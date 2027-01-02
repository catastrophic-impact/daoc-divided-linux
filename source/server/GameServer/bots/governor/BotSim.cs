using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Threading;
using DOL.Events;
using DOL.GS.ServerProperties;
using DOL.Logging;

namespace DOL.GS
{
    /// <summary>Settings for the simulation of far (sleeping) bots (daoc-divided-linux addition, not part of DividedRealms).</summary>
    public static class BotSimProperties
    {
        [ServerProperty("bots", "bot_sim_enabled", "Simulate bots that are logged out by level-of-detail (needs bot_lod_enabled): a bot on a PvE task walks to its camp at its real speed and then fights there in cycles, so when a player comes near it logs in where it would really be, with the health, power and endurance it would have. Nothing is placed or pathed while it sleeps.", true)]
        public static bool ENABLED;

        [ServerProperty("bots", "bot_sim_interval_seconds", "Seconds between steps of the simulation of sleeping bots.", 5)]
        public static int INTERVAL_SECONDS;

        [ServerProperty("bots", "bot_sim_fight_seconds", "A simulated camp cycle: seconds of fighting (health and power fall to the low point) ...", 60)]
        public static int FIGHT_SECONDS;

        [ServerProperty("bots", "bot_sim_rest_seconds", "... then seconds of resting (they recover).", 30)]
        public static int REST_SECONDS;

        [ServerProperty("bots", "bot_sim_death_percent", "Chance in percent that a simulated bot dies at the end of a camp fight (0 = never). A dead bot lies at its camp until the release time has run out, then it is released at its bind point and walks back.", 3)]
        public static int DEATH_PERCENT;

        [ServerProperty("bots", "bot_sim_release_seconds", "Seconds a simulated dead bot waits before it releases to its bind point. A player who wakes it earlier finds it already released at the bind point.", 90)]
        public static int RELEASE_SECONDS;

        [ServerProperty("bots", "bot_sim_pvp_enabled", "Simulate skirmishes between sleeping bots on an RvR or battleground task: two bots of different realms in the same region within bot_sim_skirmish_radius fight each other; health and power fall, one of them dies (release timer as for PvE deaths) and the winner gets realm points.", true)]
        public static bool PVP_ENABLED;

        [ServerProperty("bots", "bot_sim_skirmish_radius", "Distance in game units within which two sleeping enemy bots start a simulated skirmish.", 3000)]
        public static int SKIRMISH_RADIUS;

        [ServerProperty("bots", "bot_sim_skirmish_damage_percent", "Base damage of a simulated skirmish: percent of the other bot's health per second (a duel of equals lasts about 100 / this seconds).", 3)]
        public static int SKIRMISH_DAMAGE_PERCENT;

        [ServerProperty("bots", "bot_sim_kill_realm_points_per_level", "Realm points a simulated kill gives the winner, per level of the dead bot.", 2)]
        public static int KILL_REALM_POINTS_PER_LEVEL;

        [ServerProperty("bots", "bot_sim_return_seconds", "A simulated RvR bot that was released outside a frontier region (at its bind point) is back at its realm's border keep after this many seconds, and walks to the front from there.", 120)]
        public static int RETURN_SECONDS;
    }

    /// <summary>
    /// The server plays far bots instead of running their brains (owner 2026-12-22). In memory only (a restart starts a bot from its saved
    /// record). Each step moves a sleeping bot toward its camp and, at the camp, runs a fight/rest cycle that sets its health, power and
    /// endurance. The saved record's position is updated, so the level-of-detail wake check (BotLod.WantsOnline) follows the bot. When
    /// the bot logs in, <see cref="ApplyOnWake"/> puts it on the navmesh floor near its simulated spot with its simulated stats; a fight
    /// that was in progress just ends and the real brain starts a new one. PvE tasks only so far; XP, gold and realm points are still
    /// credited by BotLod.CreditAwayTime.
    /// </summary>
    public static class BotSim
    {
        private static Logger _log; // created on first use: LoggerManager hands out a NullLogger before it is initialized
        private static Logger Log => _log ??= LoggerManager.Create(typeof(BotSim));
        private const double BaseRunSpeed = 191.0; // units per second
        private const double ArriveRadius = 700;
        private const double LowPoint = 0.45; // health fraction at the end of a fight
        private const double LowPower = 0.35;

        public sealed class State
        {
            public double X, Y, Z;
            public ushort Region;
            public string CampId = string.Empty;
            public long LastMs;
            public double CycleSeconds;
            public double Health = 1, Mana = 1, Endurance = 1;
            public bool AtCamp;
            public bool Dead;
            public double DeadSeconds;
            public bool Pvp;
            public double AwaySeconds; // time since it was released outside a frontier
            public long Opponent; // BotId of the enemy it is fighting, 0 = none
            public BotSimRoute.Trip Trip; // the walk it is on, null = none planned
            public long PinnedUntilMs; // being woken beside a player: the simulation leaves the bot where the wake put it
        }

        private static readonly ConcurrentDictionary<long, State> States = new();
        private static readonly ConcurrentDictionary<string, int> CampZ = new(StringComparer.OrdinalIgnoreCase);
        private static Timer _timer;

        [GameServerStartedEvent]
        public static void OnServerStarted(DOLEvent e, object sender, EventArgs args)
        {
            _timer = new Timer(Tick, null, 30_000, 1_000);
            Log.Warn("SIM_ timer started");
        }

        [GameServerStoppedEvent]
        public static void OnServerStopped(DOLEvent e, object sender, EventArgs args)
        {
            _timer?.Dispose();
            _timer = null;
            States.Clear();
        }

        /// <summary>Starts the timer if the server-started event did not (called from the level-of-detail check, which runs all the time).</summary>
        public static void EnsureStarted()
        {
            if (_timer == null)
                lock (States)
                    _timer ??= new Timer(Tick, null, 30_000, 1_000);
        }

        public static bool TryGetState(long botId, out State state) => States.TryGetValue(botId, out state);

        /// <summary>Moves a point toward a target by speed*seconds without overshooting. Returns the distance left. Pure.</summary>
        public static double Advance(ref double x, ref double y, double targetX, double targetY, double speed, double seconds)
        {
            double dx = targetX - x, dy = targetY - y;
            double distance = Math.Sqrt(dx * dx + dy * dy);
            double step = Math.Max(0, speed) * Math.Max(0, seconds);
            if (distance <= step || distance < 1e-6)
            {
                x = targetX;
                y = targetY;
                return 0;
            }
            x += dx / distance * step;
            y += dy / distance * step;
            return distance - step;
        }

        /// <summary>Health, power and endurance fractions at a time in a camp cycle: down over the fight, back up over the rest. Pure.</summary>
        public static (double Health, double Mana, double Endurance) Cycle(double cycleSeconds, double fightSeconds, double restSeconds)
        {
            double total = Math.Max(1, fightSeconds + restSeconds);
            double t = cycleSeconds % total;
            if (t < fightSeconds)
            {
                double f = fightSeconds <= 0 ? 1 : t / fightSeconds;
                return (1 - (1 - LowPoint) * f, 1 - (1 - LowPower) * f, 1 - 0.5 * f);
            }
            double r = restSeconds <= 0 ? 1 : (t - fightSeconds) / restSeconds;
            double health = LowPoint + (1 - LowPoint) * r, mana = LowPower + (1 - LowPower) * r, endurance = 0.5 + 0.5 * r;
            return (health, mana, endurance);
        }

        /// <summary>True when a fight ended between two cycle times (the fight part of a cycle is passed). Pure.</summary>
        public static bool FightEnded(double previousSeconds, double currentSeconds, double fightSeconds, double restSeconds)
        {
            double total = Math.Max(1, fightSeconds + restSeconds);
            if (currentSeconds <= previousSeconds)
                return false;
            // Fight k ends at k*total + fightSeconds: count the fight ends passed so far at both times.
            static double Ends(double t, double fight, double total) => t < fight ? 0 : Math.Floor((t - fight) / total) + 1;
            return Ends(currentSeconds, fightSeconds, total) > Ends(previousSeconds, fightSeconds, total);
        }

        /// <summary>Whether a fight that just ended killed the bot: <paramref name="roll"/> is uniform in [0,1). Pure.</summary>
        public static bool Dies(double roll, int percent) => percent > 0 && roll < Math.Min(100, percent) / 100.0;

        /// <summary>Fraction of the defender's health lost in a skirmish step: scales with seconds and the level ratio, roll in [0,1). Pure.</summary>
        public static double SkirmishDamage(int attackerLevel, int defenderLevel, double seconds, double roll, int basePercent)
        {
            double ratio = Math.Clamp((double)Math.Max(1, attackerLevel) / Math.Max(1, defenderLevel), 0.5, 2.0);
            return Math.Max(0, basePercent) / 100.0 * Math.Max(0, seconds) * ratio * (0.5 + Math.Clamp(roll, 0, 1));
        }

        /// <summary>The bot's walking speed while it sleeps: run speed, or its horse (BotHorse) when it would ride. Pure.</summary>
        public static double TravelSpeed(int level, bool horseEnabled, int horseMinLevel, int horseBase, int pveHorsePercent) =>
            BaseRunSpeed * (horseEnabled && level >= horseMinLevel ? BotHorse.HorseFactor(horseBase, false, pveHorsePercent) : 1.25);

        private static double SpeedFor(OfflineWorldBotRecord record) =>
            TravelSpeed(record.Level, BotHorseProperties.ENABLED, BotHorseProperties.MIN_LEVEL,
                BotHorse.BaseSpeed(record.Level, Properties.MOUNT_ANY_LEVEL_FULL_SPEED, Properties.MOUNT_UNDER_LEVEL_35_SPEED,
                    Properties.MOUNT_OVER_LEVEL_35_SPEED), BotHorseProperties.PVE_SPEED_PERCENT);

        /// <summary>Where the fighting is in a frontier region (1, 100, 200): the middle of the home realm's border keeps and the two
        /// invading realms' portal arrival points. Sleeping RvR bots walk there, so enemies meet. False for any other region.</summary>
        public static bool TryGetFront(ushort region, out double x, out double y)
        {
            x = y = 0;
            double sx = 0, sy = 0;
            int n = 0;
            foreach (eRealm realm in new[] { eRealm.Albion, eRealm.Midgard, eRealm.Hibernia })
            {
                foreach (var keep in AutonomousRvrStaging.BorderKeeps(realm))
                    if (keep.RegionId == region)
                    {
                        sx += keep.Position.X;
                        sy += keep.Position.Y;
                        n++;
                    }
                var passage = AutonomousFrontierTransport.Destination(realm, region);
                if (passage != null && passage.Medallion != "home_necklace")
                {
                    sx += passage.Location.X;
                    sy += passage.Location.Y;
                    n++;
                }
            }
            if (n == 0)
                return false;
            x = sx / n;
            y = sy / n;
            return true;
        }

        /// <summary>A stable spot around the front for one bot, so a realm's bots do not all stand on one point. Pure.</summary>
        public static (double X, double Y) FrontSpot(double frontX, double frontY, long botId, double radius)
        {
            ulong seed = unchecked((ulong)botId * 11400714819323198485UL);
            double angle = ((seed >> 16) % 65536) * (Math.PI * 2 / 65536);
            double r = radius * (((seed >> 40) % 1000) / 1000.0);
            return (frontX + Math.Cos(angle) * r, frontY + Math.Sin(angle) * r);
        }

        /// <summary>Starts a sleeping bot over from its saved record.</summary>
        public static void Forget(long botId) => States.TryRemove(botId, out _);

        private static void Tick(object unused)
        {
            try
            {
                if (!_ticked) { _ticked = true; Log.Warn($"SIM_ first tick enabled={BotSimProperties.ENABLED} lod={BotLod.Enabled}"); }
                if (!BotSimProperties.ENABLED || !BotLod.Enabled)
                {
                    if (!States.IsEmpty)
                        States.Clear();
                    return;
                }
                long now = Environment.TickCount64;
                if (now - _lastStep < Math.Max(1, BotSimProperties.INTERVAL_SECONDS) * 1000L)
                    return;
                _lastStep = now;
                foreach (GameBot live in AutonomousBotRegistry.Snapshot())
                {
                    string campId = live?.PersistentRecord?.CurrentCampId;
                    if (!string.IsNullOrEmpty(campId) && live.ObjectState == GameObject.eObjectState.Active && !CampZ.ContainsKey(campId) &&
                        AutonomousCampCompetition.TryGetSpot(campId, out AutonomousCampCompetition.CampSpot where) && where.Region == live.CurrentRegionID &&
                        Math.Abs(where.X - live.X) < 1_500 && Math.Abs(where.Y - live.Y) < 1_500)
                        NoteCampHeight(campId, live.Z);
                }
                var sleeping = BotLod.Sleeping(0);
                BotSimFrontier.Step(sleeping); // daoc-divided-linux: goals for sleepers, and the frontier draft
                var keep = new System.Collections.Generic.HashSet<long>();
                var skirmishers = new System.Collections.Generic.List<(OfflineWorldBotRecord Record, State State, double Seconds)>();
                foreach (OfflineWorldBotRecord record in sleeping)
                {
                    if (!record.IsAlive || record.RegionId <= 0)
                        continue;
                    if (States.TryGetValue(record.BotId, out State pinned) && pinned.PinnedUntilMs > now)
                    {
                        keep.Add(record.BotId);
                        continue;
                    }
                    if (record.ObjectiveKind is "RvR" or "Battleground")
                    {
                        if (!BotSimProperties.PVP_ENABLED)
                            continue;
                        keep.Add(record.BotId);
                        State fighter = States.GetOrAdd(record.BotId, _ => new State
                        {
                            X = record.X, Y = record.Y, Z = record.Z, Region = (ushort)record.RegionId, LastMs = now, Pvp = true,
                        });
                        if (!fighter.Pvp)
                        {
                            States.TryRemove(record.BotId, out _); // changed from PvE to PvP: start over from the record
                            continue;
                        }
                        double pvpSeconds = Math.Min(60, (now - fighter.LastMs) / 1000.0);
                        fighter.LastMs = now;
                        if (!StepDead(fighter, record, pvpSeconds))
                            skirmishers.Add((record, fighter, pvpSeconds));
                        continue;
                    }
                    if (record.ObjectiveKind is not ("SoloPve" or "GroupPve"))
                        continue;
                    // A camp in another realm's lands (an earlier build picked them): drop it, a new one is picked below.
                    if (!string.IsNullOrEmpty(record.CurrentCampId) && AutonomousCampCompetition.TryGetSpot(record.CurrentCampId, out AutonomousCampCompetition.CampSpot old) &&
                        !old.Dungeon && !CampAllowed((eRealm)record.Realm, old.Region, old.X, old.Y))
                    {
                        Log.Info($"SIM_ badcamp bot={record.BotId} realm={record.Realm} camp={record.CurrentCampId}");
                        record.CurrentCampId = string.Empty;
                        States.TryRemove(record.BotId, out _);
                    }
                    // A camp in another region than the record (logged out on the way there) can't be walked to: it is at the camp now.
                    if (!string.IsNullOrEmpty(record.CurrentCampId) && AutonomousCampCompetition.TryGetSpot(record.CurrentCampId, out AutonomousCampCompetition.CampSpot away) &&
                        !away.Dungeon && away.Region != record.RegionId &&
                        AutonomousWorldBotController.TryFindSimCamp(record.CurrentCampId, out ushort campRegion, out int campX, out int campY, out int campHeight))
                    {
                        record.RegionId = campRegion;
                        record.X = campX + Random.Shared.Next(-300, 301);
                        record.Y = campY + Random.Shared.Next(-300, 301);
                        record.Z = campHeight;
                        record.Dirty = true;
                        GameServer.Database.SaveObject(record);
                        States.TryRemove(record.BotId, out _);
                        Log.Info($"SIM_ moved bot={record.BotId} to its camp's region {campRegion}");
                    }
                    // daoc-divided-linux: a bot that was never awake has a task but no camp: put it at one that fits (disposable bots), so the world runs without a login
                    if (string.IsNullOrEmpty(record.CurrentCampId) && AutonomousWorldBotController.TryPickSimCamp(record.Realm, record.Level, Random.Shared,
                            out string pickedCamp, out ushort pickedRegion, out int pickedX, out int pickedY, out int pickedZ))
                    {
                        record.CurrentCampId = pickedCamp;
                        record.RegionId = pickedRegion;
                        record.X = pickedX + Random.Shared.Next(-300, 301);
                        record.Y = pickedY + Random.Shared.Next(-300, 301);
                        record.Z = pickedZ;
                        record.Dirty = true; // SaveObject skips a record that is not marked dirty
                        GameServer.Database.SaveObject(record); // else the next roster reload brings the old record back
                        Log.Info($"SIM_ placed bot={record.BotId} level={record.Level} camp={pickedCamp}");
                    }
                    if (!AutonomousCampCompetition.TryGetSpot(record.CurrentCampId, out AutonomousCampCompetition.CampSpot spot) ||
                        spot.Region != record.RegionId || spot.Dungeon)
                        continue;
                    keep.Add(record.BotId);
                    State state = States.GetOrAdd(record.BotId, _ => new State
                    {
                        X = record.X, Y = record.Y, Z = record.Z, Region = (ushort)record.RegionId, CampId = record.CurrentCampId, LastMs = now,
                    });
                    if (state.Pvp)
                    {
                        States.TryRemove(record.BotId, out _); // changed from PvP to PvE
                        continue;
                    }
                    if (!string.Equals(state.CampId, record.CurrentCampId, StringComparison.OrdinalIgnoreCase))
                    {
                        state.CampId = record.CurrentCampId; // a new task: carry on from where it is
                        state.AtCamp = false;
                    }
                    double seconds = Math.Min(60, (now - state.LastMs) / 1000.0);
                    state.LastMs = now;
                    if (StepDead(state, record, seconds))
                        continue;
                    double speed = SpeedFor(record);
                    int campZ = CampZ.TryGetValue(record.CurrentCampId, out int z) ? z : record.Z;
                    double left = Travel(state, record.BotId, spot.X, spot.Y, campZ, speed * seconds);
                    state.AtCamp = left <= ArriveRadius;
                    if (state.AtCamp)
                    {
                        double before = state.CycleSeconds;
                        state.CycleSeconds += seconds;
                        if (FightEnded(before, state.CycleSeconds, BotSimProperties.FIGHT_SECONDS, BotSimProperties.REST_SECONDS) &&
                            Dies(Random.Shared.NextDouble(), BotSimProperties.DEATH_PERCENT))
                        {
                            Kill(state, record);
                            Log.Info($"SIM_ death bot={record.BotId} camp={record.CurrentCampId}");
                            continue;
                        }
                        (state.Health, state.Mana, state.Endurance) = Cycle(state.CycleSeconds, BotSimProperties.FIGHT_SECONDS, BotSimProperties.REST_SECONDS);
                    }
                    else
                    {
                        state.Health = state.Mana = state.Endurance = 1; // walking: it recovers
                        state.CycleSeconds = 0;
                    }
                    // The saved record follows the simulated bot, so the wake check sees where it really is.
                    record.X = (int)state.X;
                    record.Y = (int)state.Y;
                    record.Z = (int)state.Z;
                }
                StepSkirmishes(skirmishers);
                BotSimKeeps.Step(skirmishers);
                if (now - _lastSummary > 60_000)
                {
                    _lastSummary = now;
                    Log.Info($"SIM_ tracking {States.Count} sleeping bots, {States.Values.Count(v => v.AtCamp)} at their camp, {sleeping.Count} asleep in all; walks {BotSimRoute.Planned}, by network {BotSimRoute.ByNetwork}; " +
                             $"pvp {States.Values.Count(v => v.Pvp)} (engaged {States.Values.Count(v => v.Pvp && v.Opponent != 0)}, dead {States.Values.Count(v => v.Pvp && v.Dead)}) " +
                             string.Join(" ", States.Values.Where(v => v.Pvp).Take(3).Select(v => $"[{(int)v.X},{(int)v.Y}]")));
                }
                foreach (long id in States.Keys.Where(id => !keep.Contains(id)).ToArray())
                    States.TryRemove(id, out _);
            }
            catch (Exception exception)
            {
                Log.Warn("Bot simulation step failed", exception);
            }
        }

        private static long _lastStep, _lastSummary;
        private static bool _ticked;

        /// <summary>Walks a sleeping bot along the travel network (straight where there is none). Returns the distance left.</summary>
        private static double Travel(State state, long botId, double x, double y, double z, double distance)
        {
            if (state.Trip == null || !state.Trip.Leads(state.Region, x, y))
                state.Trip = BotSimRoute.Plan(state.Region, new((float)state.X, (float)state.Y, (float)state.Z), x, y, z,
                    (int)((ulong)botId % AutonomousTravelNetwork.Variants));
            return state.Trip.Walk(ref state.X, ref state.Y, ref state.Z, distance);
        }

        /// <summary>A sleeping battleground bot roams from place to place; one released outside goes back in.</summary>
        private static void StepBattleground(State state, OfflineWorldBotRecord record, double seconds)
        {
            if (BattlegroundBrackets.IsBattlegroundRegion(state.Region))
            {
                if (BotSimRoute.TryGetRoamSpot(state.Region, record.BotId, Environment.TickCount64 / 1000, out var spot))
                    Travel(state, record.BotId, spot.X, spot.Y, spot.Z, SpeedFor(record) * seconds);
                return;
            }
            state.AwaySeconds += seconds;
            BattlegroundBrackets.Bracket bracket = BattlegroundBrackets.ForLevel(record.Level);
            if (state.AwaySeconds < BotSimProperties.RETURN_SECONDS || bracket == null)
                return;
            var arrival = BattlegroundBrackets.BotArrival(bracket, (eRealm)record.Realm);
            if (arrival == null)
                return;
            state.Region = arrival.RegionID;
            state.X = arrival.X;
            state.Y = arrival.Y;
            state.Z = arrival.Z;
            state.AwaySeconds = 0;
            state.Trip = null;
            record.RegionId = arrival.RegionID;
            Log.Info($"SIM_ return bot={record.BotId} to {bracket.Name}");
        }

        /// <summary>A dead simulated bot lies still until its release time is over, then goes to its bind point. True while it is dead (or just released).</summary>
        private static bool StepDead(State state, OfflineWorldBotRecord record, double seconds)
        {
            if (!state.Dead)
                return false;
            state.DeadSeconds += seconds;
            if (state.DeadSeconds >= BotSimProperties.RELEASE_SECONDS)
                ReleaseToBind(state, record);
            record.X = (int)state.X;
            record.Y = (int)state.Y;
            record.Z = (int)state.Z;
            record.RegionId = state.Region;
            return true;
        }

        private static void Kill(State state, OfflineWorldBotRecord record)
        {
            state.Dead = true;
            state.DeadSeconds = 0;
            state.Opponent = 0;
            state.Health = state.Mana = state.Endurance = 0;
            record.DeathCount++;
        }

        /// <summary>Pairs sleeping enemy bots that stand close together and plays their fights, one step for all of them.</summary>
        private static void StepSkirmishes(System.Collections.Generic.List<(OfflineWorldBotRecord Record, State State, double Seconds)> fighters)
        {
            var byId = fighters.ToDictionary(f => f.Record.BotId);
            double radius = Math.Max(0, BotSimProperties.SKIRMISH_RADIUS);
            foreach (var f in fighters)
            {
                if (f.State.Dead)
                    continue;
                if (f.State.Opponent != 0 && (!byId.TryGetValue(f.State.Opponent, out var current) || current.State.Dead || current.State.Opponent != f.Record.BotId))
                    f.State.Opponent = 0; // it woke up, died or fights someone else: this fight just ends
                if (f.State.Opponent == 0)
                {
                    var best = default((OfflineWorldBotRecord Record, State State, double Seconds));
                    double bestDistance = radius * radius;
                    foreach (var other in fighters)
                    {
                        if (other.State.Dead || other.State.Opponent != 0 || other.Record.Realm == f.Record.Realm || other.State.Region != f.State.Region)
                            continue;
                        double dx = other.State.X - f.State.X, dy = other.State.Y - f.State.Y, d = dx * dx + dy * dy;
                        if (d <= bestDistance)
                        {
                            bestDistance = d;
                            best = other;
                        }
                    }
                    if (best.Record != null)
                    {
                        f.State.Opponent = best.Record.BotId;
                        best.State.Opponent = f.Record.BotId;
                    }
                }
                if (f.State.Opponent == 0)
                {
                    if (f.Record.ObjectiveKind == "RvR" && !TryGetFront(f.State.Region, out _, out _))
                    {
                        // Released at a bind point outside the frontier: it travels back to its realm's border keep.
                        f.State.AwaySeconds += f.Seconds;
                        if (f.State.AwaySeconds >= BotSimProperties.RETURN_SECONDS && AutonomousRvrStaging.TryGetBorderKeep((eRealm)f.Record.Realm, out var keep))
                        {
                            f.State.Region = keep.RegionId;
                            f.State.X = keep.Position.X;
                            f.State.Y = keep.Position.Y;
                            f.State.Z = keep.Position.Z;
                            f.State.AwaySeconds = 0;
                            f.State.Trip = null;
                            f.Record.RegionId = keep.RegionId;
                            Log.Info($"SIM_ return bot={f.Record.BotId} to {keep.Name}");
                        }
                    }
                    else if (f.Record.ObjectiveKind == "RvR" && BotSimFrontier.TryPatrolSpot(f.State.Region, f.Record.BotId, Environment.TickCount64, out double px, out double py))
                        Travel(f.State, f.Record.BotId, px, py, double.NaN, SpeedFor(f.Record) * f.Seconds);
                    else if (f.Record.ObjectiveKind == "RvR" && TryGetFront(f.State.Region, out double fx, out double fy))
                    {
                        (double tx, double ty) = FrontSpot(fx, fy, f.Record.BotId, radius * 0.6);
                        Travel(f.State, f.Record.BotId, tx, ty, double.NaN, SpeedFor(f.Record) * f.Seconds);
                    }
                    else if (f.Record.ObjectiveKind == "Battleground")
                        StepBattleground(f.State, f.Record, f.Seconds);
                    // Nobody to fight: recover (a full recovery takes about two minutes).
                    double heal = f.Seconds / 120.0;
                    f.State.Health = Math.Min(1, f.State.Health + heal);
                    f.State.Mana = Math.Min(1, f.State.Mana + heal);
                    f.State.Endurance = Math.Min(1, f.State.Endurance + heal);
                }
            }
            foreach (var f in fighters)
            {
                if (f.State.Dead || f.State.Opponent == 0 || !byId.TryGetValue(f.State.Opponent, out var foe) || foe.State.Dead)
                    continue;
                double damage = SkirmishDamage(f.Record.Level, foe.Record.Level, f.Seconds, Random.Shared.NextDouble(), BotSimProperties.SKIRMISH_DAMAGE_PERCENT);
                foe.State.Health -= damage;
                f.State.Mana = Math.Max(0.05, f.State.Mana - damage * 0.6);
                f.State.Endurance = Math.Max(0.05, f.State.Endurance - damage * 0.4);
                if (foe.State.Health > 0)
                    continue;
                long rp = (long)foe.Record.Level * Math.Max(0, BotSimProperties.KILL_REALM_POINTS_PER_LEVEL);
                f.Record.RealmPoints += rp;
                f.State.Opponent = 0;
                f.State.Health = Math.Max(0.05, f.State.Health);
                Kill(foe.State, foe.Record);
                Log.Info($"SIM_ skirmish kill killer={f.Record.BotId} victim={foe.Record.BotId} rp={rp}");
            }
            foreach (var f in fighters)
            {
                f.Record.X = (int)f.State.X;
                f.Record.Y = (int)f.State.Y;
                f.Record.Z = (int)f.State.Z;
            }
        }

        /// <summary>A dead simulated bot releases: it is put at its bind point at full health and starts over (walks back to its camp).</summary>
        private static void ReleaseToBind(State state, OfflineWorldBotRecord record)
        {
            if (record.BindRegionId > 0)
            {
                state.Region = (ushort)record.BindRegionId;
                state.X = record.BindX;
                state.Y = record.BindY;
                state.Z = record.BindZ;
            }
            state.Dead = false;
            state.DeadSeconds = 0;
            state.Opponent = 0;
            state.AtCamp = false;
            state.CycleSeconds = 0;
            state.Trip = null;
            state.Health = state.Mana = state.Endurance = 1;
            Log.Info($"SIM_ release bot={record.BotId} at={(int)state.X},{(int)state.Y},{(int)state.Z}");
        }

        private static bool CampAllowed(eRealm realm, ushort region, int x, int y)
        {
            Zone zone = WorldMgr.GetRegion(region)?.GetZone(x, y);
            return zone == null || AutonomousRealmBoundary.Allows(realm, region, zone.ID);
        }

        /// <summary>A sleeping bot is about to log in beside a player: that spot wins over the simulated one.</summary>
        public static void MoveForWake(long botId, ushort region, int x, int y, int z)
        {
            if (States.TryGetValue(botId, out State state))
                Pin(state, region, x, y, z, Environment.TickCount64);
        }

        /// <summary>Puts a simulated bot at a spot and holds it there for half a minute. A dead one gets up hurt. Pure.</summary>
        public static void Pin(State state, ushort region, int x, int y, int z, long nowMs)
        {
            state.Region = region;
            state.X = x;
            state.Y = y;
            state.Z = z;
            state.Trip = null;
            state.AtCamp = false;
            state.Opponent = 0;
            if (state.Dead)
            {
                state.Dead = false;
                state.DeadSeconds = 0;
                state.Health = state.Mana = state.Endurance = 1.0 / 3;
            }
            state.PinnedUntilMs = nowMs + 30_000;
        }

        /// <summary>Remembers the height of a camp from a bot that really stands there (the camp catalog has none).</summary>
        public static void NoteCampHeight(string campId, int z)
        {
            if (!string.IsNullOrEmpty(campId))
                CampZ[campId] = z;
        }

        /// <summary>Called while a bot logs in (before it is added to the world): puts it at its simulated spot on the navmesh floor, with its
        /// simulated health, power and endurance. A no-op for a bot that was not simulated.</summary>
        public static void ApplyOnWake(GameBot bot, OfflineWorldBotRecord record)
        {
            if (!States.TryRemove(record.BotId, out State state))
                return;
            try
            {
                if (state.Dead)
                    ReleaseToBind(state, record); // woken before its release time: a player never finds a bot dead at login, it is already at the bind point
                int x = (int)state.X, y = (int)state.Y, z = (int)state.Z;
                Zone zone = WorldMgr.GetRegion(state.Region)?.GetZone(x, y);
                var nav = PathfindingProvider.Instance;
                if (zone != null && nav.IsAvailable && nav.HasNavmesh(zone))
                {
                    Vector3? floor = nav.GetClosestPoint(zone, new Vector3(x, y, z), 150, 150, 2000, nav.DefaultFilters);
                    if (floor.HasValue)
                    {
                        x = (int)Math.Round(floor.Value.X);
                        y = (int)Math.Round(floor.Value.Y);
                        z = (int)Math.Round(floor.Value.Z);
                    }
                }
                bot.CurrentRegionID = state.Region;
                bot.X = x;
                bot.Y = y;
                bot.Z = z;
                record.RegionId = state.Region;
                record.X = x;
                record.Y = y;
                record.Z = z;
                bot.Health = Math.Max(1, (int)(bot.MaxHealth * state.Health));
                bot.Mana = Math.Max(0, (int)(bot.MaxMana * state.Mana));
                bot.Endurance = Math.Max(0, (int)(bot.MaxEndurance * state.Endurance));
                Log.Info($"SIM_ wake bot={record.BotId} at={x},{y},{z} hp={state.Health:0.00} mana={state.Mana:0.00} atCamp={state.AtCamp}");
            }
            catch (Exception exception)
            {
                Log.Warn("Bot simulation wake failed", exception);
            }
        }
    }
}
