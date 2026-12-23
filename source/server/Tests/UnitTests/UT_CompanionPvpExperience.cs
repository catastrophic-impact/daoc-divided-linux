using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.GS;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using DOL.GS.ServerRules;
using NUnit.Framework;

namespace DOL.UnitTests
{
    [TestFixture, NonParallelizable]
    public class UT_CompanionPvpExperience
    {
        private sealed class RewardServer : GameServer
        {
            protected override IServerRules ServerRulesImpl => new NormalServerRules();
            protected override IObjectDatabase DataBaseImpl =>
                DispatchProxy.Create<IObjectDatabase, UT_UnobservedConcentration.EmptyReads>();

            public void SetKeeps()
            {
                m_keepManager = new DefaultKeepManager();
            }
        }

        private sealed class RewardBot : GameBot
        {
            private RewardBot() : base((OfflineWorldBotRecord)null) { }
            public override byte Level { get; set; }
            public override eRealm Realm { get; set; }
            public override bool IsAlive => true;
            public override IList<IArea> CurrentAreas => Array.Empty<IArea>();
            public int Distance;
            public override int X => Distance;
            public override int Y => 0;
            public override int Z => 0;
            public long BountyNotified;
            public int BountyBonus;
            public override int GetModified(eProperty property) => property == eProperty.BountyPoints ? BountyBonus : 0;
            public override void Notify(DOLEvent e, object sender, EventArgs args)
            {
                if (args is GainedBountyPointsEventArgs bp)
                    BountyNotified += bp.BountyPoints;
            }
        }

        private sealed class RewardPlayer : GamePlayer
        {
            private RewardPlayer() : base(null, null) { }
            public int BountyBonus;
            public override bool IsAlive => true;
            public override IPacketLib Out => new BotDummyPacketLib();
            public override int GetModified(eProperty property) => property == eProperty.BountyPoints ? BountyBonus : 0;
            public override long MoneyValue => 0;
            public override void GainExperience(GainedExperienceEventArgs arguments, bool notify = true) { }
            public override void GainRealmPoints(long amount, bool modify, bool sendMessage, bool notify) { }
            public override void Notify(DOLEvent e, object sender, EventArgs args) { }
            public override byte Level { get; set; }
            public override eRealm Realm { get; set; }
            public override int X => 0;
            public override int Y => 0;
            public override int Z => 0;
        }

        private GameServer _previous;
        private double _mlRate;
        private double _bpRate;
        private int _cap;
        private bool _bgBounty;
        private bool _zoneBonuses;
        private PetTestLanguageScope _language;

        [SetUp]
        public void SetUp()
        {
            _language = new PetTestLanguageScope();
            _previous = GameServer.Instance;
            _mlRate = Properties.ML_XP_RATE;
            _bpRate = Properties.BP_RATE;
            _cap = Properties.XP_PVP_CAP_PERCENT;
            _bgBounty = Properties.ALLOW_BPS_IN_BGS;
            _zoneBonuses = Properties.ENABLE_ZONE_BONUSES;
            Properties.ALLOW_BPS_IN_BGS = true;
            Properties.ENABLE_ZONE_BONUSES = false;
            var server = (RewardServer)RuntimeHelpers.GetUninitializedObject(typeof(RewardServer));
            server.SetKeeps();
            GameServer.LoadTestDouble(server);
            Properties.ML_XP_RATE = 1;
            Properties.BP_RATE = 1;
            Properties.XP_PVP_CAP_PERCENT = 125;
        }

        [TearDown]
        public void TearDown()
        {
            _language.Dispose();
            GameServer.LoadTestDouble(_previous);
            Properties.ML_XP_RATE = _mlRate;
            Properties.BP_RATE = _bpRate;
            Properties.XP_PVP_CAP_PERCENT = _cap;
            Properties.ALLOW_BPS_IN_BGS = _bgBounty;
            Properties.ENABLE_ZONE_BONUSES = _zoneBonuses;
        }

        private static RewardBot Bot(byte level, bool companion = true)
        {
            var bot = (RewardBot)RuntimeHelpers.GetUninitializedObject(typeof(RewardBot));
            const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(GameNPC).GetField("m_brains", hidden)!.SetValue(bot, new ArrayList());
            typeof(GameNPC).GetField("m_ownBrain", hidden)!.SetValue(bot, new BotBrain { Body = bot });
            typeof(GameLiving).GetField("<TempProperties>k__BackingField", hidden)!.SetValue(bot, new PropertyCollection());
            typeof(GameBot).GetProperty(nameof(GameBot.IsAccountCompanion))!.SetValue(bot, companion);
            typeof(GameBot).GetProperty(nameof(GameBot.IsTemporaryGroupHelper))!.SetValue(bot, companion);
            typeof(GameBot).GetProperty(nameof(GameBot.IsAutonomousWorldBot))!.SetValue(bot, !companion);
            bot.Realm = companion ? eRealm.Midgard : eRealm.Albion;
            bot.ObjectState = GameObject.eObjectState.Active;
            bot.Level = level;
            return bot;
        }

        private static void DamageTable(GameLiving victim)
        {
            const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(GameLiving).GetField("m_xpGainers", hidden)!.SetValue(victim, new Dictionary<GameLiving, double>());
            typeof(GameLiving).GetField(nameof(GameLiving.XpGainersLock))!.SetValue(victim, new System.Threading.Lock());
        }

        // Combat registers a GameLiving and a double, not the legacy empty GameBot overload.
        private static GameLiving DefenseVictim()
        {
            var victim = Bot(50, false);
            DamageTable(victim);
            typeof(GameBot).GetProperty(nameof(GameBot.IsEpicSpecialForce))!.SetValue(victim, true);
            return victim;
        }

        private static RewardPlayer Player(eRealm realm, bool repeat = false)
        {
            const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
            var player = (RewardPlayer)RuntimeHelpers.GetUninitializedObject(typeof(RewardPlayer));
            typeof(GamePlayer).GetField("m_dbCharacter", hidden)!.SetValue(player,
                new DbCoreCharacter { PlayedTime = 1200, DeathTime = repeat ? 1200 : 0, LastPlayed = DateTime.Now });
            typeof(GamePlayer).GetField("m_client", hidden)!.SetValue(player,
                new GameClient(null) { Account = new DbAccount { PrivLevel = 1, Language = "EN" } });
            typeof(GamePlayer).GetField("_killStatsOnPlayerKillLock", hidden)!.SetValue(player, new System.Threading.Lock());
            typeof(GamePlayer).GetProperty(nameof(GamePlayer.AwardLock))!.SetValue(player, new System.Threading.Lock());
            typeof(GameLiving).GetField("<TempProperties>k__BackingField", hidden)!.SetValue(player, new PropertyCollection());
            player.CreateStatistics();
            player.Level = 50;
            player.Realm = realm;
            player.ObjectState = GameObject.eObjectState.Active;
            DamageTable(player);
            return player;
        }

        private static void AddMember(Group group, GameLiving member)
        {
            var members = (List<GameLiving>)typeof(Group).GetField("_groupMembers", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(group);
            members.Add(member);
            member.Group = group;
        }

        private static void Kill(GameLiving victim, GameLiving killer)
        {
            if (victim is GamePlayer player)
                GameServer.ServerRules.OnPlayerKilled(player, killer);
            else
                AutonomousBotRealmPointRewards.Award((GameBot)victim, killer);
        }

        [TestCase(false, 100, 31)]
        [TestCase(false, 18.42, 5)]
        [TestCase(false, 4, 1)]
        [TestCase(false, 2, 0)]
        [TestCase(true, 100, 3)]
        [TestCase(true, 15, 0)]
        [TestCase(true, 18.42, 0)]
        public void EightMemberGroupMatchesTheActualLeaderAward(bool defense, double share, int expected)
        {
            GameLiving victim = defense ? DefenseVictim() : Player(eRealm.Albion);

            RewardPlayer leader = Player(eRealm.Midgard);
            var group = new Group(leader);
            AddMember(group, leader);
            victim.AddXPGainer(leader, share);
            var companions = new List<RewardBot>();
            for (int i = 0; i < 7; ++i)
            {
                var companion = Bot(50);
                AddMember(group, companion);
                companions.Add(companion);
                victim.AddXPGainer(companion, 0);
            }
            if (share < 100)
            {
                var other = Bot(50, false);
                other.Realm = eRealm.Midgard;
                other.ObjectState = GameObject.eObjectState.Inactive;
                victim.AddXPGainer(other, 100 - share);
            }

            Kill(victim, leader);
            Assert.That(leader.BountyPoints, Is.EqualTo(expected));
            foreach (var companion in companions)
            {
                Assert.That(companion.CompanionBountyPoints, Is.EqualTo(leader.BountyPoints));
                Assert.That(companion.BountyNotified, Is.EqualTo(leader.BountyPoints));
                if (defense)
                    Assert.That(companion.CompanionMLExperience, Is.EqualTo(share == 100 ? 20 : 3));
            }
        }

        private static void Pay(GameLiving victim, RewardBot companion, double share = 1)
        {
            AutonomousBotRealmPointRewards.PayGamebots(victim, 900, 0,
                new Dictionary<GameLiving, double> { [companion] = share }, 1);
        }

        [Test]
        public void DefenseEventVictimPaysOnceEvenWithImmediateRepeatKill()
        {
            var victim = Bot(50, false);
            typeof(GameBot).GetProperty(nameof(GameBot.IsEpicSpecialForce))!.SetValue(victim, true);
            typeof(GameLiving).GetField("m_xpGainers", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(victim, new Dictionary<GameLiving, double>());
            typeof(GameLiving).GetField(nameof(GameLiving.XpGainersLock))!.SetValue(victim, new System.Threading.Lock());
            var companion = Bot(50);
            var owner = (RewardPlayer)RuntimeHelpers.GetUninitializedObject(typeof(RewardPlayer));
            typeof(GameBot).GetProperty(nameof(GameBot.Owner))!.SetValue(companion, owner);
            // Combat registers damage through GameLiving, which takes a GameLiving and a double.
            ((GameLiving)victim).AddXPGainer(companion, 100);
            Assert.That(victim.XPGainers[companion], Is.EqualTo(100));
            int oldWindow = Properties.RP_WORTH_SECONDS;
            try
            {
                Properties.RP_WORTH_SECONDS = 300;
                AutonomousBotRealmPointRewards.Award(victim, null);
                Assert.That(companion.CompanionMLExperience, Is.EqualTo(167));
                Assert.That(companion.CompanionBountyPoints, Is.EqualTo(31));
                AutonomousBotRealmPointRewards.Award(victim, null);
                Assert.That(companion.CompanionMLExperience, Is.EqualTo(167));
                Assert.That(companion.CompanionBountyPoints, Is.EqualTo(31));
            }
            finally
            {
                Properties.RP_WORTH_SECONDS = oldWindow;
            }
        }

        [TestCase(false, 83L)]
        [TestCase(true, 0L)]
        public void RealPlayerKillCountsTheCompanionAndItsPetOnceAndHonorsTheRepeatWindow(bool repeat, long expected)
        {
            var victim = Player(eRealm.Albion, repeat);
            var owner = Player(eRealm.Midgard);
            var companion = Bot(50);
            typeof(GameBot).GetProperty(nameof(GameBot.Owner))!.SetValue(companion, owner);
            GroupTogether(owner, companion);
            var pet = Bot(50, false);
            pet.Realm = companion.Realm;
            typeof(GameNPC).GetField("m_ownBrain", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(pet, new ControlledMobBrain(companion) { Body = pet });
            victim.AddXPGainer(owner, 20);
            victim.AddXPGainer(companion, 30);
            victim.AddXPGainer(pet, 50);
            Assert.That(victim.XPGainers.Count, Is.EqualTo(3));

            int oldWindow = Properties.RP_WORTH_SECONDS;
            try
            {
                Properties.RP_WORTH_SECONDS = 300;
                Kill(victim, owner);
                Assert.That(companion.CompanionMLExperience, Is.EqualTo(expected));
                Assert.That(owner.BountyPoints, Is.EqualTo(repeat ? 0 : 6));
                Assert.That(companion.CompanionBountyPoints, Is.EqualTo(owner.BountyPoints));
            }
            finally
            {
                Properties.RP_WORTH_SECONDS = oldWindow;
            }
        }

        private static void GroupTogether(GameLiving leader, GameBot companion)
        {
            var group = new Group(leader);
            AddMember(group, leader);
            AddMember(group, companion);
        }

        [TestCase(1.0, 167L)]
        [TestCase(0.25, 41L)]
        [TestCase(0.0, 0L)]
        public void EligibleDefenseKillFeedsTheCompanionsActualMasterLevelBar(double share, long expected)
        {
            var companion = Bot(50);
            Pay(Bot(50, false), companion, share);
            Assert.That(companion.CompanionMLExperience, Is.EqualTo(expected));
            Assert.That(companion.Experience, Is.Zero);
        }

        [Test]
        public void BattlegroundCompanionGetsCappedLevelXpWithoutPveMultipliers()
        {
            var companion = Bot(24);
            Properties.XP_PVP_CAP_PERCENT = 50;
            Pay(Bot(50, false), companion);
            Assert.That(companion.Experience, Is.EqualTo(companion.ExperienceValue * 4 / 2));
            Assert.That(companion.CompanionMLExperience, Is.Zero);
        }

        [Test]
        public void GroupedSupportCompanionSharesCreditOnce()
        {
            var fighter = Bot(50);
            var healer = Bot(50);
            GroupTogether(fighter, healer);
            AutonomousBotRealmPointRewards.PayGamebots(Bot(50, false), 900, 0,
                new Dictionary<GameLiving, double> { [fighter] = 100, [healer] = 0 }, 100);
            Assert.That(fighter.CompanionMLExperience, Is.EqualTo(83));
            Assert.That(healer.CompanionMLExperience, Is.EqualTo(83));
        }

        [TestCase(100, true, 15)]
        [TestCase(100, false, 31)]
        [TestCase(4, true, 0)]
        [TestCase(4, false, 1)]
        public void DefenseSupportMatchesTheLeadersSplitAndReceivesNoRepeatAward(int damage, bool registered, int expected)
        {
            GameLiving victim = DefenseVictim();
            var leader = Player(eRealm.Midgard);
            var support = Bot(50);
            support.BountyBonus = 100;
            GroupTogether(leader, support);
            victim.AddXPGainer(leader, damage);
            if (registered)
                victim.AddXPGainer(support, 0);
            if (damage < 100)
                victim.AddXPGainer(Player(eRealm.Midgard), 100 - damage);

            int oldWindow = Properties.RP_WORTH_SECONDS;
            try
            {
                Properties.RP_WORTH_SECONDS = 300;
                Kill(victim, leader);
                Assert.That(leader.BountyPoints, Is.EqualTo(expected));
                Assert.That(support.CompanionBountyPoints, Is.EqualTo(expected));
                Kill(victim, leader);
                Assert.That(leader.BountyPoints, Is.EqualTo(expected));
                Assert.That(support.CompanionBountyPoints, Is.EqualTo(expected));
                Assert.That(support.BountyNotified, Is.EqualTo(expected));
            }
            finally
            {
                Properties.RP_WORTH_SECONDS = oldWindow;
            }
        }

        [Test]
        public void ALeaderWhoGetsNoCreditCannotGenerateOrCarryBountyForAnotherKill()
        {
            var victim = Player(eRealm.Albion);
            var leader = Player(eRealm.Midgard);
            leader.BountyPoints = 500;
            var companion = Bot(50);
            GroupTogether(leader, companion);
            leader.ObjectState = GameObject.eObjectState.Inactive;
            victim.AddXPGainer(companion, 100);
            victim.AddXPGainer(leader, 0);
            Kill(victim, companion);
            Assert.That(leader.BountyPoints, Is.EqualTo(500));
            Assert.That(companion.CompanionBountyPoints, Is.Zero);
            Assert.That(companion.CompanionMLExperience, Is.Positive);

            leader.ObjectState = GameObject.eObjectState.Active;
            var next = Player(eRealm.Albion);
            next.AddXPGainer(leader, 100);
            Kill(next, leader);
            Assert.That(leader.BountyPoints, Is.EqualTo(531));
            Assert.That(companion.CompanionBountyPoints, Is.EqualTo(31));
        }

        [TestCase(1, 40)]
        [TestCase(2, 86)]
        [TestCase(0, 0)]
        public void SupportGetsOnlyTheFinalLeaderCreditIncludingZoneAndEquipment(double rate, int expected)
        {
            // 31 at rate 1 gives 31 + 6 item + 3 zone. At rate 2 the player's separate zone payment is 12.
            Properties.BP_RATE = rate;
            Properties.ENABLE_ZONE_BONUSES = true;
            var victim = Player(eRealm.Albion);
            var leader = Player(eRealm.Midgard);
            var companion = Bot(49);
            SetZone(81, 10, victim, leader, companion);
            leader.BountyPoints = 1200;
            leader.BountyBonus = 20;
            companion.BountyBonus = 50;
            GroupTogether(leader, companion);
            victim.AddXPGainer(leader, 100);
            Kill(victim, leader);

            Assert.That(leader.BountyPoints, Is.EqualTo(1200 + expected));
            Assert.That(companion.CompanionBountyPoints, Is.EqualTo(expected));
            Assert.That(companion.BountyNotified, Is.EqualTo(expected));
        }

        private static void SetZone(ushort id, int bonus, params GameLiving[] characters)
        {
            var region = new Region(new RegionData { Id = 79, Name = "test", Description = "test", Mobs = [] });
            region.Zones.Add(new Zone(region, id, "test", 0, 0, 65536, 65536, id, false, 0, false, 0, 0, bonus, 0, 0));
            foreach (GameLiving character in characters)
                character.CurrentRegion = region;
        }

        [TestCase(false)]
        [TestCase(true)]
        public void NoBountiesInDisabledBattlegrounds(bool defense)
        {
            Properties.ALLOW_BPS_IN_BGS = false;
            GameLiving victim = defense ? DefenseVictim() : Player(eRealm.Albion);
            var leader = Player(eRealm.Midgard);
            var companion = Bot(50);
            SetZone(252, 0, victim, leader, companion);
            GroupTogether(leader, companion);
            victim.AddXPGainer(leader, 100);
            Kill(victim, leader);
            Assert.That(leader.BountyPoints, Is.Zero);
            Assert.That(companion.CompanionBountyPoints, Is.Zero);
            Assert.That(companion.CompanionMLExperience, Is.Positive);
        }

        [Test]
        public void MultipleGroupsCopyOnlyTheirOwnLeadersCreditAndIgnoreIneligibleMembers()
        {
            var victim = Player(eRealm.Albion);
            var first = Player(eRealm.Midgard);
            var second = Player(eRealm.Midgard);
            var member = Player(eRealm.Midgard);
            var support = Bot(50);
            var fighter = Bot(50);
            GroupTogether(first, support);
            GroupTogether(second, fighter);
            AddMember(first.Group, member);
            member.BountyBonus = 100;
            var remote = Bot(50);
            remote.Distance = WorldMgr.MAX_EXPFORKILL_DISTANCE + 1000;
            var inactive = Bot(50);
            inactive.ObjectState = GameObject.eObjectState.Inactive;
            var helper = Bot(50, false);
            helper.Realm = eRealm.Midgard;
            typeof(GameBot).GetProperty(nameof(GameBot.IsTemporaryGroupHelper))!.SetValue(helper, true);
            AddMember(first.Group, remote);
            AddMember(first.Group, inactive);
            AddMember(first.Group, helper);
            victim.AddXPGainer(first, 10);
            victim.AddXPGainer(member, 10);
            victim.AddXPGainer(second, 80);
            victim.AddXPGainer(fighter, 0);
            victim.AddXPGainer(remote, 0);
            victim.AddXPGainer(inactive, 0);
            Kill(victim, second);
            Assert.That(first.BountyPoints, Is.EqualTo(3));
            Assert.That(member.BountyPoints, Is.EqualTo(6));
            Assert.That(second.BountyPoints, Is.EqualTo(24));
            Assert.That(support.CompanionBountyPoints, Is.EqualTo(3));
            Assert.That(fighter.CompanionBountyPoints, Is.EqualTo(24));
            Assert.That(remote.CompanionBountyPoints, Is.Zero);
            Assert.That(inactive.CompanionBountyPoints, Is.Zero);
            Assert.That(helper.BountyNotified, Is.Zero);
        }

        [Test]
        public void InactiveOrXpDisabledCompanionGetsNoXp()
        {
            var companion = Bot(50);
            companion.ObjectState = GameObject.eObjectState.Inactive;
            Pay(Bot(50, false), companion);
            Assert.That(companion.CompanionMLExperience, Is.Zero);
            companion.ObjectState = GameObject.eObjectState.Active;
            typeof(GameBot).GetProperty(nameof(GameBot.CompanionCharacter))!.SetValue(companion, new DbCoreCharacter { GainXP = false });
            Pay(Bot(50, false), companion);
            Assert.That(companion.CompanionMLExperience, Is.Zero);
        }
    }
}
