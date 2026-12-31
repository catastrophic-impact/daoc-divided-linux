using DOL.AI.Brain;
using NUnit.Framework;
using Ward = DOL.AI.Brain.BotBrain.Ward;

namespace DOL.Tests.Units
{
    [TestFixture]
    public class UT_TankGuardChoice
    {
        private static Ward Member(int health, bool hit = false, bool healer = false, bool inReach = true,
            bool ours = false, bool taken = false) => new(health, hit, healer, inReach, ours, taken);

        [Test]
        public void GuardsTheLowestMemberBeingHit() =>
            Assert.That(BotBrain.ChooseWard([Member(90, healer: true), Member(70, hit: true), Member(40, hit: true)]), Is.EqualTo(2));

        [Test]
        public void GuardsTheHealerWhenNobodyIsHit() =>
            Assert.That(BotBrain.ChooseWard([Member(20), Member(100, healer: true)]), Is.EqualTo(1));

        [Test]
        public void PrefersAMemberInReachOverALowerOneOutOfReach() =>
            Assert.That(BotBrain.ChooseWard([Member(10, hit: true, inReach: false), Member(80, hit: true)]), Is.EqualTo(1));

        [Test]
        public void StaysOnItsWardForASmallDifference() =>
            Assert.That(BotBrain.ChooseWard([Member(60, hit: true, ours: true), Member(50, hit: true)]), Is.EqualTo(0));

        [Test]
        public void SwitchesToAMuchLowerMember() =>
            Assert.That(BotBrain.ChooseWard([Member(80, hit: true, ours: true), Member(30, hit: true)]), Is.EqualTo(1));

        [Test]
        public void LeavesAnotherTanksWardAlone() =>
            Assert.That(BotBrain.ChooseWard([Member(20, hit: true, taken: true), Member(70, hit: true)]), Is.EqualTo(1));

        [Test]
        public void PicksNobodyWhenEveryoneIsUnhurtAndNoHealer() =>
            Assert.That(BotBrain.ChooseWard([Member(100), Member(100)]), Is.EqualTo(-1));

        // playerLike, attacking, inCombat, bowOut, hostile
        [TestCase(true, true, true, false, true, true)]
        [TestCase(true, false, true, false, true, false)]  // only in combat: a groupmate healing
        [TestCase(true, true, true, false, false, false)]  // not allowed to hurt them
        [TestCase(true, true, true, true, true, false)]    // bow out
        [TestCase(false, false, true, false, true, true)]  // a monster, as before
        public void CountsMeleeAttackers(bool playerLike, bool attacking, bool inCombat, bool bowOut, bool hostile, bool counts) =>
            Assert.That(BotBrain.CountsAsMeleeAttack(playerLike, attacking, inCombat, bowOut, hostile), Is.EqualTo(counts));
    }
}
