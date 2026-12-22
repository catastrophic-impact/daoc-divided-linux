using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using DOL.AI.Brain;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
    /// <summary>
    /// One player-started battle (/wavestart, /defstart): its enemy-realm bots, siege engines and spawn queue. The shared
    /// parts live here (spawning a few bots per tick, picking fights, walking, reaping the dead, cleanup); the two events
    /// say where the bots go and when the event ends.
    /// </summary>
    public abstract class PlayerBattleEvent
    {
        /// <summary>A bot to make: where is worked out when it is made (a ring around <paramref name="Centre"/>), a few per tick.</summary>
        public sealed record SpawnOrder(eRealm Realm, eCharacterClass Class, int Level, ushort Region, Vector3 Centre, float MinRadius,
            float MaxRadius, string Goal);

        public GamePlayer Starter { get; init; }
        public ushort Region { get; init; }
        public long StartedTick { get; init; }
        public abstract string Kind { get; }
        /// <summary>The bots' shown activity and the command that stops it, for messages.</summary>
        public abstract string StopCommand { get; }

        internal readonly object Sync = new();
        internal readonly List<GameBot> Bots = new();
        internal readonly Queue<SpawnOrder> Pending = new();
        internal readonly Dictionary<GameBot, long> DeadSince = new();
        internal readonly List<GameSiegeWeapon> Engines = new();
        internal readonly Dictionary<GameBot, (Vector3 Point, long Tick)> LastMove = new();
        internal readonly HashSet<string> Names = new(StringComparer.OrdinalIgnoreCase);
        internal long NextStatusLog;
        public int Spawned { get; internal set; }
        public int Killed { get; internal set; }
        public bool Ended { get; private set; }
        public string EndReason { get; private set; }

        public int Alive { get { lock (Sync) return Bots.Count(b => b.IsAlive && b.ObjectState == GameObject.eObjectState.Active); } }
        public int Queued { get { lock (Sync) return Pending.Count; } }

        /// <summary>Game loop, outside the AI turns: the event's own rules (waves, crews, the end).</summary>
        public abstract void Pulse(long now);

        /// <summary>A brain turn of one of this event's bots (parallel AI phase). True: the turn is spent.</summary>
        public abstract bool Think(BotBrain brain, GameBot bot, long now);

        public abstract string Status();

        /// <summary>Marks the event over; the manager removes its bots and engines on the next pulse.</summary>
        public void End(string reason)
        {
            lock (Sync)
            {
                if (Ended) return;
                Ended = true;
                EndReason = reason;
            }
            OnEnded(reason);
        }

        protected virtual void OnEnded(string reason) { }

        internal void Queue(SpawnOrder order) { lock (Sync) Pending.Enqueue(order); }
    }

    /// <summary>
    /// DR-609 / DR-576 shared code: the registry of player battle events, their bots' brain hook and the cleanup.
    ///
    /// Event bots are made like the Epic Special Forces (GameBot.CreateEpicSpecialForce): in memory only, never saved,
    /// never in the roster, the population count or the planners, no loot and no coin; ids from <see cref="FirstBotId"/>
    /// up. A dead one is removed after <see cref="CorpseMilliseconds"/> (it never releases and comes back), and every
    /// bot and engine of an event goes when the event ends or the server stops (nothing is written, so a crash leaves
    /// nothing either). Bots are spawned a few per tick (<see cref="SpawnPerPulse"/>), never a whole wave in one tick.
    /// </summary>
    public static class PlayerEventArmy
    {
        public const long FirstBotId = 1_950_000_000;
        public const string GuildName = "Raiding Host";
        public const int SpawnPerPulse = 6;
        public const long PulseMilliseconds = 250;
        public const long CorpseMilliseconds = 10_000;
        private static long _lastBotId = FirstBotId;
        private static long _nextPulse;

        private static readonly Logging.Logger Log = Logging.LoggerManager.Create(typeof(PlayerEventArmy));
        private static readonly object RegistrySync = new();
        private static readonly List<PlayerBattleEvent> Events = new();
        private static readonly ConcurrentDictionary<GameBot, PlayerBattleEvent> BotEvents = new();

        /// <summary>Fighters and nukers of each realm: no healers or pet classes (a lone event bot has nobody to heal,
        /// and pets double the load). The first ones can crew siege engines (AutonomousSiegeJobs.CanOperate).</summary>
        public static readonly IReadOnlyDictionary<eRealm, eCharacterClass[]> Classes = new Dictionary<eRealm, eCharacterClass[]>
        {
            [eRealm.Albion] = [eCharacterClass.Armsman, eCharacterClass.Mercenary, eCharacterClass.Paladin, eCharacterClass.Scout,
                eCharacterClass.Reaver, eCharacterClass.Wizard],
            [eRealm.Midgard] = [eCharacterClass.Warrior, eCharacterClass.Berserker, eCharacterClass.Savage, eCharacterClass.Thane,
                eCharacterClass.Valkyrie, eCharacterClass.Runemaster],
            [eRealm.Hibernia] = [eCharacterClass.Hero, eCharacterClass.Champion, eCharacterClass.Blademaster, eCharacterClass.Ranger,
                eCharacterClass.Valewalker, eCharacterClass.Eldritch],
        };

        public static bool IsEventBotId(long id) => id > FirstBotId && id < FirstBotId + 40_000_000;

        public static eCharacterClass ClassFor(eRealm realm, int index) =>
            Classes.TryGetValue(realm, out var list) ? list[Math.Abs(index) % list.Length] : eCharacterClass.Armsman;

        /// <summary>The two realms at war with <paramref name="realm"/> (Midgard and Hibernia for a realmless GM).</summary>
        public static eRealm[] EnemiesOf(eRealm realm) => realm is eRealm.Albion or eRealm.Midgard or eRealm.Hibernia
            ? new[] { eRealm.Albion, eRealm.Midgard, eRealm.Hibernia }.Where(r => r != realm).ToArray()
            : [eRealm.Midgard, eRealm.Hibernia];

        /// <summary>A realm named on the command line (alb, albion, mid, hib...), or None.</summary>
        public static eRealm ParseRealm(string text) => (text ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "alb" or "albion" => eRealm.Albion,
            "mid" or "midgard" => eRealm.Midgard,
            "hib" or "hibernia" => eRealm.Hibernia,
            _ => eRealm.None,
        };

        // ---- registry ----

        public static PlayerBattleEvent[] Snapshot() { lock (RegistrySync) return Events.ToArray(); }

        public static T Find<T>(GamePlayer player) where T : PlayerBattleEvent
        {
            lock (RegistrySync) return Events.OfType<T>().FirstOrDefault(e => e.Starter == player && !e.Ended);
        }

        public static T Any<T>() where T : PlayerBattleEvent
        {
            lock (RegistrySync) return Events.OfType<T>().FirstOrDefault(e => !e.Ended);
        }

        public static void Info(string line)
        {
            if (Log.IsInfoEnabled) Log.Info(line);
        }

        public static void Add(PlayerBattleEvent ev)
        {
            lock (RegistrySync) Events.Add(ev);
            Log.Info($"PLAYER_EVENT_START kind={ev.Kind} player=\"{ev.Starter?.Name}\" region={ev.Region} {ev.Status()}");
        }

        /// <summary>The event this bot fights for, if any.</summary>
        public static PlayerBattleEvent EventOf(GameBot bot) => bot != null && BotEvents.TryGetValue(bot, out var ev) ? ev : null;

        // ---- game loop ----

        /// <summary>Coordinator phase (serial, before the AI turns): spawns, reaps the dead, runs each event, cleans up.</summary>
        public static void Pulse(long now)
        {
            if (now < _nextPulse) return;
            _nextPulse = now + PulseMilliseconds;
            PlayerBattleEvent[] events;
            lock (RegistrySync)
            {
                if (Events.Count == 0) return;
                events = Events.ToArray();
            }
            foreach (PlayerBattleEvent ev in events)
            {
                try
                {
                    if (!ev.Ended)
                    {
                        Reap(ev, now);
                        ev.Pulse(now);
                        if (now >= ev.NextStatusLog)
                        {
                            ev.NextStatusLog = now + 30_000;
                            Info($"PLAYER_EVENT_STATUS kind={ev.Kind} player=\"{ev.Starter?.Name}\" {ev.Status()}");
                        }
                    }
                    if (!ev.Ended) SpawnSome(ev);
                    if (ev.Ended)
                    {
                        Cleanup(ev);
                        lock (RegistrySync) Events.Remove(ev);
                    }
                }
                catch (Exception exception)
                {
                    Log.Error($"PLAYER_EVENT_ERROR kind={ev.Kind} player=\"{ev.Starter?.Name}\"", exception);
                    ev.End("an error stopped the event");
                    Cleanup(ev);
                    lock (RegistrySync) Events.Remove(ev);
                }
            }
        }

        private static void SpawnSome(PlayerBattleEvent ev)
        {
            for (int i = 0; i < SpawnPerPulse; i++)
            {
                PlayerBattleEvent.SpawnOrder order;
                lock (ev.Sync) { if (!ev.Pending.TryDequeue(out order)) return; }
                GameBot bot = Create(ev, order);
                if (bot == null) continue;
                lock (ev.Sync) { ev.Bots.Add(bot); ev.Spawned++; }
                BotEvents[bot] = ev;
            }
        }

        private static void Reap(PlayerBattleEvent ev, long now)
        {
            GameBot[] gone;
            lock (ev.Sync)
            {
                foreach (GameBot bot in ev.Bots)
                {
                    if (bot.IsAlive && bot.ObjectState == GameObject.eObjectState.Active) { ev.DeadSince.Remove(bot); continue; }
                    if (!ev.DeadSince.ContainsKey(bot))
                    {
                        ev.DeadSince[bot] = now;
                        if (!bot.IsAlive) ev.Killed++;
                    }
                }
                gone = ev.DeadSince.Where(p => now - p.Value >= CorpseMilliseconds || p.Key.ObjectState == GameObject.eObjectState.Deleted)
                    .Select(p => p.Key).ToArray();
                foreach (GameBot bot in gone)
                {
                    ev.Bots.Remove(bot);
                    ev.DeadSince.Remove(bot);
                    ev.LastMove.Remove(bot);
                }
            }
            foreach (GameBot bot in gone) Remove(bot);
        }

        private static void Remove(GameBot bot)
        {
            BotEvents.TryRemove(bot, out _);
            foreach (GameSiegeWeapon weapon in AutonomousSiegeOwnership.All(bot)) weapon.ReleaseControl();
            if (bot.ObjectState != GameObject.eObjectState.Deleted) bot.Delete();
        }

        /// <summary>Every bot and engine of the event leaves the world.</summary>
        public static void Cleanup(PlayerBattleEvent ev)
        {
            GameBot[] bots;
            GameSiegeWeapon[] engines;
            lock (ev.Sync)
            {
                bots = ev.Bots.ToArray();
                engines = ev.Engines.ToArray();
                ev.Bots.Clear(); ev.Engines.Clear(); ev.Pending.Clear(); ev.DeadSince.Clear(); ev.LastMove.Clear();
            }
            foreach (GameBot bot in bots) Remove(bot);
            foreach (GameSiegeWeapon weapon in engines)
            {
                weapon.ReleaseControl();
                if (weapon.ObjectState != GameObject.eObjectState.Deleted) weapon.Delete();
            }
            Log.Info($"PLAYER_EVENT_END kind={ev.Kind} player=\"{ev.Starter?.Name}\" reason=\"{ev.EndReason}\" spawned={ev.Spawned} " +
                     $"killed={ev.Killed} removedBots={bots.Length} removedEngines={engines.Length} minutes={(GameLoop.GameLoopTime - ev.StartedTick) / 60_000}");
        }

        [DOL.Events.GameServerStoppedEvent]
        public static void OnServerStopped(DOL.Events.DOLEvent e, object sender, EventArgs args) => StopAll("the server stopped");

        /// <summary>Server shutdown: nothing of an event is ever saved, but the bots and engines go anyway.</summary>
        public static void StopAll(string reason)
        {
            foreach (PlayerBattleEvent ev in Snapshot())
            {
                ev.End(reason);
                Cleanup(ev);
            }
            lock (RegistrySync) Events.Clear();
        }

        // ---- bots ----

        private static GameBot Create(PlayerBattleEvent ev, PlayerBattleEvent.SpawnOrder order)
        {
            try
            {
                eGender gender = Random.Shared.Next(2) == 0 ? eGender.Male : eGender.Female;
                var identity = AutonomousBotIdentityGenerator.GenerateForClass(order.Realm, gender, order.Class, ev.Names);
                ev.Names.Add(identity.Name);
                int level = Math.Clamp(order.Level, 1, 50);
                Vector3 at = SpawnPoint(order.Region, order.Centre, order.MinRadius, order.MaxRadius);
                int x = (int)at.X, y = (int)at.Y, z = (int)at.Z;
                var record = new OfflineWorldBotRecord
                {
                    BotId = Interlocked.Increment(ref _lastBotId), Name = identity.Name, Realm = (int)order.Realm,
                    ClassId = (int)order.Class, RaceId = (int)identity.Race, RaceName = identity.Race.ToString(),
                    Gender = (int)gender, Level = level, Experience = level >= 50 ? 169_999_999_950L : 0, IsOnline = true, IsAlive = true,
                    Activity = GuildName, CurrentGoal = order.Goal, LastUpdateUtc = DateTime.UtcNow.ToString("O"),
                    RegionId = order.Region, X = x, Y = y, Z = z, BindRegionId = order.Region, BindX = x, BindY = y, BindZ = z,
                };
                GameBot bot = GameBot.CreateEpicSpecialForce(record);
                bot.SynchronizePositionForLoginValidation();
                AutonomousStuckWatchdog.RepairInvalidLoginPosition(bot);
                if (!bot.AddToWorld()) { bot.Delete(); return null; }
                return bot;
            }
            catch (Exception exception)
            {
                Log.Error($"PLAYER_EVENT_SPAWN_FAILED kind={ev.Kind} class={order.Class} realm={GlobalConstants.RealmToName(order.Realm)}", exception);
                return null;
            }
        }

        /// <summary>A walkable spot <paramref name="minimum"/>-<paramref name="maximum"/> from <paramref name="centre"/> that
        /// connects to it (a few tries), else the nearest floor to a raw spot on the ring, else the raw spot.</summary>
        public static Vector3 SpawnPoint(ushort regionId, Vector3 centre, float minimum, float maximum)
        {
            Region region = WorldMgr.GetRegion(regionId);
            var nav = PathfindingProvider.Instance;
            Vector3 fallback = centre;
            for (int attempt = 0; attempt < 6; attempt++)
            {
                double angle = Random.Shared.NextDouble() * Math.PI * 2;
                float distance = minimum + (float)Random.Shared.NextDouble() * Math.Max(0, maximum - minimum);
                Vector3 raw = new(centre.X + (float)Math.Cos(angle) * distance, centre.Y + (float)Math.Sin(angle) * distance, centre.Z);
                Zone zone = region?.GetZone((int)raw.X, (int)raw.Y);
                if (zone == null || !nav.IsAvailable || !nav.HasNavmesh(zone)) { fallback = raw; continue; }
                Vector3? floor = nav.GetClosestPoint(zone, raw, 256, 256, 1024, nav.DefaultFilters);
                if (floor == null) continue;
                fallback = floor.Value;
                if (AutonomousZoneItinerary.HasCompleteCorridor(nav, zone, floor.Value, centre)) return floor.Value;
            }
            return fallback;
        }

        // ---- the shared brain turn ----

        /// <summary>BotBrain.Think, right after the companion raid siege: an event bot runs only its event's orders, never the
        /// gamebot goal controller.</summary>
        public static bool Think(BotBrain brain)
        {
            GameBot bot = brain?.BotBody;
            if (bot == null || !IsEventBotId(bot.DatabaseID)) return false;
            PlayerBattleEvent ev = EventOf(bot);
            if (ev == null || ev.Ended)
            {
                // Between the end and the cleanup pulse: stand still.
                if (bot.IsMoving) bot.StopMoving();
                return true;
            }
            if (!bot.IsAlive) return true;
            brain.ThinkInterval = 1_200 + (int)(bot.DatabaseID % 300);
            return ev.Think(brain, bot, GameLoop.GameLoopTime);
        }

        /// <summary>Fights what it already fights, or the nearest legal enemy within <paramref name="radius"/>. True: fighting.</summary>
        public static bool Fight(BotBrain brain, GameBot bot, int radius, Func<GameLiving, bool> allowed = null)
        {
            if (brain.HasAggro)
            {
                brain.FSM.Think();
                return true;
            }
            GameLiving target = NearestEnemy(bot, radius, allowed);
            if (target == null) return false;
            Attack(brain, target);
            return true;
        }

        public static void Attack(BotBrain brain, GameLiving target)
        {
            brain.AddToAggroList(target, 1);
            if (brain.FSM.GetCurrentState()?.StateType != eFSMStateType.AGGRO)
                brain.FSM.SetCurrentState(eFSMStateType.AGGRO);
            brain.FSM.Think();
        }

        public static GameLiving NearestEnemy(GameBot bot, int radius, Func<GameLiving, bool> allowed = null)
        {
            GameLiving best = null;
            long bestDistance = long.MaxValue;
            ushort r = (ushort)Math.Clamp(radius, 1, ushort.MaxValue);
            foreach (GameLiving t in bot.GetPlayersInRadius(r).Cast<GameLiving>().Concat(bot.GetNPCsInRadius(r)))
            {
                if (!IsFoe(bot, t) || allowed != null && !allowed(t)) continue;
                long dx = t.X - bot.X, dy = t.Y - bot.Y, d = dx * dx + dy * dy;
                if (d < bestDistance) { best = t; bestDistance = d; }
            }
            return best;
        }

        /// <summary>Players, gamebots and companions, pets and keep guards of another realm the bot may attack (a lord only
        /// once its doors are down). Doors and siege engines are left to the event's own orders.</summary>
        public static bool IsFoe(GameBot bot, GameLiving t) =>
            t != null && t != bot && t is not GameKeepDoor && t is not GameSiegeWeapon && !t.IsStealthed &&
            (t is GamePlayer || t is GameBot || t is GameKeepGuard { IsPortalKeepGuard: false } ||
             t is GameNPC { Brain: IControlledBrain }) &&
            t is not GuardLord { ShieldedFromBots: true } &&
            BotSiegeRuntime.LegalEnemy(bot, t);

        /// <summary>Walks toward <paramref name="point"/>; the path is re-issued at most every 5 s, or when the point moves.</summary>
        public static void MoveTo(PlayerBattleEvent ev, GameBot bot, Vector3 point, float arrive, long now)
        {
            Vector3 at = new(bot.X, bot.Y, bot.Z);
            if (Vector2.Distance(new(at.X, at.Y), new(point.X, point.Y)) <= arrive)
            {
                if (bot.IsMoving) { bot.StopMovingOnPath(); bot.StopMoving(); }
                return;
            }
            lock (ev.Sync)
            {
                if (ev.LastMove.TryGetValue(bot, out var last) && bot.IsMoving && now - last.Tick < 5_000 &&
                    Vector3.Distance(last.Point, point) < 150) return;
                ev.LastMove[bot] = (point, now);
            }
            bot.PathTo(point, bot.MaxSpeed);
        }

        // ---- messages ----

        public static void Tell(IEnumerable<GamePlayer> players, string text, bool center = true)
        {
            foreach (GamePlayer player in players ?? [])
            {
                if (player?.Client == null || player.ObjectState != GameObject.eObjectState.Active) continue;
                if (center) player.Out.SendMessage(text, eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage(text, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            }
        }

        /// <summary>Real players within <paramref name="radius"/> of a spot.</summary>
        public static List<GamePlayer> PlayersNear(ushort region, Vector3 spot, int radius) =>
            ClientService.Instance.GetPlayers()
                .Where(p => p.CurrentRegionID == region && p.ObjectState == GameObject.eObjectState.Active &&
                            Vector2.Distance(new(p.X, p.Y), new(spot.X, spot.Y)) <= radius)
                .ToList();

        /// <summary>Tests only.</summary>
        public static void ResetForTests()
        {
            lock (RegistrySync) Events.Clear();
            BotEvents.Clear();
            _nextPulse = 0;
        }
    }
}
