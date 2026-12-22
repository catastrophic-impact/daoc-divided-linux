using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using DOL.GS;
using DOL.GS.ServerProperties;
using NUnit.Framework;
using static DOL.UnitTests.DutyLeaseTestKit;

namespace DOL.UnitTests
{
    [TestFixture, NonParallelizable]
    public class UT_PartyMainAssist569 : DutyLeaseFixture
    {
        private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        private readonly List<GameNPC> _monsters = new();
        private bool _previous;

        private sealed class Monster : GameNPC
        {
            public override bool IsAlive => ObjectState == eObjectState.Active;
            public override eRealm Realm { get; set; }
        }

        [SetUp]
        public void Enable()
        {
            _previous = Properties.BOT_PARTY_MAIN_ASSIST;
            Properties.BOT_PARTY_MAIN_ASSIST = true;
        }

        [TearDown]
        public void Restore()
        {
            Properties.BOT_PARTY_MAIN_ASSIST = _previous;
            foreach (GameNPC npc in _monsters)
                ServiceObjectStore.Remove(npc.effectListComponent);
            _monsters.Clear();
        }

        private GameNPC Mob()
        {
            var npc = (Monster)RuntimeHelpers.GetUninitializedObject(typeof(Monster));
            typeof(GameNPC).GetField("m_brains", Hidden)!.SetValue(npc, new ArrayList());
            npc.ObjectState = GameObject.eObjectState.Active;
            npc.effectListComponent = EffectListComponent.Create(npc);
            _monsters.Add(npc);
            return npc;
        }

        private static Group Party(params GameLiving[] members)
        {
            var group = new Group(members[0]);
            var roster = (List<GameLiving>)typeof(Group).GetField("_groupMembers", Hidden)!.GetValue(group)!;
            foreach (GameLiving member in members)
            {
                member.Group = group;
                if (member is GameBot bot)
                    bot.ObjectState = GameObject.eObjectState.Active;
                roster.Add(member);
            }
            return group;
        }

        [Test]
        public void SwitchDefaultsOnAndOnlyOrdinaryGroupPveCanUseIt()
        {
            var setting = typeof(Properties).GetField(nameof(Properties.BOT_PARTY_MAIN_ASSIST))!.GetCustomAttribute<ServerPropertyAttribute>();
            Assert.That(setting.Key, Is.EqualTo("bot_party_main_assist"));
            Assert.That(setting.DefaultValue, Is.EqualTo(true));
            Bot bot = Gamebot(objective: "GroupPve");
            Bot second = Gamebot(objective: "GroupPve");
            Group group = Party(bot, second);
            Assert.That(BotPartyMainAssist.Applies(bot, group), Is.True);
            Properties.BOT_PARTY_MAIN_ASSIST = false;
            Assert.That(BotPartyMainAssist.Applies(bot, group), Is.False);
            Properties.BOT_PARTY_MAIN_ASSIST = true;
            bot.PersistentRecord.ObjectiveKind = "RvR";
            Assert.That(BotPartyMainAssist.Applies(bot, group), Is.False);
            bot.PersistentRecord.ObjectiveKind = "GroupPve";
            Assert.That(BotPartyMainAssist.Applies(bot, Party(bot, second, RealPlayer())), Is.False);
            Assert.That(BotPartyMainAssist.Applies(bot, Party(bot, Companion())), Is.False);
            Assert.That(BotPartyMainAssist.Applies(bot, Party(bot, SpecialForce())), Is.False);
            Assert.That(BotPartyMainAssist.Applies(bot, Party(bot)), Is.False);
        }

        [TestCase(eDutyLeaseKind.RealmRaid)]
        [TestCase(eDutyLeaseKind.RvrEvent)]
        [TestCase(eDutyLeaseKind.BattlegroundWave)]
        [TestCase(eDutyLeaseKind.PlayerGroup)]
        [TestCase(eDutyLeaseKind.BotLedGroupWithPlayer)]
        public void HigherPriorityDutyKeepsItsOwnOrders(eDutyLeaseKind kind)
        {
            Bot bot = Gamebot(objective: "GroupPve");
            Group group = Party(bot, Gamebot(objective: "GroupPve"));
            try
            {
                Assert.That(BotDutyLeases.Claim(bot, kind, "assist-test", "test", group: group).Granted, Is.True);
                Assert.That(BotPartyMainAssist.Applies(bot, group), Is.False);
            }
            finally
            {
                BotDutyLeases.Release(bot, kind, "assist-test");
            }
        }

        [Test]
        public void PveObjectivesDoNotOverrideBattleRegions()
        {
            Bot bot = Gamebot(objective: "GroupPve");
            Group group = Party(bot, Gamebot(objective: "GroupPve"));
            bot.Region = RealmRaidNeutralEvents.DarknessFalls;
            Assert.That(BotPartyMainAssist.Applies(bot, group), Is.False);
            bot.Region = 235;
            Assert.That(BotPartyMainAssist.Applies(bot, group), Is.False);
            bot.Region = AutonomousNewFrontiersPolicy.RegionId;
            Assert.That(BotPartyMainAssist.Applies(bot, group), Is.False);
        }

        [Test]
        public void AnOffTankAndAPeelLeaveTheLiveCallAlone()
        {
            Bot first = Gamebot(), second = Gamebot();
            Group group = Party(first, second);
            GameNPC pull = Mob(), add = Mob();
            var call = new BotPartyMainAssist();
            first.TargetObject = pull;
            Assert.That(call.Offer(group, first, pull, false, 10), Is.True);
            Assert.That(call.Offer(group, second, add, false, 11), Is.False);
            first.TargetObject = add;
            Assert.That(call.Offer(group, first, add, true, 12), Is.False);
            Assert.That(call.Read(group, 12), Is.SameAs(pull));
            pull.ObjectState = GameObject.eObjectState.Deleted;
            Assert.That(call.Read(group, 13), Is.Null);
            Assert.That(call.Offer(group, second, add, true, 14), Is.True);
            Assert.That(call.Read(group, 14), Is.SameAs(add));
            second.Group = null;
            Assert.That(call.Read(group, 15), Is.Null);
        }

        [Test]
        public void RefreshExtendsTheCallButAnOlderWriteDoesNotTakeOver()
        {
            Bot tank = Gamebot();
            Group group = Party(tank, Gamebot());
            GameNPC mob = Mob();
            var call = new BotPartyMainAssist();
            Assert.That(call.Offer(group, tank, mob, false, 10), Is.True);
            Assert.That(call.Offer(group, tank, mob, false, 2_010), Is.False);
            Assert.That(call.Offer(group, tank, Mob(), false, 1_000), Is.False);
            Assert.That(call.Read(group, 12_010), Is.SameAs(mob));
            Assert.That(call.Read(group, 12_011), Is.Null);
        }

        [Test]
        public void ControlAppliedBetweenTurnsPreventsAssistingOrPublishing()
        {
            Bot tank = Gamebot();
            Group group = Party(tank, Gamebot());
            GameNPC mob = Mob();
            var call = new BotPartyMainAssist();
            Assert.That(call.Offer(group, tank, mob, false, 1), Is.True);
            mob.IsMezzed = true;
            Assert.That(call.Read(group, 2), Is.Null);
            Assert.That(call.Offer(group, tank, mob, false, 3), Is.False);
            mob.IsMezzed = false;
            Assert.That(call.Read(group, 10_002), Is.Null, "a controlled monster never refreshed the call");
        }

        [Test]
        public void SelfDefenseTakesPriorityAgainstPlayersAndAtLowHealth()
        {
            GameNPC mob = Mob();
            Assert.That(BotPartyMainAssist.DefendsSelf(49, mob), Is.True);
            Assert.That(BotPartyMainAssist.DefendsSelf(50, mob), Is.False);
            Assert.That(BotPartyMainAssist.DefendsSelf(20, null), Is.False);
            Assert.That(BotPartyMainAssist.DefendsSelf(100, RealPlayer(eRealm.Midgard)), Is.True);
            Assert.That(BotPartyMainAssist.DefendsSelf(100, Gamebot()), Is.True);
            Assert.That(BotPartyMainAssist.IsMonster(RealPlayer()), Is.False);
            Assert.That(BotPartyMainAssist.IsMonster(Gamebot()), Is.False);
            mob.Realm = eRealm.Midgard;
            Assert.That(BotPartyMainAssist.IsMonster(mob), Is.False);
        }
    }
}
