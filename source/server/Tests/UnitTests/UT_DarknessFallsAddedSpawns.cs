using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>DR-034 follow-up: spawns this server added to Darkness Falls must not close the bots' DF certificate.</summary>
    [TestFixture]
    public class UT_DarknessFallsAddedSpawns
    {
        [TestCase("ClassicQuest", true)]
        [TestCase("OfflineDFLilith", true)]   // DR-485 Lilith the Demon Queen
        [TestCase("Public_DB", false)]
        [TestCase(null, false)]
        [TestCase("offlinedflilith", false)]
        public void AddedEventSpawnsAreLeftOutOfTheAudit(string package, bool added) =>
            Assert.That(AutonomousDarknessFallsGoalScope.IsAddedEventSpawn(package), Is.EqualTo(added));
    }
}
