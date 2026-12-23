using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests.Gameserver
{
    [TestFixture]
    public class UT_BotHorse
    {
        [Test]
        public void HorseFactor_PveUsesTheSecondBestSpeedFrontiersKeepTheMountSpeed()
        {
            Assert.That(BotHorse.HorseFactor(145, false, 189), Is.EqualTo(1.89).Within(1e-9));
            Assert.That(BotHorse.HorseFactor(145, true, 189), Is.EqualTo(1.45).Within(1e-9), "frontiers: mount speed");
            Assert.That(BotHorse.HorseFactor(145, false, 0), Is.EqualTo(1.45).Within(1e-9), "0 = mount speed everywhere");
            Assert.That(BotHorse.HorseFactor(145, false, 100), Is.EqualTo(1.45).Within(1e-9), "never slower than the mount");
        }

        [Test]
        public void BaseSpeed_FollowsThePlayerRule()
        {
            Assert.That(BotHorse.BaseSpeed(20, false, 135, 145), Is.EqualTo(135));
            Assert.That(BotHorse.BaseSpeed(36, false, 135, 145), Is.EqualTo(145));
            Assert.That(BotHorse.BaseSpeed(20, true, 135, 145), Is.EqualTo(145));
        }

        [Test]
        public void WantsToRide_OnlyWhenTravellingOutOfCombat()
        {
            bool Ride(bool enabled = true, int level = 30, bool alive = true, bool combat = false, bool moving = true, bool rvr = false,
                bool anyLevel = false, bool relic = false, bool stable = false) =>
                BotHorse.WantsToRide(enabled, level, 20, alive, combat, moving, rvr, anyLevel, relic, stable);
            Assert.That(Ride(), Is.True);
            Assert.That(Ride(enabled: false), Is.False);
            Assert.That(Ride(level: 19), Is.False, "below the minimum level");
            Assert.That(Ride(combat: true), Is.False);
            Assert.That(Ride(moving: false), Is.False);
            Assert.That(Ride(alive: false), Is.False);
            Assert.That(Ride(relic: true), Is.False, "a relic carrier cannot ride");
            Assert.That(Ride(stable: true), Is.False);
            Assert.That(Ride(rvr: true, level: 30), Is.False, "level 35 and under cannot ride in the frontiers");
            Assert.That(Ride(rvr: true, level: 36), Is.True);
            Assert.That(Ride(rvr: true, level: 30, anyLevel: true), Is.True);
        }
    }
}
