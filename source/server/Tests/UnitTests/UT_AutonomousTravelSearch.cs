using System;
using System.Numerics;
using DOL.Database;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests;

[TestFixture, NonParallelizable]
public class UT_AutonomousTravelSearch
{
    private sealed class Mesh : PathfindingMgrBase
    {
        public int Calls;
        public Func<Vector3, Vector3, bool> Reachable = (_, _) => false;
        public bool Partial;
        public bool Door;
        public override bool IsAvailable => true;
        public override bool HasNavmesh(Zone zone) => true;
        public override Vector3? GetClosestPoint(Zone zone, Vector3 position, float xRange, float yRange, float zRange,
            EDtPolyFlags[] filters) => position;
        public override PathfindingResult GetPathStraight(Zone zone, Vector3 start, Vector3 end,
            EDtPolyFlags[] filters, Span<WrappedPathfindingNode> nodes)
        {
            Calls++;
            if (!Reachable(start, end)) return new(PathfindingStatus.NoPathFound, 0);
            bool partial = Partial && end.X - start.X > 100;
            nodes[0] = new(partial ? start + new Vector3(100, 0, 0) : end,
                Door ? EDtPolyFlags.AnyDoor : EDtPolyFlags.Walk);
            return new(partial ? PathfindingStatus.PartialPathFound : PathfindingStatus.PathFound, 1);
        }
    }

    private static Zone Map(ushort id, Region region = null, int x = 0) =>
        new(region, id, "test", x, 0, 65536, 65536, id, false, 0, false, 0, 0, 0, 0, 0);

    private static bool Finish(Mesh nav, Zone zone, Vector3 start, Vector3 end, Func<bool> plan)
    {
        AutonomousTravelSearch pending = null;
        for (int i = 0; i < 100; i++)
        {
            int before = nav.Calls;
            bool? found = AutonomousTravelSearch.Run(ref pending, nav, zone, start, end, plan);
            Assert.That(nav.Calls - before, Is.InRange(1, AutonomousTravelSearch.QueriesPerSlice));
            if (found.HasValue)
            {
                Assert.That(i, Is.GreaterThan(0), "The test route must span multiple turns");
                Assert.That(pending, Is.Null);
                return found.Value;
            }
            Assert.That(pending, Is.Not.Null);
        }
        Assert.Fail("The search never completed");
        return false;
    }

    [Test]
    public void ApproachPointSearchSpansTurnsAndAnswersAsAnUnslicedOne()
    {
        // Only the far side of the portal can be walked to, so many candidates fail first.
        var nav = new Mesh { Reachable = (_, end) => end.X > 5100 };
        Zone zone = Map(62046);
        Vector3 start = new(1000, 5000, 0), portal = new(5000, 5000, 0);
        Vector3 approach = default;
        bool Plan() => AutonomousZonePointApproach.TryResolve(nav, zone, start, portal, 200, out approach);

        Assert.That(Finish(nav, zone, start, portal, Plan), Is.True);
        Vector3 sliced = approach;
        Assert.That(Plan(), Is.True);
        Assert.That(sliced, Is.EqualTo(approach));
    }

    [Test]
    public void FormationDeadlineCanInterruptOneCorridorWithoutRecordingFailure()
    {
        var nav = new Mesh { Partial = true, Reachable = (_, _) => true };
        Zone zone = Map(62042);
        bool Walk() => AutonomousZoneItinerary.HasDirectCorridor(nav, zone, default, new(1300, 0, 0));
        string result = AutonomousTravelSearch.PlanFormation(nav, () => nav.Calls >= 4,
            () => Walk() ? "connected" : "failed");
        Assert.That(result, Is.Null);
        Assert.That(nav.Calls, Is.EqualTo(4));
        Assert.That(Walk(), Is.True);
        Assert.That(nav.Calls, Is.EqualTo(17));
    }

    [Test]
    public void RepeatedBacktrackCanUseAnotherCrossingWithoutChangingTheSharedRoute()
    {
        var region = new Region(new RegionData { Id = 62044, Name = "test", Description = "test", Mobs = [] });
        Zone from = Map(62044, region), to = Map(62045, region, 65536);
        region.Zones.Add(from);
        region.Zones.Add(to);
        Vector3 start = new(64000, 1000, 512), goal = new(67000, 1000, 512);
        var nav = new Mesh { Reachable = (_, _) => true };
        Assert.That(AutonomousZoneItinerary.TryNextStep(region, from, to, start, goal, nav, out var first), Is.True);
        var last = new AutonomousZoneBoundaryRouting.Step(first.Outside, first.Inside);
        AutonomousTravelSearch pending = null;
        AutonomousZoneBoundaryRouting.Step alternative = default;
        bool? result = null;
        for (int i = 0; i < 100 && result == null; i++)
            result = AutonomousZoneItinerary.PlanTravelStep(ref pending, region, from, to, start, goal, nav,
                out alternative, out _, previous: last);
        Assert.That(result, Is.True);
        Assert.That(AutonomousZoneBoundaryRouting.IsReversal(last, alternative), Is.False);
        Assert.That(AutonomousZoneItinerary.TryNextStep(region, from, to, start, goal, nav, out var shared), Is.True);
        Assert.That(shared, Is.EqualTo(first));
    }

    [Test]
    public void LateCrossingSurvivesDeferralWithoutCachingAFailedZoneStep()
    {
        var region = new Region(new RegionData { Id = 62001, Name = "test", Description = "test", Mobs = [] });
        Zone from = Map(62001, region), to = Map(62002, region, 65536);
        region.Zones.Add(from);
        region.Zones.Add(to);
        var nav = new Mesh { Reachable = (a, b) => a.X > 65536 || b.Y > 65000 };
        Vector3 start = new(64000, 1000, 512), goal = new(67000, 1000, 512);
        AutonomousZoneBoundaryRouting.Step step = default;
        bool Plan() => AutonomousZoneItinerary.TryNextStep(region, from, to, start, goal, nav, out step);
        Assert.That(Finish(nav, from, start, goal, Plan), Is.True);
        Assert.That(step.Inside.Y, Is.GreaterThan(65000));
        int calls = nav.Calls;
        Assert.That(Plan(), Is.True);
        Assert.That(nav.Calls, Is.EqualTo(calls), "The completed step should use the normal shared cache");
    }

    [TestCase(false)]
    [TestCase(true)]
    public void MovingLeaderKeepsTheCrossingUntilTheDestinationCellChanges(bool changesCell)
    {
        ushort id = (ushort)(changesCell ? 62010 : 62012);
        var region = new Region(new RegionData { Id = id, Name = "test", Description = "test", Mobs = [] });
        Zone from = Map(id, region), to = Map((ushort)(id + 1), region, 65536);
        region.Zones.Add(from);
        region.Zones.Add(to);
        var nav = new Mesh { Reachable = (a, b) => a.X < 65536 || a.Y > 65000 || b.X >= 70000 };
        Vector3 start = new(64000, 1000, 512), original = new(67000, 1000, 512);
        AutonomousTravelSearch pending = null;
        Vector3 planned = default;
        bool? result = null;
        for (int i = 0; i < 100 && result == null; i++)
        {
            Vector3 live = original + new Vector3(i == 0 || !changesCell ? i : 3000, 0, 0);
            result = AutonomousZoneItinerary.PlanTravelStep(ref pending, region, from, to, start, live, nav, out _, out planned);
            if (i == 0) Assert.That(result, Is.Null);
        }
        Assert.That(result, Is.True);
        Assert.That(planned.X, Is.EqualTo(changesCell ? 70000 : 67000));
        Assert.That(pending, Is.Null);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void ServiceChecksAllCandidatesInTheOriginalOrder(bool lastReachable)
    {
        Zone zone = Map(62003);
        Vector3 start = new(1000, 1000, 500), goal = new(8000, 1000, 500);
        var nav = new Mesh { Reachable = (_, b) => lastReachable && b.X > goal.X + 210 };
        bool expected = AutonomousZonePointApproach.TryResolve(nav, zone, start, goal, 240, out var expectedPoint);
        int calls = nav.Calls;
        nav.Calls = 0;
        Vector3 point = default;
        Assert.That(Finish(nav, zone, start, goal,
            () => AutonomousZonePointApproach.TryResolve(nav, zone, start, goal, 240, out point)), Is.EqualTo(expected));
        Assert.That(expected, Is.EqualTo(lastReachable));
        Assert.That(point, Is.EqualTo(expectedPoint));
        Assert.That(nav.Calls, Is.EqualTo(calls), "Earlier candidates must not be queried again");
    }

    [TestCase(1300, true)]
    [TestCase(1700, false)]
    public void PartialCorridorsResumeWithTheirOriginalSegmentLimit(int distance, bool reachable)
    {
        Zone zone = Map(62004);
        Vector3 goal = new(distance, 0, 0);
        var nav = new Mesh { Partial = true, Reachable = (_, b) => b == goal };
        bool Plan()
        {
            for (int i = 1; i <= 20; i++)
                AutonomousZoneItinerary.HasCompleteCorridor(nav, zone, default, new(i, 0, 0));
            return AutonomousZoneItinerary.HasCompleteCorridor(nav, zone, default, goal);
        }
        Assert.That(Finish(nav, zone, default, goal, Plan), Is.EqualTo(reachable));
        Assert.That(nav.Calls, Is.EqualTo(20 + Math.Min(16, distance / 100)));
    }

    [TestCase("revision")]
    [TestCase("origin")]
    [TestCase("goal")]
    public void ChangedGeometryOrTripRetriesEarlierChecks(string change)
    {
        Zone zone = Map(62005);
        var nav = new Mesh();
        Vector3 start = default, goal = new(2500, 0, 0);
        bool Plan()
        {
            for (int i = 0; i <= AutonomousTravelSearch.QueriesPerSlice; i++)
                if (AutonomousZoneItinerary.HasDirectCorridor(nav, zone, default, new(500 + i, 0, 0))) return true;
            return false;
        }
        AutonomousTravelSearch pending = null;
        Assert.That(AutonomousTravelSearch.Run(ref pending, nav, zone, start, goal, Plan), Is.Null);
        nav.Reachable = (_, b) => b.X == 500;
        if (change == "revision") NavigationGeometryRevision.Changed(zone);
        if (change == "origin") start.X++;
        if (change == "goal") goal.X++;
        Assert.That(AutonomousTravelSearch.Run(ref pending, nav, zone, start, goal, Plan), Is.True);
        Assert.That(pending, Is.Null);
    }

    [Test]
    public void DoorAndCorridorAnswersStayDistinctAndWorkDoesNotLeak()
    {
        var nav = new Mesh { Reachable = (_, _) => true, Door = false };
        Zone zone = Map(62006);
        Vector3 end = new(1000, 0, 0);
        bool Plan()
        {
            for (int i = 0; i < 30; i++)
            {
                Vector3 from = new(i, 0, 0);
                if (!AutonomousZoneItinerary.HasDirectCorridor(nav, zone, from, end) ||
                    AutonomousZoneRoads.CrossesDoor(nav, zone, from, end)) return false;
            }
            return true;
        }
        Assert.That(Finish(nav, zone, default, end, Plan), Is.True);
        Assert.That(nav.Calls, Is.EqualTo(60));
        nav.Door = true;
        Assert.That(AutonomousZoneRoads.CrossesDoor(nav, zone, default, end), Is.True);
        Assert.That(nav.Calls, Is.EqualTo(61));
    }
}
