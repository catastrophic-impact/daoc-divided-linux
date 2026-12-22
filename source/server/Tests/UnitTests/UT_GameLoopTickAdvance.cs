using NUnit.Framework;

namespace DOL.GS.Tests;

/// <summary>
/// DR-526: the game clock moved one tick length per tick whatever the tick really took, so a server whose ticks overran
/// (4,500 bots: 3.0 s pulses arrived 3.75 s apart) ran in slow motion. Dropped frames now still count as game time, up to a cap.
/// </summary>
[TestFixture]
public sealed class UT_GameLoopTickAdvance
{
    private const double Tick = 1000.0 / 30;

    [Test]
    public void TickOnScheduleMovesOneTickLength() =>
        Assert.That(GameLoopTickPacer.TickAdvanceMs(Tick, 0, 500), Is.EqualTo(Tick));

    [Test]
    public void DroppedFramesStillCountAsGameTime() =>
        Assert.That(GameLoopTickPacer.TickAdvanceMs(Tick, 80, 500), Is.EqualTo(Tick + 80).Within(0.0001));

    [Test]
    public void LongStallIsCapped() =>
        Assert.That(GameLoopTickPacer.TickAdvanceMs(Tick, 4000, 500), Is.EqualTo(500));

    [TestCase(0)]
    [TestCase(20)]
    [TestCase(-1)]
    public void CapAtOrUnderOneTickKeepsTheFixedStepClock(double cap) =>
        Assert.That(GameLoopTickPacer.TickAdvanceMs(Tick, 80, cap), Is.EqualTo(Tick));

    [Test]
    public void ClockNeverMovesLessThanOneTick() =>
        Assert.That(GameLoopTickPacer.TickAdvanceMs(Tick, -5, 500), Is.EqualTo(Tick));
}
