using System.Numerics;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    [TestFixture]
    public class UT_RoadLegCache
    {
        private static Zone MakeZone(ushort id) => new(null, id, $"zone{id}", 0, 0, 65536, 65536, id, false, 0, false, 0, 0, 0, 0, 0);

        [Test]
        public void StoredLegComesBackWithItsNodesAndStatus()
        {
            Zone zone = MakeZone(4242);
            var from = new Vector3(100, 200, 300);
            var to = new Vector3(2000, 2200, 310);
            EDtPolyFlags[] filters = { EDtPolyFlags.Walk };
            var source = new WrappedPathfindingNode[8];
            source[0] = new(from, EDtPolyFlags.Walk);
            source[1] = new(to, EDtPolyFlags.Walk);
            RoadLegCache.Store(zone, from, to, filters, source, new(PathfindingStatus.PathFound, 2));

            var destination = new WrappedPathfindingNode[16];
            Assert.That(RoadLegCache.TryGet(zone, from, to, filters, destination, out PathfindingResult result), Is.True);
            Assert.That(result.NodeCount, Is.EqualTo(2));
            Assert.That(result.Status, Is.EqualTo(PathfindingStatus.PathFound));
            Assert.That(destination[1].Position, Is.EqualTo(to));
        }

        [Test]
        public void OtherFiltersOrOtherLegMiss()
        {
            Zone zone = MakeZone(4243);
            var from = new Vector3(1, 2, 3);
            var to = new Vector3(2000, 2000, 3);
            var source = new WrappedPathfindingNode[4];
            source[0] = new(from, EDtPolyFlags.Walk);
            RoadLegCache.Store(zone, from, to, new[] { EDtPolyFlags.Walk }, source, new(PathfindingStatus.PathFound, 1));
            var destination = new WrappedPathfindingNode[8];
            Assert.That(RoadLegCache.TryGet(zone, from, to, new[] { EDtPolyFlags.Walk, EDtPolyFlags.Door }, destination, out _), Is.False);
            Assert.That(RoadLegCache.TryGet(zone, to, from, new[] { EDtPolyFlags.Walk }, destination, out _), Is.False);
        }
    }
}
