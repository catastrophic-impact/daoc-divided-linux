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
        private sealed class Server : GameServer
        {
            private static readonly IObjectDatabase Empty = DispatchProxy.Create<IObjectDatabase, UT_UnobservedConcentration.EmptyReads>();
            protected override IObjectDatabase DataBaseImpl => Empty;
        }

        private GameServer _previousServer;

        [OneTimeSetUp]
        public void InstallDouble()
        {
            _previousServer = GameServer.Instance;
            GameServer.LoadTestDouble((Server)RuntimeHelpers.GetUninitializedObject(typeof(Server)));
        }

        [OneTimeTearDown]
        public void RestoreServer() => GameServer.LoadTestDouble(_previousServer);

        private string _previousLevels;
        private bool _previousFree;

        private sealed class Player : GamePlayer
        {
            private Player() : base(null, null) { }
            public override byte Level { get; set; }
            public override IPacketLib Out => new BotDummyPacketLib();
            public long Balance;
            public override bool RemoveMoney(long cost)
            {
                if (Balance < cost) return false;
                Balance -= cost;
                return true;
            }
            public override void SaveIntoDatabase() { }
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
            _previousLevels = DOL.GS.GameEvents.LevelUpRespec.GIVE_DOL_RESPEC_AT_LEVEL;
            _previousFree = Properties.FREE_RESPEC;
            Properties.FREE_RESPEC = false;
        }

        [TearDown]
        public void TearDown()
        {
            DOL.GS.GameEvents.LevelUpRespec.GIVE_DOL_RESPEC_AT_LEVEL = _previousLevels;
            Properties.FREE_RESPEC = _previousFree;
        }

        [TestCase(20)]
        [TestCase(40)]
        public void LevelRewardExpiresAndNeverTakesAStone(byte level)
        {
            var player = Player.Create();
            player.Level = level;
            player.RespecAmountSingleSkill = 1;
            DOL.GS.GameEvents.LevelUpRespec.GIVE_DOL_RESPEC_AT_LEVEL = "0";
            DOL.GS.GameEvents.LevelUpRespec.OnLevelUp(null, player, null);
            Assert.That(player.RespecSingle(player.Line), Is.EqualTo(5));
            Assert.That(player.RespecAmountSingleSkill, Is.EqualTo(1));
            player.Line.Level = 3;
            Assert.That(player.RespecSingle(player.Line), Is.EqualTo(5));
            Assert.That(player.RespecAmountSingleSkill, Is.Zero);
            player.Line.Level = 3;
            player.Level++;
            Assert.That(player.RespecSingle(player.Line), Is.Zero);
        }

        [Test]
        public void BuyAnywhereRechecksFundsAndCredits()
        {
            var player = Player.Create();
            var client = (GameClient)RuntimeHelpers.GetUninitializedObject(typeof(GameClient));
            typeof(GameClient).GetField("<Player>k__BackingField", Hidden).SetValue(client, player);
            var dialogs = new Dialogs();
            client.Out = dialogs;
            new RespecCommandHandler().OnCommand(client, new[] { "/respec", "buy" });
            Assert.That(dialogs.Pending, Is.Not.Null);
            dialogs.Pending(player, 1);
            Assert.That(player.RespecBought, Is.Zero);
            player.Balance = 40000000;
            dialogs.Pending(player, 0);
            Assert.That(player.Balance, Is.EqualTo(40000000));
            dialogs.Pending(player, 1);
            dialogs.Pending(player, 1);
            Assert.That(player.Balance, Is.EqualTo(20000000));
            Assert.That(player.RespecAmountSingleSkill, Is.EqualTo(1));
            Assert.That(player.RespecBought, Is.EqualTo(1));
            Assert.That(player.RespecCost, Is.EqualTo(5000));
        }

        [Test]
        public void PurchasesExpireButStonesRemain()
        {
            var player = Player.Create();
            player.Level = 25;
            player.Balance = 10000000;
            var client = (GameClient)RuntimeHelpers.GetUninitializedObject(typeof(GameClient));
            typeof(GameClient).GetField("<Player>k__BackingField", Hidden).SetValue(client, player);
            var dialogs = new Dialogs();
            client.Out = dialogs;
            new RespecCommandHandler().OnCommand(client, new[] { "/respec", "buy" });
            dialogs.Pending(player, 1);
            Assert.That(player.CanBuyRespec, Is.False);
            Assert.That(player.CanAcceptRespecStone("respec_single"), Is.True);
            player.RespecAmountSingleSkill++;
            Assert.That(player.CanAcceptRespecStone("respec_single"), Is.False);
            player.Level++;
            DOL.GS.GameEvents.LevelUpRespec.GIVE_DOL_RESPEC_AT_LEVEL = "0";
            DOL.GS.GameEvents.LevelUpRespec.OnLevelUp(null, player, null);
            Assert.That(player.RespecAmountSingleSkill, Is.EqualTo(1));
            Assert.That(player.RespecBought, Is.EqualTo(1));
            player.RespecAmountRealmSkill = player.RespecAmountAllSkill = 1;
            Assert.That(player.CanAcceptRespecStone("respec_full"), Is.False);
            Assert.That(player.CanAcceptRespecStone("respec_realm"), Is.False);
        }

        [Test]
        public void PricesNeverFallAndFullPriceRepeats()
        {
            var player = Player.Create();
            for (byte level = 1; level <= 50; level++)
            {
                player.Level = level;
                long previous = 0;
                for (int i = 0; i <= 10; i++)
                {
                    player.RespecBought = i;
                    Assert.That(player.RespecCost, Is.GreaterThanOrEqualTo(previous), $"Level {level}, purchase {i + 1}");
                    previous = player.RespecCost;
                }
            }
            Assert.That(player.RespecCost, Is.EqualTo(50000));
            player.RespecBought = 8;
            Assert.That(player.RespecCost, Is.EqualTo(43000));
        }

        [TestCase(20)]
        [TestCase(40)]
        public void GraceDoesNotSpendRewardAndUnusedRewardExpires(byte level)
        {
            var player = Player.Create(100);
            player.Level = level;
            DOL.GS.GameEvents.LevelUpRespec.GIVE_DOL_RESPEC_AT_LEVEL = "0";
            DOL.GS.GameEvents.LevelUpRespec.OnLevelUp(null, player, null);
            Assert.That(player.RespecSingle(player.Line), Is.EqualTo(5));
            Assert.That(player.IsLevelRespecUsed, Is.False);
            Assert.That(player.CanBuyRespec, Is.False);
            player.Level++;
            DOL.GS.GameEvents.LevelUpRespec.OnLevelUp(null, player, null);
            Assert.That(player.CanBuyRespec, Is.True);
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
