using DOL.GS;
using NUnit.Framework;

namespace DOL.Tests.Unit.Gameserver
{
    /// <summary>DR-546 (Discord 2026-11-27): the Tuscaran Glacier raid stood at the door, and raiders stood just inside.</summary>
    [TestFixture]
    public class UT_Discord1127Raid
    {
        private const long Minute = 60_000L;

        [Test]
        public void ARaidGoesInWhenNobodyNewHasComeForTenMinutes()
        {
            // 121 of 125 staged, the last four stuck in other regions.
            Assert.That(RealmRaidRecruitmentPolicy.GoesWithoutStragglers(30 * Minute, 121, 125, 10 * Minute, true), Is.True);
            Assert.That(RealmRaidRecruitmentPolicy.GoesWithoutStragglers(30 * Minute, 121, 125, 9 * Minute, true), Is.False,
                "bots are still arriving");
            Assert.That(RealmRaidRecruitmentPolicy.GoesWithoutStragglers(14 * Minute, 121, 125, 10 * Minute, true), Is.False,
                "the minimum staging time is not over");
            Assert.That(RealmRaidRecruitmentPolicy.GoesWithoutStragglers(30 * Minute, 80, 125, 20 * Minute, true), Is.False,
                "under the late-start share");
            Assert.That(RealmRaidRecruitmentPolicy.GoesWithoutStragglers(30 * Minute, 121, 125, 20 * Minute, false), Is.False,
                "the dragon is in the air");
        }

        [Test]
        public void TheLateStartShareIsEnoughForAQuietStart()
        {
            int share = RealmRaidRecruitmentPolicy.LateStartMinimum(125);
            Assert.That(RealmRaidRecruitmentPolicy.GoesWithoutStragglers(20 * Minute, share, 125, 10 * Minute, true), Is.True);
            Assert.That(RealmRaidRecruitmentPolicy.GoesWithoutStragglers(20 * Minute, share - 1, 125, 10 * Minute, true), Is.False);
        }

        [Test]
        public void ARaiderWhoseHoldRanOutFightsWithoutAFarPuller()
        {
            // AUTONOMOUS_DUNGEON_HOLD_LONG Doomfist region=160 unbroken_s=2881 puller="Tythix" pullerRegion=160.
            Assert.That(AutonomousDungeonPolicy.FightsWithoutFarPuller(true, true, 6000), Is.True);
            Assert.That(AutonomousDungeonPolicy.FightsWithoutFarPuller(false, true, 6000), Is.False, "still inside its 90 seconds");
            Assert.That(AutonomousDungeonPolicy.FightsWithoutFarPuller(true, true, 800), Is.False, "the puller is beside it");
            Assert.That(AutonomousDungeonPolicy.FightsWithoutFarPuller(true, false, 6000), Is.False,
                "a puller in another region is PullerAway's case");
        }
    }
}
