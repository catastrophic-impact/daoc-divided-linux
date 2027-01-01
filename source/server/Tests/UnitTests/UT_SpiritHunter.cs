using DOL.AI.Brain;
using NUnit.Framework;

namespace DOL.GS.Tests;

[TestFixture]
public sealed class UT_SpiritHunter
{
    [TestCase(false, 200_000, 120_000, true)]
    [TestCase(false, 100_000, 120_000, false)]
    [TestCase(true, 200_000, 0, false)]
    public void TheWolfComesWhenThereIsNoneAndItIsOffCooldown(bool alive, long now, long next, bool due) =>
        Assert.That(SpiritHunterBrain.WolfDue(alive, now, next), Is.EqualTo(due));

    [Test]
    public void TheWolfConsBlueToItsOwner()
    {
        Assert.That(SpiritHunterBrain.WolfLevel(50), Is.EqualTo(45));
        Assert.That(ConLevels.GetConLevel(20, SpiritHunterBrain.WolfLevel(20)), Is.EqualTo(-1));
    }
}
