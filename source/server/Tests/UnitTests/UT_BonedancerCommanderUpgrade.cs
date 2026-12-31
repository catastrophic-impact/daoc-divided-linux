using NUnit.Framework;
using static DOL.GS.CommanderPet;

namespace DOL.GS.Tests;

/// <summary>
/// Night 2026-11-04: seven level 50 Bonedancers froze in Jordheim all night. Summon Dread Lord (level 50, template 52)
/// summons a DreadCommander (rank 45), and 45 &lt; 50 made the bot replace its commander on every think.
/// </summary>
[TestFixture]
public sealed class UT_BonedancerCommanderUpgrade
{
    [Test]
    public void ADreadCommanderIsNotReplacedByTheLevel50DreadLordSpell()
    {
        Assert.That(AutonomousPetSupport.CommanderNeedsUpgrade(eCommanderType.DreadCommander, 52, 50), Is.False);
        Assert.That(AutonomousPetSupport.CommanderNeedsUpgrade(eCommanderType.DreadCommander, 52, 40), Is.False);
    }

    [Test]
    public void ALowerTierIsStillReplaced()
    {
        Assert.That(AutonomousPetSupport.CommanderNeedsUpgrade(eCommanderType.ReturnedCommander, 50, 15), Is.True);
        Assert.That(AutonomousPetSupport.CommanderNeedsUpgrade(eCommanderType.BoneCommander, 52, 40), Is.True);
        Assert.That(AutonomousPetSupport.CommanderNeedsUpgrade(eCommanderType.SkeletalCommander, 50, 22), Is.False);
    }

    [Test]
    public void AnUnknownCommanderIsNeverReplacedInALoop()
    {
        Assert.That(AutonomousPetSupport.CommanderNeedsUpgrade(eCommanderType.Unknown, 52, 50), Is.False);
    }

    // DR-097 (2026-11-08): the Dread spells now summon their own templates.
    [Test]
    public void TheDreadLordOutranksTheDreadCommanderOnce()
    {
        Assert.That(AutonomousPetSupport.CommanderNeedsUpgrade(eCommanderType.DreadCommander, AutonomousPetSupport.DreadLordTemplateId, 50), Is.True);
        Assert.That(AutonomousPetSupport.CommanderNeedsUpgrade(eCommanderType.DreadLord, AutonomousPetSupport.DreadLordTemplateId, 50), Is.False);
    }

    [Test]
    public void TheDreadGuardianAndLichRankWithTheDreadCommander()
    {
        foreach (int template in new[] { 211, 212, 213 })
        {
            Assert.That(AutonomousPetSupport.CommanderNeedsUpgrade(eCommanderType.DreadCommander, template, 40), Is.False, $"template {template}");
            Assert.That(AutonomousPetSupport.CommanderNeedsUpgrade(eCommanderType.BoneCommander, template, 40), Is.True, $"template {template}");
            Assert.That(AutonomousPetSupport.CommanderNeedsUpgrade(eCommanderType.DreadLich, template, 40), Is.False, $"template {template}");
        }
    }

    // Owner 2026-12-30: three subpets at 82% of the caster's level (cap 45), as live.
    [TestCase(30, 75)]
    [TestCase(45, 108)]
    [TestCase(50, 123)]
    [TestCase(0, 75)]
    public void TheBudgetHoldsThreeSubpets(int level, int budget)
    {
        Assert.That(AutonomousPetSupport.BonedancerMinionLevelBudget(level), Is.EqualTo(budget));
        Assert.That(budget, Is.GreaterThanOrEqualTo(3 * System.Math.Min(45, level * 82 / 100)));
    }

    [TestCase(5, "5c")]
    [TestCase(8_000, "80s")]
    [TestCase(125_000, "12g 50s")]
    [TestCase(12_000_000, "1p 200g")]
    public void ListingPricesReadAsPlayersTypeThem(long copper, string text) =>
        Assert.That(AutonomousBotChatCoordinator.ShortPrice(copper), Is.EqualTo(text));

    [TestCase(1, 1)]
    [TestCase(29, 1)]
    [TestCase(30, 2)]
    [TestCase(44, 2)]
    [TestCase(45, 3)]
    public void SubpetSlotsOpenWithTheCommandersLevel(int level, int slots) =>
        Assert.That(AutonomousPetSupport.BonedancerSubPetSlots(level), Is.EqualTo(slots));
}
