using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests.Gameserver
{
    [TestFixture]
    public class UT_BotSleepInvite
    {
        [Test]
        public void Fits_NeedsCloseLevelDistanceAndTheSameKindOfPlace()
        {
            Assert.That(BotSleepInvite.Fits("GroupPve", 20, 20, 1000, 8000, false), Is.True);
            Assert.That(BotSleepInvite.Fits("GroupPve", 15, 20, 1000, 8000, false), Is.False, "too low");
            Assert.That(BotSleepInvite.Fits("GroupPve", 27, 20, 1000, 8000, false), Is.False, "too high");
            Assert.That(BotSleepInvite.Fits("GroupPve", 20, 20, 9000, 8000, false), Is.False, "too far");
            Assert.That(BotSleepInvite.Fits("RvR", 50, 50, 1000, 8000, false), Is.False, "frontier bot, player outside");
            Assert.That(BotSleepInvite.Fits("GroupPve", 50, 50, 1000, 8000, true), Is.False, "pve bot, player in a frontier");
            Assert.That(BotSleepInvite.Fits("Battleground", 30, 30, 1000, 8000, true), Is.True);
        }

        [Test]
        public void Tell_MatchesTheRecordAndNeverOverruns()
        {
            Assert.That(BotSleepInvite.Tell("SoloPve", 12, "Cleric", 0), Does.Contain("12").And.Contain("cleric"));
            Assert.That(BotSleepInvite.Tell("RvR", 50, "Mauler", 5.0), Does.Contain("50").And.Contain("mauler"));
        }
    }
}
