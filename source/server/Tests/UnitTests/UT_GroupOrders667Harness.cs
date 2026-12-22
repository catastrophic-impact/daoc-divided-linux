using System;
using System.Collections;
using System.Collections.Generic;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using DOL.AI.Brain;
using DOL.Database;
using DOL.GS;
using DOL.GS.PacketHandler;
using DOL.GS.PlayerClass;
using DOL.GS.ServerRules;
using NUnit.Framework;
using Properties = DOL.GS.ServerProperties.Properties;

namespace DOL.UnitTests
{
    /// <summary>
    /// Living Server #667 and #846 (3c60a80604), adapted to the Divided Realms companion and co-op rules.
    /// Use the same in-memory actors as the pull tests. Run the real group, order and aggro
    /// decisions, stopping at movement and combat execution. No world, timers or network.
    /// </summary>
    [TestFixture, NonParallelizable]
    public sealed class UT_GroupOrders667Harness
    {
        private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        private static readonly PropertyInfo Clock = typeof(GameLoop).GetProperty(nameof(GameLoop.GameLoopTime));
        private static readonly IObjectDatabase EmptyDatabase =
            DispatchProxy.Create<IObjectDatabase, UT_UnobservedConcentration.EmptyReads>();
        private readonly List<GameLiving> _actors = new();
        private GameServer _previous;
        private long _previousTime;
        private bool _previousSwitch;
        private Player _owner;
        private Bot _fighter;
        private Bot _enemy;

        private sealed class Server : GameServer
        {
            protected override IObjectDatabase DataBaseImpl => EmptyDatabase;
            protected override IServerRules ServerRulesImpl => new Rules();
        }

        private sealed class Rules : NormalServerRules
        {
            public override bool IsAllowedToAttack(GameLiving attacker, GameLiving defender, bool quiet) =>
                attacker.Realm != defender.Realm;
        }

        private sealed class Player : GamePlayer
        {
            private Player() : base(null, null) { }
            public bool Attacking;
            public bool Fighting;
            public override string Name { get; set; }
            public override byte Level { get => 50; set { } }
            public override bool IsAlive => !Dead && ObjectState == GameObject.eObjectState.Active;
            public override bool IsAttacking => Attacking;
            public override bool InCombat => Fighting;
            public override bool IsCasting => false;
            public override bool IsMoving => false;
            public int Distance;
            public bool Dead;
            public bool Riding;
            public override bool IsRiding => Riding;
            public override int X => Distance;
            public override int Y => 0;
            public override int Z => 0;
            public override ushort CurrentRegionID { get; set; }
            public override eRealm Realm { get => eRealm.Albion; set { } }
            public override GameObject TargetObject { get; set; }
            public override IControlledBrain ControlledBrain { get; set; }
            public override IPacketLib Out => new BotDummyPacketLib();
        }

        private sealed class Bot : GameBot
        {
            private Bot() : base((OfflineWorldBotRecord)null) { }
            public ICharacterClass TestClass;
            public int Distance;
            public bool Attacking;
            public bool Alive;
            public override bool IsAlive => Alive;
            public override bool IsAttacking => Attacking;
            public override bool IsCasting => false;
            public override bool IsMoving => false;
            public override bool IsCrowdControlled => false;
            public override bool InCombat => false;
            public override byte HealthPercent => 100;
            public override short MaxSpeed => 200;
            public override int X => Distance;
            public override int Y => 0;
            public override int Z => 0;
            public override ushort CurrentRegionID { get; set; }
            public override eRealm Realm { get; set; }
            public override byte Level { get => 50; set { } }
            public override int EffectiveLevel => Level;
            public override int Mana { get; set; }
            public override int GetSkillDisabledDuration(Skill skill) => 0;
            public void LearnResurrection()
            {
                ResurrectionSpell = new Spell(new DbSpell { Type = "Resurrect", Target = "Corpse" }, 10);
            }
            public override ICharacterClass CharacterClass => TestClass;
            public override IControlledBrain ControlledBrain { get; set; }
            public override void StopAttack() { }
            public Vector3? RequestedPath;
            public override void PathTo(Vector3 position, short speed) => RequestedPath = position;
        }

        private sealed class Brain : BotBrain
        {
            public override void AttackMostWanted() { }
        }

        [SetUp]
        public void Setup()
        {
            _previous = GameServer.Instance;
            _previousTime = GameLoop.GameLoopTime;
            _previousSwitch = Properties.BOT_GROUP_ORDERS;
            Properties.BOT_GROUP_ORDERS = true;
            GameServer.LoadTestDouble((Server)RuntimeHelpers.GetUninitializedObject(typeof(Server)));
            Clock.SetValue(null, 1_000_000L);
            _owner = Human("Leader");
            Add(new Group(_owner), _owner);
            _fighter = Companion(_owner, "Fighter");
            _enemy = MakeBot("Enemy", new ClassWarrior(), eRealm.Midgard);
            _enemy.Distance = 1_500;
        }

        [TearDown]
        public void Cleanup()
        {
            foreach (GameLiving actor in _actors)
                ServiceObjectStore.Remove(actor.effectListComponent);
            _actors.Clear();
            Properties.BOT_GROUP_ORDERS = _previousSwitch;
            Clock.SetValue(null, _previousTime);
            GameServer.LoadTestDouble(_previous);
        }

        private T Actor<T>() where T : GameLiving
        {
            T actor = (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
            actor.ObjectState = GameObject.eObjectState.Active;
            typeof(GameLiving).GetField("<TempProperties>k__BackingField", Hidden).SetValue(actor, new PropertyCollection());
            if (actor is GameNPC npc)
            {
                typeof(GameNPC).GetField("m_brains", Hidden).SetValue(npc, new ArrayList());
                typeof(GameNPC).GetField("m_spells", Hidden).SetValue(npc, new List<Spell>());
                npc.movementComponent = new NpcMovementComponent(npc);
            }
            actor.effectListComponent = EffectListComponent.Create(actor);
            _actors.Add(actor);
            return actor;
        }

        private Player Human(string name)
        {
            Player player = Actor<Player>();
            player.CurrentRegionID = 1;
            player.Name = name;
            player.InternalID = "orders-667-" + name;
            return player;
        }

        private Bot MakeBot(string name, ICharacterClass characterClass, eRealm realm)
        {
            Bot bot = Actor<Bot>();
            bot.Alive = true;
            bot.CurrentRegionID = 1;
            bot.Realm = realm;
            bot.TestClass = characterClass;
            bot.Name = name;
            typeof(GameNPC).GetField("m_ownBrain", Hidden).SetValue(bot, new Brain { Body = bot });
            return bot;
        }

        private static void Add(Group group, GameLiving member)
        {
            var members = (List<GameLiving>)typeof(Group).GetField("_groupMembers", Hidden).GetValue(group);
            members.Add(member);
            member.Group = group;
        }

        private Bot Companion(Player owner, string name, ICharacterClass characterClass = null)
        {
            Bot bot = MakeBot(name, characterClass ?? new ClassMercenary(), owner.Realm);
            typeof(GameBot).GetProperty(nameof(GameBot.IsTemporaryGroupHelper)).SetValue(bot, true);
            typeof(GameBot).GetProperty(nameof(GameBot.Owner)).SetValue(bot, owner);
            Add(owner.Group, bot);
            Assert.That(bot.EnterPlayerLedGroup(owner), Is.True);
            return bot;
        }

        private Bot InvitedWorldBot()
        {
            Bot visitor = MakeBot("Visitor", new ClassMercenary(), eRealm.Albion);
            typeof(GameBot).GetProperty(nameof(GameBot.IsAutonomousWorldBot)).SetValue(visitor, true);
            typeof(GameBot).GetProperty(nameof(GameBot.PlayerGroupLeader)).SetValue(visitor, _owner);
            Add(_owner.Group, visitor);
            return visitor;
        }

        private static void Camp(Player player)
        {
            string reply = PartyCamp.Make(player, "command", out bool set);
            Assert.That(set, Is.True, reply);
            Assert.That(PartyCamp.Camped(player), Is.True);
        }

        [Test]
        public void CampStaysAtTheOriginalPositionUntilMovedOrEnded()
        {
            _owner.Distance = _fighter.Distance = 1_000;
            Camp(_owner);
            var spot = PartyCamp.For(_fighter);
            Assert.That(spot, Is.SameAs(PartyCamp.Of(_owner)));
            Assert.That(spot.Position.X, Is.EqualTo(1_000f));
            var slot = PartyCamp.Slot(_fighter, spot);
            _owner.Distance = 2_500;
            After(PlayerGroupOrders.NoFightMilliseconds + 1);
            Assert.That(PartyCamp.For(_fighter), Is.SameAs(spot));
            Assert.That(PartyCamp.Slot(_fighter, spot), Is.EqualTo(slot));
            Assert.That(PartyCamp.AtCamp(_fighter), Is.True);
            Assert.That(PartyCamp.LeavesCamp(_fighter, _owner), Is.True);
            Assert.That(CompanionEngagementMode.Allows(_fighter, _owner), Is.True, "Healing is allowed without walking out.");
            Camp(_owner);
            Assert.That(PartyCamp.For(_fighter).Position.X, Is.EqualTo(2_500f));
            Assert.That(PartyCamp.AtCamp(_fighter), Is.False);
            Assert.That(PartyCamp.LeavesCamp(_fighter, _owner), Is.False);
            PartyCamp.Follow(_owner, "command");
            Assert.That(PartyCamp.Camped(_owner), Is.False);
            Assert.That(PartyCamp.Restricts(_fighter), Is.False);
        }

        [Test]
        public void BrainPathsBackToCampWhenTheOwnerMovesButHonorsAnIndividualStay()
        {
            MethodInfo follow = typeof(BotBrain).GetMethod("FollowFormation", Hidden);
            Vector3? Destination()
            {
                _fighter.RequestedPath = null;
                follow.Invoke(_fighter.Brain, new object[] { false });
                return _fighter.RequestedPath;
            }

            _owner.Distance = 1_000;
            Camp(_owner);
            Vector3 slot = PartyCamp.Slot(_fighter, PartyCamp.For(_fighter));
            Assert.That(Destination(), Is.EqualTo(slot));
            _owner.Distance = 3_000;
            After(1_000);
            Assert.That(Destination(), Is.EqualTo(slot));
            _fighter.Distance = 500;
            try
            {
                Assert.That(PlayerBotStay.Hold(_owner, new[] { _fighter }), Is.EqualTo(1));
                _fighter.Distance = 0;
                After(1_000);
                Assert.That(Destination(), Is.EqualTo(new Vector3(500, 0, 0)));
            }
            finally
            {
                PlayerBotStay.Release(new[] { _fighter });
            }
        }

        [Test]
        public void CampDropsDistantAggroAndDefendsThePartyAtTheSpot()
        {
            Bot healer = Companion(_owner, "Cleric", new ClassCleric());
            var brain = (Brain)_fighter.Brain;
            brain.AssistPlayerAttack(_enemy);
            Assert.That(brain.HasAggro, Is.True);
            Camp(_owner);
            Assert.That(brain.HasAggro, Is.False);
            _owner.Distance = _enemy.Distance;
            _owner.TargetObject = _enemy;
            _owner.Attacking = true;
            Assert.That(CompanionEngagementMode.Allows(_fighter, _enemy), Is.False);
            _enemy.Distance = PartyCamp.CampRadius;
            Assert.That(CompanionEngagementMode.Allows(_fighter, _enemy), Is.True);
            _enemy.Distance++;
            Assert.That(CompanionEngagementMode.Allows(_fighter, _enemy), Is.False);
            _enemy.Attacking = true;
            _enemy.TargetObject = _owner;
            Assert.That(CompanionEngagementMode.Allows(_fighter, _enemy), Is.False, "The puller is away from camp.");
            _enemy.TargetObject = healer;
            Assert.That(CompanionEngagementMode.Allows(_fighter, _enemy), Is.True);
            _enemy.TargetObject = _fighter;
            Assert.That(CompanionEngagementMode.Allows(_fighter, _enemy), Is.True);
        }

        [TestCase(GroupOrder.Attack)]
        [TestCase(GroupOrder.Assist)]
        public void AnExplicitFightOrderAllowsOnlyItsTargetOutsideCamp(GroupOrder order)
        {
            Bot other = MakeBot("Other", new ClassWarrior(), eRealm.Midgard);
            other.Distance = _enemy.Distance;
            Camp(_owner);
            _owner.TargetObject = _enemy;
            _owner.Attacking = true;
            Give(order);
            Assert.That(CompanionEngagementMode.Allows(_fighter, _enemy), Is.True);
            Assert.That(PartyCamp.MayFight(_fighter, other), Is.False);
            PlayerGroupOrders.Cancel(_owner);
            Assert.That(PartyCamp.Holds(_fighter), Is.True);
            Assert.That(CompanionEngagementMode.Allows(_fighter, _enemy), Is.False);
        }

        [Test]
        public void AnExplicitPullAllowsOneEnemyOnlyDuringTheContactWindow()
        {
            Bot other = MakeBot("Other", new ClassWarrior(), eRealm.Midgard);
            other.Distance = _enemy.Distance;
            Camp(_owner);
            string reply = PlayerLedPullCoordinator.Begin(_owner, _enemy);
            Assert.That(CompanionEngagementMode.Allows(_fighter, _enemy), Is.True, reply);
            Assert.That(CompanionEngagementMode.Allows(_fighter, other), Is.False);
            After(PlayerLedPullCoordinator.ContactTimeoutMilliseconds + 1);
            Assert.That(CompanionEngagementMode.Allows(_fighter, _enemy), Is.False);
            Assert.That(PartyCamp.Holds(_fighter), Is.True);
        }

        [Test]
        public void CampForgetsADeadPullTargetEvenIfItRespawnsWithinTheContactWindow()
        {
            Camp(_owner);
            string reply = PlayerLedPullCoordinator.Begin(_owner, _enemy);
            Assert.That(CompanionEngagementMode.Allows(_fighter, _enemy), Is.True, reply);
            _enemy.Alive = false;
            Assert.That(PartyCamp.Holds(_fighter), Is.True);
            _enemy.Alive = true;
            Assert.That(CompanionEngagementMode.Allows(_fighter, _enemy), Is.False);
        }

        [Test]
        public void ReturningToTheOriginalGroupDoesNotRestoreACompanionsCampOrder()
        {
            Bot second = Companion(_owner, "Second");
            Camp(_owner);
            Add(new Group(_fighter), _fighter);
            Assert.That(PartyCamp.Holds(_fighter), Is.False);
            _fighter.Group = _owner.Group;
            Assert.That(PlayerGroupOrders.Obeys(_fighter, _owner), Is.True);
            Assert.That(PartyCamp.Holds(_fighter), Is.False);
            Assert.That(PartyCamp.Holds(second), Is.True);
        }

        [Test]
        public void CampReplacesRegroupAndRespectsHoldUntilRegroupBreaksCamp()
        {
            Give(GroupOrder.Regroup);
            Camp(_owner);
            Assert.That(PlayerGroupOrders.Current(_owner), Is.EqualTo(GroupOrder.None));
            _enemy.Distance = 100;
            Assert.That(CompanionEngagementMode.Allows(_fighter, _enemy), Is.True);
            Give(GroupOrder.Hold);
            Assert.That(PartyCamp.Holds(_fighter), Is.True);
            Assert.That(CompanionEngagementMode.Allows(_fighter, _enemy), Is.False);
            Give(GroupOrder.Regroup);
            Assert.That(PartyCamp.Camped(_owner), Is.False);
        }

        [Test]
        public void CoOpOwnersCanCampAndFollowIndependentlyInOneGroup()
        {
            Player friend = Human("Friend");
            Add(_owner.Group, friend);
            Bot theirs = Companion(friend, "FriendHelper");
            Bot visitor = InvitedWorldBot();
            Camp(_owner);
            Assert.That(PartyCamp.Holds(theirs), Is.False);
            friend.Distance = 2_000;
            Camp(friend);
            Assert.That(PartyCamp.Holds(visitor), Is.False);
            Assert.That(PartyCamp.For(theirs).Position.X, Is.EqualTo(2_000f));
            Assert.That(PartyCamp.For(_fighter).Position.X, Is.Zero);
            Assert.That(PartyCamp.Release(_owner, theirs), Is.False);
            PartyCamp.Follow(_owner, "command");
            Assert.That(PartyCamp.Holds(_fighter), Is.False);
            Assert.That(PartyCamp.Holds(theirs), Is.True);
        }

        [Test]
        public void IndividualFollowReleasesOnlyThatCompanionUntilTheNextCamp()
        {
            Bot second = Companion(_owner, "Second");
            Camp(_owner);
            Assert.That(PartyCamp.Release(_owner, _fighter), Is.True);
            Assert.That(PartyCamp.Holds(_fighter), Is.False);
            Assert.That(CompanionEngagementMode.Allows(_fighter, _enemy), Is.True);
            Assert.That(PartyCamp.Holds(second), Is.True);
            Assert.That(CompanionEngagementMode.Allows(second, _enemy), Is.False);
            Camp(_owner);
            Assert.That(PartyCamp.Holds(_fighter), Is.True);
        }

        [Test]
        public void CampAndFollowPreserveIndependentStayAndPassiveOrders()
        {
            Bot passive = Companion(_owner, "Passive");
            Bot posted = Companion(_owner, "Posted");
            CompanionOrders.SetStance(_owner, passive.Name, CompanionStance.Passive);
            try
            {
                Assert.That(PlayerBotStay.Hold(_owner, new[] { posted }), Is.EqualTo(1));
                Camp(_owner);
                Assert.That(PartyCamp.Holds(posted), Is.False);
                Assert.That(PartyCamp.Holds(passive), Is.False);
                Assert.That(PartyCamp.Holds(Companion(_owner, "LateArrival")), Is.False);
                PartyCamp.Follow(_owner, "command");
                Assert.That(PlayerBotStay.IsHeld(posted), Is.True);
                Assert.That(CompanionOrders.OwnStance(_owner, passive.Name), Is.EqualTo(CompanionStance.Passive));
            }
            finally
            {
                CompanionOrders.SetStance(_owner, passive.Name, null);
                PlayerBotStay.Release(new[] { posted });
            }
        }

        [Test]
        public void CampIsNotInheritedByANewGroupOrRestoredAfterDisband()
        {
            Camp(_owner);
            Add(new Group(_owner), _owner);
            Add(_owner.Group, _fighter);
            Assert.That(PartyCamp.Camped(_owner), Is.False);
            Camp(_owner);
            _owner.Group = null;
            Assert.That(PartyCamp.Camped(_owner), Is.False);
        }

        [Test]
        public void RegionChangeDeathAndMountingEndCampEvenAfterThePlayerReturns()
        {
            Camp(_owner);
            _owner.CurrentRegionID = 2;
            Assert.That(PartyCamp.Camped(_owner), Is.False);
            _owner.CurrentRegionID = 1;
            Assert.That(PartyCamp.Holds(_fighter), Is.False);
            Camp(_owner);
            _owner.Dead = true;
            Assert.That(PartyCamp.Camped(_owner), Is.False);
            _owner.Dead = false;
            Camp(_owner);
            _owner.Riding = true;
            Assert.That(PartyCamp.Camped(_owner), Is.False);
            PartyCamp.Make(_owner, "command", out bool set);
            Assert.That(set, Is.False);
            _owner.Riding = false;
            Assert.That(PartyCamp.Holds(_fighter), Is.False);
        }

        private void Give(GroupOrder order)
        {
            string reply = PlayerGroupOrders.Give(_owner, order, "command", out bool given);
            Assert.That(given, Is.True, reply);
            Assert.That(PlayerGroupOrders.Current(_owner), Is.EqualTo(order));
        }

        private GroupOrder After(long milliseconds)
        {
            Clock.SetValue(null, GameLoop.GameLoopTime + milliseconds);
            return PlayerGroupOrders.Current(_owner);
        }

        [Test]
        public void AttackOverridesDefensiveRangeForTheOrderedEnemyOnly()
        {
            Bot healer = Companion(_owner, "Cleric", new ClassCleric());
            Bot other = MakeBot("Other", new ClassWarrior(), eRealm.Midgard);
            other.Distance = _enemy.Distance;
            CompanionEngagementMode.Set(_owner, true);
            Assert.That(CompanionEngagementMode.Allows(_fighter, _enemy), Is.False);
            _owner.TargetObject = _enemy;
            Give(GroupOrder.Attack);
            Assert.That(PlayerGroupOrders.AttackTarget(_owner), Is.SameAs(_enemy));
            Assert.That(CompanionEngagementMode.Allows(_fighter, _enemy), Is.True);
            Assert.That(CompanionEngagementMode.Allows(_fighter, other), Is.False);
            Assert.That(((Brain)_fighter.Brain).HasAggro, Is.True);
            Assert.That(PlayerGroupOrders.FocusFor(healer, out bool applies), Is.Null);
            Assert.That(applies, Is.False, "Healers keep their support role.");
            Assert.That(((Brain)healer.Brain).HasAggro, Is.False);

            _enemy.Alive = false;
            Assert.That(After(PlayerGroupOrders.CheckIntervalMilliseconds), Is.EqualTo(GroupOrder.None));
            Assert.That(PlayerGroupOrders.AttackTarget(_owner), Is.Null);
            Assert.That(CompanionEngagementMode.LeaderDefensive(_owner), Is.True);
        }

        [Test]
        public void AssistTracksTheOwnersFightInsteadOfTheSelection()
        {
            _owner.TargetObject = _enemy;
            Give(GroupOrder.Assist);
            Assert.That(PlayerGroupOrders.FocusFor(_fighter, out bool applies), Is.Null);
            Assert.That(applies, Is.True, "Wait for the owner to start fighting.");
            _owner.Attacking = true;
            Assert.That(PlayerGroupOrders.FocusFor(_fighter, out _), Is.SameAs(_enemy));
            Bot other = MakeBot("Other", new ClassWarrior(), eRealm.Midgard);
            _owner.TargetObject = other;
            Assert.That(PlayerGroupOrders.FocusFor(_fighter, out _), Is.SameAs(other));
            _owner.Attacking = false;
            Assert.That(PlayerGroupOrders.FocusFor(_fighter, out _), Is.Null);
        }

        [Test]
        public void DisabledOrdersCannotSendTheGroupIntoCombat()
        {
            Properties.BOT_GROUP_ORDERS = false;
            PartyCamp.Make(_owner, "command", out bool camped);
            Assert.That(camped, Is.False);
            _owner.TargetObject = _enemy;
            PlayerGroupOrders.Give(_owner, GroupOrder.Attack, "command", out bool given);
            Assert.That(given, Is.False);
            Assert.That(PlayerGroupOrders.Current(_owner), Is.EqualTo(GroupOrder.None));
            Assert.That(((Brain)_fighter.Brain).HasAggro, Is.False);
        }

        [Test]
        public void ControlSelectsOneCasterAndProtectsTheHeldEnemyUntilRelease()
        {
            Bot caster = Companion(_owner, "Caster", new ClassSorcerer());
            caster.CrowdControlSpells = [new Spell(new DbSpell { Type = "Mesmerize", Target = "Enemy", Range = 1_500 }, 10)];
            _owner.TargetObject = _enemy;
            Give(GroupOrder.Control);
            Assert.That(PlayerGroupOrders.Controller(_owner), Is.SameAs(caster));
            Assert.That(PlayerGroupOrders.ControlLeader(caster, out GameLiving target), Is.SameAs(_owner));
            Assert.That(target, Is.SameAs(_enemy));
            Assert.That(PlayerGroupOrders.ControlLeader(_fighter, out _), Is.Null);
            Assert.That(CompanionEngagementMode.Allows(_fighter, _enemy), Is.False, "Hold damage while the mez is still pending.");
            _enemy.IsMezzed = true;
            Assert.That(After(PlayerGroupOrders.CheckIntervalMilliseconds), Is.EqualTo(GroupOrder.Control));
            Assert.That(CompanionEngagementMode.Allows(_fighter, _enemy), Is.False);
            _enemy.IsMezzed = false;
            Assert.That(After(PlayerGroupOrders.CheckIntervalMilliseconds), Is.EqualTo(GroupOrder.None));
        }

        [Test]
        public void ResurrectionReservesEachCorpseOnceAndEndsWhenEveryoneIsAlive()
        {
            Bot first = Companion(_owner, "First", new ClassCleric());
            Bot second = Companion(_owner, "Second", new ClassCleric());
            first.LearnResurrection();
            second.LearnResurrection();
            _fighter.Alive = false;
            Give(GroupOrder.Rez);
            GameLiving firstClaim = null, secondClaim = null;
            Parallel.Invoke(
                () => firstClaim = PlayerGroupOrders.RezClaim(_owner, first),
                () => secondClaim = PlayerGroupOrders.RezClaim(_owner, second));
            Assert.That(new[] { firstClaim, secondClaim }, Is.EquivalentTo(new GameLiving[] { _fighter, null }));
            Bot winner = firstClaim == _fighter ? first : second;
            Bot waiting = winner == first ? second : first;
            Assert.That(PlayerGroupOrders.RezClaim(_owner, winner), Is.SameAs(_fighter));
            Assert.That(PlayerGroupOrders.RezClaim(_owner, waiting), Is.Null);
            PlayerGroupOrders.RezRelease(_owner, winner);
            Assert.That(PlayerGroupOrders.RezClaim(_owner, waiting), Is.SameAs(_fighter));
            _fighter.Alive = true;
            Assert.That(After(PlayerGroupOrders.CheckIntervalMilliseconds), Is.EqualTo(GroupOrder.None));
            Assert.That(PlayerGroupOrders.RezLeader(second), Is.Null);
        }

        [Test]
        public void TwoOwnersShareOneResurrectionReservationAndARefusedCastFreesIt()
        {
            Player friend = Human("Friend");
            Add(_owner.Group, friend);
            Bot first = Companion(_owner, "First", new ClassCleric());
            Bot second = Companion(friend, "Second", new ClassCleric());
            first.LearnResurrection();
            second.LearnResurrection();
            _fighter.Alive = false;
            Give(GroupOrder.Rez);
            PlayerGroupOrders.Give(friend, GroupOrder.Rez, "command", out bool accepted);
            Assert.That(accepted, Is.True);
            Assert.That(PlayerGroupOrders.RezClaim(_owner, first), Is.SameAs(_fighter));
            Assert.That(PlayerGroupOrders.RezClaim(friend, second), Is.SameAs(_fighter));

            bool a = false, b = false;
            Parallel.Invoke(
                () => a = BotGroupSupport.TryReserveOrderedResurrection(first, _fighter),
                () => b = BotGroupSupport.TryReserveOrderedResurrection(second, _fighter));
            Assert.That(a ^ b, Is.True, "Only one cast can start, even across owners.");
            Bot winner = a ? first : second, waiting = a ? second : first;
            Player other = a ? friend : _owner;
            Assert.That(PlayerGroupOrders.RezClaim(other, waiting), Is.Null);
            BotGroupSupport.CancelResurrection(winner);
            Assert.That(PlayerGroupOrders.RezClaim(other, waiting), Is.SameAs(_fighter));
            Assert.That(BotGroupSupport.TryReserveOrderedResurrection(waiting, _fighter), Is.True);
            Assert.That(After(2_001), Is.EqualTo(GroupOrder.Rez));
            Assert.That(BotGroupSupport.TryReserveOrderedResurrection(winner, _fighter), Is.True);
        }

        [Test]
        public void InvalidAttackCannotReplaceHold()
        {
            Give(GroupOrder.Hold);
            void Refuse(GameLiving target)
            {
                _owner.TargetObject = target;
                PlayerGroupOrders.Give(_owner, GroupOrder.Attack, "command", out bool given);
                Assert.That(given, Is.False);
                Assert.That(PlayerGroupOrders.Current(_owner), Is.EqualTo(GroupOrder.Hold));
            }
            Refuse(null);
            Refuse(_fighter);
            _enemy.Alive = false;
            Refuse(_enemy);
            _enemy.Alive = true;
            _enemy.CurrentRegionID = 2;
            Refuse(_enemy);
            _enemy.CurrentRegionID = 1;
            _enemy.Distance = BotBrain.GROUP_DEFENSE_ASSIST_RADIUS + 1;
            Refuse(_enemy);
        }

        [Test]
        public void CoOpOrdersDoNotReachAnotherOwnersCompanionOrAnInvitedWorldBot()
        {
            Player friend = Human("Friend");
            Add(_owner.Group, friend);
            Bot theirs = Companion(friend, "FriendHelper");
            Bot visitor = InvitedWorldBot();
            _owner.TargetObject = _enemy;
            Give(GroupOrder.Attack);
            Assert.That(PlayerGroupOrders.Obeying(_owner), Is.EquivalentTo(new[] { _fighter }));
            foreach (Bot excluded in new[] { theirs, visitor })
            {
                Assert.That(PlayerGroupOrders.Obeys(excluded, _owner), Is.False);
                Assert.That(PlayerGroupOrders.FocusFor(excluded, out bool applies), Is.Null);
                Assert.That(applies, Is.False);
                Assert.That(((Brain)excluded.Brain).HasAggro, Is.False);
            }
            Give(GroupOrder.Regroup);
            Assert.That(PlayerGroupOrders.Restricts(_fighter), Is.True);
            Assert.That(PlayerGroupOrders.Restricts(theirs), Is.False);
            Assert.That(PlayerGroupOrders.Restricts(visitor), Is.False);
        }

        [Test]
        public void GuestCannotGiveAnOrderToABotLedGroup()
        {
            Group group = _owner.Group;
            BotLedGroups.SetHosted(group, new BotLedGroups.HostedView(_owner, "orders-667"));
            try
            {
                _owner.TargetObject = _enemy;
                PartyCamp.Make(_owner, "command", out bool set);
                Assert.That(set, Is.False);
                PlayerGroupOrders.Give(_owner, GroupOrder.Attack, "command", out bool given);
                Assert.That(given, Is.False);
                Assert.That(PlayerGroupOrders.Current(_owner), Is.EqualTo(GroupOrder.None));
                Assert.That(((Brain)_fighter.Brain).HasAggro, Is.False);
            }
            finally
            {
                BotLedGroups.ClearHosted(group);
            }
        }

        [Test]
        public void HoldAllowsSelfDefenseAndRegroupDefendsTheOwnerAfterReturning()
        {
            Give(GroupOrder.Hold);
            Assert.That(PlayerGroupOrders.MayFight(_fighter, _enemy), Is.False);
            _enemy.Attacking = true;
            _enemy.TargetObject = _fighter;
            Assert.That(PlayerGroupOrders.MayFight(_fighter, _enemy), Is.True);
            _enemy.TargetObject = _owner;
            Assert.That(PlayerGroupOrders.MayFight(_fighter, _enemy), Is.False);
            _fighter.Distance = PlayerGroupOrders.RegroupRadius + 100;
            Give(GroupOrder.Regroup);
            Assert.That(PlayerGroupOrders.MayFight(_fighter, _enemy), Is.False);
            _fighter.Distance = 0;
            Assert.That(PlayerGroupOrders.MayFight(_fighter, _enemy), Is.True);
            Assert.That(PlayerGroupOrders.MayFight(_fighter, _owner), Is.True, "A friendly target stays available for healing.");
        }

        [Test]
        public void PassiveAndStayArePreservedWhenTheRestOfThePartyAttacks()
        {
            Bot passive = Companion(_owner, "Passive");
            Bot posted = Companion(_owner, "Posted");
            CompanionOrders.SetStance(_owner, passive.Name, CompanionStance.Passive);
            try
            {
                Assert.That(PlayerBotStay.Hold(_owner, new[] { posted }), Is.EqualTo(1));
                _owner.TargetObject = _enemy;
                Give(GroupOrder.Attack);
                Assert.That(((Brain)_fighter.Brain).HasAggro, Is.True);
                Assert.That(((Brain)passive.Brain).HasAggro, Is.False);
                Assert.That(((Brain)posted.Brain).HasAggro, Is.False);
                Assert.That(PlayerBotStay.IsHeld(posted), Is.True);
                Assert.That(CompanionOrders.OwnStance(_owner, passive.Name), Is.EqualTo(CompanionStance.Passive));
            }
            finally
            {
                CompanionOrders.SetStance(_owner, passive.Name, null);
                PlayerBotStay.Release(new[] { posted });
            }
        }

        [Test]
        public void RegroupDropsTheAttackAndWaitsForTheCompanionToReturn()
        {
            _owner.TargetObject = _enemy;
            Give(GroupOrder.Attack);
            _fighter.Distance = PlayerGroupOrders.RegroupRadius + 100;
            Give(GroupOrder.Regroup);
            Assert.That(PlayerGroupOrders.MayFight(_fighter, _enemy), Is.False);
            Assert.That(((Brain)_fighter.Brain).HasAggro, Is.False);
            Assert.That(After(PlayerGroupOrders.RegroupMinimumMilliseconds), Is.EqualTo(GroupOrder.Regroup));
            _fighter.Distance = 0;
            Assert.That(After(PlayerGroupOrders.CheckIntervalMilliseconds), Is.EqualTo(GroupOrder.None));
            Assert.That(PlayerGroupOrders.Restricts(_fighter), Is.False);
        }

        [TestCase(GroupOrder.Assist)]
        [TestCase(GroupOrder.Hold)]
        public void FightOrdersExpireAfterQuietWithoutChangingTheStandingStance(GroupOrder order)
        {
            CompanionEngagementMode.Set(_owner, true);
            _owner.Fighting = true;
            Give(order);
            Assert.That(After(PlayerGroupOrders.CheckIntervalMilliseconds), Is.EqualTo(order));
            _owner.Fighting = false;
            long interval = PlayerGroupOrders.CheckIntervalMilliseconds;
            Assert.That(After(PlayerGroupOrders.FightOverQuietMilliseconds - interval), Is.EqualTo(order));
            Assert.That(After(interval), Is.EqualTo(GroupOrder.None));
            Assert.That(CompanionEngagementMode.LeaderDefensive(_owner), Is.True);
        }

        [Test]
        public void AnOrderThatNeverSeesCombatTimesOut()
        {
            Give(GroupOrder.Assist);
            Assert.That(After(PlayerGroupOrders.NoFightMilliseconds), Is.EqualTo(GroupOrder.None));
        }

        [Test]
        public void DisbandEndsTheOrderAndTheBrainCanScanWithoutAParty()
        {
            Give(GroupOrder.Hold);
            _fighter.LearnResurrection();
            _fighter.Group = null;
            _owner.Group = null;
            Assert.That(PlayerGroupOrders.Current(_owner), Is.EqualTo(GroupOrder.None));
            Assert.That(CompanionPvpEngagement.Leader(_fighter), Is.Null);
            Assert.That(PlayerLedPullCoordinator.IsWaiting(_fighter), Is.False);
            Assert.That(PlayerGroupOrders.MayFight(_fighter, _enemy), Is.True);
            Assert.That(BotGroupSupport.TryReserveOrderedResurrection(_fighter, _enemy), Is.False);
            object Scan(string name, params object[] args) => typeof(BotBrain).GetMethod(name, Hidden).Invoke(_fighter.Brain, args);
            Assert.That(Scan("HasResurrectionDuty"), Is.False);
            Assert.That(Scan("GroupmateHasStrongerSpeed", new Spell(new DbSpell { Type = "SpeedEnhancement", Target = "Group" }, 10)), Is.False);
            Assert.That(Scan("GroupIsHitting", _enemy), Is.False);
            Assert.That(Scan("GroupFightsUncontrolled"), Is.False);
        }

        [Test]
        public void AnOrderDoesNotCarryOverIntoANewGroup()
        {
            Give(GroupOrder.Hold);
            Add(new Group(_owner), _owner);
            Add(_owner.Group, _fighter);
            Assert.That(PlayerGroupOrders.Current(_owner), Is.EqualTo(GroupOrder.None));
            Assert.That(PlayerGroupOrders.Restricts(_fighter), Is.False);
        }
    }
}
