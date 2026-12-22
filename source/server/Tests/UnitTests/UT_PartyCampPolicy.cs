using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    [TestFixture]
    public sealed class UT_PartyCampPolicy
    {
        [TestCase(699, true)]
        [TestCase(700, true)]
        [TestCase(701, false)]
        public void OrdinaryCombatAndSupportMovementRespectTheSameBoundary(int distance, bool inside)
        {
            Assert.That(PartyCamp.MayFight(true, false, distance, false, false, false), Is.EqualTo(inside));
            Assert.That(PartyCamp.LeavesCamp(true, distance), Is.EqualTo(!inside));
        }

        [Test]
        public void DistantFriendsMayReceiveSupportWithoutSendingTheHealerOut()
        {
            Assert.That(PartyCamp.MayFight(true, true, 900, false, false, false), Is.True);
            Assert.That(PartyCamp.LeavesCamp(true, 900), Is.True);
        }

        [TestCase(true, false, false, true)]
        [TestCase(false, true, false, true)]
        [TestCase(false, false, true, true)]
        [TestCase(false, false, false, false)]
        public void DistantEnemiesRequireDefenseOrAnExplicitOrder(bool hitsMe, bool hitsCamp, bool ordered, bool allowed)
        {
            Assert.That(PartyCamp.MayFight(true, false, 900, hitsMe, hitsCamp, ordered), Is.EqualTo(allowed));
        }

        [Test]
        public void FollowingDoesNotLimitCombatOrMovement()
        {
            Assert.That(PartyCamp.MayFight(false, false, 900, false, false, false), Is.True);
            Assert.That(PartyCamp.LeavesCamp(false, 900), Is.False);
        }

        [TestCase(true, true, true, false, null)]
        [TestCase(false, true, true, false, "left")]
        [TestCase(true, false, true, false, "group")]
        [TestCase(true, true, false, false, "region")]
        [TestCase(true, true, true, true, "ride")]
        public void CampLifetimeFollowsTheOwner(bool active, bool inGroup, bool sameRegion, bool riding, string reason)
        {
            Assert.That(PartyCamp.Ends(active, inGroup, sameRegion, riding), Is.EqualTo(reason));
        }

        [Test]
        public void ManualPullNeedsAValidTargetAndAnOpenContactWindow()
        {
            const long window = PlayerLedPullCoordinator.ContactTimeoutMilliseconds;
            Assert.That(PartyCamp.PullActive(true, -1), Is.False);
            Assert.That(PartyCamp.PullActive(true, 0), Is.True);
            Assert.That(PartyCamp.PullActive(true, window - 1), Is.True);
            Assert.That(PartyCamp.PullActive(true, window), Is.False);
            Assert.That(PartyCamp.PullActive(false, 1), Is.False);
        }
    }
}
