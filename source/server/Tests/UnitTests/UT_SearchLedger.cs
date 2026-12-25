using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    [TestFixture]
    public class UT_SearchLedger
    {
        [Test]
        public void OnlyABotsLongSearchInANetworkZoneThatIsNotANetworkStretchIsRefused()
        {
            Assert.Multiple(() =>
            {
                Assert.That(LocalPathfindingMgr.RefusesLongSearch(true, 6000, 6000, true, false, true), Is.True);
                Assert.That(LocalPathfindingMgr.RefusesLongSearch(false, 50000, 6000, true, false, true), Is.False, "monster or server");
                Assert.That(LocalPathfindingMgr.RefusesLongSearch(true, 5999, 6000, true, false, true), Is.False, "short");
                Assert.That(LocalPathfindingMgr.RefusesLongSearch(true, 50000, 0, true, false, true), Is.False, "switched off");
                Assert.That(LocalPathfindingMgr.RefusesLongSearch(true, 50000, 6000, false, false, true), Is.False, "no network here");
                Assert.That(LocalPathfindingMgr.RefusesLongSearch(true, 50000, 6000, true, true, true), Is.False, "network stretch");
                Assert.That(LocalPathfindingMgr.RefusesLongSearch(true, 50000, 6000, true, false, false), Is.False, "door detour");
            });
        }

        [Test]
        public void EachOverBudgetReasonCountsAndOneSearchIsOverOnlyOnce()
        {
            var row = new SearchLedger.Row();
            SearchLedger.Add(row, 500, 0, 1, false);
            SearchLedger.Add(row, SearchLedger.LongDistance, 0, 1, false);
            SearchLedger.Add(row, 500, SearchLedger.WideTiles, SearchLedger.SlowMilliseconds, true);

            Assert.That((row.Calls, row.Over, row.Far, row.Wide, row.Slow, row.Incomplete), Is.EqualTo((3, 2, 1, 1, 1, 1)));
            Assert.That(row.MaxMs, Is.EqualTo(SearchLedger.SlowMilliseconds));
        }
    }
}
