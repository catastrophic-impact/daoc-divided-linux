using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>DR-608: a raid never pulls back from, or holds off, a boss a real player of its realm is fighting.</summary>
    [TestFixture]
    public class UT_RaidPlayerPull
    {
        [Test]
        public void APlayerInTheFightMakesTheRaidCommit()
        {
            // 5 of 100 near, a boss a pull-back would shake off: without a player the raid pulls back.
            Assert.That(EpicEncounterTactics.ChooseEarlyPull(5, 40, 100, true, false, 70), Is.EqualTo(EpicEncounterTactics.EarlyPull.Disengage));
            Assert.That(EpicEncounterTactics.ChooseEarlyPull(5, 40, 100, true, false, 70, true), Is.EqualTo(EpicEncounterTactics.EarlyPull.Commit));
            // A boss that chases with too few inside: the raid would hold, but a player is in it.
            Assert.That(EpicEncounterTactics.ChooseEarlyPull(5, 20, 100, false, false, 70), Is.EqualTo(EpicEncounterTactics.EarlyPull.Hold));
            Assert.That(EpicEncounterTactics.ChooseEarlyPull(5, 20, 100, false, false, 70, true), Is.EqualTo(EpicEncounterTactics.EarlyPull.Commit));
        }
    }
}
