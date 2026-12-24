using System.Numerics;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests.Gameserver
{
    [TestFixture]
    public class UT_BotSimRoute
    {
        private static AutonomousTravelNetwork.Graph Zone(params Vector3[] path) => new(new[] { path });

        [Test]
        public void Route_GoesAlongTheNetworkAcrossAZoneBorder()
        {
            var west = Zone(new(0, 0, 0), new(0, 5000, 0), new(5000, 5000, 0));
            var east = Zone(new(5800, 5000, 0), new(10000, 5000, 0));
            var graph = AutonomousTravelNetwork.Graph.Join(new[] { west, east }, 1500, 600);
            Vector3[] route = BotSimRoute.Route(graph, new(0, 0, 0), 10000, 5100, 0, 0);
            Assert.That(route, Does.Contain(new Vector3(0, 5000, 0)).And.Contain(new Vector3(5800, 5000, 0)));
            Assert.That(route[^1], Is.EqualTo(new Vector3(10000, 5100, 0)));
        }

        [Test]
        public void Route_IsStraightWithoutANetworkOrAWayThrough()
        {
            Assert.That(BotSimRoute.Route(null, new(0, 0, 0), 100, 200, 30, 0), Is.EqualTo(new[] { new Vector3(100, 200, 30) }));
            var apart = AutonomousTravelNetwork.Graph.Join(new[] { Zone(new(0, 0, 0), new(100, 0, 0)), Zone(new(90000, 0, 0), new(90100, 0, 0)) }, 1500, 600);
            Assert.That(BotSimRoute.Route(apart, new(0, 0, 0), 90000, 0, 0, 0), Has.Length.EqualTo(1));
        }

        [Test]
        public void Walk_FollowsTheWaypointsAndReportsWhatIsLeft()
        {
            var trip = new BotSimRoute.Trip(1, new[] { new Vector3(0, 100, 10), new Vector3(100, 100, 30) });
            double x = 0, y = 0, z = 0;
            Assert.That(trip.Walk(ref x, ref y, ref z, 50), Is.EqualTo(150).Within(1e-6));
            Assert.That((x, y, z), Is.EqualTo((0.0, 50.0, 5.0)));
            Assert.That(trip.Walk(ref x, ref y, ref z, 100), Is.EqualTo(50).Within(1e-6), "round the corner");
            Assert.That((x, y, z), Is.EqualTo((50.0, 100.0, 20.0)));
            Assert.That(trip.Walk(ref x, ref y, ref z, 500), Is.EqualTo(0));
            Assert.That((x, y, z), Is.EqualTo((100.0, 100.0, 30.0)));
            Assert.That(trip.Leads(1, 100, 100), Is.True);
            Assert.That(trip.Leads(1, 500, 100), Is.False);
            Assert.That(trip.Leads(100, 100, 100), Is.False);
        }

        [Test]
        public void RoamIndex_ChangesEveryFewMinutesAndStaysInRange()
        {
            Assert.That(BotSimRoute.RoamIndex(7, 1000, 500), Is.InRange(0, 499));
            Assert.That(BotSimRoute.RoamIndex(7, 1000, 500), Is.EqualTo(BotSimRoute.RoamIndex(7, 1001, 500)));
            Assert.That(BotSimRoute.RoamIndex(7, 1000, 500), Is.Not.EqualTo(BotSimRoute.RoamIndex(7, 1300, 500)));
        }
    }
}
