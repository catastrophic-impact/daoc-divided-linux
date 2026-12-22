using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using DOL.Database;
using DOL.GS;
using DOL.GS.Spells;
using DOL.Logging;
using NUnit.Framework;

namespace DOL.UnitTests
{
    [TestFixture, NonParallelizable]
    public sealed class UT_BotPoisonCoating
    {
        private const int MinorLethalPoison = 77400;
        private static readonly SpellLine Envenom = new("Infiltrator Envenom", "Envenom", Specs.Envenom, false);
        private Spell _previous;
        private EpicTestServerScope _server;
        private PetTestLanguageScope _language;

        private sealed class Index : SkillBase
        {
            public static Dictionary<int, Spell> Spells => m_spellIndex;
        }

        private sealed class Assassin : GameBot
        {
            private Assassin() : base((OfflineWorldBotRecord)null) { }
            public override byte Level { get; set; }
            public override int GetModified(eProperty property) => 0;
        }

        private sealed class Npc : GameNPC
        {
            public override byte Level { get; set; }
            public override int GetModified(eProperty property) => 0;
        }

        // Inspect the real proc constructor's child without starting a fight or loading a world.
        private sealed class Coating(GameLiving caster, Spell buff) : PoisonCoatingSpellHandler(caster, buff, Envenom)
        {
            public Spell Child => _procSpell;
        }

        private sealed class OtherProc(GameLiving caster, Spell buff) : OffensiveProcSpellHandler(caster, buff, Envenom)
        {
            public Spell Child => _procSpell;
        }

        private sealed class NeutralTick(GameLiving caster, Spell child) : DoTSpellHandler(caster, child, Envenom)
        {
            protected override double CalculateDamageEffectiveness() => 1;
            public override double CalculateToHitChance(GameLiving target) => 100;
            public override void CalculateDamageVariance(GameLiving target, out double min, out double max)
            {
                min = max = 1.0;
            }

            public override double ModifyDamageWithTargetResist(AttackData ad, double damage) => damage;
        }

        [SetUp]
        public void SetUp()
        {
            LoggerManager.InitializeWithExplicitLibrary(null, LogLibrary.None);
            _server = new EpicTestServerScope();
            _language = new PetTestLanguageScope();
            Index.Spells.TryGetValue(MinorLethalPoison, out _previous);
            Index.Spells[MinorLethalPoison] = new Spell(new DbSpell
            {
                SpellID = MinorLethalPoison, Name = "Minor Lethal Poison", Type = "DamageOverTime",
                Target = "Enemy", Damage = 9, Duration = 20, Frequency = 39
            }, 1);
        }

        [TearDown]
        public void TearDown()
        {
            if (_previous == null)
                Index.Spells.Remove(MinorLethalPoison);
            else
                Index.Spells[MinorLethalPoison] = _previous;
            _language.Dispose();
            _server.Dispose();
        }

        private static Spell Buff(string type = "PoisonCoating")
        {
            return new Spell(new DbSpell { SpellID = 77401, Type = type, Target = "Self", Value = MinorLethalPoison }, 1);
        }

        private static Assassin Bot(byte level)
        {
            var bot = (Assassin)RuntimeHelpers.GetUninitializedObject(typeof(Assassin));
            bot.Level = level;
            typeof(GameNPC).GetField("m_brains", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(bot, new ArrayList());
            return bot;
        }

        [TestCase(1)]
        [TestCase(5)]
        [TestCase(50)]
        public void BotCoatingUsesPlayerDamageAtTheSameRank(byte level)
        {
            Assassin bot = Bot(level);
            Spell child = new Coating(bot, Buff()).Child;
            var player = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));
            Spell playerChild = new Coating(player, Buff()).Child;
            var target = (Npc)RuntimeHelpers.GetUninitializedObject(typeof(Npc));
            target.Level = level;
            int damage = new NeutralTick(bot, child).CalculateDamageToTarget(target).Damage;

            Assert.That(playerChild.Damage, Is.EqualTo(9));
            Assert.That(damage, Is.EqualTo(9), $"Level {level} bot proc base {child.Damage}, player base {playerChild.Damage}");
            Assert.That(child.Damage, Is.EqualTo(playerChild.Damage));
            Assert.That(child.Duration, Is.EqualTo(20000));
            Assert.That(child.Frequency, Is.EqualTo(3900));
        }

        [Test]
        public void OrdinaryNpcCoatingsAndOtherBotProcsKeepNpcScaling()
        {
            var npc = (Npc)RuntimeHelpers.GetUninitializedObject(typeof(Npc));
            npc.Level = 5;
            Assert.That(new Coating(npc, Buff()).Child.Damage, Is.EqualTo(0.9));
            Assert.That(new OtherProc(Bot(5), Buff("OffensiveProc")).Child.Damage, Is.EqualTo(0.9));
            Assert.That(SkillBase.GetSpellByID(MinorLethalPoison).Damage, Is.EqualTo(9));
        }
    }
}
