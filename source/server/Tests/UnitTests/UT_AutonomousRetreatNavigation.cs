using System;
using System.Numerics;
using DOL.GS;
using NUnit.Framework;
using Monster = DOL.GS.AutonomousSoloPackPolicy.Monster;

namespace DOL.UnitTests
{
    [TestFixture]
    public class UT_AutonomousRetreatNavigation
    {
        private static readonly Vector3 Start = new(1_000, 1_000, 0);
        private static readonly Vector2 Pack = new(900, 1_000);
        private static readonly Monster Behind = new(new(400, 1_000, 0), 500);
        private const int Margin = AutonomousRouteThreatPolicy.RangedMargin;

        private sealed class Mesh : PathfindingMgrBase
        {
            public int Floors, Paths;
            public Vector3? Bend;
            public float SnapInward;
            public PathfindingStatus Status = PathfindingStatus.PathFound;

            public override Vector3? GetClosestPoint(Zone zone, Vector3 point, float xRange, float yRange, float zRange,
                EDtPolyFlags[] filters)
            {
                Floors++;
                return point - Vector3.Normalize(point - new Vector3(Pack, 0)) * SnapInward;
            }

            public override PathfindingResult GetPathStraight(Zone zone, Vector3 start, Vector3 end,
                EDtPolyFlags[] filters, Span<WrappedPathfindingNode> destination)
            {
                Paths++;
                int count = 0;
                destination[count++] = new(start, EDtPolyFlags.Walk);
                if (Bend is { } bend)
                    destination[count++] = new(bend, EDtPolyFlags.Walk);
                destination[count++] = new(end, EDtPolyFlags.Walk);
                return new(Status, count);
            }
        }

        private static Vector3? Escape(Mesh mesh, params Monster[] hazards) =>
            AutonomousRetreatNavigation.FindFloor(mesh, null, Start, Pack, AutonomousSoloFightReadiness.FleeRadius,
                hazards, Margin, soloFlee: true);

        [Test]
        public void AlreadyInAnotherMonstersMarginCanRunStraightOut()
        {
            var mesh = new Mesh { Bend = new(1_050, 1_000, 0) };
            Assert.That(AutonomousReplanGuardPolicy.Slack(Start, Behind, Margin), Is.LessThan(0));
            Assert.That(Escape(mesh, Behind), Is.EqualTo(new Vector3(2_700, 1_000, 0)));
            Assert.That(mesh.Paths, Is.EqualTo(1));
        }

        [Test]
        public void NormalRouteRetreatKeepsItsExistingClearanceRule()
        {
            var mesh = new Mesh();
            Assert.That(AutonomousRetreatNavigation.FindFloor(mesh, null, Start, Pack, 1_800, [Behind], Margin,
                soloFlee: false), Is.Null);
            Assert.That(mesh.Floors, Is.Zero);
        }

        [Test]
        public void NoDirectionMovesOutOfBothMarginsWithoutGettingCloser()
        {
            var mesh = new Mesh();
            Assert.That(Escape(mesh, Behind, new Monster(new(1_200, 1_000, 0), 500)), Is.Null);
            Assert.That(mesh.Floors, Is.Zero);
            Assert.That(mesh.Paths, Is.Zero);
        }

        [Test]
        public void RejectsStraightRouteThroughANewPackAndTakesTheFirstClearTurn()
        {
            var mesh = new Mesh();
            var ahead = new Monster(new(1_850, 1_000, 0), 250);
            Vector3? floor = Escape(mesh, Behind, ahead);
            Assert.That(floor.HasValue, Is.True);
            Assert.That(floor.Value.Y, Is.GreaterThan(Start.Y));
            Assert.That(AutonomousRouteThreatPolicy.SegmentDistance2D(Start, floor.Value, ahead.Position),
                Is.GreaterThanOrEqualTo(ahead.AggroRange + Margin));
            Assert.That(mesh.Paths, Is.EqualTo(1));
        }

        [Test]
        public void ApparentlyClearDestinationCannotHideAnUnsafeBend()
        {
            Assert.That(Escape(new Mesh { Bend = new(990, 1_000, 0) }, Behind), Is.Null,
                "the first step heads further into the original danger");
            var side = new Monster(new(1_000, 1_850, 0), 250);
            Assert.That(Escape(new Mesh { Bend = new(1_050, 1_850, 0) }, Behind, side), Is.Null,
                "a bend goes inside a new monster's reach");
            Assert.That(Escape(new Mesh { Bend = new(2_000, 1_000, 0) }, Behind), Is.Not.Null);
        }

        [Test]
        public void SnappingToTheFloorMustStillLeaveTheMargin()
        {
            var danger = new Monster(new(Pack, 0), 1_550); // reach 1,770, nominal endpoint 1,800
            Assert.That(Escape(new Mesh(), danger), Is.Not.Null);
            Assert.That(Escape(new Mesh { SnapInward = 60 }, danger), Is.Null);
        }

        [TestCase(PathfindingStatus.NoPathFound)]
        [TestCase(PathfindingStatus.PartialPathFound)]
        [TestCase(PathfindingStatus.BufferTooSmall)]
        public void IncompleteEscapeCannotBeTrustedEvenWithAnApparentEndpoint(PathfindingStatus status)
        {
            var mesh = new Mesh { Status = status };
            Assert.That(Escape(mesh, Behind), Is.Null);
            Assert.That(mesh.Paths, Is.InRange(1, 5));
        }

        [Test]
        public void OrdinaryClearRoutesStillUseTheExistingNearEndCorridorCheck()
        {
            var mesh = new Mesh { Status = PathfindingStatus.PartialPathFound };
            Assert.That(Escape(mesh), Is.EqualTo(new Vector3(2_700, 1_000, 0)));
            Assert.That(mesh.Paths, Is.EqualTo(1));
        }
    }
}
