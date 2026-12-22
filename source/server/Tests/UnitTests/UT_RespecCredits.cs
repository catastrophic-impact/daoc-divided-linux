using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using DOL.Database;
using DOL.GS;
using DOL.GS.Commands;
using DOL.GS.PacketHandler;
using DOL.GS.RealmAbilities;
using DOL.GS.ServerProperties;
using NUnit.Framework;

namespace DOL.UnitTests
{
    [TestFixture, NonParallelizable]
    public class UT_RespecCredits
    {
        private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;
        private bool _previousFree;

        private sealed class Player : GamePlayer
        {
            private Player() : base(null, null) { }
            public override byte Level { get; set; }
            public bool AutoTrain { get; set; }
            public override int GetAutoTrainPoints(Specialization spec, int mode) => AutoTrain ? (mode == 4 ? 1 : 5) : 0;
            public override bool RemoveAbility(string key) => true;
            public override int SkillSpecialtyPoints => 0;
            public override int RealmSpecialtyPoints => 0;
            public Specialization Line { get; set; }
            public override IList<Specialization> GetSpecList() => new[] { Line };
            public override Specialization GetSpecializationByName(string name) => Line;

            public static Player Create(long seconds = 86401, int fullCredits = 0)
            {
                var player = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
                player.m_dbCharacter = new DbCoreCharacter { PlayedTimeSinceLevel = seconds, RespecAmountAllSkill = fullCredits };
                player.Level = 50;
                player.Line = new Specialization("Fire", "Fire", 0) { Level = 3 };
                var abilities = new ReaderWriterList<RealmAbility>
                {
                    new RealmAbility(new DbAbility { KeyName = "Test", Name = "Test" }, 1)
                };
                typeof(GamePlayer).GetField("m_realmAbilities", Hidden).SetValue(player, abilities);
                player.m_dbCharacter.LastPlayed = DateTime.Now;
                return player;
            }
        }

        [SetUp]
        public void SetUp()
        {
            _previousFree = Properties.FREE_RESPEC;
            Properties.FREE_RESPEC = false;
        }

        [TearDown]
        public void TearDown()
        {
            Properties.FREE_RESPEC = _previousFree;
        }

        [TestCase(86399, false)]
        [TestCase(86400, false)]
        [TestCase(259201, true)]
        public void FreeRespecsKeepEarnedCredits(long seconds, bool alwaysFree)
        {
            Properties.FREE_RESPEC = alwaysFree;
            var player = Player.Create(seconds);
            player.RespecAmountAllSkill = player.RespecAmountSingleSkill = player.RespecAmountRealmSkill = 1;
            Assert.That(player.RespecSingle(player.Line), Is.EqualTo(5));
            player.Line.Level = 3;
            Assert.That(player.RespecAll(), Is.True);
            Assert.That(player.RespecRealm(), Is.True);
            Assert.That(player.RespecAmountSingleSkill, Is.EqualTo(1));
            Assert.That(player.RespecAmountAllSkill, Is.EqualTo(1));
            Assert.That(player.RespecAmountRealmSkill, Is.EqualTo(1));
        }

        [Test]
        public void NoCreditIsRequiredDuringGrace()
        {
            var player = Player.Create(3600);
            Assert.That(player.RespecAll(), Is.True);
            player.Line.Level = 3;
            Assert.That(player.RespecSingle(player.Line), Is.EqualTo(5));
            Assert.That(player.RespecRealm(), Is.True);
            Assert.That(player.RespecAmountAllSkill, Is.Zero);
            Assert.That(player.RespecAmountSingleSkill, Is.Zero);
            Assert.That(player.RespecAmountRealmSkill, Is.Zero);
        }

        [TestCase(86401)]
        [TestCase(172800)]
        public void NoCreditAfterGraceDoesNotResetAnything(long seconds)
        {
            var player = Player.Create(seconds);
            Assert.That(player.RespecSingle(player.Line), Is.Zero);
            Assert.That(player.RespecAll(), Is.False);
            Assert.That(player.RespecRealm(), Is.False);
            Assert.That(player.Line.Level, Is.EqualTo(3));
            Assert.That(player.GetRealmAbilities(), Has.Count.EqualTo(1));
            Assert.That(player.RespecAmountAllSkill, Is.Zero);
            Assert.That(player.RespecAmountSingleSkill, Is.Zero);
            Assert.That(player.RespecAmountRealmSkill, Is.Zero);
        }

        [Test]
        public void OnlyTheMatchingCreditIsSpentAndOnlyOnSuccess()
        {
            var player = Player.Create();
            player.RespecAmountSingleSkill = 1;
            Assert.That(player.RespecAll(), Is.False);
            Assert.That(player.RespecRealm(), Is.False);
            Assert.That(player.RespecSingle(player.Line), Is.EqualTo(5));
            Assert.That(player.RespecAmountSingleSkill, Is.Zero);

            player.RespecAmountAllSkill = 1;
            Assert.That(player.RespecAll(), Is.False);
            Assert.That(player.RespecAmountAllSkill, Is.EqualTo(1));
            player.Line.Level = 3;
            Assert.That(player.RespecAll(), Is.True);
            Assert.That(player.RespecAmountAllSkill, Is.Zero);

            player.RespecAmountRealmSkill = 2;
            Assert.That(player.RespecRealm(), Is.True);
            Assert.That(player.RespecRealm(), Is.False);
            Assert.That(player.RespecAmountRealmSkill, Is.EqualTo(1));
        }

        [Test]
        public void PartlyAutotrainedLineWithNoRefundStaysAtItsCurrentLevel()
        {
            var player = Player.Create();
            player.AutoTrain = true;
            player.RespecAmountAllSkill = player.RespecAmountSingleSkill = 1;
            Assert.That(player.RespecSingle(player.Line), Is.Zero);
            Assert.That(player.Line.Level, Is.EqualTo(3));
            Assert.That(player.RespecAll(), Is.False);
            Assert.That(player.Line.Level, Is.EqualTo(3));
            Assert.That(player.RespecAmountSingleSkill, Is.EqualTo(1));
            Assert.That(player.RespecAmountAllSkill, Is.EqualTo(1));
        }

        [Test]
        public void LevelFiveTrainerAndExplicitRealmOverrideRemainFree()
        {
            var player = Player.Create();
            player.Level = 5;
            player.IsLevelRespecUsed = false;
            Assert.That(player.RespecAll(), Is.True);
            Assert.That(player.IsLevelRespecUsed, Is.True);
            player.Line.Level = 3;
            Assert.That(player.RespecAll(), Is.False);
            Assert.That(player.RespecRealm(useRespecPoint: false), Is.True);
            Assert.That(player.RespecAmountRealmSkill, Is.Zero);
        }

        [Test]
        public void ExistingDeficitDoesNotSwallowTheNextStoneOrDolCredit()
        {
            var player = Player.Create(fullCredits: -5);
            player.RespecAmountAllSkill++;
            player.RespecAmountDOL = 1;
            Assert.That(player.RespecAll(), Is.True);
            Assert.That(player.RespecAmountAllSkill, Is.Zero);
            Assert.That(player.RespecAmountDOL, Is.EqualTo(1));
            player.Line.Level = 3;
            Assert.That(player.RespecAll(), Is.True);
            Assert.That(player.RespecAmountDOL, Is.Zero);
        }

        private sealed class Trainer : GameTrainer
        {
            public override bool CanTrain(GamePlayer player) => true;
        }

        private sealed class Dialogs : BotDummyPacketLib, IPacketLib
        {
            public CustomDialogResponse Pending;
            void IPacketLib.SendCustomDialog(string message, CustomDialogResponse callback)
            {
                Pending = callback;
            }
        }

        [Test]
        public void DeclinedRequestDoesNotCarryOverAndConfirmationRechecksTheBalance()
        {
            var player = Player.Create();
            player.TargetObject = (Trainer)RuntimeHelpers.GetUninitializedObject(typeof(Trainer));
            var client = (GameClient)RuntimeHelpers.GetUninitializedObject(typeof(GameClient));
            typeof(GameClient).GetField("<Player>k__BackingField", Hidden).SetValue(client, player);
            var dialogs = new Dialogs();
            client.Out = dialogs;
            var handler = new RespecCommandHandler();
            foreach (string choice in new[] { "all", "realm", "Fire" })
            {
                handler.OnCommand(client, new[] { "/respec", choice });
                Assert.That(dialogs.Pending, Is.Null);
            }

            player.RespecAmountAllSkill = 1;
            handler.OnCommand(client, new[] { "/respec", "all" });
            dialogs.Pending(player, 0);
            player.RespecAmountRealmSkill = 1;
            handler.OnCommand(client, new[] { "/respec", "realm" });
            player.RespecAmountRealmSkill = 0;
            dialogs.Pending(player, 1);
            Assert.That(player.Line.Level, Is.EqualTo(3));
            Assert.That(player.RespecAmountAllSkill, Is.EqualTo(1));
            Assert.That(player.GetRealmAbilities(), Has.Count.EqualTo(1));
        }
    }
}
