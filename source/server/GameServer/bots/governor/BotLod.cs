using System;
using System.Reflection;
using System.Threading;
using DOL.Events;
using DOL.GS.ServerProperties;
using DOL.Logging;

namespace DOL.GS
{
    /// <summary>Settings for level-of-detail bots (daoc-divided-linux addition, not part of DividedRealms).</summary>
    public static class BotLodProperties
    {
        [ServerProperty("bots", "bot_lod_enabled", "Level-of-detail bots: ordinary bots are only in the world while a player is within the wake distance; the rest stay logged out (no pathfinding, no memory). Read live.", true)]
        public static bool ENABLED;

        [ServerProperty("bots", "bot_lod_wake_distance", "A logged-out bot logs in when a player in the same region is closer than this (game units).", 30000)]
        public static int WAKE_DISTANCE;

        [ServerProperty("bots", "bot_lod_xp_percent_per_hour", "While a bot is logged out by level-of-detail it earns this percent of its current level's experience per hour (it never levels up while away: it stops just short and levels when it is back in the world). Only for bots on a PvE task, below level 50.", 8)]
        public static int XP_PERCENT_PER_HOUR;

        [ServerProperty("bots", "bot_lod_copper_per_level_hour", "Copper a bot earns per level per hour while logged out by level-of-detail (100 = 1 silver).", 100)]
        public static int COPPER_PER_LEVEL_HOUR;

        [ServerProperty("bots", "bot_lod_max_away_hours", "The most hours of away progress a bot is credited at once.", 12)]
        public static int MAX_AWAY_HOURS;

        [ServerProperty("bots", "bot_lod_rp_per_level_hour", "Realm points a bot earns per level per hour while logged out by level-of-detail, when its task is RvR or a battleground (a simple stand-in for fighting nobody is watching; 5 = about 250 an hour at level 50). 0 = none.", 5)]
        public static int RP_PER_LEVEL_HOUR;

        [ServerProperty("bots", "bot_lod_sleep_distance", "A bot in the world may log out (when it is idle) once every player in its region is farther than this. Keep it above the wake distance so bots do not flap.", 40000)]
        public static int SLEEP_DISTANCE;

        [ServerProperty("bots", "bot_lod_lookahead_seconds", "Bots also wake near where a fast player (mount, flight) will be this many seconds from now, going by the player's last movement. 0 = off.", 20)]
        public static int LOOKAHEAD_SECONDS;
    }

    /// <summary>
    /// Which bots need to be in the world: only those near a player. Hooked into BotOnline (<c>Active</c>,
    /// <c>Pulse</c>, <c>WantsOnline</c>; see UPSTREAM.md), which already logs bots out safely (only idle, ungrouped bots, never
    /// mid-siege or mid-trip) and keeps the population controller from logging them back in. A logged-out bot is just its saved
    /// record, so it costs no pathfinding and no navmesh tiles.
    /// </summary>
    public static class BotLod
    {
        private static Logger _log; // created on first use: LoggerManager hands out a NullLogger before it is initialized
        private static Logger Log => _log ??= LoggerManager.Create(typeof(BotLod));

        public readonly record struct Spot(ushort Region, int X, int Y);

        private static Timer _timer;
        private static DateTime _serverStartedUtc = DateTime.UtcNow;
        private static volatile Spot[] _players = Array.Empty<Spot>();
        private static System.Collections.Generic.Dictionary<GamePlayer, Spot> _lastSeen = new();
        private const int MaxLookaheadUnits = 90_000;

        public static bool Enabled => BotLodProperties.ENABLED;

        [GameServerStartedEvent]
        public static void OnServerStarted(DOLEvent e, object sender, EventArgs args)
        {
            _serverStartedUtc = DateTime.UtcNow;
            _timer = new Timer(Tick, null, 2_000, 3_000);
        }

        [GameServerStoppedEvent]
        public static void OnServerStopped(DOLEvent e, object sender, EventArgs args)
        {
            _timer?.Dispose();
            _timer = null;
        }

        /// <summary>The rule, apart from the clock and the server, so it can be tested. A record with no saved position is always wanted
        /// (a fresh bot has to log in once to be placed).</summary>
        public static bool WantsOnline(int region, int x, int y, bool isOnline, Spot[] players, int wakeDistance, int sleepDistance)
        {
            if (region <= 0 || (x == 0 && y == 0))
                return true;
            long limit = Math.Max(0, isOnline ? Math.Max(wakeDistance, sleepDistance) : wakeDistance);
            long limitSquared = limit * limit;
            foreach (Spot player in players)
            {
                if (player.Region != region)
                    continue;
                long dx = player.X - x, dy = player.Y - y;
                if (dx * dx + dy * dy <= limitSquared)
                    return true;
            }
            return false;
        }

        /// <summary>A bot's group may log out with it when level-of-detail is on, no human is in the group, and every member is far from every player
        /// (so they all leave together; the autonomous group coordinator forms new groups when they wake). Pure.</summary>
        public static bool GroupMaySleep(bool enabled, bool humanInGroup, bool playerLed, System.Collections.Generic.IEnumerable<bool> membersWantOnline)
        {
            if (!enabled || humanInGroup || playerLed)
                return false;
            foreach (bool wants in membersWantOnline)
                if (wants)
                    return false;
            return true;
        }

        public static bool GroupMaySleep(GameBot bot)
        {
            if (!Enabled || bot?.Group == null)
                return false;
            bool human = false;
            var wants = new System.Collections.Generic.List<bool>();
            foreach (GameLiving member in bot.Group.GetMembersInTheGroup())
            {
                if (member is GameBot other)
                    wants.Add(WantsOnline(other.PersistentRecord));
                else if (member is GamePlayer)
                    human = true;
            }
            return GroupMaySleep(true, human, bot.IsPlayerLedGroup, wants);
        }

        /// <summary>Away progress, pure: experience and copper a PvE bot earned while it was logged out. Experience stops one point short
        /// of the next level (the bot levels itself when it is back in the world); nothing at level 50 or for a bot that is not on PvE.</summary>
        public static (long Experience, long Copper) AwayGain(int level, long experience, long xpAtLevel, long xpAtNextLevel, bool pve,
            double awaySeconds, int percentPerHour, int copperPerLevelHour, int maxHours)
        {
            if (!pve || level < 1 || level >= 50 || awaySeconds <= 0)
                return (0, 0);
            double hours = Math.Min(awaySeconds / 3600.0, Math.Max(0, maxHours));
            long span = Math.Max(0, xpAtNextLevel - xpAtLevel);
            long xp = (long)(span * (Math.Max(0, percentPerHour) / 100.0) * hours);
            long room = Math.Max(0, xpAtNextLevel - 1 - experience);
            xp = Math.Min(xp, room);
            long copper = (long)(level * (long)Math.Max(0, copperPerLevelHour) * hours);
            return (xp, copper);
        }

        /// <summary>Away realm points, pure: only for a bot on an RvR or battleground task (level 1 and up, same hour cap as the other gains).</summary>
        public static long AwayRealmPoints(int level, bool rvr, double awaySeconds, int rpPerLevelHour, int maxHours)
        {
            if (!rvr || level < 1 || awaySeconds <= 0)
                return 0;
            double hours = Math.Min(awaySeconds / 3600.0, Math.Max(0, maxHours));
            return (long)(level * (long)Math.Max(0, rpPerLevelHour) * hours);
        }

        /// <summary>Called when a logged-out bot is about to log in: credits what it earned while away (saved time of the logout, but not
        /// before this server run began, so server downtime earns nothing).</summary>
        public static void CreditAwayTime(OfflineWorldBotRecord record)
        {
            if (!Enabled || record == null || record.IsOnline)
                return;
            if (!DateTime.TryParse(record.LastSavedUtc, null, System.Globalization.DateTimeStyles.RoundtripKind, out DateTime left))
                return;
            DateTime from = left > _serverStartedUtc ? left : _serverStartedUtc;
            bool pve = record.ObjectiveKind == "SoloPve" || record.ObjectiveKind == "GroupPve";
            bool rvr = record.ObjectiveKind == "RvR" || record.ObjectiveKind == "Battleground";
            double away = (DateTime.UtcNow - from).TotalSeconds;
            long rp = AwayRealmPoints(record.Level, rvr, away, BotLodProperties.RP_PER_LEVEL_HOUR, BotLodProperties.MAX_AWAY_HOURS);
            if (rp > 0)
            {
                record.RealmPoints += rp;
                Log.Info($"LOD_away progress bot={record.BotId} level={record.Level} +{rp} realm points");
            }
            if (record.Level < 1 || record.Level >= 50)
                return;
            if (record.Level >= AutonomousBotGoalPolicy.Settings.LevelSpread.StopLevelFor(record.BotId))
                pve = false; // held at its level-spread stop: no experience, copper still
            (long xp, long copper) = AwayGain(record.Level, record.Experience, GamePlayer.GetExperienceAmountForLevel(record.Level),
                GamePlayer.GetExperienceAmountForLevel(record.Level + 1), pve, (DateTime.UtcNow - from).TotalSeconds,
                BotLodProperties.XP_PERCENT_PER_HOUR, BotLodProperties.COPPER_PER_LEVEL_HOUR, BotLodProperties.MAX_AWAY_HOURS);
            if (xp <= 0 && copper <= 0)
                return;
            record.Experience += xp;
            record.MoneyCopper += copper;
            Log.Info($"LOD_away progress bot={record.BotId} level={record.Level} +{xp} xp +{copper} copper");
        }

        /// <summary>Uses the live bot's position when it is in the world (the saved one is only written now and then).</summary>
        public static bool WantsOnline(OfflineWorldBotRecord record)
        {
            if (record == null || !Enabled)
                return true;
            BotSim.EnsureStarted(); BotSleepRegionChat.EnsureStarted(); BotSleepInvite.EnsureStarted(); BotSleepGuildChat.EnsureStarted();
            if (AutonomousBotRegistry.TryGet(record.BotId, out GameBot bot) && bot != null && bot.ObjectState == GameObject.eObjectState.Active)
                return WantsOnline(bot.CurrentRegionID, bot.X, bot.Y, true, _players, BotLodProperties.WAKE_DISTANCE, BotLodProperties.SLEEP_DISTANCE);
            return WantsOnline(record.RegionId, record.X, record.Y, record.IsOnline, _players, BotLodProperties.WAKE_DISTANCE, BotLodProperties.SLEEP_DISTANCE);
        }

        /// <summary>Saved records of bots that are asleep right now (LOD on, not in the world), for /who. Realm 0 = every realm.</summary>
        public static System.Collections.Generic.List<OfflineWorldBotRecord> Sleeping(int realm)
        {
            var list = new System.Collections.Generic.List<OfflineWorldBotRecord>();
            if (!Enabled)
                return list;
            foreach (OfflineWorldBotRecord record in AutonomousPopulationController.CachedRoster)
            {
                if (record == null || record.IsRetired || (realm != 0 && record.Realm != realm))
                    continue;
                if (AutonomousBotRegistry.TryGet(record.BotId, out GameBot live) && live != null)
                    continue;
                list.Add(record);
            }
            list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            return list;
        }

        /// <summary>The sleeping bot an invite by name means: exact name first, else a single prefix match. Pure.</summary>
        public static OfflineWorldBotRecord FindSleepingByName(System.Collections.Generic.IEnumerable<OfflineWorldBotRecord> sleeping, string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return null;
            OfflineWorldBotRecord partial = null;
            int partials = 0;
            foreach (OfflineWorldBotRecord record in sleeping)
            {
                if (record.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                    return record;
                if (record.Name.StartsWith(name, StringComparison.OrdinalIgnoreCase))
                {
                    partial = record;
                    partials++;
                }
            }
            return partials == 1 ? partial : null;
        }

        /// <summary>/invite &lt;name&gt; for a bot that is logged out by level-of-detail: logs it in beside the player, then invites it once it is in
        /// the world. False when no sleeping bot of the player's realm (or any realm with co-op) has that name, so the command goes on.</summary>
        public static bool TryWakeForInvite(GamePlayer player, string name, System.Collections.Generic.IEnumerable<eRealm> realms)
        {
            if (!Enabled || player == null)
                return false;
            OfflineWorldBotRecord record = null;
            foreach (eRealm realm in realms)
                if ((record = FindSleepingByName(Sleeping((int)realm), name)) != null)
                    break;
            if (record == null || !record.IsAlive)
                return false;
            return WakeBeside(player, record);
        }

        /// <summary>Logs a sleeping bot in beside the player and invites it into the player's group once it is in the world (used by /invite and by the sleeper's own invite box).</summary>
        public static bool WakeBeside(GamePlayer player, OfflineWorldBotRecord record)
        {
            long botId = record.BotId;
            string botName = record.Name;
            ushort region = player.CurrentRegionID;
            int x = player.X + Random.Shared.Next(-150, 151), y = player.Y + Random.Shared.Next(-150, 151), z = player.Z;
            bool queued = AutonomousPopulationController.QueueLogin(botId, r =>
            {
                r.RegionId = region;
                r.X = x;
                r.Y = y;
                r.Z = z;
                BotSim.MoveForWake(botId, region, x, y, z); // else the simulated spot replaces the player's when it logs in
            });
            if (!queued)
            {
                ChatUtil.SendSystemMessage(player, $"{botName} is not available right now. Try again in a moment.");
                return true;
            }
            ChatUtil.SendSystemMessage(player, $"{botName} is on the way.");
            int tries = 0;
            Timer waiter = null;
            waiter = new Timer(_ =>
            {
                try
                {
                    bool here = AutonomousBotRegistry.TryGet(botId, out GameBot bot) && bot != null && bot.ObjectState == GameObject.eObjectState.Active;
                    if (!here && ++tries < 40)
                        return;
                    waiter?.Dispose();
                    if (here && player.ObjectState == GameObject.eObjectState.Active)
                        NpcService.Instance.Post(_ => BotGroupInvite.TryInvite(player, bot), 0);
                    else
                        ChatUtil.SendSystemMessage(player, $"{botName} could not be reached.");
                }
                catch (Exception exception)
                {
                    Log.Warn("Bot LOD invite wake failed", exception);
                }
            }, null, 1_000, 1_000);
            return true;
        }

        /// <summary>Same filters as the in-world bot lines of /who, applied to a saved record. Pure.</summary>
        public static bool MatchesWho(string[] args, string name, string className, string zone, int level, bool inFrontiers)
        {
            if (args.Length < 2 || args[1].Equals("all", StringComparison.OrdinalIgnoreCase) || args[1].Equals("nogroup", StringComparison.OrdinalIgnoreCase))
                return true;
            string first = args[1].ToLowerInvariant();
            if (first == "frontiers")
                return inFrontiers;
            if (first is "help" or "staff" or "gm" or "admin" or "cg" or "bg" or "adv" or "rp" or "hc" or "hardcore")
                return false;
            if (int.TryParse(first, out int minimum))
            {
                if (args.Length > 2 && int.TryParse(args[2], out int maximum))
                    return level >= Math.Min(minimum, maximum) && level <= Math.Max(minimum, maximum);
                return level == minimum;
            }
            for (int i = 1; i < args.Length; i++)
            {
                string f = args[i];
                if (!(name ?? "").StartsWith(f, StringComparison.OrdinalIgnoreCase) && !(className ?? "").StartsWith(f, StringComparison.OrdinalIgnoreCase)
                    && !(zone ?? "").Contains(f, StringComparison.OrdinalIgnoreCase))
                    return false;
            }
            return true;
        }

        /// <summary>Where a player will be after lookaheadSeconds if it keeps its last movement (same region only; capped so a teleport does not
        /// throw it across the map). Null when it has not moved or there is no earlier sample. Pure.</summary>
        public static Spot? Project(Spot? previous, Spot current, double elapsedSeconds, int lookaheadSeconds)
        {
            if (previous == null || previous.Value.Region != current.Region || elapsedSeconds <= 0 || lookaheadSeconds <= 0)
                return null;
            double vx = (current.X - previous.Value.X) / elapsedSeconds, vy = (current.Y - previous.Value.Y) / elapsedSeconds;
            double dx = vx * lookaheadSeconds, dy = vy * lookaheadSeconds;
            double length = Math.Sqrt(dx * dx + dy * dy);
            if (length < 5000)
                return null; // slower than a run (about 190 units/s): the normal radius covers it
            if (length > MaxLookaheadUnits)
            {
                dx *= MaxLookaheadUnits / length;
                dy *= MaxLookaheadUnits / length;
            }
            return new Spot(current.Region, current.X + (int)dx, current.Y + (int)dy);
        }

        /// <summary>"playerDistance=N" to the nearest player (or pretended one) in the region, for diagnostics.</summary>
        public static string DescribePlayerDistance(int region, int x, int y)
        {
            double best = double.MaxValue;
            foreach (Spot player in _players)
                if (player.Region == region)
                    best = Math.Min(best, Math.Sqrt((double)(player.X - x) * (player.X - x) + (double)(player.Y - y) * (player.Y - y)));
            return best == double.MaxValue ? "playerDistance=none-in-region" : $"playerDistance={best:F0}";
        }

        private static void Tick(object state)
        {
            try
            {
                if (!Enabled)
                {
                    if (_players.Length > 0)
                        _players = Array.Empty<Spot>();
                    return;
                }
                var list = new System.Collections.Generic.List<Spot>();
                var seen = new System.Collections.Generic.Dictionary<GamePlayer, Spot>();
                foreach (GamePlayer player in ClientService.Instance.GetPlayers())
                    if (player.ObjectState == GameObject.eObjectState.Active)
                    {
                        var spot = new Spot(player.CurrentRegionID, player.X, player.Y);
                        list.Add(spot);
                        seen[player] = spot;
                        if (_lastSeen.TryGetValue(player, out Spot before) && Project(before, spot, 3.0, BotLodProperties.LOOKAHEAD_SECONDS) is Spot ahead)
                            list.Add(ahead);
                    }
                _lastSeen = seen;
                // For measuring without a client: "region,x,y" where a player is pretended to stand.
                if (Environment.GetEnvironmentVariable("DAOC_LOD_FAKE_PLAYER")?.Split(',') is { Length: 3 } fake &&
                    int.TryParse(fake[0], out int fakeRegion) && int.TryParse(fake[1], out int fakeX) && int.TryParse(fake[2], out int fakeY))
                    list.Add(new Spot((ushort)fakeRegion, fakeX, fakeY));
                _players = list.ToArray();
            }
            catch (Exception exception)
            {
                Log.Warn("Bot LOD tick failed", exception);
            }
        }
    }
}
