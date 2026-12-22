using System.Numerics;
using DOL.GS;
using NUnit.Framework;
using Route = DOL.GS.RealmRaidDungeonRoute;
using Policy = DOL.GS.RealmRaidRecruitmentPolicy;
using Raid = DOL.GS.AutonomousRealmRaid;

namespace DOL.UnitTests;

/// <summary>Living Server #843, #411, #852 and #1114 adapted to the DR routes and formation tests.</summary>
[TestFixture]
public sealed class UT_RealmRaidCoordination
{
    private const long Minute = 60_000;

    [TestCase(0, 0)]
    [TestCase(8, 8)]
    [TestCase(50, 45)]
    [TestCase(51, 46)]
    [TestCase(70, 63)]
    public void ShortMusterRequiresNinetyPercentRoundedUp(int required, int minimum) =>
        Assert.That(Route.ShortMusterFloor(required), Is.EqualTo(minimum));

    [Test]
    public void KrondonStartsAfterTenMinutesNearTheReducedTargetInsteadOfSkippingTheBoss()
    {
        var progress = new Route.MusterProgress();
        var muster = new Route.ShortMuster();
        // 101 living, 48 present by minute 5. The normal target falls from 70 to 50 at minute 20.
        // A plain progress timeout would skip the encounter at minute 25.
        for (int minute = 0; minute <= 30; minute++)
        {
            long now = minute * Minute;
            int needed = Route.FinalMusterNeeded(101, now);
            int present = minute < 5 ? minute * 9 : 48;
            var decision = muster.Observe(progress, present, needed, now, false);
            Assert.That(decision.SetAside, Is.False);
            Assert.That(decision.StartShort, Is.EqualTo(minute == 30));
        }
        Assert.That(muster.Since, Is.EqualTo(20 * Minute));
    }

    [Test]
    public void LosingTheFloorFillingTheMusterOrChangingTargetsRestartsTheWait()
    {
        var progress = new Route.MusterProgress();
        var muster = new Route.ShortMuster();
        bool Start(int n, long minute) => muster.Observe(progress, n, 50, minute * Minute, false).StartShort;
        Assert.That(Start(45, 0), Is.False);
        Assert.That(Start(44, 6), Is.False);
        Assert.That(Start(46, 7), Is.False);
        Assert.That(Start(49, 16), Is.False);
        Assert.That(Start(49, 17), Is.True);
        Assert.That(Start(50, 18), Is.False);
        Assert.That(muster.Since, Is.Null);
        Assert.That(Start(45, 19), Is.False);
        muster.Reset();
        Assert.That(Start(45, 29), Is.False);
    }

    [TestCase(44, false)]
    [TestCase(49, true)]
    public void BelowTheFloorOrAfterAWipeTheOrdinaryStallStillApplies(int present, bool regroup)
    {
        var progress = new Route.MusterProgress();
        var muster = new Route.ShortMuster();
        for (long now = 0; now <= Route.MusterStalledMilliseconds; now += Minute)
        {
            var decision = muster.Observe(progress, present, 50, now, regroup);
            Assert.That(decision.StartShort, Is.False);
            Assert.That(decision.SetAside, Is.EqualTo(now == Route.MusterStalledMilliseconds));
        }
    }

    [Test]
    public void BriefDetourKeepsTheMusterRecordButAWholeStallWindowMakesItStale()
    {
        var progress = new Route.MusterProgress();
        progress.Observe(43, 50, 0);
        Assert.That(progress.StaleAt(5 * Minute), Is.False);
        progress.Observe(40, 50, 5 * Minute);
        Assert.That(progress.BestSince, Is.Zero);
        Assert.That(progress.StaleAt(25 * Minute - 1), Is.False);
        Assert.That(progress.StaleAt(25 * Minute), Is.True);
    }

    [Test]
    public void OnlyAHoldingRaidCallsAQueuedPartyInFromTwoThousandUnits()
    {
        Assert.That(Raid.QueuedHoldApproachDistance, Is.LessThan(Route.FinalMusterRadius));
        Assert.That(Raid.QueuedWalksToFront(1_200, true), Is.False);
        Assert.That(Raid.QueuedWalksToFront(2_000, true), Is.True);
        Assert.That(Raid.QueuedWalksToFront(2_000, false), Is.False);
        Assert.That(Raid.QueuedWalksToFront(2_501, false), Is.True);
    }

    [Test]
    public void RetryPullAndItsOwnLowExtendTheClockOnlyOncePerWipe()
    {
        var before = new Policy.ProgressWatch(3, 0, 0, "Nosdoden", 20, false);
        var wipe = Policy.WatchStep(before, 3, 1, 0, before.Target, 20);
        Assert.That(wipe.Progress, Is.True);
        var healed = Policy.WatchStep(wipe.Next, 3, 1, 0, before.Target, 100);
        Assert.That(healed.LowReset, Is.True);
        Assert.That(healed.Progress, Is.False, "Healing alone buys no time.");
        var retry = Policy.WatchStep(healed.Next, 3, 1, 1, before.Target, 100);
        Assert.That(retry.Progress, Is.True);
        Assert.That(Policy.WatchStep(retry.Next, 3, 1, 1, before.Target, 100).Progress, Is.False);
        var damaged = Policy.WatchStep(retry.Next, 3, 1, 1, before.Target, 90);
        Assert.That(damaged.Progress, Is.True);
        var healedAgain = Policy.WatchStep(damaged.Next, 3, 1, 1, before.Target, 100);
        Assert.That(healedAgain.LowReset, Is.False);
        Assert.That(healedAgain.Next.Lowest, Is.EqualTo(90));
        Assert.That(Policy.WatchStep(healedAgain.Next, 3, 1, 1, before.Target, 90).Progress, Is.False);
    }

    [Test]
    public void APartialHealCannotEraseALowAndAnotherBossDoesNotInheritTheReset()
    {
        var before = new Policy.ProgressWatch(3, 1, 0, "Aidon", 30, true);
        var partial = Policy.WatchStep(before, 3, 1, 0, "Aidon", 94);
        Assert.That(partial.Next.Lowest, Is.EqualTo(30));
        Assert.That(partial.Next.LowRearmed, Is.True);
        var changed = Policy.WatchStep(partial.Next, 3, 1, 0, "Roesia", 100);
        Assert.That(changed.Next.LowRearmed, Is.False);
        Assert.That(changed.Progress, Is.False);
    }

    [Test]
    public void TheFormationSkipsAnUnsafePostAndUsesAnotherReachableFloorPoint()
    {
        var mesh = new UT_RealmRaidFormation.Mesh();
        Vector3 center = new(20_000, 20_000, 1_000);
        var guard = new Route.PostGuard([new("Resting boss", center, 160)], []);
        Assert.That(RealmRaidFormation.TryResolve(mesh, UT_RealmRaidFormation.Zone(), center, 0, [],
            out Vector3 post, out bool dangerOnly, guard), Is.True);
        Assert.That(post, Is.Not.EqualTo(center));
        Assert.That(guard.Refuses(post), Is.False);
        Assert.That(dangerOnly, Is.False);
        Assert.That(mesh.Samples, Is.EqualTo(2));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void UnsafeSharedPostsAreRejectedInOneSearchAndARealWallIsStillAWall(bool connected)
    {
        var mesh = new UT_RealmRaidFormation.Mesh { Visible = connected };
        Vector3 center = new(20_000, 20_000, 1_000);
        var guard = new Route.PostGuard([new("Resting boss", center, 1_500)], []);
        Assert.That(RealmRaidFormation.TryResolve(mesh, UT_RealmRaidFormation.Zone(), center, 1, [center],
            out _, out bool dangerOnly, guard), Is.False);
        Assert.That(dangerOnly, Is.EqualTo(connected));
        Assert.That(mesh.Samples, Is.EqualTo(22));
    }

    [Test]
    public void ARegroupPostMustRespectBothTheAggroMarginAndTheSpawnBound()
    {
        var guard = new Route.PostGuard([new("Neighbour", new(1_400, 0, 0), 900)], [new("Conservator", default, 500)]);
        Assert.That(guard.Refuses(new(500, 0, 0)), Is.False);
        Assert.That(guard.Refuses(new(-501, 0, 0)), Is.True);
        Assert.That(guard.Refuses(new(900, 0, 0)), Is.True);
    }

    [TestCase(false, long.MaxValue, -1)]
    [TestCase(true, 600_000L, -1)]
    [TestCase(false, 600_000L, 500_000)]
    [TestCase(false, 50_000L, 0)]
    public void OnlyTimedStagingPublishesAFiniteClock(bool forced, long deadline, long expected) =>
        Assert.That(Raid.PublishedRemaining(forced, deadline, 100_000), Is.EqualTo(expected));
}
