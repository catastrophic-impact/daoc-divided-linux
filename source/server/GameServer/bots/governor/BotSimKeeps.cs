using System;
using System.Collections.Generic;
using System.Linq;
using DOL.GS.Keeps;
using DOL.GS.ServerProperties;
using DOL.Logging;

namespace DOL.GS
{
    /// <summary>Settings for keep ownership changes by sleeping bots (daoc-divided-linux addition).</summary>
    public static class BotSimKeepProperties
    {
        [ServerProperty("bots", "bot_sim_keeps_enabled", "Sleeping RvR bots can take a frontier keep: when one realm has clearly more sleeping bots at the front of a region than the others, after a delay it takes the keep nearest the front through the normal keep capture code. Never a keep with a player or an awake bot nearby (the real fight decides there).", true)]
        public static bool ENABLED;

        [ServerProperty("bots", "bot_sim_keeps_seconds", "Seconds between keep checks per region, and the delay between choosing a keep and the capture.", 300)]
        public static int SECONDS;

        [ServerProperty("bots", "bot_sim_keeps_min_bots", "Fewest sleeping bots a realm needs at the front of a region to take a keep.", 6)]
        public static int MIN_BOTS;

        [ServerProperty("bots", "bot_sim_keeps_guard_bots_per_level", "Extra attackers a keep's guards are worth per keep level (a castle also needs a base of twice bot_sim_keeps_min_bots, a tower the base itself): sleepers cannot take a strongly upgraded keep with a handful of bots.", 2)]
        public static int GUARD_BOTS_PER_LEVEL;

        [ServerProperty("bots", "bot_sim_keeps_ratio_percent", "A realm takes a keep only with at least this percent of the strength of the strongest other realm (150 = one and a half times).", 150)]
        public static int RATIO_PERCENT;

        [ServerProperty("bots", "bot_sim_keeps_realm_cooldown_seconds", "After a realm takes a keep this way it waits this long before it takes another (other realms are not held back).", 600)]
        public static int REALM_COOLDOWN_SECONDS;

        [ServerProperty("bots", "bot_sim_keeps_front_radius", "A sleeping RvR bot counts as standing at the front of its region when it is within this distance of the front point (fighting bots stop where they meet, so this is wide).", 25000)]
        public static int FRONT_RADIUS;

        [ServerProperty("bots", "bot_sim_keeps_clear_radius", "No capture while a player or awake bot is within this distance of the keep.", 15000)]
        public static int CLEAR_RADIUS;
    }

    /// <summary>
    /// Campaign stand-in for far bots (B14): the sleeping RvR bots standing at a region's front decide who takes a keep. The decision is pure
    /// (<see cref="PickAttacker"/>, <see cref="PickKeep"/>); the capture itself is the keep's own Reset (what a killed lord does), run on the game loop.
    /// </summary>
    public static class BotSimKeeps
    {
        private static Logger _log;
        private static Logger Log => _log ??= LoggerManager.Create(typeof(BotSimKeeps));
        private static readonly Dictionary<ushort, long> NextCheck = new();
        private static readonly Dictionary<eRealm, long> LastCapture = new();

        private static bool OnCooldown(eRealm realm, long now) =>
            LastCapture.TryGetValue(realm, out long last) && now - last < Math.Max(0, BotSimKeepProperties.REALM_COOLDOWN_SECONDS) * 1000L;
        private static readonly Dictionary<ushort, (int KeepId, eRealm Attacker, long DueMs)> Pending = new();

        public readonly record struct KeepSpot(int Id, eRealm Owner, double X, double Y, int Required = 0);

        /// <summary>Attackers needed to beat a keep's guards: the base (a castle twice the tower's) plus a share per keep level. Pure.</summary>
        public static int RequiredBots(bool isTower, int keepLevel, int minBots, int perLevel) =>
            Math.Max(1, minBots) * (isTower ? 1 : 2) + Math.Max(0, keepLevel) * Math.Max(0, perLevel);

        /// <summary>The realm that may take a keep: at least minBots and ratioPercent of the strongest other realm. None otherwise. Pure.</summary>
        public static eRealm PickAttacker(IReadOnlyDictionary<eRealm, int> strength, int minBots, int ratioPercent)
        {
            eRealm best = eRealm.None;
            int bestCount = 0;
            foreach (var pair in strength)
                if (pair.Value > bestCount)
                {
                    best = pair.Key;
                    bestCount = pair.Value;
                }
            if (best == eRealm.None || bestCount < Math.Max(1, minBots))
                return eRealm.None;
            int second = strength.Where(p => p.Key != best).Select(p => p.Value).DefaultIfEmpty(0).Max();
            return bestCount * 100L >= second * (long)Math.Max(100, ratioPercent) ? best : eRealm.None;
        }

        /// <summary>The keep the attacker takes: the nearest to the front among those not already its own. -1 if none. Pure.</summary>
        public static int PickKeep(IEnumerable<KeepSpot> keeps, eRealm attacker, double frontX, double frontY, int attackers = int.MaxValue)
        {
            int id = -1;
            double best = double.MaxValue;
            foreach (KeepSpot k in keeps)
            {
                if (k.Owner == attacker || k.Required > attackers)
                    continue;
                double d = (k.X - frontX) * (k.X - frontX) + (k.Y - frontY) * (k.Y - frontY);
                if (d < best)
                {
                    best = d;
                    id = k.Id;
                }
            }
            return id;
        }

        /// <summary>Sleeping bots of the keep's owner within the radius of it: each one cancels an attacker. Pure.</summary>
        public static int Defenders(IEnumerable<(int Realm, double X, double Y)> bots, eRealm owner, double keepX, double keepY, double radius) =>
            bots.Count(b => b.Realm == (int)owner && (b.X - keepX) * (b.X - keepX) + (b.Y - keepY) * (b.Y - keepY) <= radius * radius);

        /// <summary>Called from the simulation step with every sleeping PvP bot (alive and dead).</summary>
        public static void Step(IEnumerable<(OfflineWorldBotRecord Record, BotSim.State State, double Seconds)> fighters)
        {
            if (!BotSimKeepProperties.ENABLED)
                return;
            long now = Environment.TickCount64;
            long interval = Math.Max(5, BotSimKeepProperties.SECONDS) * 1000L;
            foreach (var group in fighters.Where(f => f.Record.ObjectiveKind == "RvR" && !f.State.Dead).GroupBy(f => f.State.Region))
            {
                ushort region = group.Key;
                if (!BotSim.TryGetFront(region, out double fx, out double fy))
                    continue;
                var strength = new Dictionary<eRealm, int>();
                foreach (var f in group)
                {
                    double dx = f.State.X - fx, dy = f.State.Y - fy;
                    double frontRadius = Math.Max(1, BotSimKeepProperties.FRONT_RADIUS);
                    if (dx * dx + dy * dy <= frontRadius * frontRadius) // standing at the front, not walking there
                        strength[(eRealm)f.Record.Realm] = strength.GetValueOrDefault((eRealm)f.Record.Realm) + 1;
                }
                if (Pending.TryGetValue(region, out var pending))
                {
                    if (now < pending.DueMs)
                        continue;
                    Pending.Remove(region);
                    if (PickAttacker(strength, BotSimKeepProperties.MIN_BOTS, BotSimKeepProperties.RATIO_PERCENT) == pending.Attacker && !OnCooldown(pending.Attacker, now))
                        Capture(region, pending.KeepId, pending.Attacker);
                    continue;
                }
                if (NextCheck.TryGetValue(region, out long next) && now < next)
                    continue;
                NextCheck[region] = now + interval;
                eRealm attacker = PickAttacker(strength, BotSimKeepProperties.MIN_BOTS, BotSimKeepProperties.RATIO_PERCENT);
                if (attacker == eRealm.None || OnCooldown(attacker, now))
                    continue;
                var keeps = GameServer.KeepManager.GetKeepsOfRegion(region)
                    .Where(k => k is not RelicGameKeep && !k.IsPortalKeep && !k.IsBattlegroundKeep && k.Realm != eRealm.None)
                    .Select(k => new KeepSpot(k.KeepID, k.Realm, k.X, k.Y,
                        RequiredBots(k is GameKeepTower, k.Level, BotSimKeepProperties.MIN_BOTS, BotSimKeepProperties.GUARD_BOTS_PER_LEVEL) +
                        Defenders(group.Select(f => (f.Record.Realm, f.State.X, f.State.Y)), k.Realm, k.X, k.Y, BotSimKeepProperties.CLEAR_RADIUS)))
                    .ToList();
                int keepId = PickKeep(keeps, attacker, fx, fy, strength.GetValueOrDefault(attacker));
                if (keepId < 0)
                    continue;
                Pending[region] = (keepId, attacker, now + interval);
                Log.Info($"SIM_keep chosen region={region} keep={keepId} attacker={attacker} bots={strength.GetValueOrDefault(attacker)}");
            }
        }

        private static void Capture(ushort region, int keepId, eRealm attacker)
        {
            _ = new ECSGameTimer(null, _ =>
            {
                try
                {
                    AbstractGameKeep keep = GameServer.KeepManager.GetKeepByID(keepId);
                    if (keep == null || keep.Realm == attacker || keep.CurrentRegion == null || keep.InCombat)
                        return 0;
                    long radius = Math.Max(0, BotSimKeepProperties.CLEAR_RADIUS);
                    bool Near(GameObject o) => o != null && o.CurrentRegionID == region &&
                        (long)(o.X - keep.X) * (o.X - keep.X) + (long)(o.Y - keep.Y) * (o.Y - keep.Y) <= radius * radius;
                    if (ClientService.Instance.GetPlayersOfRegion(keep.CurrentRegion).Any(Near) ||
                        AutonomousBotRegistry.Snapshot().Any(b => b.ObjectState == GameObject.eObjectState.Active && Near(b)))
                    {
                        Log.Info($"SIM_keep skipped region={region} keep={keepId}: someone is near");
                        return 0;
                    }
                    Log.Info($"SIM_keep captured region={region} keep={keep.Name} {keep.Realm}->{attacker}");
                    keep.Reset(attacker);
                    LastCapture[attacker] = Environment.TickCount64;
                }
                catch (Exception ex)
                {
                    Log.Error($"SIM_keep capture failed: {ex}");
                }
                return 0;
            }, 1);
        }
    }
}
