using System.Collections.Generic;
using NUnit.Framework;
using static DOL.GS.BotGroupFinder;

namespace DOL.GS.Tests;

[TestFixture]
public class UT_BotGroupFinder
{
    private sealed record Candidate(eCharacterClass Class);

    private static (eCharacterClass, Need)? Pick(List<HashSet<Need>> members, bool haveSpeed, params eCharacterClass[] free)
    {
        var found = Choose(Missing(members), System.Array.ConvertAll(free, c => new Candidate(c)), c => c.Class, haveSpeed);
        return found is { } f ? (f.Pick.Class, f.Need) : null;
    }

    [Test]
    public void Missing_FollowsTheOwnersOrder()
    {
        Assert.That(Missing([]), Is.EqualTo(new[] { Need.Tank, Need.Healer, Need.Speed, Need.RangedDps, Need.Buffer, Need.CrowdControl, Need.Any }));
        Assert.That(Missing([Covers(eCharacterClass.Warrior), Covers(eCharacterClass.Cleric), Covers(eCharacterClass.Minstrel)]),
            Is.EqualTo(new[] { Need.RangedDps, Need.Buffer, Need.CrowdControl, Need.Any }));
    }

    [Test]
    public void Missing_CountsWhatAMemberWasAskedToDoNow()
    {
        Assert.That(Missing([Covers(eCharacterClass.Cleric, BotPartyRole.Damage)]), Does.Contain(Need.Healer));
        Assert.That(Missing([Covers(eCharacterClass.Mercenary, BotPartyRole.Tank)]), Does.Not.Contain(Need.Tank));
    }

    [Test]
    public void Choose_TakesAMainClassBeforeABackupAndNoSecondSpeed()
    {
        Assert.That(Pick([], false, eCharacterClass.Mercenary, eCharacterClass.Armsman),
            Is.EqualTo((eCharacterClass.Armsman, Need.Tank)));
        Assert.That(Pick([], false, eCharacterClass.Mercenary), Is.EqualTo((eCharacterClass.Mercenary, Need.Tank)));
        Assert.That(Pick([Covers(eCharacterClass.Minstrel)], true, eCharacterClass.Minstrel), Is.Null);
    }

    [Test]
    public void Choose_WantsARealMezzerBeforeMoreDamage()
    {
        List<HashSet<Need>> five = [Covers(eCharacterClass.Warrior), Covers(eCharacterClass.Cleric),
            Covers(eCharacterClass.Minstrel), Covers(eCharacterClass.Wizard), Covers(eCharacterClass.Friar)];
        Assert.That(Pick(five, true, eCharacterClass.Infiltrator, eCharacterClass.Spiritmaster),
            Is.EqualTo((eCharacterClass.Spiritmaster, Need.CrowdControl)));
        Assert.That(Missing([Covers(eCharacterClass.Sorcerer)]), Does.Not.Contain(Need.CrowdControl));
    }

    [Test]
    public void Choose_FallsBackToTheNextBestJob()
    {
        Assert.That(Pick([], false, eCharacterClass.Wizard), Is.EqualTo((eCharacterClass.Wizard, Need.RangedDps)));
        Assert.That(Pick([], false, eCharacterClass.Infiltrator), Is.EqualTo((eCharacterClass.Infiltrator, Need.Any)));
    }
}
