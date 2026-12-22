using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using DOL.AI.Brain;
using DOL.GS.Keeps;

namespace DOL.GS
{
    /// <summary>
    /// DR-576 (owner yes 2026-12-05, idea from _frostalf's DefStartSiegeEventManager): /defstart sends an army of
    /// <see cref="ArmySize"/> level 50 bots of an enemy realm, with siege engines, against a keep the player's realm holds
    /// (the one named, or the nearest). They come in waves of <see cref="WaveSize"/> every <see cref="WaveMilliseconds"/>
    /// from a muster point 2,500 out from the main gate, at most <see cref="MaxAlive"/> at once (server load: thousands
    /// of gamebots already run), until all 200 have come. Dead attackers do not come back.
    ///
    /// Siege: the gamebot siege code (AutonomousWorldBotController.Siege: door order, engine spots, targets) is reused.
    /// Five crews (two rams, a trebuchet, a catapult, a ballista: AutonomousSiegeJobs.SlotKind) are each led by a living
    /// attacker that can crew engines (AutonomousSiegeJobs.CanOperate); a dead crew leader's job goes to another. The
    /// engines work under the normal siege rules (no flat damage outside them, unlike the community script). Everyone
    /// else fights defenders near them, batters the door the rams are on, and storms the lord once the doors are down.
    ///
    /// Ends when the keep falls ("lost"), when every attacker has come and fallen ("held"), at <see cref="LimitMinutes"/>
    /// minutes (the attackers withdraw: "held"), when the starter logs out, or with /defstop. One at a time on the server.
    /// Every attacker and every engine it made is removed at the end.
    /// </summary>
    public sealed class KeepDefenseEvent : PlayerBattleEvent
    {
        public const int ArmySize = 200;
        public const int WaveSize = 40;
        public const int MaxAlive = 100;
        public const long FirstWaveMilliseconds = 30_000;
        public const long WaveMilliseconds = 120_000;
        public const int LimitMinutes = 60;
        public const int MusterDistance = 2_500;
        public const int ChaseRadius = 1_500;
        public const int CrewCount = 5;

        public override string Kind => "defense";
        public override string StopCommand => "/defstop";

        public AbstractGameKeep Keep { get; init; }
        public eRealm Attacker { get; init; }
        public eRealm Defender { get; init; }
        public Vector3 Muster { get; init; }
        public int Left { get; private set; } = ArmySize;
        public int WavesSent { get; private set; }
        private long _nextWaveTick;
        private long _deadlineTick;
        private int _classOffset = Random.Shared.Next(100);

        private sealed class Crew
        {
            public BotSiegeKind Kind;
            public GameBot Leader;
            public GameSiegeWeapon Engine;
            public Vector3? Spot;
            public long NextTry;
        }

        private readonly Crew[] _crews = Enumerable.Range(0, CrewCount)
            .Select(i => new Crew { Kind = AutonomousSiegeJobs.SlotKind(i, true) }).ToArray();

        /// <summary>How many of the army come in the next wave. Pure.</summary>
        public static int NextWave(int left, int alive) => Math.Max(0, Math.Min(Math.Min(WaveSize, left), MaxAlive - alive));

        /// <summary>The outcome: lost when the attackers hold the keep, held when the whole army came and fell or time ran
        /// out, null while it goes on. Pure.</summary>
        public static string Outcome(eRealm keepRealm, eRealm attacker, int left, int queued, int alive, bool timeUp)
        {
            if (keepRealm == attacker) return "lost";
            if (left == 0 && queued == 0 && alive == 0) return "held";
            if (timeUp) return "held";
            return null;
        }

        /// <summary>A keep this player may call the attack on: a real siege objective (no portal keep) their realm holds. Pure
        /// over the keep's facts.</summary>
        public static string Refusal(bool exists, bool siegeObjective, eRealm keepRealm, eRealm playerRealm) =>
            !exists ? "No keep was found." :
            !siegeObjective ? "That keep cannot be besieged." :
            keepRealm != playerRealm ? "You can only call an attack on a keep your realm holds." : null;

        /// <summary>The main gate the army aims for (gate before postern, then keep order).</summary>
        public static GameKeepDoor MainDoor(AbstractGameKeep keep) => keep.Doors.Values
            .Where(d => d.IsAlive && d.IsAttackableDoor && d.State == eDoorState.Closed)
            .OrderBy(d => AutonomousWorldBotController.PosternLike(keep, d) ? 1 : 0)
            .ThenBy(AutonomousWorldBotController.SiegeDoorNumber)
            .ThenByDescending(d => Vector2.DistanceSquared(new(d.X, d.Y), new(keep.X, keep.Y)))
            .FirstOrDefault();

        /// <summary>A keep of the player's region: by (part of its) name, else the nearest.</summary>
        public static AbstractGameKeep FindKeep(GamePlayer player, string name)
        {
            var keeps = GameServer.KeepManager.GetKeepsOfRegion(player.CurrentRegionID) ?? [];
            if (!string.IsNullOrWhiteSpace(name))
                return keeps.Where(k => k.Name?.Contains(name, StringComparison.OrdinalIgnoreCase) == true)
                    .OrderBy(k => Vector2.DistanceSquared(new(k.X, k.Y), new(player.X, player.Y))).FirstOrDefault();
            return keeps.Where(k => !k.IsPortalKeep)
                .OrderBy(k => Vector2.DistanceSquared(new(k.X, k.Y), new(player.X, player.Y))).FirstOrDefault();
        }

        public static KeepDefenseEvent Create(GamePlayer player, AbstractGameKeep keep, eRealm attacker)
        {
            GameKeepDoor gate = MainDoor(keep);
            Vector2 centre = new(keep.X, keep.Y);
            Vector3 muster;
            if (gate != null)
            {
                Vector2 outward = SiegePlacement.OutwardNormal(new(gate.X, gate.Y), gate.Heading, centre,
                    AutonomousWorldBotController.InnerDoorApproach(keep, gate));
                Vector2 m = new Vector2(gate.X, gate.Y) + outward * MusterDistance;
                muster = PlayerEventArmy.SpawnPoint(keep.Region, new(m.X, m.Y, gate.Z), 0, 200);
            }
            else muster = PlayerEventArmy.SpawnPoint(keep.Region, new(keep.X, keep.Y, keep.Z), MusterDistance, MusterDistance + 300);
            var ev = new KeepDefenseEvent
            {
                Starter = player, Region = keep.Region, StartedTick = GameLoop.GameLoopTime, Keep = keep,
                Attacker = attacker, Defender = keep.Realm, Muster = muster,
            };
            ev._nextWaveTick = ev.StartedTick + FirstWaveMilliseconds;
            ev._deadlineTick = ev.StartedTick + LimitMinutes * 60_000L;
            return ev;
        }

        private List<GamePlayer> Audience() => PlayerEventArmy.PlayersNear(Region, new(Keep.X, Keep.Y, Keep.Z), 8_000)
            .Union([Starter]).ToList();

        public override void Pulse(long now)
        {
            if (Starter.Client == null || Starter.ObjectState == GameObject.eObjectState.Deleted) { End("the player who called it logged out"); return; }
            string outcome = Outcome(Keep.Realm, Attacker, Left, Queued, Alive, now > _deadlineTick);
            if (outcome != null)
            {
                End(outcome == "lost" ? $"{Keep.Name} fell to {GlobalConstants.RealmToName(Attacker)}"
                    : now > _deadlineTick ? $"{Keep.Name} held for {LimitMinutes} minutes; the attackers withdraw"
                    : $"{Keep.Name} held: all {ArmySize} attackers fell");
                return;
            }
            AssignCrews();
            if (now < _nextWaveTick || Left == 0) return;
            int size = NextWave(Left, Alive + Queued);
            _nextWaveTick = now + WaveMilliseconds;
            if (size == 0) return;
            Left -= size;
            WavesSent++;
            for (int i = 0; i < size; i++)
                Queue(new SpawnOrder(Attacker, PlayerEventArmy.ClassFor(Attacker, _classOffset++), 50, Region, Muster, 0, 350,
                    $"Assault on {Keep.Name}"));
            PlayerEventArmy.Tell(Audience(), $"{size} {GlobalConstants.RealmToName(Attacker)} attackers march on {Keep.Name} " +
                $"(wave {WavesSent}, {Left} more to come)!");
        }

        /// <summary>Each crew without a living leader takes the nearest free attacker that can crew engines.</summary>
        private void AssignCrews()
        {
            lock (Sync)
            {
                var busy = _crews.Where(c => c.Leader is { IsAlive: true }).Select(c => c.Leader).ToHashSet();
                foreach (Crew crew in _crews)
                {
                    if (crew.Leader is { IsAlive: true, ObjectState: GameObject.eObjectState.Active }) continue;
                    if (crew.Leader != null)
                    {
                        crew.Engine?.ReleaseControl();
                        crew.Leader = null;
                    }
                    GameBot next = Bots.Where(b => b.IsAlive && b.ObjectState == GameObject.eObjectState.Active && !busy.Contains(b) &&
                            b.CharacterClass != null && AutonomousSiegeJobs.CanOperate((eCharacterClass)b.CharacterClass.ID))
                        .OrderBy(b => Vector2.DistanceSquared(new(b.X, b.Y), new(Keep.X, Keep.Y))).FirstOrDefault();
                    if (next == null) continue;
                    crew.Leader = next;
                    busy.Add(next);
                }
            }
        }

        private Crew CrewOf(GameBot bot)
        {
            lock (Sync) return _crews.FirstOrDefault(c => c.Leader == bot);
        }

        public override bool Think(BotBrain brain, GameBot bot, long now)
        {
            if (bot.TargetObject is GuardLord { ShieldedFromBots: true } shielded)
            {
                brain.RemoveFromAggroList(shielded);
                bot.StopAttack();
                bot.TargetObject = null;
            }
            Crew crew = CrewOf(bot);
            if (crew != null && Operate(bot, crew, now)) return true;
            if (PlayerEventArmy.Fight(brain, bot, ChaseRadius)) return true;

            GameKeepDoor door = AutonomousWorldBotController.SiegeDoor(bot, Keep);
            if (door != null)
            {
                if (bot.IsWithinRadius(door, 400)) { PlayerEventArmy.Attack(brain, door); return true; }
                Vector2 outward = SiegePlacement.OutwardNormal(new(door.X, door.Y), door.Heading, new(Keep.X, Keep.Y),
                    AutonomousWorldBotController.InnerDoorApproach(Keep, door));
                Vector2 post = new Vector2(door.X, door.Y) + outward * 250;
                PlayerEventArmy.MoveTo(this, bot, new(post.X, post.Y, door.Z), 150, now);
                return true;
            }
            GameKeepGuard lord = Keep.Guards.Values.OfType<GuardLord>().FirstOrDefault(l => l.IsAlive);
            if (lord != null)
            {
                if (bot.IsWithinRadius(lord, 900)) { PlayerEventArmy.Attack(brain, lord); return true; }
                PlayerEventArmy.MoveTo(this, bot, new(lord.X, lord.Y, lord.Z), 200, now);
                return true;
            }
            PlayerEventArmy.MoveTo(this, bot, new(Keep.X, Keep.Y, Keep.Z), 300, now);
            return true;
        }

        /// <summary>The crew leader's turn on its engine (the companion raid crews' steps, CompanionRaidSiege.Operate).
        /// False: nothing to do with an engine right now, so it fights like the rest.</summary>
        private bool Operate(GameBot bot, Crew crew, long now)
        {
            GameKeepDoor door = AutonomousWorldBotController.SiegeDoor(bot, Keep);
            GameNPC[] nearby = bot.GetNPCsInRadius(5000).ToArray();
            GameSiegeWeapon[] engines = nearby.OfType<GameSiegeWeapon>()
                .Where(w => w.IsAlive && w.ObjectState == GameObject.eObjectState.Active).ToArray();
            GameLiving target = AutonomousWorldBotController.SelectSiegeTarget(bot, Keep, door, crew.Kind, nearby, engines);
            GameSiegeWeapon owned;
            lock (Sync) owned = crew.Engine is { IsAlive: true, ObjectState: GameObject.eObjectState.Active } e ? e : null;
            if (target == null)
            {
                owned?.ReleaseControl();
                return false;
            }
            if (owned != null && owned.Owner != bot && owned.Owner != null) owned = null; // someone else took it
            if (owned != null && !AutonomousWorldBotController.InSiegeRange(owned, target))
            {
                owned.ReleaseControl();
                lock (Sync) { crew.Engine = null; crew.Spot = null; }
                owned = null;
            }
            if (owned == null)
            {
                if (now < crew.NextTry) return false;
                Vector3? spot;
                lock (Sync) spot = crew.Spot;
                if (spot == null)
                {
                    spot = AutonomousWorldBotController.ChooseSiegePosition(bot, target, crew.Kind, engines, Keep, out string blocked);
                    if (spot == null)
                    {
                        crew.NextTry = now + 20_000;
                        PlayerEventArmy.Info($"PLAYER_EVENT_SIEGE_BLOCKED keep=\"{Keep.Name}\" bot={bot.Name} kind={crew.Kind} target=\"{target.Name}\" {blocked}");
                        return false;
                    }
                    lock (Sync) crew.Spot = spot;
                }
                if (Vector3.Distance(new(bot.X, bot.Y, bot.Z), spot.Value) > (crew.Kind == BotSiegeKind.Ballista ? 55 : 90))
                {
                    PlayerEventArmy.MoveTo(this, bot, spot.Value, 40, now);
                    return true;
                }
                bot.StopMovingOnPath(); bot.StopMoving();
                GameSiegeWeapon weapon = AutonomousWorldBotController.CreateSiegeWeapon(crew.Kind);
                weapon.CurrentRegion = bot.CurrentRegion;
                weapon.X = (int)spot.Value.X; weapon.Y = (int)spot.Value.Y; weapon.Z = (int)spot.Value.Z;
                weapon.Realm = bot.Realm;
                bool placed = weapon.AddToWorld();
                if (placed)
                {
                    weapon.Heading = weapon.GetHeading(target);
                    placed = AutonomousWorldBotController.InSiegeRange(weapon, target) && weapon.TryTakeControl(bot);
                    if (!placed) weapon.Delete();
                }
                if (!placed)
                {
                    lock (Sync) { crew.Spot = null; crew.NextTry = now + 20_000; }
                    PlayerEventArmy.Info($"PLAYER_EVENT_SIEGE_FAILED keep=\"{Keep.Name}\" bot={bot.Name} kind={crew.Kind} target=\"{target.Name}\"");
                    return false;
                }
                lock (Sync) { Engines.Add(weapon); crew.Engine = weapon; }
                PlayerEventArmy.Info($"PLAYER_EVENT_SIEGE_PLACED keep=\"{Keep.Name}\" bot={bot.Name} kind={crew.Kind} target=\"{target.Name}\" " +
                    $"range={(int)weapon.GetDistanceTo(target)}");
                owned = weapon;
            }
            // A new crew leader (the last one fell) walks to the crew's engine before taking it over, instead of placing
            // another one (sandbox 2026-12-05: a third ram went up beside the first after its leader died).
            if (!bot.IsWithinRadius(owned, Math.Max(32, owned.SIEGE_WEAPON_CONTROLE_DISTANCE - 20)))
            {
                PlayerEventArmy.MoveTo(this, bot, new(owned.X, owned.Y, owned.Z), 20, now);
                return true;
            }
            if (owned.Owner == null && !owned.TryTakeControl(bot)) { lock (Sync) crew.Engine = null; return false; }
            bot.StopMovingOnPath(); bot.StopMoving(); bot.TargetObject = target;
            if (owned.TargetObject != target && !owned.SiegeWeaponTimer.IsAlive)
            { owned.TargetObject = target; owned.CurrentState &= ~GameSiegeWeapon.eState.Aimed; }
            if (!owned.SiegeWeaponTimer.IsAlive)
            {
                (owned as GameSiegeRam)?.UpdateRamStatus();
                if ((owned.CurrentState & GameSiegeWeapon.eState.Armed) == 0) owned.Arm();
                else if ((owned.CurrentState & GameSiegeWeapon.eState.Aimed) == 0) owned.Aim();
                else owned.Fire();
            }
            return true;
        }

        protected override void OnEnded(string reason)
        {
            PlayerEventArmy.Tell(Audience(), $"The attack on {Keep.Name} is over: {reason}. {Killed} attackers fell.");
            GameWideAnnouncements.Queue(AnnouncementKind.RvrBattleground, $"The {GlobalConstants.RealmToName(Attacker)} attack on {Keep.Name} is over: {reason}.");
        }

        public override string Status() =>
            $"keep=\"{Keep?.Name}\" attacker={GlobalConstants.RealmToName(Attacker)} waves={WavesSent} left={Left} alive={Alive} " +
            $"queued={Queued} killed={Killed} keepRealm={GlobalConstants.RealmToName(Keep?.Realm ?? eRealm.None)} " +
            $"door={(Keep == null ? "-" : MainDoor(Keep) is { } d ? $"{d.Name}:{d.HealthPercent}%" : "down")} engines={Engines.Count} crews={string.Join(",", _crews.Select(c => $"{c.Kind}:{c.Leader?.Name ?? "-"}:{(c.Engine?.IsAlive == true ? "up" : "none")}"))}";
    }
}
