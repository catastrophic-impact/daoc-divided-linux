using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>/bots stance, /bots assist and /bots orders: parsing, the stance a companion acts on, and what /bots why says.</summary>
    [TestFixture]
    public class UT_CompanionOrders
    {
        private static CompanionWhy.Facts Idle(string name = "Ailidh") => new(
            Name: name, Alive: true, Mezzed: false, Stunned: false, Silenced: false,
            Gate: "fsm", GateAgeMs: 100, State: "FOLLOW_THE_LEADER",
            CastingSpell: null, CastingAt: null, Attacking: false,
            TargetName: null, TargetMezzed: false, TargetDistance: -1,
            LeaderTargetName: null, LeaderTargetMezzed: false,
            Resting: false, HealthPercent: 100, ManaPercent: 90, EndurancePercent: 80, Weapon: "Lute");

        [TestCase("aggressive", CompanionStance.Aggressive)]
        [TestCase("AGG", CompanionStance.Aggressive)]
        [TestCase("defensive", CompanionStance.Defensive)]
        [TestCase("def", CompanionStance.Defensive)]
        [TestCase("passive", CompanionStance.Passive)]
        [TestCase(" Pass ", CompanionStance.Passive)]
        public void StanceWordsParse(string word, CompanionStance expected)
        {
            Assert.That(CompanionOrders.TryParseStance(word, out CompanionStance stance), Is.True);
            Assert.That(stance, Is.EqualTo(expected));
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("berserk")]
        public void UnknownStanceWordsAreRefused(string word) =>
            Assert.That(CompanionOrders.TryParseStance(word, out _), Is.False);

        [Test]
        public void AnOwnStanceBeatsTheGroupSetting()
        {
            Assert.That(CompanionOrders.Effective(null, false), Is.EqualTo(CompanionStance.Aggressive));
            Assert.That(CompanionOrders.Effective(null, true), Is.EqualTo(CompanionStance.Defensive));
            Assert.That(CompanionOrders.Effective(CompanionStance.Aggressive, true), Is.EqualTo(CompanionStance.Aggressive));
            Assert.That(CompanionOrders.Effective(CompanionStance.Passive, false), Is.EqualTo(CompanionStance.Passive));
        }

        [Test]
        public void NamesPickByPrefixAndNoNamePicksEveryone()
        {
            string[] bots = ["Ailidh", "Aine", "Gwarp"];
            Assert.That(CompanionOrders.Pick(bots, b => b, null), Is.EqualTo(bots));
            Assert.That(CompanionOrders.Pick(bots, b => b, "ai"), Is.EqualTo(new[] { "Ailidh", "Aine" }));
            Assert.That(CompanionOrders.Pick(bots, b => b, "gw "), Is.EqualTo(new[] { "Gwarp" }));
            Assert.That(CompanionOrders.Pick(bots, b => b, "zed"), Is.Empty);
        }

        [Test]
        public void OrdersSummaryReadsPlainly()
        {
            Assert.That(CompanionOrders.Summary("Gwarp", CompanionStance.Defensive, false, null, false),
                Is.EqualTo("Gwarp: defensive (group setting), assists you, following you"));
            Assert.That(CompanionOrders.Summary("Ailidh", CompanionStance.Passive, true, "Gwarp", true),
                Is.EqualTo("Ailidh: passive, assists Gwarp, staying put"));
        }

        [Test]
        public void WhyNamesAPassiveOrderAsTheReason()
        {
            string line = CompanionWhy.Headline(Idle() with { Stance = CompanionStance.Passive, OwnStance = true, LeaderTargetName = "cambion" });
            Assert.That(line, Does.Contain("passive by your order").And.Contain("/bots stance aggressive Ailidh"));
            Assert.That(CompanionWhy.Headline(Idle() with { Stance = CompanionStance.Passive, CastingSpell = "Heal", CastingAt = "Nate" }),
                Is.EqualTo("is casting Heal on Nate"), "a passive healer still heals, and that is what it is doing");
        }

        [Test]
        public void WhyNamesADefensiveOrderWhenTheLeadersTargetIsLeftAlone()
        {
            Assert.That(CompanionWhy.Headline(Idle() with { Stance = CompanionStance.Defensive, LeaderTargetName = "cambion" }),
                Does.Contain("defensive by your order").And.Contain("cambion"));
            Assert.That(CompanionWhy.Headline(Idle() with { LeaderTargetName = "cambion" }), Does.Contain("/bots attack"),
                "an aggressive companion is still pointed at /bots attack");
        }

        [Test]
        public void WhyListsOrdersOnlyWhenThereAreAny()
        {
            Assert.That(CompanionWhy.Describe(Idle()), Does.Not.Contain("orders"));
            Assert.That(CompanionWhy.Describe(Idle() with { Stance = CompanionStance.Defensive, AssistName = "Gwarp" }),
                Does.Contain("orders: defensive (group setting), assisting Gwarp"));
            Assert.That(CompanionWhy.Describe(Idle() with { Stance = CompanionStance.Passive, OwnStance = true }),
                Does.Contain("orders: passive)"));
        }

        [Test]
        public void RoleOrdersDecideHealOrFight()
        {
            Assert.That(CompanionOrders.HealsFirst(CompanionRole.Auto, true, 90), Is.True, "auto keeps the class's answer");
            Assert.That(CompanionOrders.HealsFirst(CompanionRole.Auto, false, 10), Is.False);
            Assert.That(CompanionOrders.HealsFirst(CompanionRole.Heal, false, 95), Is.True);
            Assert.That(CompanionOrders.HealsFirst(CompanionRole.Fight, true, 60), Is.False);
            Assert.That(CompanionOrders.HealsFirst(CompanionRole.Fight, true, 40), Is.True, "below half a fighter still heals");
        }

        [TestCase("heal", CompanionRole.Heal)]
        [TestCase("DPS", CompanionRole.Fight)]
        [TestCase("auto", CompanionRole.Auto)]
        public void RoleWordsParse(string word, CompanionRole expected)
        {
            Assert.That(CompanionOrders.TryParseRole(word, out CompanionRole role), Is.True);
            Assert.That(role, Is.EqualTo(expected));
        }

        [Test]
        public void SavedOrdersRoundTrip()
        {
            string text = CompanionOrders.Encode(CompanionStance.Passive, "Gwarp", CompanionRole.Heal);
            Assert.That(text, Is.EqualTo("stance=passive;assist=Gwarp;role=heal"));
            Assert.That(CompanionOrders.Decode(text), Is.EqualTo(((CompanionStance?)CompanionStance.Passive, "Gwarp", CompanionRole.Heal)));
            Assert.That(CompanionOrders.Encode(null, null, CompanionRole.Auto), Is.Empty);
            Assert.That(CompanionOrders.Decode(""), Is.EqualTo(((CompanionStance?)null, (string)null, CompanionRole.Auto)));
            Assert.That(CompanionOrders.Decode(null).Stance, Is.Null, "rows saved before the column existed");
        }

        [Test]
        public void BrokenSavedOrdersAreSkippedNotFatal()
        {
            var orders = CompanionOrders.Decode("stance=berserk; junk ;assist=;role=fight;=x");
            Assert.That(orders.Stance, Is.Null);
            Assert.That(orders.Assist, Is.Null);
            Assert.That(orders.Role, Is.EqualTo(CompanionRole.Fight));
        }

        [Test]
        public void OrdersSummaryAndWhyNameTheRole()
        {
            Assert.That(CompanionOrders.Summary("Ailidh", CompanionStance.Aggressive, false, null, false, CompanionRole.Fight),
                Does.EndWith("following you, fights first"));
            Assert.That(CompanionWhy.Describe(Idle() with { Role = CompanionRole.Heal }), Does.Contain("orders: heals first"));
        }
    }
}
