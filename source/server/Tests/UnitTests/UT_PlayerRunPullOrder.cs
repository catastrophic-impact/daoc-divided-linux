using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    [TestFixture]
    public class UT_PlayerRunPullOrder
    {
        [TestCase("run", true)]
        [TestCase("RUN!!", true)]
        [TestCase("everyone run", true)]
        [TestCase("i can run there", false)]
        [TestCase("pull", false)]
        public void RunCalls(string line, bool expected) => Assert.That(PlayerRunOrder.IsRunCall(line), Is.EqualTo(expected));

        [Test]
        public void EndsAfterTenQuietSecondsFromTheLastHit()
        {
            Assert.That(PlayerRunOrder.Quiet(19_999, 10_000, 0), Is.False);
            Assert.That(PlayerRunOrder.Quiet(20_000, 10_000, 0), Is.True);
            Assert.That(PlayerRunOrder.Quiet(20_000, 10_000, 15_000), Is.False);
            Assert.That(PlayerRunOrder.Quiet(25_000, 10_000, 15_000), Is.True);
        }
    }
}
