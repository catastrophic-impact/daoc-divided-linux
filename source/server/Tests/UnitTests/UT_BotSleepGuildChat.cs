using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests.Gameserver
{
    [TestFixture]
    public class UT_BotSleepGuildChat
    {
        [Test]
        public void Line_MatchesTheRecordAndNeverOverruns()
        {
            Assert.That(BotSleepGuildChat.Line("GroupPve", 30, "Cleric", "Salisbury Plain", 0), Does.Contain("30").And.Contain("cleric"));
            Assert.That(BotSleepGuildChat.Line("SoloPve", 12, "Mauler", "", 5.0), Is.Not.Empty);
            Assert.That(BotSleepGuildChat.Line("RvR", 50, "Mauler", "x", 0.5), Does.Not.Contain("Mauler"));
        }
    }
}
