using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests.Gameserver
{
    [TestFixture]
    public class UT_BotClientGround
    {
        [Test]
        public void Offset_LowersTheZ() => Assert.That(BotClientGround.ZForClient(2235f, 4), Is.EqualTo(2231f));

        [TestCase(0)]
        [TestCase(-3)]
        public void NoOffset_SendsTheRealZ(int offset) => Assert.That(BotClientGround.ZForClient(2235f, offset), Is.EqualTo(2235f));

        [Test]
        public void HugeOffset_IsCapped() => Assert.That(BotClientGround.ZForClient(1000f, 500), Is.EqualTo(1000f - BotClientGround.MaximumOffset));

        [Test]
        public void StandingBot_UsesItsRealPosition_NotTheExtrapolatedEstimate()
        {
            // 2026-11-13, on a hill: real Z 2201, the estimate 2229 (destination 25 units lower, extrapolated 2.1x), no horizontal speed.
            var packet = BotClientGround.PositionForPacket((573224f, 527398f, 2229.3f), (573224f, 527398f, 2201f), 0f);
            Assert.That(packet.Z, Is.EqualTo(2201f));
        }

        [Test]
        public void MovingBot_KeepsTheEstimate()
        {
            var packet = BotClientGround.PositionForPacket((100f, 200f, 300f), (90f, 190f, 290f), 190f);
            Assert.That(packet, Is.EqualTo((100f, 200f, 300f)));
        }

        [Test]
        public void FormationSlot_TakesTheFloorUnderIt_NotTheLeadersHeight()
            => Assert.That(FormationGround.Choose(2216.4f, 2176), Is.EqualTo(2216));

        [TestCase(null, 2176)]
        [TestCase(5000f, 2176)] // another floor far away: not this slot's ground
        public void FormationSlot_FallsBackToTheLeadersHeight(float? floor, int expected)
            => Assert.That(FormationGround.Choose(floor, 2176), Is.EqualTo(expected));
    }
}
