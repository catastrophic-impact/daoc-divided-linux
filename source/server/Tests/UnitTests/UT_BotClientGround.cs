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
    }
}
