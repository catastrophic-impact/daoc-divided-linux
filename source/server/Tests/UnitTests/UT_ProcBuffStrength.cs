using DOL.Database;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests;

/// <summary>daoc-divided-linux: competing proc buffs are ranked by what they trigger, not by spell ID.</summary>
[TestFixture]
public class UT_ProcBuffStrength
{
    private static Spell Triggered(int id, double value, double damage = 0) =>
        new(new DbSpell { SpellID = id, Value = value, Damage = damage, Type = "CombatSpeedBuff", Target = "Self" }, 50);

    [Test]
    public void StrengthThenDamageDecides_NotTheId()
    {
        Spell strong = Triggered(31148, 25), weak = Triggered(33509, 11);
        Assert.That(ProcECSGameEffect.Stronger(strong, 1, weak, 1), Is.True);
        Assert.That(ProcECSGameEffect.Stronger(weak, 1, strong, 1), Is.False);
        Assert.That(ProcECSGameEffect.Stronger(Triggered(1, 0, 90), 1, Triggered(2, 0, 40), 1), Is.True);
        Assert.That(ProcECSGameEffect.Stronger(Triggered(2, 0, 40), 1, Triggered(1, 0, 90), 1), Is.False);
    }
}
