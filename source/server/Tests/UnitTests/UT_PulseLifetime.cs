using DOL.Database;
using NUnit.Framework;

namespace DOL.GS.Tests;

/// <summary>
/// DR-558: live's Bainshee sight debuffs pulse for 30 s; ours pulsed until the focus was dropped. A pulsing spell with the
/// custom value "PulseLifetime" now stops that many seconds after it was cast.
/// </summary>
[TestFixture]
public sealed class UT_PulseLifetime
{
    private static Spell Pulse(string lifetime = null, int pulse = 1) => new(new DbSpell
    {
        SpellID = 68075, Type = eSpellType.Nearsight.ToString(), Target = "Enemy", Range = 1800, Radius = 200,
        Pulse = pulse, Frequency = 30, Duration = 4, IsFocus = true,
        CustomValues = lifetime == null ? [] : [new DbSpellXCustomValues(68075, EffectService.PulseLifetimeParam, lifetime)],
    }, 30);

    [Test]
    public void SpellWithTheValueIsCappedInSeconds() => Assert.That(EffectService.PulseLifetimeMs(Pulse("30")), Is.EqualTo(30000));

    [Test]
    public void SpellWithoutTheValueIsNotCapped()
    {
        Assert.That(EffectService.PulseLifetimeMs(Pulse()), Is.EqualTo(0));
        Assert.That(EffectService.PulseLifetimeMs(Pulse("0")), Is.EqualTo(0));
        Assert.That(EffectService.PulseLifetimeMs(Pulse("30", pulse: 0)), Is.EqualTo(0), "not a pulsing spell");
        Assert.That(EffectService.PulseLifetimeMs(null), Is.EqualTo(0));
    }

    [TestCase(30000, 1000, 28000, 3000, false, TestName = "The 27 s pulse still fires")]
    [TestCase(30000, 1000, 30950, 3000, true, TestName = "A tick just short of 30 s ends the spell (seen on the sandbox: 29.95 s)")]
    [TestCase(30000, 1000, 31000, 3000, true, TestName = "The 30 s pulse ends the spell")]
    [TestCase(30000, 1000, 40000, 3000, true, TestName = "Later ticks end it too")]
    [TestCase(30000, 1000, 31000, 0, true, TestName = "Unknown pulse length uses the exact mark")]
    [TestCase(0, 1000, 999999, 3000, false, TestName = "No cap never ends a pulse")]
    public void LifetimeOver(int lifetimeMs, long start, long now, int pulseFreqMs, bool over) =>
        Assert.That(EffectService.PulseLifetimeOver(lifetimeMs, start, now, pulseFreqMs), Is.EqualTo(over));
}
