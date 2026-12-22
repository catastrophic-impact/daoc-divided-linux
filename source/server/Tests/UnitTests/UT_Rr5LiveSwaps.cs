using System.Collections.Generic;
using System.Linq;
using DOL.AI.Brain;
using DOL.Database;
using DOL.GS;
using DOL.GS.RealmAbilities;
using DOL.GS.Spells;
using NUnit.Framework;

namespace DOL.UnitTests
{
    // DR-584: Savage Blissful Ignorance, Enchanter Protection of the Underhill and Warden Nature's Bellow (daoc.gg live RR5s).
    [TestFixture, NonParallelizable]
    public class UT_Rr5LiveSwaps
    {
        private ModernRaTestScope _scope;
        private readonly List<Actor> _actors = new();
        private sealed class Actor : GameNPC
        {
            public int Disabled;
            public IControlledBrain Pet;
            public Actor() { m_ObjectState = eObjectState.Active; }
            public override byte Level { get; set; } = 50;
            public override bool IsAlive => true;
            public override int MaxHealth => 1000;
            public override IControlledBrain ControlledBrain => Pet;
            public override void DisableSkill(Skill skill, int duration) { Disabled = duration; }
        }
        private sealed class DurationProbe : ModernProtectionOfTheUnderhillAblative
        {
            public DurationProbe(GameLiving caster) : base(caster, ModernProtectionOfTheUnderhill.Ablative, GlobalSpellsLines.RealmSpellsSpellLine) { }
            public int For(GameLiving target) => CalculateEffectDuration(target);
        }
        private static DbAbility Def(string key) => new DbAbility { KeyName = key, Name = key, Description = key };
        private static Spell Savagery(int id, string type, string target, int group, int level, double value = 10) =>
            new(new DbSpell { SpellID = id, Name = "s" + id, Type = type, Target = target, SpellGroup = group, EffectGroup = group == 2 ? 100 : 0,
                Value = value, Duration = 30, Power = -5, ClientEffect = id, Icon = (ushort)id }, level);
        [SetUp] public void Setup() => _scope = new ModernRaTestScope();
        [TearDown] public void Cleanup()
        {
            foreach (var actor in _actors)
            {
                foreach (var effect in actor.effectListComponent.GetEffects()) { effect.End(); ServiceObjectStore.Remove(effect); }
                actor.effectListComponent.BeginTick(); ServiceObjectStore.Remove(actor.effectListComponent);
            }
            _actors.Clear();
            _scope.Dispose();
        }
        private Actor New() { var actor = new Actor(); _actors.Add(actor); return actor; }

        [Test]
        public void LiveReuseTimersAndFreeRanks()
        {
            Assert.That(new BlissfulIgnoranceAbility(Def("b"), 1).GetReUseDelay(1), Is.EqualTo(600), "1.122b: 10 minutes, up from 5");
            Assert.That(new ModernProtectionOfTheUnderhill(Def("p"), 1).GetReUseDelay(1), Is.EqualTo(600), "1.111");
            Assert.That(new ModernNaturesBellow(Def("n"), 1).GetReUseDelay(1), Is.EqualTo(300), "1.113");
            Assert.That(new ModernNaturesBellow(Def("n"), 1).CostForUpgrade(0), Is.Zero, "RR5s are free");
            Assert.That(new BlissfulIgnoranceAbility(Def("b"), 1), Is.InstanceOf<RR5RealmAbility>());
        }

        [Test]
        public void BlissfulIgnoranceStartsTheBestTrainedSelfSpellOfEachGroup()
        {
            var spells = new[]
            {
                Savagery(10536, "SavageDPSBuff", "Self", 3, 4), Savagery(10540, "SavageDPSBuff", "Self", 3, 39),
                Savagery(10541, "SavageDPSBuff", "Self", 3, 49),          // above the spec level
                Savagery(10501, "SavageParryBuff", "Self", 5, 1), Savagery(10505, "SavageParryBuff", "Self", 5, 36),
                Savagery(10532, "SavageCombatSpeedBuff", "Self", 2, 11),
                Savagery(10546, "Taunt", "Enemy", 1, 15),                  // not a self spell
                Savagery(99999, "SavageEvadeBuff", "Self", 0, 1),          // no spell group
            };
            var chosen = BlissfulIgnoranceAbility.TrainedSelfSpells(spells, 40).Select(s => s.ID).OrderBy(id => id).ToArray();
            Assert.That(chosen, Is.EqualTo(new[] { 10505, 10532, 10540 }));
        }

        [Test]
        public void BlissfulIgnoranceCopiesKeepTheSpellButCostNoHealth()
        {
            Spell real = Savagery(10532, "SavageCombatSpeedBuff", "Self", 2, 11, 20);
            Spell free = BlissfulIgnoranceAbility.FreeCopy(real);
            Assert.That(free.ID, Is.EqualTo(10532), "Same spell ID: refreshes the real buff, and the copies do not replace each other");
            Assert.That(free.Power, Is.Zero);
            Assert.That(free.SpellType, Is.EqualTo(eSpellType.SavageCombatSpeedBuff));
            Assert.That(free.Value, Is.EqualTo(20));
            Assert.That(free.Duration, Is.EqualTo(30000));
            Assert.That(free.Group, Is.EqualTo(2));
            Assert.That(free.EffectGroup, Is.EqualTo(100));
            Assert.That(free.Target, Is.EqualTo(eSpellTarget.SELF));
            var savage = New();
            Assert.That(new SavageCombatSpeedBuff(savage, free, new SpellLine("Savagery", "Savagery", "Savagery", true)).PowerCost(savage), Is.Zero);
            Assert.That(new SavageCombatSpeedBuff(savage, real, new SpellLine("Savagery", "Savagery", "Savagery", true)).PowerCost(savage), Is.EqualTo(50),
                "The trained spell still costs 5% health");
        }

        [Test]
        public void ProtectionOfTheUnderhillIsAFixedTwoThousandPointAblative()
        {
            Spell spell = ModernProtectionOfTheUnderhill.Ablative;
            Assert.That(spell.SpellType, Is.EqualTo(eSpellType.BothAblativeArmor), "Melee and magic");
            Assert.That(spell.Value, Is.EqualTo(2000));
            Assert.That(spell.Damage, Is.EqualTo(50));
            Assert.That(spell.Duration, Is.EqualTo(180000));
            var enchanter = New();
            Assert.That(new DurationProbe(enchanter).For(enchanter), Is.EqualTo(180000));
            AttackData nuke = new() { Target = enchanter, Damage = 600, AttackType = AttackData.eAttackType.Spell, AttackResult = eAttackResult.HitUnstyled };
            Assert.That(new DurationProbe(enchanter).MatchingDamageType(ref nuke), Is.True);
            Assert.That(AblativeArmorSpellHandler.AbsorbDamage(nuke, 2000, 50), Is.EqualTo(300));
        }

        [Test]
        public void ProtectionOfTheUnderhillNeedsALivingPet()
        {
            var enchanter = New();
            Assert.That(ModernProtectionOfTheUnderhill.HasLivePet(enchanter), Is.False);
            new ModernProtectionOfTheUnderhill(Def("p"), 1).Execute(enchanter);
            Assert.That(enchanter.Disabled, Is.Zero, "No pet: nothing happens and the timer is not used");
            var pet = New();
            enchanter.Pet = new ControlledMobBrain(enchanter) { Body = pet };
            Assert.That(ModernProtectionOfTheUnderhill.HasLivePet(enchanter), Is.True);
        }

        [Test]
        public void NaturesBellowScaresPetsForThirtySecondsEvenWhenImmune()
        {
            var warden = New(); var pet = New();
            ECSGameEffectFactory.Create(new(pet, 60000, 1), static (in ECSGameEffectInitParams i) => new WarlockPetFearImmunityEffect(i));
            pet.effectListComponent.BeginTick();
            ModernNaturesBellow.Scare(warden, pet); pet.effectListComponent.BeginTick();
            var fear = pet.effectListComponent.GetAbilityEffects(eEffect.WarlockPetFear).SingleOrDefault();
            Assert.That(fear, Is.Not.Null, "Cannot be resisted");
            Assert.That(fear.Duration, Is.EqualTo(30000));
            Assert.That(ModernNaturesBellow.Radius, Is.EqualTo(500));
        }
    }
}
