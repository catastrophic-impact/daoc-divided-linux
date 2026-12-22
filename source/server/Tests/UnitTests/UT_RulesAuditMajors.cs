using System.Linq;
using System.Reflection;
using DOL.GS;
using DOL.GS.Effects;
using DOL.GS.PropertyCalc;
using DOL.GS.ServerProperties;
using NUnit.Framework;

namespace DOL.UnitTests;

/// <summary>Rules from the official patch notes that the 2026-11-08 game-rules audit found missing (DR-184, 189, 190).</summary>
[TestFixture]
public class UT_RulesAuditMajors
{
    // DR-189 / DR-648: the pure tanks' magic resistance from 41 to 50 is Memories of War alone (UT_SiegeDefense);
    // the separate class-based 15% absorption counted the same 1.81 rule twice and was removed.
    [Test]
    public void NoClassBasedMagicAbsorptionIsLeft()
    {
        Assert.That(typeof(MagicAbsorptionCalculator).Assembly.GetTypes().Any(type => type.Name == "TankMagicResistance"), Is.False);
    }

    [Test]
    public void BlockCapBetweenPlayersDefaultsToSixtyPercent()
    {
        FieldInfo field = typeof(Properties).GetField(nameof(Properties.BLOCK_CAP));
        ServerPropertyAttribute attribute = field.GetCustomAttribute<ServerPropertyAttribute>();
        Assert.That(System.Convert.ToDouble(attribute.DefaultValue), Is.EqualTo(0.60).Within(0.0001));
    }

    [Test]
    public void StatDebuffsNoLongerCarryASpellIdInterruptList()
    {
        Assert.That(typeof(StatDebuffECSEffect).GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
            .Any(method => method.Name == "TryDebuffInterrupt"), Is.False,
            "live: Reaver pulsing debuffs (1.72) and Bonedancer instant body debuffs (1.87) do not interrupt");
    }
}
