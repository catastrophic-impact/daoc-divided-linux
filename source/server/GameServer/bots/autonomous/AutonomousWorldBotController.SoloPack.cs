using System;
using System.Linq;
using System.Numerics;
using DOL.AI.Brain;

namespace DOL.GS
{
    /// <summary>
    /// DR-626: solo gamebots in dungeons pull one monster, not the room (AutonomousSoloPackPolicy has the rule and the
    /// numbers). Three parts: the Darkness Falls room approach stops before the first aggro reach on the certified route and
    /// pulls that monster from there (or gives the camp up when it is too strong or brings too many adds); the camp target
    /// search prefers the target with the fewest adds and leaves a camp where every target brings too many; and a solo bot
    /// with an add on it and another about to join steps back out of reach and fights there. Parties are unchanged.
    /// </summary>
    public sealed partial class AutonomousWorldBotController
    {
        private long _soloApproachNextScanTick;
        private bool _soloApproachHeld;
        private long _nextSoloFightingRetreatTick;
        // Monsters this bot opened on from the room approach, and when: one that never came (no path, a ledge) is walked past
        // instead of being pulled again on every scan.
        private readonly System.Collections.Generic.Dictionary<GameNPC, long> _soloApproachPulls = new();
        public const long SoloApproachRepullMilliseconds = 20_000;

        private bool IsSoloForPackRules(GameBot bot) =>
            _groupDirective?.IsDynamic != true && (bot.Group?.MemberCount ?? 1) <= 1 &&
            AutonomousRealmRaid.GetView(bot.Group) == null;

        private int SoloAllowedAdds(GameBot bot) =>
            AutonomousSoloPackPolicy.AllowedAdds(bot.Level, AutonomousRvrPetCap.IsPetClass(bot),
                bot.CharacterClass != null && BotPartyRoles.IsHealingClass((eCharacterClass)bot.CharacterClass.ID));

        private bool CanPullFromRange(GameBot bot)
        {
            eCharacterClass characterClass = (eCharacterClass)(bot.CharacterClass?.ID ?? 0);
            return BotSpellPower.IsOffensiveCaster(bot) ||
                characterClass is eCharacterClass.Scout or eCharacterClass.Hunter or eCharacterClass.Ranger;
        }

        private GameNPC[] SoloAggressors(GameBot bot, ushort radius, int take) =>
            bot.GetNPCsInRadius(radius)
                .Where(npc => npc.IsAlive && IsExperienceMonster(npc) &&
                    npc.Brain is StandardMobBrain { AggroRange: > 0 } mob && mob.CanAggroTarget(bot))
                .OrderBy(npc => bot.GetDistanceTo(npc)).Take(take).ToArray();

        private static AutonomousSoloPackPolicy.Monster[] PackView(GameNPC[] monsters, GameNPC except) =>
            monsters.Where(npc => npc != except)
                .Select(npc => new AutonomousSoloPackPolicy.Monster(new(npc.X, npc.Y, npc.Z),
                    (npc.Brain as StandardMobBrain)?.AggroRange ?? 0))
                .ToArray();

        /// <summary>
        /// On a solo bot's certified Darkness Falls camp route: the first aggressive monster whose aggro reach (plus the
        /// margin) covers the next stretch of the route is pulled from where the bot stands, before the bot walks into the
        /// room. True consumes the turn (pulling, resting first, or the camp was given up).
        /// </summary>
        private bool GuardDarknessFallsSoloApproach(GameBot bot, bool leaving = false)
        {
            if (!IsSoloForPackRules(bot) || bot.Brain is not BotBrain brain || brain.HasAggro || bot.InCombat ||
                bot.IsAttacking || _darknessFallsWaypoints == null ||
                _darknessFallsNextWaypoint >= _darknessFallsWaypoints.Length)
                return false;
            long now = GameLoop.GameLoopTime;
            if (now < _soloApproachNextScanTick)
                return _soloApproachHeld;
            _soloApproachNextScanTick = now + AutonomousSoloPackPolicy.ScanMilliseconds + bot.ObjectID % 250;
            _soloApproachHeld = false;
            Zone zone = bot.CurrentZone;
            IPathfindingMgr nav = PathfindingProvider.Instance;
            if (zone == null || !nav.IsAvailable || !nav.HasNavmesh(zone))
                return false;

            Vector3 here = new(bot.X, bot.Y, bot.Z);
            int legs = Math.Min(8, _darknessFallsWaypoints.Length - _darknessFallsNextWaypoint);
            Vector3[] route = new Vector3[legs + 1];
            route[0] = here;
            Array.Copy(_darknessFallsWaypoints, _darknessFallsNextWaypoint, route, 1, legs);

            GameNPC[] aggressors = SoloAggressors(bot, 2_400, 32);
            GameNPC threat = null;
            float first = float.MaxValue;
            foreach (GameNPC npc in aggressors)
            {
                int aggro = ((StandardMobBrain)npc.Brain).AggroRange;
                Vector3 position = new(npc.X, npc.Y, npc.Z);
                if (!AutonomousDungeonPolicy.IntersectsCorridor(route, position, aggro + AutonomousSoloPackPolicy.Margin,
                        AutonomousSoloPackPolicy.ApproachLookAhead, out float along) || along >= first ||
                    npc is IGameEpicNpc || !GameServer.ServerRules.IsAllowedToAttack(bot, npc, true) ||
                    _soloApproachPulls.TryGetValue(npc, out long pulledAt) && now - pulledAt < SoloApproachRepullMilliseconds &&
                        npc.HealthPercent >= 100 ||
                    !nav.HasLineOfSight(zone, here, position, nav.DefaultFilters))
                    continue;
                threat = npc;
                first = along;
            }
            if (threat == null)
                return false;

            bot.StopMovingOnPath();
            bot.StopMoving();
            _soloApproachHeld = true;
            Vector3 at = new(threat.X, threat.Y, threat.Z);
            int pullDistance = CanPullFromRange(bot) ? AutonomousSoloPackPolicy.RangedPullDistance : 0;
            int adds = AutonomousSoloPackPolicy.AddsOnApproach(here,
                AutonomousSoloPackPolicy.EngagePoint(here, at, pullDistance), PackView(aggressors, threat));
            int allowed = SoloAllowedAdds(bot);
            ConColor con = ConLevels.GetConColor(bot.GetConLevel(threat));
            bool ready = AutonomousSoloFightReadiness.ReadyForRoutePull(bot.HealthPercent, bot.ManaPercent,
                bot.EndurancePercent, bot.MaxMana > 0);
            SoloApproachAction action = leaving
                ? AutonomousSoloPackPolicy.DecideExit(con, adds, allowed, ready)
                : AutonomousSoloPackPolicy.DecideApproach(con, MaximumTargetCon(1), adds, allowed, ready);
            switch (action)
            {
                case SoloApproachAction.WalkOn:
                    _soloApproachHeld = false;
                    if (_soloApproachPulls.Count > 16)
                        _soloApproachPulls.Clear();
                    // Not looked at again for a while: walking on is the old behaviour.
                    _soloApproachPulls[threat] = now;
                    return false;
                case SoloApproachAction.Rest:
                    BeginRoadRest(bot, now, $"Resting before pulling {threat.Name}");
                    return true;
                case SoloApproachAction.SkipCamp:
                    Log.Info($"AUTONOMOUS_SOLO_PACK_SKIP stage=approach bot={bot.Name} id={bot.DatabaseID} level={bot.Level} " +
                             $"class=\"{bot.ClassName}\" realm={GlobalConstants.RealmToName(bot.Realm)} target=\"{threat.Name}\" " +
                             $"targetLevel={threat.Level} con={con} adds={adds} allowed={allowed} camp=\"{_camp?.Id}\" " +
                             $"region={bot.CurrentRegionID} at={threat.X},{threat.Y},{threat.Z}");
                    RejectDungeonRoute(bot, $"{threat.Name} (level {threat.Level}) guards the room with {adds} more in reach; too many to pull alone");
                    return true;
                default:
                    _soloApproachHeld = false;
                    if (_soloApproachPulls.Count > 16)
                        _soloApproachPulls.Clear();
                    _soloApproachPulls[threat] = now;
                    EndRoadRest(bot);
                    bot.WakeRecoveryRest();
                    bot.TargetObject = threat;
                    _lastEngagedCon = con;
                    brain.AddToAggroList(threat, Math.Max(25, threat.EffectiveLevel * 10));
                    brain.CommitDungeonPull(threat);
                    brain.FSM.SetCurrentState(eFSMStateType.AGGRO);
                    if (BotDiagnostics.Enabled)
                        Log.Info($"AUTONOMOUS_SOLO_ROOM_PULL leaving={leaving} bot={bot.Name} id={bot.DatabaseID} level={bot.Level} " +
                                 $"class=\"{bot.ClassName}\" realm={GlobalConstants.RealmToName(bot.Realm)} target=\"{threat.Name}\" " +
                                 $"targetLevel={threat.Level} con={con} adds={adds} ranged={pullDistance > 0} " +
                                 $"distance={bot.GetDistanceTo(threat)} camp=\"{_camp?.Id}\" region={bot.CurrentRegionID}");
                    SetStatus(bot, $"Pulling {threat.Name}", GoalText(),
                        "Pulling the first monster in reach of the route from outside the room, one at a time",
                        threat.Name, _camp?.ZoneName ?? string.Empty);
                    AutonomousStuckWatchdog.MarkProgress(bot, eAutonomousProgressKind.Objective);
                    return true;
            }
        }

        /// <summary>
        /// At a dungeon camp where every live target brings more adds than a solo bot can handle: hold still (patrolling
        /// would walk into the pack) and after <see cref="AutonomousSoloPackPolicy.DenseCampGiveUpMilliseconds"/> give the
        /// camp up for half an hour so the next plan picks another. True consumes the turn.
        /// </summary>
        private bool LeaveDenseSoloCamp(GameBot bot)
        {
            if (_camp == null || _soloPackDenseTargets == 0 || _soloPackPullableTargets > 0)
            {
                _soloPackDenseSince = 0;
                return false;
            }
            long now = GameLoop.GameLoopTime;
            if (_soloPackDenseSince == 0)
                _soloPackDenseSince = now;
            if (!AutonomousSoloPackPolicy.CampTooDense(_soloPackDenseTargets, _soloPackPullableTargets, _soloPackDenseSince, now))
            {
                bot.StopMovingOnPath();
                bot.StopMoving();
                SetStatus(bot, $"Watching the {_camp.MonsterName} pack", GoalText(),
                    "Every live target here would bring others with it; waiting for one to stand apart",
                    _camp.MonsterName, _camp.ZoneName);
                return true;
            }
            Log.Info($"AUTONOMOUS_SOLO_PACK_SKIP stage=camp bot={bot.Name} id={bot.DatabaseID} level={bot.Level} " +
                     $"class=\"{bot.ClassName}\" realm={GlobalConstants.RealmToName(bot.Realm)} target=\"{_camp.MonsterName}\" " +
                     $"dense={_soloPackDenseTargets} allowed={SoloAllowedAdds(bot)} camp=\"{_camp.Id}\" region={bot.CurrentRegionID} " +
                     $"at={bot.X},{bot.Y},{bot.Z}");
            _soloPackDenseSince = 0;
            RejectDungeonRoute(bot, $"Every {_camp.MonsterName} here stands in a pack too dense to pull alone");
            return true;
        }

        /// <summary>
        /// A solo bot in a dungeon with two or more on it and another aggressive monster about to join steps back out of that
        /// monster's reach (ContinueSoloFlee keeps it moving a few seconds) and then fights what followed. True consumes the turn.
        /// </summary>
        private bool TrySoloFightingRetreat(GameBot bot, long now)
        {
            if (now < _nextSoloFightingRetreatTick || bot.CurrentZone?.IsDungeon != true || !IsSoloForPackRules(bot) ||
                bot.IsCrowdControlled || !bot.IsAlive || _soloFleeUntilTick != 0)
                return false;
            GameNPC[] foes = bot.attackComponent?.AttackerTracker?.Attackers?.OfType<GameNPC>()
                .Where(npc => npc.IsAlive && npc is not GameBot && npc.Realm == eRealm.None &&
                              npc.CurrentRegionID == bot.CurrentRegionID && npc.Brain is not IControlledBrain &&
                              bot.IsWithinRadius(npc, 2_000))
                .ToArray() ?? [];
            if (foes.Length < 2)
                return false;
            Zone zone = bot.CurrentZone;
            IPathfindingMgr nav = PathfindingProvider.Instance;
            if (zone == null || !nav.IsAvailable || !nav.HasNavmesh(zone))
                return false;
            Vector3 here = new(bot.X, bot.Y, bot.Z);
            GameNPC[] nearby = SoloAggressors(bot, (ushort)AutonomousRouteThreatPolicy.ScanRadius, 24);
            GameNPC[] idle = nearby.Where(npc => !foes.Contains(npc) && npc.Brain is StandardMobBrain { HasAggro: false } mob &&
                    bot.IsWithinRadius(npc, mob.AggroRange + AutonomousSoloPackPolicy.CountMargin) &&
                    nav.HasLineOfSight(zone, here, new(npc.X, npc.Y, npc.Z), nav.DefaultFilters))
                .ToArray();
            if (!AutonomousSoloPackPolicy.ShouldFightingRetreat(foes.Length, idle.Length, bot.HealthPercent))
                return false;
            _nextSoloFightingRetreatTick = now + AutonomousSoloFightReadiness.FleeCooldownMilliseconds;
            GameNPC[] others = nearby.Where(npc => !foes.Contains(npc)).ToArray();
            if (!BackAwayFrom(bot, nav, zone, idle[0], idle, AutonomousSoloPackPolicy.Margin, others))
                return false;
            if (bot.Brain is BotBrain brain)
                brain.PrepareForTankPull();
            _soloFleeUntilTick = now + AutonomousSoloPackPolicy.FightingRetreatMilliseconds;
            _soloFleeLastHitTick = Math.Max(now, bot.LastAttackedByEnemyTick);
            Log.Info($"AUTONOMOUS_SOLO_FIGHTING_RETREAT bot={bot.Name} id={bot.DatabaseID} level={bot.Level} class=\"{bot.ClassName}\" " +
                     $"realm={GlobalConstants.RealmToName(bot.Realm)} hp={bot.HealthPercent} foes={foes.Length} idle={idle.Length} " +
                     $"near=\"{idle[0].Name}\" camp=\"{_camp?.Id}\" region={bot.CurrentRegionID} at={bot.X},{bot.Y},{bot.Z}");
            SetStatus(bot, $"Falling back from {idle[0].Name}", GoalText(),
                $"{foes.Length} on the bot and more about to join: stepping out of their reach to fight there", idle[0].Name);
            return true;
        }
    }
}
