using DOL.GS;
using NUnit.Framework;
using static DOL.GS.PlayerGroupOrders;

namespace DOL.UnitTests
{
    [TestFixture]
    public sealed class UT_GroupOrderPolicy667
    {
        [TestCase("  Attack   my TARGET!  ", GroupOrder.Attack)]
        [TestCase("assist me", GroupOrder.Assist)]
        [TestCase("hold", GroupOrder.Hold)]
        [TestCase("on me", GroupOrder.Regroup)]
        [TestCase("cc that", GroupOrder.Control)]
        [TestCase("res", GroupOrder.Rez)]
        [TestCase("could you attack", GroupOrder.None)]
        [TestCase("hold the line", GroupOrder.None)]
        [TestCase(null, GroupOrder.None)]
        public void OrdersMatchTheWholeCall(string call, GroupOrder expected)
        {
            Assert.That(Parse(call), Is.EqualTo(expected));
            Assert.That(Parse(Word(expected)), Is.EqualTo(expected));
        }

        [TestCase(false, true, false, false, false)]
        [TestCase(true, false, false, false, false)]
        [TestCase(true, true, true, false, false)]
        [TestCase(true, true, false, true, false)]
        [TestCase(true, true, false, false, true)]
        public void AnOrderCannotOverrideAnIndividualRestriction(bool grouped, bool commanded, bool passive, bool suspended, bool staying)
        {
            Assert.That(Obeys(grouped, commanded, passive, suspended, staying), Is.False);
        }

        [Test]
        public void OnlyAttackAndAssistCanExtendDefensiveRangeForASpecificEnemy()
        {
            Assert.That(LetsThrough(GroupOrder.Attack, true, false), Is.True);
            Assert.That(LetsThrough(GroupOrder.Attack, false, true), Is.False);
            Assert.That(LetsThrough(GroupOrder.Assist, true, false), Is.False);
            Assert.That(LetsThrough(GroupOrder.Assist, false, true), Is.True);
            Assert.That(LetsThrough(GroupOrder.Control, true, false), Is.False);
            Assert.That(Spares(GroupOrder.Control, true), Is.True);
            Assert.That(Spares(GroupOrder.Control, false), Is.False);
        }

        [Test]
        public void HoldDefendsSelfAndRegroupDefendsNearbyGroupmatesAfterReturning()
        {
            Assert.That(MayFight(GroupOrder.Hold, true, false, true, false, 100), Is.False);
            Assert.That(MayFight(GroupOrder.Hold, false, true, false, false, 100), Is.True);
            Assert.That(MayFight(GroupOrder.Regroup, true, false, true, false, 100), Is.True);
            Assert.That(MayFight(GroupOrder.Regroup, false, true, false, false, 50), Is.False);
            Assert.That(MayFight(GroupOrder.Regroup, false, true, false, false, 49), Is.True);
            Assert.That(MayFight(GroupOrder.Regroup, false, true, false, true, 100), Is.True);
        }

        [Test]
        public void AnOrderEndsAtTheFirstRelevantDeadline()
        {
            var facts = new GroupOrderFacts(false, false, 0, 2_999, false, true);
            Assert.That(Ends(GroupOrder.Regroup, facts), Is.Null);
            Assert.That(Ends(GroupOrder.Regroup, facts with { SinceGivenMilliseconds = 3_000 }), Is.EqualTo("back"));
            Assert.That(Ends(GroupOrder.Regroup, facts with { AllBack = false, SinceGivenMilliseconds = 20_000 }), Is.EqualTo("timeout"));
            Assert.That(Ends(GroupOrder.Control, facts with { Released = true }), Is.EqualTo("released"));
            Assert.That(Ends(GroupOrder.Control, facts with { Failed = true }), Is.EqualTo("failed"));
            Assert.That(Ends(GroupOrder.Attack, facts with { TargetGone = true }), Is.EqualTo("target"));
        }

        [Test]
        public void ControllerChoosesTheClosestOfTheBestSpellKindAndRetriesOnce()
        {
            Assert.That(ControlRank(BotCasterSurvival.ControlKind.Snare), Is.EqualTo(-1));
            Assert.That(PickController([(-1, 1), (2, 45), (1, 70), (0, 120), (0, 110)]), Is.EqualTo(4));
            Assert.That(CastsNow(false, 0, 0), Is.True);
            Assert.That(CastsNow(false, 1, 4_999), Is.False);
            Assert.That(CastsNow(false, 1, 5_000), Is.True);
            Assert.That(CastsNow(true, 1, 5_000), Is.False);
            Assert.That(CastsNow(false, 2, 5_000), Is.False);
            Assert.That(ControlFailed(false, 2, 4_999), Is.False);
            Assert.That(ControlFailed(false, 2, 5_000), Is.True);
            Assert.That(ControlFailed(true, 2, 5_000), Is.False);

            // DR-762: one resisted cast and no power for another, or no way to see the target, still ends the order.
            Assert.That(ControlStalled(held: false, casting: false, canCast: false, 4_999), Is.False, "the last cast may still land");
            Assert.That(ControlStalled(false, false, false, 5_000), Is.True);
            Assert.That(ControlStalled(false, false, true, 14_999), Is.False, "walking into range");
            Assert.That(ControlStalled(false, false, true, 15_000), Is.True);
            Assert.That(ControlStalled(false, true, false, 60_000), Is.False, "casting now");
            Assert.That(ControlStalled(true, false, false, 60_000), Is.False, "the target is held");
        }

        [Test]
        public void RezSkipsTakenAndOfferedCorpsesAndOutlastsTheFight()
        {
            Assert.That(RezPick([new(false, 10, false, false), new(true, 50, true, false),
                new(true, 70, false, true), new(true, 200, false, false), new(true, 180, false, false)]), Is.EqualTo(4));
            Assert.That(RezPick([new(true, 1, true, false), new(true, 2, false, true)]), Is.EqualTo(-1));
            var facts = new GroupOrderFacts(true, false, 30_000, 59_999, false, false);
            Assert.That(Ends(GroupOrder.Rez, facts), Is.Null);
            Assert.That(Ends(GroupOrder.Rez, facts with { NoneLeft = true }), Is.EqualTo("done"));
            Assert.That(Ends(GroupOrder.Rez, facts with { SinceGivenMilliseconds = 60_000 }), Is.EqualTo("timeout"));
        }
    }
}
