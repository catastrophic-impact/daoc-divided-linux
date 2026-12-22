using System.Collections.Generic;
using DOL.Database;
using DOL.GS;
using DOL.GS.Spells;
using DOL.UnitTests;
using NUnit.Framework;

namespace DOL.GS.Tests;

/// <summary>
/// DR-619: live's ground-target "storm" nukes (Wizard Earth Eddies line, Eldritch Spheres, Runemaster Marks) blow shortly
/// after the cast ends (owner pick 2026-12-05: 550 ms); ours hit at once. A ground-target damage spell with the custom value
/// "ImpactDelayMs" now hits that long after the cast, on the spot the ground target had when the cast ended. The blast is
/// cancelled if the caster dies, leaves the world or changes region during the delay.
/// </summary>
[TestFixture, NonParallelizable]
public sealed class UT_GroundImpactDelay
{
    private ModernRaTestScope _scope;
    private readonly List<ECSGameTimer> _timers = new();

    private sealed class Caster : GameNPC
    {
        public Caster() { m_ObjectState = eObjectState.Active; }
        public bool Alive = true;
        public ushort Region = 1;
        public override ushort CurrentRegionID { get => Region; set => Region = value; }
        public override byte Level { get; set; } = 50;
        public override bool IsAlive => Alive;
        public override int MaxHealth => 1000;
        public void Leave() => m_ObjectState = eObjectState.Deleted;
    }

    /// <summary>Records what the blast would hit instead of running the damage pipeline (unchanged, tested elsewhere).</summary>
    private sealed class Blast : DirectDamageSpellHandler
    {
        public Blast(GameLiving caster, Spell spell) : base(caster, spell, new SpellLine("test", "test", "test", true)) { }
        public GameLiving Victim;
        public int Selections;
        public Point3D CentreAtSelection;
        public readonly List<(GameLiving, double)> Hits = new();
        public override List<GameLiving> SelectTargets(GameObject castTarget)
        {
            Selections++;
            CentreAtSelection = new Point3D(AreaCenter.X, AreaCenter.Y, AreaCenter.Z);
            return Victim == null ? [] : [Victim];
        }
        protected override bool CheckSpellResist(GameLiving target) => false;
        public override void ApplyEffectOnTarget(GameLiving target) => Hits.Add((target, DistanceFallOff));
        public override void CastSubSpells(GameLiving target) { }
    }

    [SetUp] public void Setup() => _scope = new ModernRaTestScope();

    [TearDown]
    public void Cleanup()
    {
        foreach (ECSGameTimer timer in _timers)
            timer?.Stop();
        _timers.Clear();
        _scope.Dispose();
    }

    private static Spell Storm(string delay = "550", string target = "Area", int range = 1500) => new(new DbSpell
    {
        SpellID = 2991, Name = "Mark of Ruin", Type = eSpellType.DirectDamage.ToString(), Target = target, Range = range,
        Radius = 350, Damage = 73, CastTime = 3, DamageType = 12,
        CustomValues = delay == null ? [] : [new DbSpellXCustomValues(2991, DirectDamageSpellHandler.ImpactDelayParam, delay)],
    }, 11);

    private Blast Cast(Caster caster, Spell spell, GameLiving victim = null)
    {
        caster.SetGroundTarget(1000, 1000, 0);
        var blast = new Blast(caster, spell) { Victim = victim };
        Assert.That(blast.StartSpell(null), Is.True);
        _timers.Add(blast.PendingImpact);
        return blast;
    }

    [Test]
    public void TheValueGivesTheDelayInMilliseconds() =>
        Assert.That(DirectDamageSpellHandler.ImpactDelayMs(Storm()), Is.EqualTo(550));

    [Test]
    public void OnlyRangedGroundSpellsWithTheValueAreDelayed()
    {
        Assert.That(DirectDamageSpellHandler.ImpactDelayMs(Storm(delay: null)), Is.Zero, "no value: hits at once as before");
        Assert.That(DirectDamageSpellHandler.ImpactDelayMs(Storm(delay: "0")), Is.Zero);
        Assert.That(DirectDamageSpellHandler.ImpactDelayMs(Storm(target: "Enemy")), Is.Zero, "a targeted nuke is never delayed");
        Assert.That(DirectDamageSpellHandler.ImpactDelayMs(Storm(range: 0)), Is.Zero, "a point blank area spell is never delayed");
        Assert.That(DirectDamageSpellHandler.ImpactDelayMs(null), Is.Zero);
    }

    [Test]
    public void TheCastEndsWithNothingHitAndTheBlastDue550MsLater()
    {
        var caster = new Caster();
        var victim = new Caster();
        Blast blast = Cast(caster, Storm(), victim);

        Assert.That(blast.Selections, Is.Zero, "nothing is looked for or hit when the cast ends");
        Assert.That(blast.Hits, Is.Empty);
        Assert.That(blast.PendingImpact, Is.Not.Null);
        Assert.That(blast.PendingImpact.IsAlive, Is.True);
        Assert.That(blast.PendingImpact.TimeUntilElapsed, Is.InRange(540, 550));
    }

    [Test]
    public void TheBlastLandsOnTheSpotOfTheCastEvenIfTheGroundTargetMoved()
    {
        var caster = new Caster();
        var victim = new Caster();
        Blast blast = Cast(caster, Storm(), victim);
        caster.SetGroundTarget(5000, 5000, 0);

        blast.Impact(blast.PendingImpact);

        Assert.That(blast.Selections, Is.EqualTo(1));
        Assert.That((blast.CentreAtSelection.X, blast.CentreAtSelection.Y), Is.EqualTo((1000, 1000)));
        Assert.That(blast.Hits, Has.Count.EqualTo(1), "the damage still lands");
        Assert.That(blast.Hits[0].Item1, Is.SameAs(victim));
        Assert.That(blast.PendingImpact, Is.Null);
    }

    [Test]
    public void ACasterWhoDiedMeanwhileHasTheBlastCancelled()
    {
        var caster = new Caster();
        Blast blast = Cast(caster, Storm(), new Caster());
        caster.Alive = false;

        blast.Impact(blast.PendingImpact);

        Assert.That(blast.Selections, Is.Zero, "owner rule 2026-12-05: the caster's death cancels the blast");
        Assert.That(blast.Hits, Is.Empty);
        Assert.That(blast.PendingImpact, Is.Null);
    }

    [Test]
    public void ACasterWhoDiedAfterTheBlastLandedKeepsTheHits()
    {
        var caster = new Caster();
        Blast blast = Cast(caster, Storm(), new Caster());

        blast.Impact(blast.PendingImpact);
        caster.Alive = false;

        Assert.That(blast.Hits, Has.Count.EqualTo(1), "only a death before the blast cancels it");
    }

    [Test]
    public void ACasterWhoChangedRegionMeanwhileDoesNot()
    {
        var caster = new Caster();
        Blast blast = Cast(caster, Storm(), new Caster());
        caster.Region = 2;

        blast.Impact(blast.PendingImpact);

        Assert.That(blast.Selections, Is.Zero);
        Assert.That(blast.Hits, Is.Empty);
    }

    [Test]
    public void ACasterWhoLeftTheWorldMeanwhileDoesNot()
    {
        var caster = new Caster();
        Blast blast = Cast(caster, Storm(), new Caster());
        caster.Leave();

        blast.Impact(blast.PendingImpact);

        Assert.That(blast.Hits, Is.Empty);
    }

    [Test]
    public void WithoutTheValueTheSpellHitsAtOnceAsBefore()
    {
        var caster = new Caster();
        Blast blast = Cast(caster, Storm(delay: null), new Caster());

        Assert.That(blast.PendingImpact, Is.Null);
        Assert.That(blast.Selections, Is.EqualTo(1));
        Assert.That(blast.Hits, Has.Count.EqualTo(1));
    }

    [TestCase(true, true, (ushort)1, (ushort)1, true)]
    [TestCase(true, false, (ushort)1, (ushort)1, false)]
    [TestCase(true, true, (ushort)1, (ushort)2, false)]
    [TestCase(false, true, (ushort)1, (ushort)1, false)]
    [TestCase(false, false, (ushort)1, (ushort)1, false)]
    public void LandingRule(bool inWorld, bool alive, ushort atCast, ushort now, bool lands) =>
        Assert.That(DirectDamageSpellHandler.ImpactLands(inWorld, alive, atCast, now), Is.EqualTo(lands));

    [Test]
    public void BotsStillCountItAsAnAreaDamageSpell()
    {
        // The bot caster's choice (BotBrain.ChooseAreaDamage, BotCasterPriority) goes by type, damage and radius: the delay
        // value changes none of them, so a bot keeps picking these spells for packs and aims them as before.
        Spell storm = Storm();
        Assert.That(BotCasterPriority.IsDamage(storm), Is.True);
        Assert.That(storm.SpellType, Is.EqualTo(eSpellType.DirectDamage));
        Assert.That(storm.IsPBAoE, Is.False);
        Assert.That(storm.Radius, Is.EqualTo(350));
    }
}
