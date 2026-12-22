using NUnit.Framework;

namespace DOL.GS.Tests
{
    /// <summary>DR-032: a realm's bot-made rams are removed when that realm takes the keep (Dun Scathaig, playtest
    /// 2026-11-07 #21 and the 2026-11-29 run: the next attackers fought two idle Albion rams for minutes).</summary>
    [TestFixture]
    public sealed class UT_AutonomousSiegeCleanup
    {
        private const long Near = 1000L * 1000L;
        private const long Far = 3000L * 3000L;

        [Test]
        public void CapturingRealmsBotRamNearTheKeep_IsRemoved()
        {
            Assert.That(AutonomousSiegeCleanup.ShouldRemoveAfterCapture(true, true, eRealm.Albion, eRealm.Albion, false, true, Near), Is.True);
            Assert.That(AutonomousSiegeCleanup.ShouldRemoveAfterCapture(true, true, eRealm.Albion, eRealm.Albion, false, true,
                (long)AutonomousSiegeCleanup.CaptureRadius * AutonomousSiegeCleanup.CaptureRadius), Is.True, "edge of the radius");
        }

        [TestCase(false, true, eRealm.Albion, eRealm.Albion, false, true, Near, TestName = "a player's ram stays")]
        [TestCase(true, false, eRealm.Albion, eRealm.Albion, false, true, Near, TestName = "catapults, trebuchets and ballistas stay")]
        [TestCase(true, true, eRealm.Midgard, eRealm.Albion, false, true, Near, TestName = "a third realm's ram still has doors to hit")]
        [TestCase(true, true, eRealm.Albion, eRealm.Albion, true, true, Near, TestName = "a ram a player controls stays")]
        [TestCase(true, true, eRealm.Albion, eRealm.Albion, false, false, Near, TestName = "another region")]
        [TestCase(true, true, eRealm.Albion, eRealm.Albion, false, true, Far, TestName = "another siege farther away")]
        [TestCase(true, true, eRealm.None, eRealm.None, false, true, Near, TestName = "a battleground keep reset to no realm")]
        public void EverythingElse_Stays(bool botMade, bool isRam, eRealm weaponRealm, eRealm newOwner, bool playerControlled,
            bool sameRegion, long distanceSquared)
        {
            Assert.That(AutonomousSiegeCleanup.ShouldRemoveAfterCapture(botMade, isRam, weaponRealm, newOwner, playerControlled,
                sameRegion, distanceSquared), Is.False);
        }

        [Test]
        public void NothingIsBotMadeUnlessMarked() => Assert.That(AutonomousSiegeCleanup.IsBotMade(null), Is.False);
    }
}
