using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests.Gameserver
{
    [TestFixture]
    public class UT_BotSleepGuildChat
    {
        [Test]
        public void Reply_FitsWhatThePlayerSaid()
        {
            Assert.That(BotSleepGuildChat.Reply("what level are you", 30, "Cleric", "", 0), Is.EqualTo("30 cleric"));
            Assert.That(BotSleepGuildChat.Reply("where are you", 30, "Cleric", "Salisbury Plains", 0), Is.EqualTo("in Salisbury Plains"));
            Assert.That(BotSleepGuildChat.Reply("the weather", 30, "Cleric", null, 5.0), Does.Contain("out in the field"));
        }

        [Test]
        public void WhyTopics_NameWhatTheLineWasAbout()
        {
            Assert.That(AutonomousBotChatCoordinator.WhyTopics("died at that camp again"), Is.EquivalentTo(new[] { "about_camp", "about_death" }));
            Assert.That(AutonomousBotChatCoordinator.WhyTopics(null), Is.Empty);
        }

        [Test]
        public void Line_MatchesTheRecordAndNeverOverruns()
        {
            Assert.That(BotSleepGuildChat.Line("GroupPve", 30, "Cleric", "Salisbury Plain", 0), Does.Contain("30").And.Contain("cleric"));
            Assert.That(BotSleepGuildChat.Line("SoloPve", 12, "Mauler", "", 5.0), Is.Not.Empty);
            Assert.That(BotSleepGuildChat.Line("RvR", 50, "Mauler", "x", 0.5), Does.Not.Contain("Mauler"));
        }
    }
}
