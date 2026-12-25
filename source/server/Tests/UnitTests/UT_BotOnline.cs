using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests.Gameserver
{
    [TestFixture]
    public class UT_BotOnline
    {
        [Test]
        public void OnlyAFreeBotLogsOut()
        {
            Assert.That(BotOnline.CanLogOut(true, false, true, true, false, false, false, false, false, false), Is.True);
            Assert.That(BotOnline.CanLogOut(true, false, true, true, true, false, false, false, false, false), Is.False, "grouped (a party or a raid)");
            Assert.That(BotOnline.CanLogOut(true, false, true, true, false, true, false, false, false, false), Is.False, "fighting");
            Assert.That(BotOnline.CanLogOut(true, false, true, true, false, false, true, false, false, false), Is.False, "on a stable route");
            Assert.That(BotOnline.CanLogOut(true, false, true, true, false, false, false, true, false, false), Is.False, "at a siege");
            Assert.That(BotOnline.CanLogOut(true, false, true, true, false, false, false, false, true, false), Is.False, "carrying a relic");
            Assert.That(BotOnline.CanLogOut(true, false, true, true, false, false, false, false, false, true), Is.False, "in a realm event");
            Assert.That(BotOnline.CanLogOut(true, false, true, false, false, false, false, false, false, false), Is.False, "dead");
            Assert.That(BotOnline.CanLogOut(false, false, true, true, false, false, false, false, false, false), Is.False, "a companion bot");
            Assert.That(BotOnline.CanLogOut(true, true, true, true, false, false, false, false, false, false), Is.False, "a temporary group helper");
        }

        [Test]
        public void AnRvrBotsForceIdAloneIsNotARealmEvent()
        {
            // Every RvR gamebot carries "rvr-<id>" once it has run its RvR goal; 1.1.2 read that as "in an event", so no RvR bot
            // could ever log off on a schedule. With no event running the id commits it to nothing.
            Assert.That(AutonomousRvrEventLayer.IsForceCommitted("rvr-4242", 0), Is.False);
            Assert.That(BotOnline.InRealmEvent(null), Is.False);
        }

        [TestCase(300, 0, 0, 0, 0, 300)]
        [TestCase(300, 250, 250, 0, 0, 50)]
        [TestCase(300, 250, 400, 0, 0, -25)]     // 150 still finishing: nobody logs in while the total is a quarter over
        [TestCase(300, 200, 300, 100, 0, 30)]    // overstays of the last 15 minutes count against the 10% slack
        [TestCase(300, 200, 300, 0, 20, 55)]
        [TestCase(1000, 990, 1000, 0, 0, 10)]
        public void LoginsWaitForTheBotsStillFinishing(int desired, int wantedOnline, int total, int overstays, int pending, int expected) =>
            Assert.That(BotOnline.LoginsWanted(desired, wantedOnline, total, overstays, pending), Is.EqualTo(expected));
    }
}
