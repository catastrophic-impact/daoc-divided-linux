using System.Collections.Generic;
using System.Numerics;
using NUnit.Framework;

namespace DOL.GS.Tests;

/// <summary>DR-637: solo bots died standing still beside the camp they had just given up, waiting for the next plan.</summary>
[TestFixture]
public sealed class UT_ReplanGuardPolicy
{
    private static AutonomousSoloPackPolicy.Monster At(float x, float y, int aggro = 400) => new(new Vector3(x, y, 0), aggro);

    [Test]
    public void AWaitingBotWatchesNearbyMovementWithoutAcceleratingSafePlansOrSlowingCombat()
    {
        int background = AutonomousFidelityPolicy.IntervalMilliseconds(eAutonomousThinkMode.Planning, eAutonomousFidelity.Efficient, 4500);
        int scan = AutonomousReplanGuardPolicy.ScanMilliseconds + 37;
        Assert.That(background, Is.GreaterThan(AutonomousReplanGuardPolicy.BlockedRetryMilliseconds));
        Assert.That(AutonomousReplanGuardPolicy.WaitInterval(background, scan, 1), Is.EqualTo(scan));
        Assert.That(AutonomousReplanGuardPolicy.WaitInterval(background, scan, AutonomousReplanGuardPolicy.TrailClearance), Is.EqualTo(background));
        Assert.That(AutonomousReplanGuardPolicy.WaitInterval(background, scan, float.MaxValue), Is.EqualTo(background));
        Assert.That(AutonomousReplanGuardPolicy.WaitInterval(500, scan, 1), Is.EqualTo(500));
    }

    [Test]
    public void AMonsterWhoseReachCoversTheBotIsAThreat()
    {
        AutonomousSoloPackPolicy.Monster[] room = [At(500, 0)];
        // 500 away, aggro 400 + outdoor margin 220 = 620: in reach.
        Assert.That(AutonomousReplanGuardPolicy.InReach(Vector3.Zero, room, AutonomousReplanGuardPolicy.OutdoorMargin), Is.True);
        // 700 away: outside outdoors, inside in a dungeon (400 + 470 = 870).
        AutonomousSoloPackPolicy.Monster[] farther = [At(700, 0)];
        Assert.That(AutonomousReplanGuardPolicy.InReach(Vector3.Zero, farther, AutonomousReplanGuardPolicy.Margin(false)), Is.False);
        Assert.That(AutonomousReplanGuardPolicy.InReach(Vector3.Zero, farther, AutonomousReplanGuardPolicy.Margin(true)), Is.True);
        Assert.That(AutonomousReplanGuardPolicy.InReach(Vector3.Zero, [], 470), Is.False);
    }

    [Test]
    public void TheTrailKeepsAPointEverySpacingAndOnlyTheNewest()
    {
        List<Vector3> trail = [];
        ushort region = 0;
        for (int x = 0; x <= 10_000; x += 50)
            AutonomousReplanGuardPolicy.Record(trail, ref region, 249, new Vector3(x, 0, 0));
        Assert.That(trail.Count, Is.EqualTo(AutonomousReplanGuardPolicy.TrailLength));
        Assert.That(trail[^1].X, Is.EqualTo(10_000));
        Assert.That(trail[^1].X - trail[^2].X, Is.EqualTo(AutonomousReplanGuardPolicy.TrailSpacing));
    }

    [Test]
    public void ATeleportOrANewRegionStartsANewTrail()
    {
        List<Vector3> trail = [];
        ushort region = 0;
        AutonomousReplanGuardPolicy.Record(trail, ref region, 249, new Vector3(0, 0, 0));
        AutonomousReplanGuardPolicy.Record(trail, ref region, 249, new Vector3(300, 0, 0));
        // A slow-thinking bot covers a few thousand units between samples: still one trail.
        AutonomousReplanGuardPolicy.Record(trail, ref region, 249, new Vector3(3_300, 0, 0));
        Assert.That(trail.Count, Is.EqualTo(3));
        AutonomousReplanGuardPolicy.Record(trail, ref region, 249, new Vector3(30_000, 0, 0));
        Assert.That(trail, Is.EqualTo(new[] { new Vector3(30_000, 0, 0) }));
        AutonomousReplanGuardPolicy.Record(trail, ref region, 1, new Vector3(30_000, 0, 0));
        Assert.That(trail.Count, Is.EqualTo(1));
        Assert.That(region, Is.EqualTo(1));
    }

    [Test]
    public void TheBotStepsBackToTheNewestTrailPointOutOfReach()
    {
        // Walked in along +X; the room it gave up is ahead at 2,400.
        List<Vector3> trail = [new(0, 0, 0), new(400, 0, 0), new(800, 0, 0), new(1_200, 0, 0), new(1_600, 0, 0)];
        Vector3 here = new(1_800, 0, 0);
        AutonomousSoloPackPolicy.Monster[] room = [At(2_400, 0), At(2_500, 200)];
        int margin = AutonomousReplanGuardPolicy.DungeonMargin;
        Assert.That(AutonomousReplanGuardPolicy.InReach(here, room, margin), Is.True);
        int pick = AutonomousReplanGuardPolicy.PickTrailPoint(trail, here, room, margin);
        // 2,400 - 400 - 470 - 250 = 1,280: the newest point at or before that is 1,200.
        Assert.That(trail[pick], Is.EqualTo(new Vector3(1_200, 0, 0)));
    }

    [Test]
    public void WithNothingClearTheBotTakesTheSafestPointOnlyIfItIsSaferThanWhereItStands()
    {
        List<Vector3> trail = [new(0, 0, 0), new(400, 0, 0)];
        AutonomousSoloPackPolicy.Monster[] around = [At(0, 300, 600), At(600, 300, 600)];
        Vector3 here = new(900, 0, 0);
        int pick = AutonomousReplanGuardPolicy.PickTrailPoint(trail, here, around, 220);
        Assert.That(pick, Is.EqualTo(-1), "both trail points are deeper in reach than the bot");

        Vector3 inside = new(300, 300, 0);
        pick = AutonomousReplanGuardPolicy.PickTrailPoint(trail, inside, around, 220);
        Assert.That(pick, Is.Not.EqualTo(-1));
        Assert.That(AutonomousReplanGuardPolicy.WorstSlack(trail[pick], around, 220),
            Is.GreaterThan(AutonomousReplanGuardPolicy.WorstSlack(inside, around, 220)));
    }

    [Test]
    public void PointsBesideTheBotAreSkipped()
    {
        List<Vector3> trail = [new(-2_000, 0, 0), new(1_950, 0, 0)];
        AutonomousSoloPackPolicy.Monster[] room = [At(2_600, 0)];
        int pick = AutonomousReplanGuardPolicy.PickTrailPoint(trail, new Vector3(2_000, 0, 0), room, 220);
        Assert.That(pick, Is.EqualTo(0));
    }
}
