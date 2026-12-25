using System.Linq;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests.Gameserver
{
    [TestFixture]
    public class UT_NavWholeZones
    {
        [Test]
        public void Probes_CoverThePlayerAndEightPointsAroundIt()
        {
            var probes = LocalPathfindingMgr.WholeZoneProbes(100_000, 200_000).ToList();
            Assert.That(probes, Has.Count.EqualTo(9).And.Unique);
            Assert.That(probes, Does.Contain((100_000, 200_000)));
            Assert.That(probes, Does.Contain((100_000 + LocalPathfindingMgr.WholeZoneMargin, 200_000 - LocalPathfindingMgr.WholeZoneMargin)));
        }
    }
}
