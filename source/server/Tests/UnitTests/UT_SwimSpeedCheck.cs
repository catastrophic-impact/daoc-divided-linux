using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>DR-520: a swimmer with a water speed buff must not look like a speed hack.</summary>
    [TestFixture]
    public class UT_SwimSpeedCheck
    {
        [Test]
        public void WaterSpeedRaisesTheAllowedSwimSpeed()
        {
            Assert.That(PlayerMovementMonitor.SwimMaxSpeed(191, 0), Is.EqualTo(191));
            Assert.That(PlayerMovementMonitor.SwimMaxSpeed(191, -20), Is.EqualTo(191));
            Assert.That(PlayerMovementMonitor.SwimMaxSpeed(191, 80), Is.EqualTo(343));
            Assert.That(PlayerMovementMonitor.SwimMaxSpeed(short.MaxValue, 100), Is.EqualTo(short.MaxValue));
        }
    }
}
