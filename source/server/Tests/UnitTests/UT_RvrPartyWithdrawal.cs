using System;
using System.Numerics;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests;

[TestFixture]
public class UT_RvrPartyWithdrawal
{
    private sealed class Mesh : PathfindingMgrBase
    {
        public PathfindingStatus Status = PathfindingStatus.PathFound;
        public bool Toward;
        public bool Short;
        public int Paths;
        public override Vector3? GetClosestPoint(Zone zone, Vector3 point, float xRange, float yRange, float zRange,
            EDtPolyFlags[] filters) => point;

        public override PathfindingResult GetPathStraight(Zone zone, Vector3 start, Vector3 end,
            EDtPolyFlags[] filters, Span<WrappedPathfindingNode> destination)
        {
            Paths++;
            destination[0] = new(start, EDtPolyFlags.Walk);
            destination[1] = new(start + (Toward ? -100 : 100) * Vector3.UnitX, EDtPolyFlags.Walk);
            destination[2] = new(Short ? Vector3.Lerp(start, end, .5f) : end, EDtPolyFlags.Walk);
            return new(Status, 3);
        }
    }

    private static readonly Vector3 Here = new(2000, 2000, 10);
    private static readonly Vector2 Threat = new(1700, 2000);

    [TestCase(250, false, true, true)]
    [TestCase(251, false, true, true)]
    [TestCase(252, false, true, true)]
    [TestCase(253, false, true, true)]
    [TestCase(249, true, true, false)]
    [TestCase(249, false, true, false)]
    [TestCase(250, true, true, false)]
    [TestCase(163, false, false, true)]
    public void RecognizeOutdoorBattlegroundsDespiteSharedDungeonOffsets(int region, bool zone, bool inferred, bool allowed) =>
        Assert.That(RvrPartyTactics.Outdoor((ushort)region, zone, inferred), Is.EqualTo(allowed));

    [TestCase(2, 4, 25, true, true)]
    [TestCase(2, 2, 10, false, false)]
    [TestCase(1, 5, 20, false, false)]
    [TestCase(2, 8, 51, false, false)]
    [TestCase(3, 4, 50, true, false)]
    [TestCase(3, 4, 50, false, true)]
    public void OnlyInjuredOutnumberedPartiesMayRun(int allies, int enemies, int health, bool healer, bool expected) =>
        Assert.That(RvrPartyTactics.ShouldWithdraw(allies, enemies, health, healer), Is.EqualTo(expected));

    [Test]
    public void ACompleteRouteGainsDistanceAndStopsTheSearch()
    {
        var mesh = new Mesh();
        Assert.That(RvrPartyTactics.FindEscape(mesh, null, Here, Threat), Is.EqualTo(new Vector3(3500, 2000, 10)));
        Assert.That(mesh.Paths, Is.EqualTo(1));
    }

    [TestCase(PathfindingStatus.PartialPathFound, false, false)]
    [TestCase(PathfindingStatus.NoPathFound, false, false)]
    [TestCase(PathfindingStatus.PathFound, true, false)]
    [TestCase(PathfindingStatus.PathFound, false, true)]
    public void NoOrderForAPartialShortOrUnsafeEscape(PathfindingStatus status, bool bend, bool shortPath)
    {
        var mesh = new Mesh { Status = status, Toward = bend, Short = shortPath };
        Assert.That(RvrPartyTactics.FindEscape(mesh, null, Here, Threat), Is.Null);
        Assert.That(mesh.Paths, Is.InRange(1, 3));
    }

    [Test]
    public void NoArbitraryDirectionWhenSurrounded()
    {
        var mesh = new Mesh();
        Assert.That(RvrPartyTactics.FindEscape(mesh, null, Here, new(Here.X, Here.Y)), Is.Null);
        Assert.That(mesh.Paths, Is.Zero);
    }
}
