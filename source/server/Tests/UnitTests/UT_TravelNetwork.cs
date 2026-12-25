using System;
using System.Linq;
using System.Numerics;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    [TestFixture]
    public class UT_TravelNetwork
    {
        private static Vector3 P(float x, float y) => new(x, y, 0);

        [Test]
        public void SolveFollowsSharedWaypointsAcrossPaths()
        {
            var graph = new AutonomousTravelNetwork.Graph(new[] { new[] { P(0, 0), P(2000, 0), P(4000, 0) }, new[] { P(2000, 0), P(2000, 2000) } });
            var via = graph.Solve(P(0, 0), new[] { 0 }, P(2000, 2100), graph.Nearby(P(2000, 2100)).Take(1).ToArray());
            Assert.That(via, Is.EqualTo(new[] { P(0, 0), P(2000, 0), P(2000, 2000) }));
        }

        [Test]
        public void VariantsSpreadOverRoutesOfSimilarLengthAndStayStable()
        {
            var graph = new AutonomousTravelNetwork.Graph(new[] { new[] { P(0, 0), P(2000, 500), P(4000, 0) }, new[] { P(0, 0), P(2000, -520), P(4000, 0) } });
            var middles = Enumerable.Range(0, 12).Select(v => graph.Solve(P(0, 0), new[] { 0 }, P(4000, 0), new[] { 2 }, v)[1]).ToArray();
            Assert.Multiple(() =>
            {
                Assert.That(middles[0], Is.EqualTo(P(2000, 500)), "variant 0 is the shortest");
                Assert.That(middles.Distinct().Count(), Is.EqualTo(2));
                Assert.That(graph.Solve(P(0, 0), new[] { 0 }, P(4000, 0), new[] { 2 }, 5)[1], Is.EqualTo(middles[5]));
            });
        }

        [Test]
        public void SolveRefusesABigDetourAndAnUnjoinedPath()
        {
            var detour = new AutonomousTravelNetwork.Graph(new[] { new[] { P(0, 0), P(0, 20000), P(1000, 20000), P(1000, 0) } });
            Assert.That(detour.Solve(P(0, 0), new[] { 0 }, P(1000, 0), new[] { 3 }), Is.Null);
            var split = new AutonomousTravelNetwork.Graph(new[] { new[] { P(0, 0), P(1000, 0) }, new[] { P(3000, 0), P(4000, 0) } });
            Assert.That(split.Solve(P(0, 0), new[] { 0 }, P(4000, 0), new[] { 3 }), Is.Null);
        }

        [Test]
        public void CampFixMovesOrDropsTheCampAndLeavesOthersAlone()
        {
            var fixes = new (System.Numerics.Vector3 At, System.Numerics.Vector3? To)[]
            {
                (new(100, 100, 0), new System.Numerics.Vector3(500, 100, 0)),
                (new(9000, 100, 0), null)
            };
            System.Numerics.Vector3 moved = new(110, 100, 0), dropped = new(9000, 100, 0), other = new(3000, 3000, 0);
            Assert.That(DOL.GS.AutonomousTravelNetwork.ApplyCampFix(fixes, ref moved), Is.True);
            Assert.That(moved, Is.EqualTo(new System.Numerics.Vector3(500, 100, 0)));
            Assert.That(DOL.GS.AutonomousTravelNetwork.ApplyCampFix(fixes, ref dropped), Is.False);
            Assert.That(DOL.GS.AutonomousTravelNetwork.ApplyCampFix(fixes, ref other), Is.True);
            Assert.That(other, Is.EqualTo(new System.Numerics.Vector3(3000, 3000, 0)));
        }
    }
}
