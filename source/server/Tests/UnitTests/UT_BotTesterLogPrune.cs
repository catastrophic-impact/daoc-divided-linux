using System;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>DR-574: bot tester event files older than the keep days are deleted, and nothing else is.</summary>
    [TestFixture]
    public class UT_BotTesterLogPrune
    {
        private static readonly DateTime Now = new(2026, 12, 1, 18, 0, 0, DateTimeKind.Utc);

        [Test]
        public void OldEventFilesExpire()
        {
            Assert.That(BotTesterLog.IsExpiredEventFile("events-20261123.jsonl", Now, 7), Is.True);
            Assert.That(BotTesterLog.IsExpiredEventFile("events-20261124.jsonl", Now, 7), Is.False, "exactly 7 days back stays");
            Assert.That(BotTesterLog.IsExpiredEventFile("events-20261201.jsonl", Now, 7), Is.False);
        }

        [Test]
        public void OtherFilesAndZeroDaysAreNeverDeleted()
        {
            Assert.That(BotTesterLog.IsExpiredEventFile("summary-latest.json", Now, 7), Is.False);
            Assert.That(BotTesterLog.IsExpiredEventFile("REPORT.txt", Now, 7), Is.False);
            Assert.That(BotTesterLog.IsExpiredEventFile("events-2026xx01.jsonl", Now, 7), Is.False);
            Assert.That(BotTesterLog.IsExpiredEventFile("events-20200101.jsonl", Now, 0), Is.False, "0 keeps all");
            Assert.That(BotTesterLog.IsExpiredEventFile(null, Now, 7), Is.False);
        }
    }
}
