using System.Numerics;
using NUnit.Framework;

namespace DOL.GS.Tests;

/// <summary>DR-626: solo DF bots died walking into their camp room and waking 2-8 monsters (sandbox botai 2026-12-04).</summary>
[TestFixture]
public sealed class UT_SoloPackPolicy
{
    private static AutonomousSoloPackPolicy.Monster At(float x, float y, int aggro = 400, float z = 0) =>
        new(new Vector3(x, y, z), aggro);

    [Test]
    public void AMeleeBotCountsEveryMonsterWhoseReachCoversTheWayToItsTarget()
    {
        // A familiar room: target at 2,000; four others stand within 300 of it.
        Vector3 bot = new(0, 0, 0), target = new(2_000, 0, 0);
        AutonomousSoloPackPolicy.Monster[] room = [At(2_200, 100), At(2_100, -200), At(1_900, 250), At(2_300, 0)];
        Vector3 engage = AutonomousSoloPackPolicy.EngagePoint(bot, target, 0);
        Assert.That(engage, Is.EqualTo(target));
        Assert.That(AutonomousSoloPackPolicy.AddsOnApproach(bot, engage, room), Is.EqualTo(4));
    }

    [Test]
    public void ARangedBotInReachPullsFromWhereItStandsAndBringsOnlyItsTarget()
    {
        Vector3 bot = new(1_100, 0, 0), target = new(2_000, 0, 0);
        AutonomousSoloPackPolicy.Monster[] room = [At(2_200, 100), At(2_100, -200), At(1_900, 250), At(2_300, 0)];
        Vector3 engage = AutonomousSoloPackPolicy.EngagePoint(bot, target, AutonomousSoloPackPolicy.RangedPullDistance);
        Assert.That(engage, Is.EqualTo(bot));
        Assert.That(AutonomousSoloPackPolicy.AddsOnApproach(bot, engage, room), Is.EqualTo(0));
    }

    [Test]
    public void ARangedBotOutOfReachWalksOnlyUntilItIsInReach()
    {
        Vector3 bot = new(0, 0, 0), target = new(3_000, 0, 0);
        Vector3 engage = AutonomousSoloPackPolicy.EngagePoint(bot, target, 1_000);
        Assert.That(engage.X, Is.EqualTo(2_000).Within(0.5));
        // A monster beside the target is not woken; one at 1,500 on the way is.
        AutonomousSoloPackPolicy.Monster[] others = [At(3_200, 0), At(1_500, 300)];
        Assert.That(AutonomousSoloPackPolicy.AddsOnApproach(bot, engage, others), Is.EqualTo(1));
    }

    [Test]
    public void AnotherFloorDoesNotCount()
    {
        Vector3 bot = new(0, 0, 0), target = new(1_000, 0, 0);
        AutonomousSoloPackPolicy.Monster[] others = [At(1_000, 100, z: 400)];
        Assert.That(AutonomousSoloPackPolicy.AddsOnApproach(bot, target, others), Is.EqualTo(0));
    }

    [Test]
    public void AMonsterWithoutAggroNeverCounts()
    {
        Vector3 bot = new(0, 0, 0), target = new(1_000, 0, 0);
        Assert.That(AutonomousSoloPackPolicy.AddsOnApproach(bot, target, [At(1_000, 50, aggro: 0)]), Is.EqualTo(0));
    }

    [Test]
    public void PetClassesAndSelfHealersAcceptOneAddEveryoneElseNone()
    {
        Assert.That(AutonomousSoloPackPolicy.AllowedAdds(25, petClass: true, selfHealer: false), Is.EqualTo(1));
        Assert.That(AutonomousSoloPackPolicy.AllowedAdds(35, petClass: false, selfHealer: true), Is.EqualTo(1));
        Assert.That(AutonomousSoloPackPolicy.AllowedAdds(25, petClass: false, selfHealer: true), Is.EqualTo(0));
        Assert.That(AutonomousSoloPackPolicy.AllowedAdds(50, petClass: false, selfHealer: false), Is.EqualTo(0));
    }

    [Test]
    public void OnlySoloBotsInDungeonsUseTheRule()
    {
        Assert.That(AutonomousSoloPackPolicy.Applies(solo: true, dungeon: true), Is.True);
        Assert.That(AutonomousSoloPackPolicy.Applies(solo: false, dungeon: true), Is.False);
        Assert.That(AutonomousSoloPackPolicy.Applies(solo: true, dungeon: false), Is.False);
    }

    [Test]
    public void TheApproachPullsRestsOrGivesTheCampUp()
    {
        // Level 21 on a familiar camp: a blue alone is pulled, after a rest if hurt.
        Assert.That(AutonomousSoloPackPolicy.DecideApproach(ConColor.BLUE, ConColor.BLUE, 0, 0, true), Is.EqualTo(SoloApproachAction.Pull));
        Assert.That(AutonomousSoloPackPolicy.DecideApproach(ConColor.BLUE, ConColor.BLUE, 0, 0, false), Is.EqualTo(SoloApproachAction.Rest));
        // A yellow in the way is still pulled (as the corridor scan does).
        Assert.That(AutonomousSoloPackPolicy.DecideApproach(ConColor.YELLOW, ConColor.BLUE, 0, 0, true), Is.EqualTo(SoloApproachAction.Pull));
        // The botai deaths: orange-purple familiars, and packs of five to eight.
        Assert.That(AutonomousSoloPackPolicy.DecideApproach(ConColor.ORANGE, ConColor.BLUE, 0, 0, true), Is.EqualTo(SoloApproachAction.SkipCamp));
        Assert.That(AutonomousSoloPackPolicy.DecideApproach(ConColor.PURPLE, ConColor.BLUE, 0, 1, true), Is.EqualTo(SoloApproachAction.SkipCamp));
        Assert.That(AutonomousSoloPackPolicy.DecideApproach(ConColor.BLUE, ConColor.BLUE, 4, 1, true), Is.EqualTo(SoloApproachAction.SkipCamp));
        Assert.That(AutonomousSoloPackPolicy.DecideApproach(ConColor.BLUE, ConColor.BLUE, 1, 1, true), Is.EqualTo(SoloApproachAction.Pull));
        // A bot whose con lessons allow orange (level 45+ solo) may pull a lone orange.
        Assert.That(AutonomousSoloPackPolicy.DecideApproach(ConColor.ORANGE, ConColor.ORANGE, 0, 0, true), Is.EqualTo(SoloApproachAction.Pull));
    }

    [Test]
    public void OnTheWayOutABotPullsWhatItCanTakeRestedAndWalksPastTheRest()
    {
        // Sandbox dfsolo run 1: level 47-50 bots died to cambions (orange) walking out hurt.
        Assert.That(AutonomousSoloPackPolicy.DecideExit(ConColor.ORANGE, 0, 0, true), Is.EqualTo(SoloApproachAction.Pull));
        Assert.That(AutonomousSoloPackPolicy.DecideExit(ConColor.ORANGE, 1, 0, false), Is.EqualTo(SoloApproachAction.Rest));
        Assert.That(AutonomousSoloPackPolicy.DecideExit(ConColor.RED, 0, 0, true), Is.EqualTo(SoloApproachAction.WalkOn));
        Assert.That(AutonomousSoloPackPolicy.DecideExit(ConColor.YELLOW, 3, 1, true), Is.EqualTo(SoloApproachAction.WalkOn));
        // Never a camp to give up on the way out.
        Assert.That(AutonomousSoloPackPolicy.DecideExit(ConColor.PURPLE, 9, 0, true), Is.Not.EqualTo(SoloApproachAction.SkipCamp));
    }

    [Test]
    public void AddsAreCountedWithTheNarrowMarginNotTheStopMargin()
    {
        // A neighbour 550 from the target with aggro 400: outside 400+80, inside 400+220.
        Vector3 bot = new(0, 0, 0), target = new(1_000, 0, 0);
        Assert.That(AutonomousSoloPackPolicy.CountMargin, Is.LessThan(AutonomousSoloPackPolicy.Margin));
        Assert.That(AutonomousSoloPackPolicy.AddsOnApproach(bot, target, [At(1_550, 0)]), Is.EqualTo(0));
        Assert.That(AutonomousSoloPackPolicy.AddsOnApproach(bot, target, [At(1_450, 0)]), Is.EqualTo(1));
    }

    [Test]
    public void ACampIsTooDenseOnlyAfterAWhileWithNothingPullable()
    {
        long now = 100_000;
        Assert.That(AutonomousSoloPackPolicy.CampTooDense(3, 0, now - 13_000, now), Is.True);
        Assert.That(AutonomousSoloPackPolicy.CampTooDense(3, 0, now - 5_000, now), Is.False);
        Assert.That(AutonomousSoloPackPolicy.CampTooDense(3, 1, now - 60_000, now), Is.False);
        Assert.That(AutonomousSoloPackPolicy.CampTooDense(0, 0, now - 60_000, now), Is.False);
    }

    [Test]
    public void AFightingRetreatNeedsAddsAnotherComingAndHealthLeft()
    {
        Assert.That(AutonomousSoloPackPolicy.ShouldFightingRetreat(2, 1, 80), Is.True);
        Assert.That(AutonomousSoloPackPolicy.ShouldFightingRetreat(1, 3, 80), Is.False);
        Assert.That(AutonomousSoloPackPolicy.ShouldFightingRetreat(3, 0, 80), Is.False);
        // Below 45% the ordinary break-off runs instead.
        Assert.That(AutonomousSoloPackPolicy.ShouldFightingRetreat(3, 2, 30), Is.False);
    }
}
