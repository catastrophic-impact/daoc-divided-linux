using System.Linq;
using NUnit.Framework;

namespace DOL.GS.Tests
{
    /// <summary>DR-761: a bot that trains after every level ends with the same points as a player or a bot made at that level.</summary>
    [TestFixture]
    public class UT_HalfLevelSpecPoints761
    {
        private static int TrainedOneByOne(int level, int multiplier) =>
            Enumerable.Range(1, level).Sum(i => GameBot.SpecPointsForLevel(i, multiplier));

        [Test]
        public void EveryLevelAddsUpToThePlayersTotal([Values(1, 2, 5, 6, 20, 40, 41, 45, 50)] int level, [Values(10, 15, 20, 22)] int multiplier)
        {
            Assert.That(TrainedOneByOne(level, multiplier), Is.EqualTo(AccountCompanionRules.EarnedSpecPoints(level, false, multiplier)));
        }

        [TestCase(40, 10, 40)]
        [TestCase(41, 10, 61)] // 41 for the level, 20 for the half level before it
        [TestCase(50, 20, 149)]
        public void HalfLevelsStartAboveForty(int level, int multiplier, int points)
        {
            Assert.That(GameBot.SpecPointsForLevel(level, multiplier), Is.EqualTo(points));
        }

        [TestCase(10, 220)]
        [TestCase(20, 445)]
        public void ASavedBotGetsBackWhatItMissedOnce(int multiplier, int missed)
        {
            int full = AccountCompanionRules.EarnedSpecPoints(50, false, multiplier);
            Assert.That(GameBot.MissingHalfLevelPoints(50, full - missed - 7, 7, multiplier), Is.EqualTo(missed));
            Assert.That(GameBot.MissingHalfLevelPoints(50, full - 7, 7, multiplier), Is.Zero, "already repaired, or made at 50");
        }

        [Test]
        public void OnlyHalfLevelsAreEverGivenBack()
        {
            Assert.That(GameBot.MissingHalfLevelPoints(40, 0, 0, 10), Is.Zero, "no half levels yet");
            Assert.That(GameBot.MissingHalfLevelPoints(50, 0, 0, 10), Is.EqualTo(220), "other gaps are not ours to fill");
            Assert.That(GameBot.MissingHalfLevelPoints(50, 99999, 0, 10), Is.Zero, "more than earned: left alone");
        }
    }
}
