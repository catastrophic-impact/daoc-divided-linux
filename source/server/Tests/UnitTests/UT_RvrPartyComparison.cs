using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using DOL.AI.Brain;
using DOL.Database;
using DOL.GS;
using DOL.GS.PlayerClass;
using NUnit.Framework;
using static DOL.GS.RvrPartyComparison;
using Properties = DOL.GS.ServerProperties.Properties;
using Tactics = DOL.GS.RvrPartyTactics;

namespace DOL.UnitTests;

/// <summary>
/// The frontier scan has already decided which contacts this observer may see. Exercise the real
/// comparison with isolated groups, the DR duty rules and real spell range checks, without a world scan.
/// </summary>
[TestFixture, NonParallelizable]
public sealed class UT_RvrPartyComparison : RvrBotFixture
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private const long Now = 100_000;
    private static long _nextId = 7_360_000_000;
    private readonly List<GameLiving> _actors = new();
    private bool _previousTactics;

    [SetUp]
    public void EnableTactics()
    {
        _previousTactics = Properties.RVR_BOT_PARTY_TACTICS;
        Properties.RVR_BOT_PARTY_TACTICS = true;
    }

    private sealed class Bot : GameBot
    {
        private Bot() : base((OfflineWorldBotRecord)null) { }
        public ICharacterClass TestClass;
        public int PositionX;
        public int Cooldown;
        public bool Attacking;
        public override bool IsAttacking => Attacking;
        public override ICharacterClass CharacterClass => TestClass;
        public override int X => PositionX;
        public override int Y => 0;
        public override int Z => 0;
        public override ushort CurrentRegionID { get; set; }
        public override eRealm Realm { get; set; }
        public override byte Level => 50;
        public override int Health { get; set; }
        public override int MaxHealth => 100;
        public override int Mana { get; set; }
        public override bool IsAlive => Health > 0 && ObjectState == GameObject.eObjectState.Active;
        public override bool IsMoving => false;
        public override bool IsBeingInterrupted => false;
        public override bool InCombat => false;
        public override int GetModified(eProperty property) => property == eProperty.SpellRange ? 100 : 0;
        public override int GetSkillDisabledDuration(Skill skill) => Cooldown;
    }

    private sealed class Human : GamePlayer
    {
        private Human() : base(null, null) { }
        public override eRealm Realm { get; set; }
        public override bool IsAlive => true;
        public override byte HealthPercent => 100;
        public override ushort CurrentRegionID { get => 1; set { } }
        public override int X => 0;
        public override int Y => 0;
        public override int Z => 0;
    }

    [TearDown]
    public void RemoveComponents()
    {
        Properties.RVR_BOT_PARTY_TACTICS = _previousTactics;
        foreach (GameLiving actor in _actors)
        {
            ServiceObjectStore.Remove(actor.castingComponent);
            ServiceObjectStore.Remove(actor.effectListComponent);
            ServiceObjectStore.Remove(actor.attackComponent);
        }
        _actors.Clear();
    }

    private T Actor<T>(eRealm realm) where T : GameLiving
    {
        T actor = (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
        typeof(GameLiving).GetField("<TempProperties>k__BackingField", Hidden).SetValue(actor, new PropertyCollection());
        if (actor is GameNPC npc)
            typeof(GameNPC).GetField("m_brains", Hidden).SetValue(npc, new ArrayList());
        actor.ObjectID = (ushort)(_actors.Count + 1);
        actor.ObjectState = GameObject.eObjectState.Active;
        actor.Realm = realm;
        actor.CurrentRegionID = 1;
        actor.attackComponent = new AttackComponent(actor);
        actor.castingComponent = CastingComponent.Create(actor);
        if (actor is GameNPC caster)
            caster.castingComponent = (NpcCastingComponent)actor.castingComponent;
        actor.effectListComponent = EffectListComponent.Create(actor);
        _actors.Add(actor);
        return actor;
    }

    private Bot Fighter(eRealm realm, int x)
    {
        Bot bot = Actor<Bot>(realm);
        bot.DatabaseID = Interlocked.Increment(ref _nextId);
        bot.Name = "Observer" + bot.ObjectID;
        bot.PositionX = x;
        bot.Health = bot.Mana = 100;
        bot.TestClass = realm switch
        {
            eRealm.Albion => new ClassArmsman(),
            eRealm.Midgard => new ClassWarrior(),
            _ => new ClassHero(),
        };
        typeof(GameBot).GetProperty(nameof(GameBot.IsAutonomousWorldBot)).SetValue(bot, true);
        typeof(GameBot).GetProperty(nameof(GameBot.PersistentRecord)).SetValue(bot,
            new OfflineWorldBotRecord { ObjectiveKind = "RvR" });
        typeof(GameNPC).GetField("m_ownBrain", Hidden).SetValue(bot, new BotBrain { Body = bot });
        return bot;
    }

    private static void Join(Group group, GameLiving member)
    {
        var members = (List<GameLiving>)typeof(Group).GetField("_groupMembers", Hidden).GetValue(group);
        members.Add(member);
        member.Group = group;
    }

    private (Bot first, Bot second) Party(eRealm realm = eRealm.Albion)
    {
        Bot first = Fighter(realm, 0), second = Fighter(realm, 50);
        Join(new Group(first), first);
        Join(first.Group, second);
        return (first, second);
    }

    private static Result Compare(Bot observer, GameLiving[] eligible, GameLiving actual, long when = Now)
    {
        Result? result = Evaluate(observer, eligible, actual, when);
        Assert.That(result.HasValue, Is.True);
        return result.Value;
    }

    [TestCase(eRealm.Albion, eRealm.Midgard)]
    [TestCase(eRealm.Midgard, eRealm.Hibernia)]
    [TestCase(eRealm.Hibernia, eRealm.Albion)]
    public void IndependentReportsBreakTiesAheadOfDistanceWithoutChangingTheActualChoice(eRealm realm, eRealm enemy)
    {
        var (scout, observer) = Party(realm);
        Bot near = Fighter(enemy, 300), far = Fighter(enemy, 900);
        Assert.That(Compare(scout, [far], far).Reports, Is.EqualTo(1));
        Assert.That(Compare(scout, [far], far, Now + 100).Reports, Is.EqualTo(1), "One bot reports only once.");
        GameLiving[] shortlist = [near, far];
        observer.TargetObject = near;
        Result result = Compare(observer, shortlist, near, Now + 200);
        Assert.That(result.Focus, Is.SameAs(far));
        Assert.That(result.Reports, Is.EqualTo(2));
        Assert.That(result.Allies, Is.EqualTo(2));
        Assert.That(result.Enemies, Is.EqualTo(2));
        Assert.That(shortlist, Is.EqualTo(new GameLiving[] { near, far }));
        Assert.That(observer.TargetObject, Is.SameAs(near));
        Assert.That(scout.TargetObject, Is.Null);
        Assert.That(((BotBrain)observer.Brain).HasAggro, Is.False);
    }

    [Test]
    public void AnotherObserversPreferredEnemyCannotEnterTheCallersShortlist()
    {
        var (scout, observer) = Party();
        Bot hidden = Fighter(eRealm.Midgard, 100), visible = Fighter(eRealm.Midgard, 800);
        hidden.TestClass = new ClassRunemaster();
        Assert.That(Compare(scout, [hidden], hidden).Focus, Is.SameAs(hidden));
        Result result = Compare(observer, [visible], visible, Now + 100);
        Assert.That(result.Focus, Is.SameAs(visible));
        Assert.That(result.Reports, Is.EqualTo(1));
        Assert.That(result.Enemies, Is.EqualTo(1));
        Assert.That(result.Opener, Is.Null);
        Assert.That(Evaluate(observer, [visible], hidden, Now + 200), Is.Null);
    }

    [Test]
    public void NonCombatantsAndOversizedScansCannotSeedReports()
    {
        var (scout, observer) = Party();
        Bot enemy = Fighter(eRealm.Midgard, 600);
        var npc = (GameNPC)RuntimeHelpers.GetUninitializedObject(typeof(GameNPC));
        typeof(GameNPC).GetField("m_brains", Hidden).SetValue(npc, new ArrayList());
        Assert.That(Evaluate(scout, [npc, enemy], npc, Now), Is.Null);
        var overBudget = new GameLiving[AutonomousFrontierThreatPolicy.VisibilityBudget + 1];
        overBudget[0] = enemy;
        for (int i = 1; i < overBudget.Length; i++)
            overBudget[i] = Fighter(eRealm.Midgard, 600 + i);
        Assert.That(Evaluate(scout, overBudget, enemy, Now + 100), Is.Null);
        Assert.That(Compare(observer, [enemy], enemy, Now + 200).Reports, Is.EqualTo(1));
    }

    [Test]
    public void HeldEnemiesAreNeitherRecommendedNorCountedAgainstTheParty()
    {
        var (observer, _) = Party();
        Bot held = Fighter(eRealm.Midgard, 150), free = Fighter(eRealm.Midgard, 850);
        held.IsMezzed = true;
        Result result = Compare(observer, [held, free], held);
        Assert.That(result.Focus, Is.SameAs(free));
        Assert.That(result.Enemies, Is.EqualTo(1));
        free.IsStunned = true;
        result = Compare(observer, [held, free], held, Now + 100);
        Assert.That(result.Focus, Is.Null);
        Assert.That(result.Reports, Is.Zero);
        Assert.That(result.Enemies, Is.Zero);
        Assert.That(result.Opener, Is.Null);
        Assert.That(result.Withdraw, Is.False);
    }

    private static void GiveMez(Bot caster)
    {
        caster.TestClass = new ClassSorcerer();
        caster.CrowdControlSpells = [new Spell(new DbSpell
        {
            Type = "Mesmerize", Target = "Enemy", Range = 1_500, CastTime = 2.0, Duration = 30, Power = 10,
        }, 10)];
    }

    private static GameLiving Pick(Bot observer, GameLiving[] eligible, GameLiving actual, long now = Now)
    {
        Result result = Compare(observer, eligible, actual, now);
        return Tactics.Choose(observer, eligible, actual, result, now);
    }

    [Test]
    public void FreshFocusSurvivesANewRecommendationOnASecondObserversOwnShortlist()
    {
        var (leader, mate) = Party();
        Bot first = Fighter(eRealm.Midgard, 300), second = Fighter(eRealm.Midgard, 600);
        Assert.That(Pick(leader, [second, first], second), Is.SameAs(first));
        second.Health = 60;
        GameLiving[] seen = [second, first];
        Result changed = Compare(mate, seen, second, Now + 500);
        Assert.That(changed.Focus, Is.SameAs(second), "The health change gives a different recommendation.");
        Assert.That(Tactics.Choose(mate, seen, second, changed, Now + 500), Is.SameAs(first));
        Assert.That(Tactics.TryPlan(mate, Now + 501, out GameLiving focus, out _), Is.True);
        Assert.That(focus, Is.SameAs(first));
        Assert.That(seen, Is.EqualTo(new GameLiving[] { second, first }));
    }

    [Test]
    public void ASharedPlanDoesNotRevealAContactOnlyTheScoutCouldSee()
    {
        var (scout, mate) = Party();
        Bot hidden = Fighter(eRealm.Midgard, 300), visible = Fighter(eRealm.Midgard, 700);
        Assert.That(Pick(scout, [hidden], hidden), Is.SameAs(hidden));
        Assert.That(Tactics.HasSeen(scout, hidden, Now + 100), Is.True);
        Assert.That(Tactics.HasSeen(mate, hidden, Now + 100), Is.False);
        Assert.That(Tactics.TryPlan(mate, Now + 100, out _, out _), Is.False);
        Assert.That(Pick(mate, [visible], visible, Now + 200), Is.SameAs(visible));
        Assert.That(Tactics.HasSeen(mate, hidden, Now + 200), Is.False);
    }

    [Test]
    public void AControllerNeedsItsOwnConfirmedSightingOfTheOpeningTarget()
    {
        var (scout, caster) = Party();
        GiveMez(caster);
        Bot focus = Fighter(eRealm.Midgard, 300), other = Fighter(eRealm.Midgard, 900);
        Assert.That(Pick(scout, [focus, other], focus), Is.SameAs(focus));
        Compare(caster, [focus], focus, Now + 100);
        Assert.That(Tactics.TryPlan(caster, Now + 100, out GameLiving seen, out GameLiving opener), Is.True);
        Assert.That(seen, Is.SameAs(focus));
        Assert.That(opener, Is.Null);
        Compare(caster, [focus, other], focus, Now + 200);
        Assert.That(Tactics.TryPlan(caster, Now + 200, out seen, out opener), Is.True);
        Assert.That(seen, Is.SameAs(focus));
        Assert.That(opener, Is.SameAs(other));
    }

    [Test]
    public void APlanExpiresEvenWhenTheSameEnemyIsStillKnown()
    {
        var (observer, _) = Party();
        Bot enemy = Fighter(eRealm.Midgard, 300);
        Pick(observer, [enemy], enemy);
        long end = Now + RvrPartyChoice.OpenerWindowMilliseconds;
        Compare(observer, [enemy], enemy, end - 1);
        Assert.That(Tactics.TryPlan(observer, end - 1, out _, out _), Is.True);
        Assert.That(Tactics.TryPlan(observer, end, out _, out _), Is.False);
    }

    [Test]
    public void JoiningAPlayerGroupInvalidatesAnExistingPlan()
    {
        var (observer, _) = Party();
        Bot enemy = Fighter(eRealm.Midgard, 300);
        Pick(observer, [enemy], enemy);
        Assert.That(Tactics.TryPlan(observer, Now + 1, out _, out _), Is.True);
        Join(observer.Group, Actor<Human>(eRealm.Albion));
        Assert.That(Tactics.TryPlan(observer, Now + 2, out _, out _), Is.False);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ARaidAssignmentOverridesAnExistingPlan(bool assignedToMate)
    {
        var (observer, mate) = Party();
        Bot assigned = assignedToMate ? mate : observer;
        Bot enemy = Fighter(eRealm.Midgard, 300);
        Pick(observer, [enemy], enemy);
        Assert.That(Tactics.TryPlan(observer, Now + 1, out _, out _), Is.True);
        const string owner = "tactics-raid";
        try
        {
            BotDutyLeases.Claim(assigned, eDutyLeaseKind.RealmRaid, owner, DutyLeaseReason.RaidReserved);
            Assert.That(Tactics.TryPlan(observer, Now + 2, out _, out _), Is.False);
            Assert.That(BotDutyLeases.Holds(assigned, eDutyLeaseKind.RealmRaid, owner), Is.True);
        }
        finally
        {
            BotDutyLeases.Release(assigned, eDutyLeaseKind.RealmRaid, owner);
        }
    }

    [Test]
    public void DisablingPartyTacticsRestoresTheDistributedPickAndHidesThePlan()
    {
        var (observer, _) = Party();
        Bot near = Fighter(eRealm.Midgard, 300), actual = Fighter(eRealm.Midgard, 800);
        GameLiving[] visible = [near, actual];
        Result result = Compare(observer, visible, actual);
        Assert.That(Tactics.Choose(observer, visible, actual, result, Now), Is.SameAs(near));
        Properties.RVR_BOT_PARTY_TACTICS = false;
        Assert.That(Tactics.HasSeen(observer, near, Now + 100), Is.False);
        Assert.That(Tactics.TryPlan(observer, Now + 100, out _, out _), Is.False);
        Assert.That(Tactics.Choose(observer, visible, actual, result, Now + 100), Is.SameAs(actual));
    }

    [Test]
    public void PersonalDefenseCanOverrideAGroupCallWithoutChangingTheOtherBotsFocus()
    {
        var (leader, mate) = Party();
        Bot focus = Fighter(eRealm.Midgard, 300), threat = Fighter(eRealm.Midgard, 600);
        Assert.That(Pick(leader, [focus, threat], focus), Is.SameAs(focus));
        threat.TargetObject = mate;
        threat.Attacking = true;
        Assert.That(Pick(mate, [focus, threat], focus, Now + 100), Is.SameAs(threat));
        Assert.That(Tactics.TryPlan(leader, Now + 100, out GameLiving current, out _), Is.True);
        Assert.That(current, Is.SameAs(focus));
    }

    [Test]
    public void ANewlyHeldFocusIsDroppedAndAFreeContactCanReplaceIt()
    {
        var (observer, _) = Party();
        Bot focus = Fighter(eRealm.Midgard, 300), other = Fighter(eRealm.Midgard, 600);
        Assert.That(Pick(observer, [focus, other], other), Is.SameAs(focus));
        focus.IsMezzed = true;
        Assert.That(Tactics.TryPlan(observer, Now + 100, out _, out _), Is.False);
        Assert.That(Pick(observer, [focus, other], other, Now + 200), Is.SameAs(other));
        Assert.That(Tactics.TryPlan(observer, Now + 200, out GameLiving replacement, out _), Is.True);
        Assert.That(replacement, Is.SameAs(other));
    }

    [Test]
    public void OpenerRequiresAReadyInRangeMezAndDoesNotReserveOrCastIt()
    {
        var (observer, caster) = Party();
        Bot focus = Fighter(eRealm.Midgard, 300), other = Fighter(eRealm.Midgard, 900);
        GiveMez(caster);
        GameLiving[] visible = [focus, other];
        Result result = Compare(observer, visible, focus);
        Assert.That(result.Focus, Is.SameAs(focus));
        Assert.That(result.Opener, Is.SameAs(other));
        Assert.That(caster.TargetObject, Is.Null);
        Assert.That(caster.castingComponent.HasPendingSkillRequests, Is.False);
        Assert.That(caster.Mana, Is.EqualTo(100));
        Assert.That(BotPvpCrowdControl.Protected(observer, other), Is.False);
        caster.Cooldown = 1_000;
        Assert.That(Compare(observer, visible, focus, Now + 100).Opener, Is.Null);
        caster.Cooldown = 0;
        other.PositionX = 1_700;
        Assert.That(Compare(observer, visible, focus, Now + 200).Opener, Is.Null);
        other.PositionX = 900;
        for (int elapsed = 1_000; elapsed < RvrPartyChoice.OpenerWindowMilliseconds; elapsed += 1_000)
            Assert.That(Compare(observer, visible, focus, Now + elapsed).Opener, Is.SameAs(other));
        Assert.That(Compare(observer, visible, focus, Now + RvrPartyChoice.OpenerWindowMilliseconds).Opener, Is.Null);
    }

    [Test]
    public void WoundedPairCanBeAdvisedToWithdrawWithoutChangingTheirOrders()
    {
        var (first, second) = Party();
        first.Health = second.Health = 25;
        GameLiving[] enemies = [Fighter(eRealm.Midgard, 400), Fighter(eRealm.Midgard, 600),
            Fighter(eRealm.Midgard, 800), Fighter(eRealm.Midgard, 1_000)];
        first.TargetObject = enemies[0];
        second.TargetObject = enemies[1];
        Result result = Compare(first, enemies, enemies[0]);
        Assert.That(result.Allies, Is.EqualTo(2));
        Assert.That(result.Enemies, Is.EqualTo(4));
        Assert.That(result.Withdraw, Is.True);
        Assert.That(first.TargetObject, Is.SameAs(enemies[0]));
        Assert.That(second.TargetObject, Is.SameAs(enemies[1]));
        Assert.That(first.Group, Is.SameAs(second.Group));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void APlayerOrCompanionExcludesTheEntirePartyEvenWithTwoOtherWorldBots(bool human)
    {
        var (observer, _) = Party();
        GameLiving guest = human ? Actor<Human>(eRealm.Albion) : RvrBotTestKit.Companion();
        guest.ObjectState = GameObject.eObjectState.Active;
        Join(observer.Group, guest);
        Bot enemy = Fighter(eRealm.Midgard, 400);
        Assert.That(Evaluate(observer, [enemy], enemy, Now), Is.Null);
    }

    [Test]
    public void SoloAndSeparatedObserversCannotFormAPartyComparison()
    {
        Bot observer = Fighter(eRealm.Albion, 0), enemy = Fighter(eRealm.Midgard, 400);
        Assert.That(Evaluate(observer, [enemy], enemy, Now), Is.Null);
        Join(new Group(observer), observer);
        Bot mate = Fighter(eRealm.Albion, RvrPartyChoice.CallRadius + 1);
        Join(observer.Group, mate);
        Assert.That(Evaluate(observer, [enemy], enemy, Now + 100), Is.Null);
        mate.PositionX = RvrPartyChoice.CallRadius;
        Assert.That(Compare(observer, [enemy], enemy, Now + 200).Allies, Is.EqualTo(2));
    }

    [Test]
    public void AReservedRaiderKeepsTheExistingAssignment()
    {
        var (observer, _) = Party();
        Bot enemy = Fighter(eRealm.Midgard, 400);
        const string owner = "party-comparison";
        try
        {
            BotDutyLeases.Claim(observer, eDutyLeaseKind.RealmRaid, owner, DutyLeaseReason.RaidReserved);
            Assert.That(AutonomousWorldBotController.MayAnswerRvrCall(observer), Is.False);
            Assert.That(Evaluate(observer, [enemy], enemy, Now), Is.Null);
            Assert.That(BotDutyLeases.Holds(observer, eDutyLeaseKind.RealmRaid, owner), Is.True);
        }
        finally
        {
            BotDutyLeases.Release(observer, eDutyLeaseKind.RealmRaid, owner);
        }
    }
}
