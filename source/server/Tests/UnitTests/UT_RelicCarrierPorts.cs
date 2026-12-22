using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>DR-289: every player teleport passes GamePlayer.MoveTo, which refuses a living relic carrier.</summary>
    [TestFixture]
    public class UT_RelicCarrierPorts
    {
        [Test]
        public void ACarrierCannotLeaveTheRegionOrJumpFar()
        {
            Assert.That(GameRelic.BlocksCarrierMove(true, true, true, 0), Is.True, "any region change");
            Assert.That(GameRelic.BlocksCarrierMove(true, true, false, 40_000), Is.True, "a same-region teleporter");
            Assert.That(GameRelic.BlocksCarrierMove(true, true, false, GameRelic.CarrierShortMoveLimit + 1), Is.True);
        }

        [Test]
        public void ShortStepsDeadCarriersAndEveryoneElseStillMove()
        {
            Assert.That(GameRelic.BlocksCarrierMove(true, true, false, 300), Is.False, "a keep door puts you through");
            Assert.That(GameRelic.BlocksCarrierMove(true, true, false, GameRelic.CarrierShortMoveLimit), Is.False);
            Assert.That(GameRelic.BlocksCarrierMove(true, false, true, 40_000), Is.False, "a dead carrier released already");
            Assert.That(GameRelic.BlocksCarrierMove(false, true, true, 40_000), Is.False, "no relic, no limit");
        }
    }
}
