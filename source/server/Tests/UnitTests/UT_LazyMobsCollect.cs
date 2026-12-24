using DOL.GS;
using NUnit.Framework;

namespace DOL.Tests.Unit.Gameserver
{
    [TestFixture]
    public class UT_LazyMobsCollect
    {
        [TestCase(2000, 0, true, Description = "first time, after start")]
        [TestCase(1500, 1260, false)]
        [TestCase(1660, 1260, true)]
        public void CollectsOnlyOnceTheHeapHasGrown(long heap, long afterLast, bool worth) =>
            Assert.That(LazyMobCells.WorthCollecting(heap, afterLast), Is.EqualTo(worth));
    }
}
