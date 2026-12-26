using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using DOL.Database;
using DOL.Events;
using DOL.GS.ServerProperties;
using DOL.Logging;
using OfflineDaoc.Configuration;

namespace DOL.GS
{
    /// <summary>Settings for level recycling (daoc-divided-linux addition, not part of DividedRealms).</summary>
    public static class BotRecycleProperties
    {
        [ServerProperty("bots", "bot_recycle_enabled", "Level recycling: when more bots are level 50 than the level spread allows, a sleeping level 50 bot (needs bot_lod_enabled) is reset to a lower level with fresh gear and specs and a new name, so there are always bots to group with at every level.", true)]
        public static bool ENABLED;

        [ServerProperty("bots", "bot_recycle_interval_seconds", "Seconds between recycle checks; at most one bot is recycled per check.", 60)]
        public static int INTERVAL_SECONDS;

        [ServerProperty("bots", "bot_recycle_player_weight_percent", "How strongly online players' levels steer recycling: this percent of the wanted low and mid level bots is placed within 5 levels of the players online (0 = only the level spread).", 40)]
        public static int PLAYER_WEIGHT_PERCENT;

        [ServerProperty("bots", "bot_recycle_role_quotas", "A recycled bot may become another class (and a race that class can be) so every realm and level band keeps healers, tanks, speed classes and the rest in the mix a group needs. Off = it keeps its class.", true)]
        public static bool ROLE_QUOTAS;

        [ServerProperty("bots", "bot_recycle_near_player_percent", "About this share of each realm's bots is kept within 5 levels of every online player of that realm, by resetting sleeping bots furthest from their level first, one per check (needs bot_lod_enabled). Friends and player guild members are left alone. 0 = off.", 25)]
        public static int NEAR_PLAYER_PERCENT;

        [ServerProperty("bots", "bot_recycle_core_per_realm", "A fixed named core: the level 50 bots with the lowest ids in each realm (this many per realm) are never recycled, so the world always has familiar max level names.", 4)]
        public static int CORE_PER_REALM;
    }

    /// <summary>
    /// Level recycling, both ways: bots are brought near the players' levels, and surplus level 50s are spread out. Only bots that are logged out by level-of-detail are touched, so nobody sees a rename. The record is reset to a
    /// fresh character of the same class and race: level, experience, specs, build plan, abilities (also clears the starter-gear marker),
    /// realm points, gold and position are reset, the inventory is deleted, and the bot gets a new name. On its next login the
    /// constructor trains it (NeedsTrainingOnArrival) and gives it starter gear, as for any bot created above level 1.
    /// </summary>
    public static class BotRecycle
    {
        private static Logger _log; // created on first use: LoggerManager hands out a NullLogger before it is initialized
        private static Logger Log => _log ??= LoggerManager.Create(typeof(BotRecycle));
        private static Timer _timer;
        private static int _busy;

        [GameServerStartedEvent]
        public static void OnServerStarted(DOLEvent e, object sender, EventArgs args)
        {
            _timer = new Timer(Tick, null, 120_000, 10_000);
        }

        [GameServerStoppedEvent]
        public static void OnServerStopped(DOLEvent e, object sender, EventArgs args)
        {
            _timer?.Dispose();
            _timer = null;
        }

        /// <summary>True when there are more level 50 bots than the spread's level 50 share of the roster (rounded up, plus one of slack). Pure.</summary>
        public static bool OverQuota(int level50Count, int rosterCount, BotLevelSpread spread)
        {
            if (spread == null || !spread.Enabled || spread.Total != 100 || rosterCount <= 0)
                return false;
            int allowed = (int)Math.Ceiling(rosterCount * spread.Reach50 / 100.0) + 1;
            return level50Count > allowed;
        }

        /// <summary>Wanted share of the roster per level 1-49 (index = level; index 50 unused). The spread's bands set the base (the 50 share is
        /// left to level 50). Each online player pulls playerWeightPercent of the rest towards the levels within 5 of their own (a triangle,
        /// so bots at their level count most). Pure.</summary>
        public static double[] WantedShares(BotLevelSpread spread, IReadOnlyCollection<int> playerLevels, int playerWeightPercent)
        {
            double[] wanted = new double[51];
            int[] shares = [spread.Stop1To9, spread.Stop10To19, spread.Stop20To34, spread.Stop35To49];
            double baseTotal = 0;
            for (int band = 0; band < 4; band++)
            {
                (int low, int high) = BotLevelSpread.Ranges[band];
                for (int level = low; level <= high; level++)
                {
                    wanted[level] = shares[band] / 100.0 / (high - low + 1);
                    baseTotal += wanted[level];
                }
            }
            double weight = playerLevels == null || playerLevels.Count == 0 ? 0 : Math.Clamp(playerWeightPercent, 0, 100) / 100.0;
            if (weight <= 0 || baseTotal <= 0)
                return wanted;
            double[] pull = new double[51];
            double pullTotal = 0;
            foreach (int player in playerLevels)
                for (int level = Math.Max(1, player - 5); level <= Math.Min(49, player + 5); level++)
                {
                    double bump = 6 - Math.Abs(level - player);
                    pull[level] += bump;
                    pullTotal += bump;
                }
            if (pullTotal <= 0)
                return wanted;
            for (int level = 1; level <= 49; level++)
                wanted[level] = (1 - weight) * wanted[level] + weight * baseTotal * pull[level] / pullTotal;
            return wanted;
        }

        /// <summary>The level a recycled bot gets: the level furthest below its wanted count (WantedShares times the roster). -1 when no level
        /// is short by at least half a bot. Ties are broken at random. levelCounts[level] = bots now at that level. Pure.</summary>
        public static int PickTargetLevel(int[] levelCounts, int rosterCount, BotLevelSpread spread, IReadOnlyCollection<int> playerLevels,
            int playerWeightPercent, Random random)
        {
            double[] wanted = WantedShares(spread, playerLevels, playerWeightPercent);
            int best = -1;
            double bestDeficit = 0.5;
            for (int level = 1; level <= 49; level++)
            {
                double deficit = rosterCount * wanted[level] - (level < levelCounts.Length ? levelCounts[level] : 0);
                if (deficit > bestDeficit + 1e-9 || best > 0 && Math.Abs(deficit - bestDeficit) <= 1e-9 && random.Next(2) == 0)
                {
                    bestDeficit = deficit;
                    best = level;
                }
            }
            return best;
        }

        /// <summary>Resets a saved record to a fresh character at the given level. Class, race, gender, realm and id stay. Pure apart from the record.</summary>
        public static void ResetRecord(OfflineWorldBotRecord record, int level, string newName, eCharacterClass? newClass = null, eRace? newRace = null)
        {
            record.Name = newName;
            if (newClass != null && newRace != null)
            {
                record.ClassId = (int)newClass.Value;
                record.ClassName = BotManager.GetClassNameById((byte)newClass.Value);
                record.RaceId = (int)newRace.Value;
                record.RaceName = newRace.Value.ToString();
            }
            record.Level = level;
            record.Experience = 0;
            record.RealmPoints = 0;
            record.MoneyCopper = 0;
            record.SerializedSpecs = string.Empty;
            record.SerializedBuildPlan = string.Empty;
            record.SerializedAbilities = string.Empty;
            record.SerializedCraftingSkills = string.Empty;
            record.UnspentSpecPoints = 0;
            record.InventoryRevision++;
            record.DeathCount = 0;
            record.IsAlive = true;
            record.Health = int.MaxValue; // the constructor clamps to the maximum
            record.Mana = int.MaxValue;
            record.Endurance = int.MaxValue;
            record.CurrentCampId = string.Empty;
            record.ItineraryJson = string.Empty;
            record.CurrentGoal = string.Empty;
            record.TargetName = string.Empty;
            record.TravelDestination = string.Empty;
            record.ObjectiveProgress = string.Empty;
            record.ObjectiveAssignmentId = string.Empty;
            record.ObjectiveAssignedUtc = string.Empty;
            record.ObjectiveExpiresUtc = string.Empty;
            record.ObjectiveRvrEligibleUtc = string.Empty;
            record.ObjectivePhase = string.Empty;
            record.ObjectiveKind = "SoloPve";
            record.Activity = "Recycled";
            // Back to its bind point (a level 50 spot is no place for a level 12). No bind saved = unplaced, which logs in once to be placed.
            if (record.BindRegionId != 0)
            {
                record.RegionId = record.BindRegionId;
                record.X = record.BindX;
                record.Y = record.BindY;
                record.Z = record.BindZ;
            }
            else
            {
                record.RegionId = 0;
                record.X = record.Y = record.Z = 0;
            }
            record.LastUpdateUtc = DateTime.UtcNow.ToString("O");
            record.Dirty = true;
        }

        /// <summary>The level 50 bots that are never recycled: the lowest <paramref name="perRealm"/> ids of each realm. Pure.</summary>
        public static HashSet<long> CoreIds(IEnumerable<OfflineWorldBotRecord> roster, int perRealm)
        {
            var core = new HashSet<long>();
            if (perRealm <= 0)
                return core;
            foreach (var realm in roster.Where(r => r.Level >= 50).GroupBy(r => r.Realm))
                foreach (OfflineWorldBotRecord r in realm.OrderBy(r => r.BotId).Take(perRealm))
                    core.Add(r.BotId);
            return core;
        }

        public const int NearPlayerGap = 5;

        private static int NearCount(IReadOnlyCollection<OfflineWorldBotRecord> roster, int realm, int level) =>
            roster.Count(r => r.Realm == realm && Math.Abs(r.Level - level) <= NearPlayerGap);

        private static int NearWanted(IReadOnlyCollection<OfflineWorldBotRecord> roster, int realm, int percent) =>
            (int)Math.Ceiling(roster.Count(r => r.Realm == realm) * Math.Clamp(percent, 0, 100) / 100.0);

        /// <summary>True when resetting this bot would leave a player of its realm short of bots near their level. Pure.</summary>
        public static bool NeededNearPlayer(IReadOnlyCollection<OfflineWorldBotRecord> roster, IReadOnlyCollection<(int Realm, int Level)> players,
            OfflineWorldBotRecord bot, int percent) =>
            players.Any(p => p.Realm == bot.Realm && Math.Abs(bot.Level - p.Level) <= NearPlayerGap &&
                             NearCount(roster, p.Realm, p.Level) <= NearWanted(roster, p.Realm, percent));

        /// <summary>
        /// The next bot to bring near a player, and its new level (owner 2026-12-25): for the first player short of bots within 5 levels,
        /// the eligible bot of their realm furthest from their level (not one near another player), sent to the level of that window with
        /// the fewest bots. Null when every player has enough. Pure apart from the random tie-break.
        /// </summary>
        public static (OfflineWorldBotRecord Bot, int Level)? PickForPlayers(IReadOnlyCollection<OfflineWorldBotRecord> roster,
            IReadOnlyCollection<(int Realm, int Level)> players, int percent, Func<OfflineWorldBotRecord, bool> eligible, Random random)
        {
            foreach ((int realm, int level) in players)
            {
                if (NearCount(roster, realm, level) >= NearWanted(roster, realm, percent))
                    continue;
                OfflineWorldBotRecord bot = roster
                    .Where(r => r.Realm == realm && eligible(r) &&
                                !players.Any(p => p.Realm == realm && Math.Abs(r.Level - p.Level) <= NearPlayerGap))
                    .OrderByDescending(r => Math.Abs(r.Level - level))
                    .ThenBy(r => r.LastSavedUtc, StringComparer.Ordinal)
                    .FirstOrDefault();
                if (bot == null)
                    continue;
                int target = Enumerable.Range(Math.Max(1, level - NearPlayerGap), Math.Min(50, level + NearPlayerGap) - Math.Max(1, level - NearPlayerGap) + 1)
                    .OrderBy(at => roster.Count(r => r.Realm == realm && r.Level == at))
                    .ThenBy(_ => random.Next())
                    .First();
                return (bot, target);
            }
            return null;
        }

        /// <summary>The names on any character's friend list: those bots are never renamed or re-levelled.</summary>
        private static HashSet<string> FriendNames() =>
            DOLDB<DbCoreCharacter>.SelectAllObjects()
                .SelectMany(c => (c.SerializedFriendsList ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

        private static void Tick(object state)
        {
            if (!BotRecycleProperties.ENABLED || !BotLod.Enabled || Interlocked.Exchange(ref _busy, 1) == 1)
                return;
            try
            {
                if (_timer == null)
                    return;
                int interval = Math.Max(10, BotRecycleProperties.INTERVAL_SECONDS);
                if ((DateTime.UtcNow - _lastRun).TotalSeconds < interval)
                    return;
                _lastRun = DateTime.UtcNow;
                OfflineWorldBotRecord[] roster = AutonomousPopulationController.CachedRoster.Where(r => r != null && !r.IsRetired).ToArray();
                var players = ClientService.Instance.GetPlayers()
                    .Where(p => p.ObjectState == GameObject.eObjectState.Active && p.Client?.Account?.PrivLevel <= 1)
                    .Select(p => (Realm: (int)p.Realm, Level: (int)p.Level)).ToList();
                HashSet<string> friends = FriendNames();
                HashSet<long> core = CoreIds(roster, BotRecycleProperties.CORE_PER_REALM);
                bool Free(OfflineWorldBotRecord r) => !core.Contains(r.BotId) && !BotRecruits.IsPersistent(r.BotId) && !friends.Contains(r.Name) &&
                    !r.IsOnline && r.IsAlive && !AutonomousBotRegistry.Contains(r.BotId);

                // Bots near the players first: the level spread below only shapes the rest.
                if (PickForPlayers(roster, players, BotRecycleProperties.NEAR_PLAYER_PERCENT, Free, Random.Shared) is { } near)
                {
                    Post(near.Bot, near.Level);
                    return;
                }

                BotLevelSpread spread = AutonomousBotGoalPolicy.Settings.LevelSpread;
                int level50 = roster.Count(r => r.Level >= 50);
                if (!OverQuota(level50, roster.Length, spread))
                    return;
                int[] counts = new int[51];
                foreach (OfflineWorldBotRecord r in roster)
                    counts[Math.Clamp(r.Level, 0, 50)]++;
                int target = PickTargetLevel(counts, roster.Length, spread, players.Select(p => p.Level).ToList(),
                    BotRecycleProperties.PLAYER_WEIGHT_PERCENT, Random.Shared);
                if (target < 1)
                    return;
                // The realm with the most level 50 bots goes first, so the realms shrink together.
                int[] fifties = new int[4];
                foreach (OfflineWorldBotRecord r in roster)
                    if (r.Level >= 50 && r.Realm is >= 1 and <= 3)
                        fifties[r.Realm]++;
                OfflineWorldBotRecord pick = roster
                    .Where(r => r.Level >= 50 && Free(r) && !NeededNearPlayer(roster, players, r, BotRecycleProperties.NEAR_PLAYER_PERCENT))
                    .OrderByDescending(r => r.Realm is >= 1 and <= 3 ? fifties[r.Realm] : 0)
                    .ThenBy(r => r.LastSavedUtc, StringComparer.Ordinal)
                    .FirstOrDefault();
                if (pick != null)
                    Post(pick, target);
            }
            catch (Exception exception)
            {
                Log.Warn("Bot recycle tick failed", exception);
            }
            finally
            {
                Volatile.Write(ref _busy, 0);
            }
        }

        private static void Post(OfflineWorldBotRecord pick, int level)
        {
            long botId = pick.BotId;
            int from = pick.Level;
            NpcService.Instance.Post(_ => Recycle(botId, from, level), 0);
        }

        private static eCharacterClass? PickClassSafe(eRealm realm, Dictionary<eCharacterClass, int> inBand) =>
            BotRoleQuota.PickClass(AutonomousBotIdentityGenerator.GetEraClasses(realm), inBand, Random.Shared);

        private static DateTime _lastRun = DateTime.MinValue;

        /// <summary>On the game loop (like the population controller's Delete command): checks again that the bot is still asleep, then resets it.</summary>
        private static void Recycle(long botId, int from, int level)
        {
            try
            {
                OfflineWorldBotRecord record = AutonomousPopulationController.CachedRoster.FirstOrDefault(r => r.BotId == botId);
                if (record == null || record.IsRetired || record.IsOnline || AutonomousBotRegistry.Contains(botId) || record.Level != from || BotRecruits.IsPersistent(botId))
                    return;
                string oldName = record.Name;
                var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (OfflineWorldBotRecord other in DOLDB<OfflineWorldBotRecord>.SelectAllObjects())
                    reserved.Add(other.Name);
                foreach (DbCoreCharacter character in DOLDB<DbCoreCharacter>.SelectAllObjects())
                    reserved.Add(character.Name);
                eCharacterClass newClass = (eCharacterClass)record.ClassId;
                if (BotRecycleProperties.ROLE_QUOTAS && level < 50) // the level bands stop at 49
                {
                    (int low, int high) = BotLevelSpread.Ranges.FirstOrDefault(r => level >= r.Low && level <= r.High);
                    var inBand = new Dictionary<eCharacterClass, int>();
                    foreach (OfflineWorldBotRecord other in AutonomousPopulationController.CachedRoster)
                        if (other != null && !other.IsRetired && other.BotId != botId && other.Realm == record.Realm && other.Level >= low && other.Level <= high)
                            inBand[(eCharacterClass)other.ClassId] = (inBand.TryGetValue((eCharacterClass)other.ClassId, out int n) ? n : 0) + 1;
                    newClass = PickClassSafe((eRealm)record.Realm, inBand) ?? newClass;
                }
                AutonomousBotIdentityGenerator.Identity identity = AutonomousBotIdentityGenerator.GenerateForClass(
                    (eRealm)record.Realm, (eGender)record.Gender, newClass, reserved);
                string name = identity.Name;

                lock (AutonomousBotStatusPersistence.DatabaseWriteLock)
                {
                    string ownerId = AutonomousBotEconomy.GetOwnerId(botId);
                    DbInventoryItem[] items = DOLDB<DbInventoryItem>.SelectObjects(DB.Column("OwnerID").IsEqualTo(ownerId)).ToArray();
                    foreach (DbInventoryItem item in items)
                        if (RealmExchangeBroker.IsExchangeOwnerLot(item.OwnerLot))
                            MarketCache.RemoveItem(item);
                    if (items.Length > 0)
                    {
                        foreach (DbInventoryItem item in items)
                            item.AllowDelete = true;
                        if (!GameServer.Database.DeleteObject(items))
                            throw new InvalidOperationException($"Could not delete inventory of recycled bot {botId}");
                    }
                    ResetRecord(record, level, name, newClass, identity.Race);
                    GameServer.Database.SaveObject(record);
                    AutonomousBotGuilds.Rename(botId, record);
                }
                Log.Info($"LOD_RECYCLED bot={botId} {oldName} -> {name} level={level} class={newClass}");
            }
            catch (Exception exception)
            {
                Log.Warn($"Bot recycle of {botId} failed", exception);
            }
        }
    }
}
