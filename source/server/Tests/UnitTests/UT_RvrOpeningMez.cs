using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using DOL.AI.Brain;
using DOL.Database;
using DOL.GS;
using DOL.GS.Spells;
using DOL.GS.ServerProperties;
using NUnit.Framework;
using Bot = DOL.UnitTests.RvrBotTestKit.Bot;

namespace DOL.UnitTests;

[TestFixture, NonParallelizable]
public sealed class UT_RvrOpeningMez : RvrBotFixture
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private const int SpellId = 7331;
    private const long Start = 100_000;
    private readonly List<Bot> _bots = new();
    private Bot _caster, _mate, _focus, _other;
    private long _oldTime;
    private bool _enabled;

    private static void Clock(long value) =>
        typeof(GameLoop).GetProperty(nameof(GameLoop.GameLoopTime)).SetValue(null, value);

    private Bot Fighter(eRealm realm, int x)
    {
        Bot bot = RvrBotTestKit.Gamebot(realm: realm, objective: "RvR");
        bot.TestX = x;
        bot.ObjectState = GameObject.eObjectState.Active;
        bot.effectListComponent = EffectListComponent.Create(bot);
        _bots.Add(bot);
        return bot;
    }

    [SetUp]
    public void Party()
    {
        _oldTime = GameLoop.GameLoopTime;
        _enabled = Properties.RVR_BOT_PARTY_TACTICS;
        Properties.RVR_BOT_PARTY_TACTICS = true;
        Clock(Start);
        _caster = Fighter(eRealm.Albion, 0);
        _mate = Fighter(eRealm.Albion, 50);
        _caster.Group = _mate.Group = RvrBotTestKit.Token();
        _focus = Fighter(eRealm.Midgard, 2_000);
        _other = Fighter(eRealm.Midgard, 600);
    }

    [TearDown]
    public void Reset()
    {
        Clock(_oldTime);
        Properties.RVR_BOT_PARTY_TACTICS = _enabled;
        foreach (Bot bot in _bots)
            ServiceObjectStore.Remove(bot.effectListComponent);
        _bots.Clear();
    }

    private static Spell Mez(int id = SpellId, int radius = 0) => new(new DbSpell
    {
        SpellID = id, Type = "Mesmerize", Target = "Enemy", Range = 1_500, Radius = radius,
        CastTime = 2.0, Duration = 30, Power = 10,
    }, 10);

    private static GameNPC Pet(GameBot owner)
    {
        var pet = (GameNPC)RuntimeHelpers.GetUninitializedObject(typeof(GameNPC));
        typeof(GameNPC).GetField("m_brains", Hidden).SetValue(pet, new ArrayList());
        typeof(GameNPC).GetField("m_ownBrain", Hidden).SetValue(pet, new ControlledMobBrain(owner) { Body = pet });
        pet.Realm = owner.Realm;
        return pet;
    }

    private void Claim() =>
        Assert.That(BotPvpCrowdControl.ReserveOpeningMez(_caster, _other, _focus, 4_000, SpellId), Is.True);

    // Install the real effect and handler without starting the world loop or sending game packets.
    private void Land(GameBot caster, int id = SpellId, long at = Start + 2_000)
    {
        Clock(at);
        var handler = new MesmerizeSpellHandler(caster, Mez(id), new SpellLine("test", "test", "test", true));
        var effect = new MezECSGameEffect(new(_other, 30_000, 1, handler));
        effect.FinalizeState(EffectListComponent.AddEffectResult.Added);
        var effects = (Dictionary<eEffect, List<ECSGameEffect>>)typeof(EffectListComponent)
            .GetField("_effects", Hidden).GetValue(_other.effectListComponent);
        effects[eEffect.Mez] = [effect];
        _other.IsMezzed = true;
    }

    [Test]
    public void OnlyTheCastingBotCanPassTheClaimAndItsPetMustWait()
    {
        Claim();
        Assert.That(BotPvpCrowdControl.Protected(_caster, _other), Is.False);
        Assert.That(BotPvpCrowdControl.Protected(_mate, _other), Is.True);
        Assert.That(BotPvpCrowdControl.Protected(Pet(_caster), _other), Is.True);
        Assert.That(BotPvpCrowdControl.Protected(_mate, _focus), Is.False);
        Assert.That(BotPvpCrowdControl.ReserveOpeningMez(_mate, _other, _focus, 4_000, SpellId), Is.False);
        BotPvpCrowdControl.Release(_mate, _other);
        Assert.That(BotPvpCrowdControl.Protected(_mate, _other), Is.True);
        BotPvpCrowdControl.Release(_caster, _other);
        Assert.That(BotPvpCrowdControl.Protected(_mate, _other), Is.False);
        Assert.That(BotPvpCrowdControl.ReserveOpeningMez(_mate, _other, _focus, 4_000, SpellId), Is.True);
    }

    [Test]
    public void NativeCastingHandlerExtendsTheStartGraceOnlyWhileRunning()
    {
        Claim();
        _caster.castingComponent = (NpcCastingComponent)CastingComponent.Create(_caster);
        ((GameLiving)_caster).castingComponent = _caster.castingComponent;
        var current = typeof(CastingComponent).GetProperty(nameof(CastingComponent.SpellHandler));
        try
        {
            current.SetValue(_caster.castingComponent, new MesmerizeSpellHandler(_caster, Mez(), null) { Target = _other });
            Clock(Start + 1_500);
            Assert.That(BotPvpCrowdControl.Protected(_mate, _other), Is.True);
            current.SetValue(_caster.castingComponent, null);
            Assert.That(BotPvpCrowdControl.Protected(_mate, _other), Is.False);
        }
        finally
        {
            ServiceObjectStore.Remove(_caster.castingComponent);
        }
    }

    [Test]
    public void AFailedCastExpiresAndCannotClaimTheFocus()
    {
        Assert.That(BotPvpCrowdControl.ReserveOpeningMez(_caster, _focus, _focus, 4_000, SpellId), Is.False);
        Claim();
        Clock(Start + BotPvpCrowdControl.ClaimStartGraceMilliseconds);
        Assert.That(BotPvpCrowdControl.Protected(_mate, _other), Is.False);
        Land(_caster);
        Assert.That(BotPvpCrowdControl.ProtectOpeningMez(_mate, _other), Is.False);
    }

    [Test]
    public void ALandedMezOutlivesTheCastButEndsWhenTheLastFreeEnemyFalls()
    {
        Claim();
        Land(_caster);
        Clock(Start + 12_000);
        Assert.That(BotPvpCrowdControl.Protected(_mate, _other), Is.True);
        Assert.That(BotPvpCrowdControl.Protected(_caster, _other), Is.True);
        Assert.That(BotPvpCrowdControl.Protected(Pet(_caster), _other), Is.True);
        Properties.RVR_BOT_PARTY_TACTICS = false;
        Assert.That(BotPvpCrowdControl.ProtectOpeningMez(_mate, _other), Is.False);
        Properties.RVR_BOT_PARTY_TACTICS = true;
        _focus.Alive = false;
        Assert.That(BotPvpCrowdControl.ProtectOpeningMez(_mate, _other), Is.False);
    }

    [Test]
    public void ChangingPartyOrLosingContactCannotExtendTheHold()
    {
        Claim();
        Land(_caster);
        _mate.Group = RvrBotTestKit.Token();
        Assert.That(BotPvpCrowdControl.ProtectOpeningMez(_mate, _other), Is.False);
        _focus.TestX = RvrPartyChoice.CallRadius + 1;
        Assert.That(BotPvpCrowdControl.ProtectOpeningMez(_caster, _other), Is.False);
        _focus.TestX = 400;
        _focus.IsMezzed = true;
        Assert.That(BotPvpCrowdControl.ProtectOpeningMez(_caster, _other), Is.False);
        _focus.IsMezzed = false;
        _other.IsMezzed = false;
        Assert.That(BotPvpCrowdControl.ProtectOpeningMez(_caster, _other), Is.False);
    }

    [Test]
    public void AnotherCastOrAnOrdinaryReservationCannotInheritTheExtendedHold()
    {
        Claim();
        Land(_mate);
        Assert.That(BotPvpCrowdControl.ProtectOpeningMez(_mate, _other), Is.False);
        Land(_caster, SpellId + 1);
        Assert.That(BotPvpCrowdControl.ProtectOpeningMez(_mate, _other), Is.False);
        Land(_caster, at: Start + 6_000);
        Assert.That(BotPvpCrowdControl.ProtectOpeningMez(_mate, _other), Is.False);
        Assert.That(BotPvpCrowdControl.Reserve(_caster, _other, 4_000, SpellId, BotCasterSurvival.ControlKind.Mez), Is.True);
        Land(_caster, at: Start + 8_000);
        Assert.That(BotPvpCrowdControl.ProtectOpeningMez(_mate, _other), Is.False);
    }

    [Test]
    public void AreaCastCannotIncludeTheFocusAndDoesNotGuessAnUnseenCluster()
    {
        var brain = new BotBrain { Body = _caster };
        var cluster = typeof(BotBrain).GetMethod("PartyMezCluster", Hidden);
        bool Accept(int radius) => (bool)cluster.Invoke(brain,
            [new List<GameLiving> { _other }, _focus, Mez(radius: radius), Start]);
        _focus.TestX = _other.TestX + 100;
        Assert.That(Accept(350), Is.False);
        Assert.That(Accept(0), Is.True);
        _focus.TestX += 1_000;
        Assert.That(Accept(350), Is.False);
    }
}
