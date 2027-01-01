using NUnit.Framework;

namespace DOL.GS.Tests;

/// <summary>Owner 2026-12-31: the pet endurance buff follows the Warrior's Battle Vigor ranks.</summary>
[TestFixture]
public sealed class UT_PetVigor
{
    [TestCase(1, 3)]
    [TestCase(11, 3)]
    [TestCase(12, 4)]
    [TestCase(22, 5)]
    [TestCase(32, 6)]
    [TestCase(41, 6)]
    [TestCase(42, 7)]
    [TestCase(50, 7)]
    public void ValueFollowsTheWarriorSteps(int petLevel, int value)
    {
        Assert.That(GameNPC.PetVigorValue(petLevel), Is.EqualTo(value));
    }
}
