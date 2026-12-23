using DOL.Database;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests.Gameserver
{
    [TestFixture]
    public class UT_BotGearTier
    {
        [Test]
        public void DropChance_FollowsRankAndALuckyDrawAndStaysInRange()
        {
            Assert.That(AutonomousStarterGear.DropChance(0, 0), Is.EqualTo(0).Within(1e-9));
            Assert.That(AutonomousStarterGear.DropChance(1, 1), Is.EqualTo(1).Within(1e-9));
            Assert.That(AutonomousStarterGear.DropChance(0.1, 0.5), Is.LessThan(0.15), "a typical bot is mostly merchant gear");
            Assert.That(AutonomousStarterGear.DropChance(0.9, 0.9), Is.GreaterThan(0.8), "a high rank and a good draw is mostly drops");
            Assert.That(AutonomousStarterGear.DropChance(5, -3), Is.InRange(0.0, 1.0));
        }

        [Test]
        public void IsDropCandidate_NeedsLevel50Quality99DroppableEquipment()
        {
            DbItemTemplate Item(int level, int quality, bool drop, eObjectType type) =>
                new() { Id_nb = "x", Level = (byte)level, Quality = (byte)quality, IsDropable = drop, Object_Type = (int)type };
            Assert.That(AutonomousStarterGear.IsDropCandidate(Item(50, 99, true, eObjectType.Plate)), Is.True);
            Assert.That(AutonomousStarterGear.IsDropCandidate(Item(49, 99, true, eObjectType.Plate)), Is.False);
            Assert.That(AutonomousStarterGear.IsDropCandidate(Item(50, 90, true, eObjectType.Plate)), Is.False);
            Assert.That(AutonomousStarterGear.IsDropCandidate(Item(50, 99, false, eObjectType.Plate)), Is.False, "untradable-by-design items stay out");
            Assert.That(AutonomousStarterGear.IsDropCandidate(Item(50, 99, true, eObjectType.Instrument)), Is.False);
        }
    }
}
