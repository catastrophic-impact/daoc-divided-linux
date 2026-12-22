using System;
using NUnit.Framework;
using Choice = DOL.GS.RvrPartyChoice;
using Candidate = DOL.GS.RvrPartyChoice.Candidate;
using Traits = DOL.GS.RvrPartyChoice.Traits;

namespace DOL.UnitTests;

[TestFixture]
public class UT_RvrPartyChoice
{
    [Test]
    public void EmptyOrInvalidContactsGiveNoRecommendation()
    {
        Assert.That(Choice.Focus([]), Is.EqualTo(-1));
        Assert.That(Choice.Opener([], -1), Is.EqualTo(-1));
        Candidate[] invalid =
        [
            default, new(0, 100, 100), new(1, -1, 100), new(2, 100, 0), new(3, 100, 101),
            new(4, 100, 100, AlliesOn: -1), new(5, 100, 100, Reports: 0),
        ];
        Assert.That(Choice.Focus(invalid), Is.EqualTo(-1));
        Assert.That(Choice.Opener(invalid, 0), Is.EqualTo(-1));
    }

    [Test]
    public void ActiveControlOrReservationsAreRespectedEvenWhenEveryTargetIsHeld()
    {
        Candidate held = new(1, 10, 5, Traits.Held | Traits.Priority | Traits.SelfDefense | Traits.CanControl, 6);
        Candidate free = new(2, 1_200, 100, Traits.CanControl);
        Assert.That(Choice.Focus([held]), Is.EqualTo(-1));
        Assert.That(Choice.Focus([held, free]), Is.EqualTo(1));
        Assert.That(Choice.Opener([held, free], 1), Is.EqualTo(-1));
        Assert.That(Choice.Opener([held, free], 0), Is.EqualTo(-1), "stale focus");
    }

    [Test]
    public void ExistingPrioritiesAndUrgentDefenseOutrankAnEasyKill()
    {
        Candidate easy = new(1, 20, 2, Traits.Caster | Traits.Casting | Traits.TargetsParty, 7, 8);
        Candidate healerThreat = new(2, 800, 100, Traits.ThreatensHealer);
        Candidate immediate = new(3, 500, 100, Traits.SelfDefense);
        Candidate priority = new(4, 900, 100, Traits.Priority);
        Assert.That(Choice.Focus([easy, healerThreat]), Is.EqualTo(1));
        Assert.That(Choice.Focus([healerThreat, immediate, easy]), Is.EqualTo(1));
        Assert.That(Choice.Focus([immediate, easy, priority, healerThreat]), Is.EqualTo(2));
    }

    [Test]
    public void JoinThePartyWithinCallRangeBeforeStartingAnotherFight()
    {
        Candidate distant = new(1, Choice.CallRadius + 1, 20, Traits.Caster, 4);
        Candidate fighting = new(2, Choice.CallRadius, 100, AlliesOn: 1);
        Candidate near = new(3, 50, 20, Traits.Caster, Reports: 7);
        Assert.That(Choice.Focus([distant, fighting, near]), Is.EqualTo(1));
        Assert.That(Choice.Focus([distant with { Distance = Choice.CallRadius }, fighting, near]), Is.EqualTo(0));
        Assert.That(Choice.Focus([distant]), Is.EqualTo(0), "the caller has already checked visibility and legality");
    }

    [Test]
    public void CastersThenHealersArePreferredForFocusAndWoundsAndActivePressureMatter()
    {
        Candidate plain = new(10, 500, 100);
        Candidate healer = new(20, 500, 100, Traits.Healer);
        Candidate caster = new(30, 500, 100, Traits.Caster);
        Assert.That(Choice.Focus([plain, healer]), Is.EqualTo(1));
        Assert.That(Choice.Focus([plain, healer, caster]), Is.EqualTo(2));
        Assert.That(Choice.Focus([caster, healer with { HealthPercent = 10 }]), Is.EqualTo(1));
        Assert.That(Choice.Focus([plain, plain with { Key = 40, Flags = Traits.Casting }]), Is.EqualTo(1));
        Assert.That(Choice.Focus([plain, plain with { Key = 40, Flags = Traits.TargetsParty }]), Is.EqualTo(1));
    }

    [Test]
    public void TiesUseIndependentSightingsThenDistanceThenStableKey()
    {
        Candidate seen = new(30, 800, 100, Reports: 3);
        Candidate closer = new(20, 500, 100, Reports: 2);
        Candidate lowerKey = new(10, 500, 100, Reports: 2);
        Assert.That(Choice.Focus([seen, closer, lowerKey]), Is.EqualTo(0));
        Assert.That(Choice.Focus([seen with { Reports = 2 }, closer]), Is.EqualTo(1));
        Assert.That(Choice.Focus([closer, lowerKey]), Is.EqualTo(1));
        Assert.That(Choice.Focus([lowerKey, closer]), Is.EqualTo(0));
    }

    [Test]
    public void OpenerSkipsTheWholeFocusKeyAndAnythingAtRiskOfBreaking()
    {
        Candidate focus = new(1, 200, 100, Traits.CanControl | Traits.Caster);
        Candidate other = new(2, 400, 100, Traits.Healer | Traits.CanControl);
        Candidate[] contacts =
        [
            focus, focus with { Flags = Traits.CanControl | Traits.Healer },
            other with { Flags = Traits.CanControl | Traits.UnderFire },
            other with { Key = 3, AlliesOn = 1 }, other with { Key = 4, Flags = Traits.Healer },
            other with { Key = 5, Flags = Traits.CanControl | Traits.Held },
        ];
        Assert.That(Choice.Opener(contacts, 0), Is.EqualTo(-1));
        Assert.That(Choice.Opener([focus, other], -1), Is.EqualTo(-1));
        Assert.That(Choice.Opener([focus, other], 2), Is.EqualTo(-1));
        Assert.That(Choice.Opener([focus, other], 0), Is.EqualTo(1));
    }

    [Test]
    public void ControlProtectsOurHealerThenFavoursTheirHealer()
    {
        Candidate focus = new(1, 200, 100, Traits.Priority);
        Candidate caster = new(2, 400, 100, Traits.Caster | Traits.CanControl);
        Candidate healer = new(3, 400, 100, Traits.Healer | Traits.CanControl);
        Candidate threat = new(4, 800, 100, Traits.ThreatensHealer | Traits.CanControl);
        Assert.That(Choice.Opener([focus, caster, healer], 0), Is.EqualTo(2));
        Assert.That(Choice.Opener([focus, caster, healer, threat], 0), Is.EqualTo(3));
    }

    [Test]
    public void ControlUsesSightingsToBreakRoleTiesButNeverToOverrideActiveDamage()
    {
        Candidate focus = new(1, 100, 100);
        Candidate close = new(2, 200, 100, Traits.Healer | Traits.CanControl);
        Candidate seen = new(3, 900, 100, Traits.Healer | Traits.CanControl, Reports: 4);
        Assert.That(Choice.Opener([focus, close, seen], 0), Is.EqualTo(2));
        Assert.That(Choice.Opener([focus, close, seen with { Flags = seen.Flags | Traits.UnderFire }], 0), Is.EqualTo(1));
    }

    [Test]
    public void SameReportsInDifferentOrdersReturnTheSamePairOfKeysWithoutChangingTheSnapshot()
    {
        Span<Candidate> contacts = stackalloc Candidate[]
        {
            new(7, 900, 100, Traits.Caster | Traits.CanControl),
            new(2, 900, 100, Traits.Caster | Traits.CanControl),
            new(5, 900, 100, Traits.Healer | Traits.CanControl),
            new(4, 900, 100, Traits.Healer | Traits.CanControl),
        };
        for (int i = 0; i < 2; ++i)
        {
            int focus = Choice.Focus(contacts);
            int control = Choice.Opener(contacts, focus);
            Assert.That(contacts[focus].Key, Is.EqualTo(2));
            Assert.That(contacts[control].Key, Is.EqualTo(4));
            Assert.That(contacts[0].Key, Is.EqualTo(i == 0 ? 7 : 4));
            contacts.Reverse();
        }
    }

    [TestCase(8, 8, 30, false, false)]
    [TestCase(8, 9, 100, true, false)]
    [TestCase(8, 18, 100, true, false)]
    [TestCase(8, 19, 100, true, true)]
    [TestCase(3, 7, 100, true, false)] // exactly 30% remains in the fight
    [TestCase(3, 4, 50, false, true)]
    [TestCase(3, 4, 50, true, false)]
    [TestCase(3, 4, 100, false, false)]
    [TestCase(0, 8, 50, false, false)]
    [TestCase(3, 0, 50, false, false)]
    [TestCase(3, 12, 0, false, false)]
    [TestCase(3, 12, 101, false, false)]
    public void RetreatIsReservedForAnOutmatchedUncommittedParty(int allies, int enemies, int health, bool healer, bool retreat)
    {
        Assert.That(Choice.Disengage(allies, enemies, health, healer), Is.EqualTo(retreat));
        Assert.That(Choice.Disengage(allies, enemies, health, healer, committed: true), Is.False);
    }
}
