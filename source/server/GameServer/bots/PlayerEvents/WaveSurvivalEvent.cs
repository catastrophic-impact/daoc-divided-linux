using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using DOL.AI.Brain;

namespace DOL.GS
{
    /// <summary>
    /// DR-609 (owner yes 2026-12-05, idea from _frostalf's WaveSurvivalEventManager): /wavestart holds the player's spot
    /// against waves of enemy-realm bots: 4, 8, 12... (4 per wave number, at most <see cref="MaxWaveSize"/>), at the
    /// starter's level, from a ring 1,600-2,200 away. A wave starts <see cref="BreakMilliseconds"/> after the last one is
    /// beaten; the two enemy realms take turns. It ends when the last wave falls (victory), when no defender is left
    /// standing at the spot (the starter and their group, players and companions alike; a GM counts), when the starter
    /// is away from the spot for a minute or logs out, or with /wavestop. Every bot is removed at the end.
    ///
    /// Not taken from the script: its database sweep, the realm point bounties per wave and boss (only the normal kill
    /// rewards apply), and spawning a whole wave in one tick. Enemy bots must be allowed to attack the player where the
    /// event is held (frontiers, battlegrounds, PvP rules); elsewhere it stops after the first bot with a message.
    /// </summary>
    public sealed class WaveSurvivalEvent : PlayerBattleEvent
    {
        public const int DefaultWaves = 25;
        public const int MaxWaves = 50;
        public const int MaxWaveSize = 100;
        public const long FirstWaveMilliseconds = 15_000;
        public const long BreakMilliseconds = 20_000;
        public const int AwayRadius = 4_000;
        public const long AwayMilliseconds = 60_000;
        public const int DefenderRadius = 3_000;
        public const int ChaseRadius = 1_800;

        public override string Kind => "wave";
        public override string StopCommand => "/wavestop";

        public Vector3 Spot { get; init; }
        public int Waves { get; init; } = DefaultWaves;
        public int Level { get; init; }
        public eRealm[] Attackers { get; init; }
        public int Wave { get; private set; }
        private long _nextWaveTick;
        private bool _waveRunning;
        private long _awaySince;
        private bool _attackChecked;

        /// <summary>Bots in wave <paramref name="wave"/>: 4 per wave number, capped. Pure.</summary>
        public static int WaveSize(int wave) => Math.Clamp(4 * wave, 0, MaxWaveSize);

        /// <summary>The realm attacking in wave <paramref name="wave"/>: the two enemies take turns. Pure.</summary>
        public static eRealm RealmFor(eRealm[] attackers, int wave) =>
            attackers == null || attackers.Length == 0 ? eRealm.None : attackers[(Math.Max(1, wave) - 1) % attackers.Length];

        /// <summary>The event goes on while someone defends the spot, or a wave is still to come with nobody hurt yet. Pure.</summary>
        public static bool Overrun(int defendersStanding, int defendersDead) => defendersStanding == 0 && defendersDead > 0;

        public static WaveSurvivalEvent Create(GamePlayer player, int waves, eRealm only)
        {
            eRealm[] enemies = only != eRealm.None ? [only] : PlayerEventArmy.EnemiesOf(player.Realm);
            var ev = new WaveSurvivalEvent
            {
                Starter = player, Region = player.CurrentRegionID, StartedTick = GameLoop.GameLoopTime,
                Spot = new(player.X, player.Y, player.Z), Waves = Math.Clamp(waves, 1, MaxWaves),
                Level = Math.Clamp((int)player.Level, 1, 50), Attackers = enemies,
            };
            ev._nextWaveTick = ev.StartedTick + FirstWaveMilliseconds;
            return ev;
        }

        /// <summary>The starter and everyone in their group, players and companions.</summary>
        private List<GameLiving> Defenders()
        {
            var list = new List<GameLiving> { Starter };
            if (Starter.Group != null) list.AddRange(Starter.Group.GetMembersInTheGroup().Where(m => m != Starter));
            return list;
        }

        private bool AtSpot(GameLiving living) => living.CurrentRegionID == Region && living.ObjectState == GameObject.eObjectState.Active &&
            Vector2.Distance(new(living.X, living.Y), new(Spot.X, Spot.Y)) <= DefenderRadius;

        private List<GamePlayer> Audience() => PlayerEventArmy.PlayersNear(Region, Spot, AwayRadius + 1_000)
            .Union(Defenders().OfType<GamePlayer>()).ToList();

        public override void Pulse(long now)
        {
            if (Starter.Client == null || Starter.ObjectState == GameObject.eObjectState.Deleted) { End("the defender logged out"); return; }
            bool starterHere = Starter.CurrentRegionID == Region &&
                Vector2.Distance(new(Starter.X, Starter.Y), new(Spot.X, Spot.Y)) <= AwayRadius;
            if (starterHere) _awaySince = 0;
            else if (_awaySince == 0) _awaySince = now;
            else if (now - _awaySince > AwayMilliseconds) { End("the defender left the spot"); return; }

            List<GameLiving> defenders = Defenders();
            int standing = defenders.Count(d => d.IsAlive && AtSpot(d));
            int dead = defenders.Count(d => !d.IsAlive && AtSpot(d));
            if (Wave > 0 && Overrun(standing, dead)) { End($"overrun in wave {Wave}"); return; }

            if (!_attackChecked && Wave > 0)
            {
                GameBot first;
                lock (Sync) first = Bots.FirstOrDefault(b => b.IsAlive && b.ObjectState == GameObject.eObjectState.Active);
                if (first != null)
                {
                    _attackChecked = true;
                    if (!GameServer.ServerRules.IsAllowedToAttack(first, Starter, true))
                    {
                        End("enemy realms cannot fight you here (try a frontier or battleground)");
                        return;
                    }
                }
            }

            if (_waveRunning)
            {
                if (Alive > 0 || Queued > 0) return;
                _waveRunning = false;
                if (Wave >= Waves) { End($"all {Waves} waves beaten"); return; }
                _nextWaveTick = now + BreakMilliseconds;
                PlayerEventArmy.Tell(Audience(), $"Wave {Wave} of {Waves} beaten! Wave {Wave + 1} ({WaveSize(Wave + 1)} " +
                    $"{GlobalConstants.RealmToName(RealmFor(Attackers, Wave + 1))}) comes in {BreakMilliseconds / 1000} seconds.");
                return;
            }
            if (now < _nextWaveTick) return;
            StartWave();
        }

        private void StartWave()
        {
            Wave++;
            _waveRunning = true;
            eRealm realm = RealmFor(Attackers, Wave);
            int size = WaveSize(Wave);
            int offset = Random.Shared.Next(100);
            for (int i = 0; i < size; i++)
                Queue(new SpawnOrder(realm, PlayerEventArmy.ClassFor(realm, offset + i), Level, Region,
                    Spot, 1_600, 2_200, $"Wave {Wave} attack on {Starter.Name}'s position"));
            PlayerEventArmy.Tell(Audience(), $"Wave {Wave} of {Waves}: {size} {GlobalConstants.RealmToName(realm)} attackers are coming!");
        }

        public override bool Think(BotBrain brain, GameBot bot, long now)
        {
            if (PlayerEventArmy.Fight(brain, bot, ChaseRadius)) return true;
            PlayerEventArmy.MoveTo(this, bot, Spot, 200, now);
            return true;
        }

        protected override void OnEnded(string reason)
        {
            string text = $"The wave survival at {Starter.Name}'s position is over after wave {Wave} of {Waves}: {reason}. " +
                          $"{Killed} attackers fell.";
            PlayerEventArmy.Tell(Audience(), text);
            if (Wave >= 5)
                GameWideAnnouncements.Queue(AnnouncementKind.RvrBattleground,
                    $"{Starter.Name} held out against {Wave} waves of enemy attackers ({reason}).");
        }

        public override string Status() =>
            $"wave={Wave}/{Waves} running={_waveRunning} alive={Alive} queued={Queued} killed={Killed} level={Level} " +
            $"attackers={string.Join("+", (Attackers ?? []).Select(GlobalConstants.RealmToName))}";
    }
}
