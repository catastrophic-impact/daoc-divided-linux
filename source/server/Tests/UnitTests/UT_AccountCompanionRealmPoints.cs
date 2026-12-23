using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using DOL.Database;
using DOL.Events;
using DOL.GS.ServerProperties;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-11-09: account companions earned no realm points beside their player. They now earn them like a
    /// gamebot in the group, keep them on the character, and /spawn helpers still earn nothing.
    /// </summary>
    [TestFixture]
    public class UT_AccountCompanionRealmPoints : RvrBotFixture
    {
        private double _rate;

        // These bots have no equipped bonuses or server property calculators.
        private sealed class RewardBot : GameBot
        {
            private RewardBot() : base((OfflineWorldBotRecord)null) { }
            public override byte Level { get; set; }
            public override eRealm Realm { get; set; }
            public override ushort CurrentRegionID { get => 1; set { } }
            public override IList<IArea> CurrentAreas => Array.Empty<IArea>();
            public override int X => 0;
            public override int Y => 0;
            public override int Z => 0;
            public int BountyBonus;
            public long NotifiedBounty;
            public override int GetModified(eProperty property) => property == eProperty.BountyPoints ? BountyBonus : 0;
            public override IList<Specialization> GetSpecList() => Array.Empty<Specialization>();
            public override bool IsAlive => true;
            public override void Notify(DOLEvent e, object sender, EventArgs args)
            {
                if (args is GainedBountyPointsEventArgs earned)
                    NotifiedBounty += earned.BountyPoints;
            }
        }

        // Server properties are not loaded in unit tests (rp_rate reads 0): use the default rate of 1.
        [SetUp]
        public void SetRate()
        {
            _rate = DOL.GS.ServerProperties.Properties.RP_RATE;
            DOL.GS.ServerProperties.Properties.RP_RATE = 1.0;
        }

        [TearDown]
        public void RestoreRate() => DOL.GS.ServerProperties.Properties.RP_RATE = _rate;

        private static GameBot Bot(bool autonomous, bool helper, bool accountCompanion)
        {
            var bot = (GameBot)RuntimeHelpers.GetUninitializedObject(typeof(RewardBot));
            typeof(GameNPC).GetField("m_brains", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(bot, new ArrayList(1));
            Set(bot, nameof(GameBot.IsAutonomousWorldBot), autonomous);
            Set(bot, nameof(GameBot.IsTemporaryGroupHelper), helper);
            Set(bot, nameof(GameBot.IsAccountCompanion), accountCompanion);
            return bot;
        }

        private static void Set(GameBot bot, string property, object value) =>
            typeof(GameBot).GetProperty(property).SetValue(bot, value);

        [Test]
        public void CompanionBountyAwardsRespectTheServerRateAndEquipmentAndReachTheSavedCharacter()
        {
            var companion = (RewardBot)Bot(false, true, true);
            var saved = new DbCoreCharacter { BountyPoints = 500 };
            Set(companion, nameof(GameBot.CompanionBountyPoints), saved.BountyPoints);
            companion.BountyBonus = 10;
            double oldRate = Properties.BP_RATE;
            try
            {
                Properties.BP_RATE = 2;
                companion.GainBountyPoints(30);
                Assert.That(companion.CompanionBountyPoints, Is.EqualTo(566));
                Assert.That(companion.NotifiedBounty, Is.EqualTo(66));
                typeof(GameBot).GetMethod("ApplyCompanionStateTo", BindingFlags.NonPublic | BindingFlags.Instance)!
                    .Invoke(companion, new object[] { saved });
                Assert.That(saved.BountyPoints, Is.EqualTo(566));
            }
            finally
            {
                Properties.BP_RATE = oldRate;
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void EligibleSupportIsIncludedOnceAndWaitsForTheLeaderAward(bool registered)
        {
            const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(GameServer).GetField("m_keepManager", hidden)!.SetValue(GameServer.Instance, new DOL.GS.Keeps.DefaultKeepManager());
            var owner = RvrBotTestKit.RealPlayer(eRealm.Midgard);
            var victim = RvrBotTestKit.SpecialForce();
            var companion = Bot(false, true, true);
            Set(companion, nameof(GameBot.CompanionCharacter), new DbCoreCharacter { GainXP = false });
            companion.Realm = eRealm.Midgard;
            companion.Level = 50;
            owner.ObjectState = companion.ObjectState = GameObject.eObjectState.Active;
            var group = new Group(owner);
            var members = (List<GameLiving>)typeof(Group).GetField("_groupMembers", hidden)!.GetValue(group);
            members.AddRange(new GameLiving[] { owner, companion });
            owner.Group = companion.Group = group;
            var contributors = new Dictionary<GameLiving, double> { [owner] = 100 };
            if (registered)
                contributors[companion] = 0;

            var recipients = AutonomousBotRealmPointRewards.PayGamebots(victim, 900, 0, contributors, 100);
            Assert.That(recipients[owner], Is.EqualTo(new[] { companion }));
            Assert.That(companion.CompanionBountyPoints, Is.Zero);
        }

        [TestCase(1.0, 31)]
        [TestCase(0.5, 15)]
        [TestCase(0.0, 0)]
        [TestCase(-1.0, 31)]
        public void AccountCompanionBountiesUseTheConfiguredRateOnce(double rate, long expected)
        {
            var companion = Bot(false, true, true);
            var helper = Bot(false, true, false);
            var worldBot = Bot(true, false, false);
            double oldRate = Properties.BP_RATE;
            try
            {
                Properties.BP_RATE = rate;
                companion.GainBountyPoints(31);
                helper.GainBountyPoints(31);
                worldBot.GainBountyPoints(31);
                Assert.That(companion.CompanionBountyPoints, Is.EqualTo(expected));
                Assert.That(helper.CompanionBountyPoints, Is.Zero);
                Assert.That(worldBot.CompanionBountyPoints, Is.Zero);
            }
            finally
            {
                Properties.BP_RATE = oldRate;
            }
        }

        [Test]
        public void AccountCompanionsAndGamebotsEarn_SpawnHelpersDoNot()
        {
            Assert.That(AutonomousBotRealmPointRewards.EarnsRealmPoints(Bot(true, false, false)), Is.True, "gamebot");
            Assert.That(AutonomousBotRealmPointRewards.EarnsRealmPoints(Bot(false, true, true)), Is.True, "account companion");
            Assert.That(AutonomousBotRealmPointRewards.EarnsRealmPoints(Bot(false, true, false)), Is.False, "/spawn helper");
        }

        [Test]
        public void CompanionRealmPoints_AddUpAndRaiseTheRealmRank()
        {
            GameBot companion = Bot(false, true, true);
            Set(companion, nameof(GameBot.CompanionRealmPoints), 0L);

            companion.GainRealmPoints(20, true);
            Assert.That(companion.CompanionRealmPoints, Is.EqualTo(20));
            Assert.That(companion.RealmLevel, Is.EqualTo(1), "RR1L1 below 25 realm points");

            companion.GainRealmPoints(GamePlayer.REALMPOINTS_FOR_LEVEL[3], true);
            Assert.That(companion.RealmLevel, Is.EqualTo(3), "RR1L3 at 145 realm points");
            Assert.That(companion.AutonomousRealmPoints, Is.EqualTo(0), "a companion's points are the character's, not a gamebot's");
        }

        [TestCase(ePrivLevel.Player, true)]
        [TestCase(ePrivLevel.Player, false)]
        [TestCase(ePrivLevel.GM, true)]
        [TestCase(ePrivLevel.GM, false)]
        public void CompanionCreditsItsOwnGuildOnceAtTheEarnedRate(ePrivLevel privilege, bool sameGuild)
        {
            string id = Guid.NewGuid().ToString("N");
            var guild = new Guild(new DbGuild { GuildID = id, GuildName = "Companion guild", RealmPoints = 100 });
            GamePlayer owner = UT_EncounterTargets.NewPlayer(privilege);
            owner.ObjectState = GameObject.eObjectState.Inactive;
            owner.Guild = sameGuild ? guild : new Guild(new DbGuild { GuildID = "other", GuildName = "Owner guild", RealmPoints = 50 });
            GameBot companion = Bot(false, true, true);
            Set(companion, nameof(GameBot.Owner), owner);
            Set(companion, nameof(GameBot.CompanionCharacter), new DbCoreCharacter { GuildID = id });
            DOL.GS.ServerProperties.Properties.RP_RATE = 2.0;

            // Register only the ID used by the real award path, without creating a persistent guild.
            var guilds = (Dictionary<string, Guild>)typeof(GuildMgr)
                .GetField("_idToGuild", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
            guilds.Add(id, guild);
            try
            {
                companion.GainRealmPoints(17, true);
                Assert.That(companion.CompanionRealmPoints, Is.EqualTo(34));
                Assert.That(guild.RealmPoints, Is.EqualTo(134));
                Assert.That(owner.Guild.RealmPoints, Is.EqualTo(sameGuild ? 134 : 50));
            }
            finally
            {
                guilds.Remove(id);
            }
        }

        [Test]
        public void CompanionRealmPoints_UseTheServerRate()
        {
            // DR-287: the player's gains were multiplied by rp_rate and the companion's were not.
            Assert.That(GameBot.CompanionRealmPointAmount(100, 3.0), Is.EqualTo(300));
            Assert.That(GameBot.CompanionRealmPointAmount(100, 0.5), Is.EqualTo(50));
            Assert.That(GameBot.CompanionRealmPointAmount(100, -1), Is.EqualTo(100), "-1 means no rate");

            double rate = DOL.GS.ServerProperties.Properties.RP_RATE;
            try
            {
                DOL.GS.ServerProperties.Properties.RP_RATE = 3.0;
                GameBot companion = Bot(false, true, true);
                Set(companion, nameof(GameBot.CompanionRealmPoints), 0L);
                companion.GainRealmPoints(10, true);
                Assert.That(companion.CompanionRealmPoints, Is.EqualTo(30));
                companion.GainRealmPoints(10, false);
                Assert.That(companion.CompanionRealmPoints, Is.EqualTo(40), "unmodified gains skip the rate");
            }
            finally
            {
                DOL.GS.ServerProperties.Properties.RP_RATE = rate;
            }
        }

        [Test]
        public void KeepLordsPayInFull_GuardsByDamageUpToTwiceTheEarnersWorth()
        {
            // DR-287: keep and tower lord realm points went to players only.
            Assert.That(DOL.GS.ServerRules.AbstractServerRules.NpcKillPoints(5000, true, 900, 0.1), Is.EqualTo(5000), "lord");
            Assert.That(DOL.GS.ServerRules.AbstractServerRules.NpcKillPoints(400, false, 900, 0.5), Is.EqualTo(200), "guard by damage");
            Assert.That(DOL.GS.ServerRules.AbstractServerRules.NpcKillPoints(5000, false, 900, 1.0), Is.EqualTo(1800), "capped");
            Assert.That(DOL.GS.ServerRules.AbstractServerRules.NpcKillPoints(0, true, 900, 1.0), Is.EqualTo(0), "lord worth nothing yet");
        }

        [Test]
        public void IdleCompanionsTakeTheLordsPoints_OnceAndOnlyWhenPresent()
        {
            // DR-287: a healer companion that never hit the tower lord got none of its realm points.
            Assert.That(DOL.GS.ServerRules.AbstractServerRules.TakesIdleLordShare(true, false, true, true), Is.True, "idle companion");
            Assert.That(DOL.GS.ServerRules.AbstractServerRules.TakesIdleLordShare(true, true, true, true), Is.False, "already paid by damage");
            Assert.That(DOL.GS.ServerRules.AbstractServerRules.TakesIdleLordShare(false, false, true, true), Is.False, "gamebot or /spawn helper");
            Assert.That(DOL.GS.ServerRules.AbstractServerRules.TakesIdleLordShare(true, false, false, true), Is.False, "dead");
            Assert.That(DOL.GS.ServerRules.AbstractServerRules.TakesIdleLordShare(true, false, true, false), Is.False, "out of range");
        }

        [Test]
        public void SpawnHelper_GainsNothing()
        {
            GameBot helper = Bot(false, true, false);
            helper.GainRealmPoints(500, true);
            Assert.That(helper.CompanionRealmPoints, Is.EqualTo(0));
            Assert.That(helper.RealmLevel, Is.EqualTo(0));
        }

        [Test]
        public void CompanionInAPlayerGroup_GetsThePlayersShare()
        {
            // Player and companion together did all the damage: both use the group's count and damage, so the
            // companion's share equals the player's when they are the same level and rank.
            int victim = AutonomousBotRealmPointRewards.GetPlayerEquivalentRealmPointValue(50, 0);
            int awarder = AutonomousBotRealmPointRewards.GetPlayerEquivalentRealmPointValue(50, 0);
            int share = AutonomousBotRealmPointRewards.CalculateRealmPointReward(victim, 0, awarder, 0, 2, 2, 1.0, true);
            Assert.That(share, Is.GreaterThan(0));
            Assert.That(share, Is.EqualTo(AutonomousBotRealmPointRewards.ApplyKillBonus(victim / 2) * 9 / 8).Within(1));
        }
    }
}
