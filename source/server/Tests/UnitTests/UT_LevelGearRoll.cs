using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests.Gameserver
{
    [TestFixture]
    public class UT_LevelGearRoll
    {
        [Test]
        public void ASlotRollsOncePerLevelAtTheSetChance()
        {
            int hits = 0;
            for (long bot = 1; bot <= 10_000; bot++)
            {
                bool hit = AutonomousStarterGear.LevelRollHits(bot, eInventorySlot.TorsoArmor, 20, 50);
                Assert.That(AutonomousStarterGear.LevelRollHits(bot, eInventorySlot.TorsoArmor, 20, 50), Is.EqualTo(hit));
                Assert.That(AutonomousStarterGear.LevelRollHits(bot, eInventorySlot.TorsoArmor, 20, 0), Is.False);
                if (hit)
                    hits++;
            }
            Assert.That(hits, Is.InRange(4_700, 5_300));
        }
    }
}
