using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DOL.Logging;

namespace DOL.GS
{
    /// <summary>
    /// daoc-divided-linux (owner 2027-01-01). Sleeping bots pick their own goals (only bots in the world did, so a fresh roster
    /// never got a PvP one), and while a player is in an Old Frontiers zone three quarters of each realm's level 50 bots
    /// are on RvR, brought into that player's region to patrol around them.
    /// </summary>
    public static class BotSimFrontier
    {
        public const double HuntedLevelFiftyShare = 0.75;
        public const double PatrolRadius = 12000;
        private const long PatrolLegMs = 180_000;

        private static readonly Logger Log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        /// <summary>Where players are in Old Frontiers zones, by region.</summary>
        private static volatile Dictionary<ushort, (int X, int Y)[]> _players = new();

        /// <summary>Whether any player is in an Old Frontiers zone.</summary>
        public static bool PlayersOut => _players.Count > 0;

        public static bool InOldFrontier(int region, int x, int y) =>
            WorldMgr.GetRegion((ushort) region)?.GetZone(x, y)?.IsOF == true;

        /// <summary>How many more of a realm's level 50 bots the draft takes. Pure.</summary>
        public static int DraftCount(int levelFifties, int onRvr) =>
            Math.Max(0, (int) Math.Ceiling(levelFifties * HuntedLevelFiftyShare) - onRvr);

        /// <summary>The spot near a player a sleeping bot walks to; it changes every few minutes, so bots roam.</summary>
        public static bool TryPatrolSpot(ushort region, long botId, long nowMs, out double x, out double y)
        {
            x = y = 0;
            if (!_players.TryGetValue(region, out (int X, int Y)[] players) || players.Length == 0)
                return false;
            (int px, int py) = players[(int) ((ulong) botId % (ulong) players.Length)];
            (x, y) = BotSim.FrontSpot(px, py, botId + nowMs / PatrolLegMs * 7919, PatrolRadius);
            return true;
        }

        public static void Step(IReadOnlyCollection<OfflineWorldBotRecord> sleeping)
        {
            _players = ClientService.Instance.GetPlayers()
                .Where(p => p.ObjectState == GameObject.eObjectState.Active && p.CurrentZone?.IsOF == true)
                .GroupBy(p => p.CurrentRegionID)
                .ToDictionary(g => g.Key, g => g.Select(p => (p.X, p.Y)).ToArray());

            DateTime utcNow = DateTime.UtcNow;
            OfflineWorldBotRecord[] free = sleeping.Where(r => !BracketBotService.IsManaged(r.BotId)).ToArray();
            foreach (OfflineWorldBotRecord record in free)
                if (!AutonomousObjectiveAssignments.HasActiveRvrTenure(record, utcNow) &&
                    !AutonomousObjectiveAssignments.HasActivePveAssignment(record, utcNow))
                    Assign(record, AutonomousObjectiveAssignments.RollObjective(record.Level,
                        AutonomousObjectiveAssignments.IsRvrEligible(record, utcNow)), utcNow);

            if (_players.Count == 0)
                return;

            foreach (var realm in AutonomousPopulationController.CachedRoster.Where(r => r.Level >= 50).GroupBy(r => r.Realm))
            {
                int need = DraftCount(realm.Count(), realm.Count(r => r.ObjectiveKind == "RvR"));
                foreach (OfflineWorldBotRecord record in free.Where(r => r.Realm == realm.Key && r.Level >= 50 && r.ObjectiveKind != "RvR").Take(need))
                    Assign(record, eAutonomousObjectiveKind.RvR, utcNow);
            }

            // Sleeping bots never leave their region by themselves, so enemies are brought in at their own side's entry.
            ushort[] hunted = _players.Keys.ToArray();
            foreach (OfflineWorldBotRecord record in free)
            {
                if (record.Level < 50 || record.ObjectiveKind != "RvR" || !record.IsAlive)
                    continue;
                if (BotSim.TryGetState(record.BotId, out BotSim.State state) && (state.Dead || hunted.Contains(state.Region)))
                    continue;
                if (hunted.Contains((ushort) record.RegionId) && InOldFrontier(record.RegionId, record.X, record.Y))
                    continue;
                ushort region = hunted[(int) ((ulong) record.BotId % (ulong) hunted.Length)];
                if (!TryEntry((eRealm) record.Realm, region, out int x, out int y, out int z))
                    continue;
                record.RegionId = region;
                record.X = x;
                record.Y = y;
                record.Z = z;
                record.Dirty = true;
                GameServer.Database.SaveObject(record);
                BotSim.Forget(record.BotId);
                Log.Info($"SIM_ frontier draft bot={record.BotId} realm={record.Realm} region={region}");
            }
        }

        private static bool TryEntry(eRealm realm, ushort region, out int x, out int y, out int z)
        {
            x = y = z = 0;
            foreach (var keep in AutonomousRvrStaging.BorderKeeps(realm))
                if (keep.RegionId == region)
                {
                    (x, y, z) = ((int) keep.Position.X, (int) keep.Position.Y, (int) keep.Position.Z);
                    return true;
                }
            var passage = AutonomousFrontierTransport.Destination(realm, region);
            if (passage == null || passage.Medallion == "home_necklace")
                return false;
            (x, y, z) = ((int) passage.Location.X, (int) passage.Location.Y, (int) passage.Location.Z);
            return true;
        }

        private static void Assign(OfflineWorldBotRecord record, eAutonomousObjectiveKind kind, DateTime utcNow)
        {
            bool changed = record.ObjectiveKind != kind.ToString();
            bool rvr = kind == eAutonomousObjectiveKind.RvR;
            record.ObjectiveKind = kind.ToString();
            record.ObjectiveAssignmentId = $"sleep-{record.BotId}-{utcNow.Ticks}-{kind}";
            record.ObjectiveAssignedUtc = utcNow.ToString("O");
            record.ObjectiveExpiresUtc = utcNow.Add(rvr ? AutonomousObjectiveAssignments.RollRvrTenure()
                : AutonomousObjectiveAssignments.RollPveTenure()).ToString("O");
            record.ObjectivePveMode = rvr ? string.Empty : eAutonomousPveCompletionMode.Time.ToString();
            record.ObjectivePhase = "Chosen while away";
            if (changed || !rvr) // a new PvE task picks a new camp, so bots move on to dungeons and other places
            {
                record.CurrentCampId = string.Empty;
                BotSim.Forget(record.BotId);
            }
            record.Dirty = true;
            GameServer.Database.SaveObject(record);
        }
    }
}
