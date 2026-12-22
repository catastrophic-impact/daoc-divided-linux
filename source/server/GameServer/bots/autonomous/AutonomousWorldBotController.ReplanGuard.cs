using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using DOL.AI.Brain;

namespace DOL.GS
{
    public sealed partial class AutonomousWorldBotController
    {
        // DR-637: where the bot walked recently (newest last), for stepping back the way it came.
        private readonly List<Vector3> _replanTrail = new();
        private ushort _replanTrailRegion;
        private long _nextReplanGuardScanTick;
        private bool _replanSteppingBack;
        private int _replanStepBacks;
        private long _nextReplanNoWayLogTick;
        // More step-backs than this while waiting for one plan: let the plan move the bot on instead.
        private const int ReplanStepBackLimit = 4;

        private void RecordReplanTrail(GameBot bot)
        {
            if (bot.CurrentRegionID == 0)
                return;
            AutonomousReplanGuardPolicy.Record(_replanTrail, ref _replanTrailRegion, bot.CurrentRegionID,
                new Vector3(bot.X, bot.Y, bot.Z));
        }

        /// <summary>
        /// DR-637: a solo PvE bot with no camp (giving one up, or waiting for the next plan) does not stand still inside a
        /// monster's reach. It walks out of the pack's reach, or back along its own trail; with no way out it stays and
        /// defends (the combat block above owns any fight). With nothing in reach, a bot hurt by its last fight rests while
        /// it waits. True consumes the turn.
        /// </summary>
        private bool GuardReplanWait(GameBot bot, long now)
        {
            if (_camp != null)
            {
                _replanStepBacks = 0;
                _replanSteppingBack = false;
                return false;
            }
            if (!IsSoloForPackRules(bot) || !bot.IsAlive || bot.IsCasting || bot.IsOnStableMasterRoute ||
                AutonomousObjectiveAssignments.KindFor(bot) is not (eAutonomousObjectiveKind.SoloPve or eAutonomousObjectiveKind.GroupPve))
                return false;
            if (_replanSteppingBack)
            {
                if (AutonomousReplanGuardPolicy.MoveInProgress(bot))
                    return true;
                _replanSteppingBack = false;
            }
            if (AutonomousReplanGuardPolicy.MoveInProgress(bot) || now < _nextReplanGuardScanTick)
                return false;
            int scanDelay = AutonomousReplanGuardPolicy.ScanMilliseconds + bot.ObjectID % 200;
            _nextReplanGuardScanTick = now + scanDelay;

            Zone zone = bot.CurrentZone;
            if (zone == null || IsSafeArea(bot))
                return false;
            int margin = AutonomousReplanGuardPolicy.Margin(zone.IsDungeon);
            GameNPC[] aggressors = SoloAggressors(bot, 2_400, 32);
            Vector3 here = new(bot.X, bot.Y, bot.Z);
            GameNPC[] threats = aggressors.Where(npc =>
                    AutonomousReplanGuardPolicy.Slack(here, Monster(npc), margin) < 0 &&
                    GameServer.ServerRules.IsAllowedToAttack(bot, npc, true))
                .ToArray();
            if (threats.Length == 0)
            {
                _replanStepBacks = 0;
                if (_nextPlanTick > now && aggressors.Length > 0 && bot.Brain is BotBrain watching)
                {
                    float closest = float.MaxValue;
                    foreach (GameNPC npc in aggressors)
                        if (npc.IsMoving)
                            closest = Math.Min(closest, AutonomousReplanGuardPolicy.Slack(here, Monster(npc), margin));
                    watching.ThinkInterval = AutonomousReplanGuardPolicy.WaitInterval(watching.ThinkInterval, scanDelay, closest);
                }
                return HoldRoadRest(bot, now);
            }
            if (_replanStepBacks >= ReplanStepBackLimit)
                return false;

            IPathfindingMgr nav = PathfindingProvider.Instance;
            if (!nav.IsAvailable || !nav.HasNavmesh(zone))
                return false;
            EndRoadRest(bot);
            bot.WakeRecoveryRest();
            GameNPC nearest = threats[0];
            string waiting = bot.ActivityBeforeFight;
            if (BackAwayFrom(bot, nav, zone, nearest, threats, margin, aggressors) &&
                AutonomousReplanGuardPolicy.MoveInProgress(bot))
                return StartedStepBack(bot, nearest, threats.Length, "pack", margin, waiting);

            AutonomousSoloPackPolicy.Monster[] all = aggressors.Select(Monster).ToArray();
            int pick = AutonomousReplanGuardPolicy.PickTrailPoint(_replanTrail, here, all, margin);
            if (pick >= 0)
            {
                Vector3 point = _replanTrail[pick];
                Vector3? found = nav.GetClosestPoint(zone, point, 64, 64, 256, nav.DefaultFilters);
                if (found is { } floor && AutonomousZoneItinerary.HasCompleteCorridor(nav, zone, here, floor))
                {
                    bot.PathTo(floor, bot.MaxSpeed);
                    float walk = Vector2.Distance(new(here.X, here.Y), new(floor.X, floor.Y));
                    _nextPlanTick = Math.Max(_nextPlanTick, now + (long)(walk * 1000 / Math.Max((short)50, bot.MaxSpeed)) + 1_000);
                    SetStatus(bot, $"Stepping back from {nearest.Name}", "Find a reachable level-appropriate XP camp",
                        "Walking back the way it came, out of reach, before choosing another camp", nearest.Name);
                    return StartedStepBack(bot, nearest, threats.Length, "trail", margin, waiting, walk);
                }
            }
            // No way out: stay and defend; look again in a few seconds (each BackAwayFrom failure is logged).
            _nextReplanGuardScanTick = now + AutonomousReplanGuardPolicy.BlockedRetryMilliseconds;
            if (bot.Brain is BotBrain blocked)
                blocked.ThinkInterval = Math.Min(blocked.ThinkInterval, AutonomousReplanGuardPolicy.BlockedRetryMilliseconds);
            if (now >= _nextReplanNoWayLogTick && BotDiagnostics.Enabled)
            {
                _nextReplanNoWayLogTick = now + 30_000;
                Log.Info($"AUTONOMOUS_REPLAN_STEP_BACK result=no_way_out bot={bot.Name} id={bot.DatabaseID} level={bot.Level} " +
                         $"target=\"{nearest.Name}\" threats={threats.Length} trail={_replanTrail.Count} region={bot.CurrentRegionID} " +
                         $"zone=\"{zone.Description}\" at={bot.X},{bot.Y},{bot.Z}");
            }
            return false;
        }

        private bool StartedStepBack(GameBot bot, GameNPC threat, int threats, string way, int margin, string waiting, float walk = -1)
        {
            _replanSteppingBack = true;
            _replanStepBacks++;
            if (BotDiagnostics.Enabled)
                Log.Info($"AUTONOMOUS_REPLAN_STEP_BACK result=walking way={way} bot={bot.Name} id={bot.DatabaseID} level={bot.Level} " +
                         $"class=\"{bot.ClassName}\" realm={GlobalConstants.RealmToName(bot.Realm)} target=\"{threat.Name}\" " +
                         $"targetLevel={threat.Level} threats={threats} margin={margin} walk={(walk < 0 ? "-" : walk.ToString("0"))} " +
                         $"waiting=\"{waiting}\" region={bot.CurrentRegionID} zone=\"{bot.CurrentZone?.Description}\" " +
                         $"at={bot.X},{bot.Y},{bot.Z}");
            AutonomousStuckWatchdog.MarkProgress(bot, eAutonomousProgressKind.Objective);
            return true;
        }

        private static AutonomousSoloPackPolicy.Monster Monster(GameNPC npc) =>
            new(new Vector3(npc.X, npc.Y, npc.Z), (npc.Brain as StandardMobBrain)?.AggroRange ?? 0);
    }
}
