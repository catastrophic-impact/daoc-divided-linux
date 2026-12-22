using DOL.Database;
using DOL.GS;
using DOL.GS.Effects;
using DOL.GS.Spells;
using NUnit.Framework;

namespace DOL.UnitTests
{
    // DR-636: the Swarm of Insects item proc (VampiirEffectivenessDeBuff, "combat effectiveness reduced by 25%") only
    // lowered GamePlayer.Effectiveness. GameLiving's Effectiveness is fixed at 1, so on mobs and bots it did nothing.
    [TestFixture, NonParallelizable]
    public class UT_EffectivenessDebuffOnNpcs
    {
        private ModernRaTestScope _scope;

        private sealed class Mob : GameNPC
        {
            public Mob() { m_ObjectState = eObjectState.Active; }
            public override byte Level { get; set; } = 50;
            public override int MaxHealth => 1000;
            public override int GetModified(eProperty property) => property == eProperty.WeaponSkill ? 100 : 50;
        }

        private sealed class OnTarget : GameSpellEffect
        {
            public OnTarget(ISpellHandler handler, GameLiving owner) : base(handler, 10_000, 0, 1.0) { Owner = owner; }
        }

        [SetUp] public void Setup() => _scope = new ModernRaTestScope();
        [TearDown] public void Cleanup() => _scope.Dispose();

        private static VampiirEffectivenessDeBuff Swarm(double value) =>
            new(null, new Spell(new DbSpell { SpellID = 809_638, Name = "Swarm of Insects", Type = "VampiirEffectivenessDeBuff",
                Target = "Enemy", Value = value, Duration = 10 }, 1), new SpellLine("Item Effects", "Item Effects", "", false));

        [Test]
        public void NpcEffectivenessCanBeLoweredAndScalesItsWeaponSkill()
        {
            var mob = new Mob();
            Assert.That(mob.Effectiveness, Is.EqualTo(1.0));
            double full = mob.GetWeaponSkill(null);
            mob.Effectiveness = 0.75;
            Assert.That(mob.GetWeaponSkill(null), Is.EqualTo(full * 0.75).Within(0.001));
        }

        [Test]
        public void SwarmOfInsectsLowersAMobsEffectivenessAndGivesItBack()
        {
            var mob = new Mob();
            var handler = Swarm(25);
            var effect = new OnTarget(handler, mob);

            handler.OnEffectStart(effect);
            Assert.That(mob.Effectiveness, Is.EqualTo(0.75).Within(1e-9), "the mob hits 25% softer while it is up");

            handler.OnEffectExpires(effect, false);
            Assert.That(mob.Effectiveness, Is.EqualTo(1.0).Within(1e-9));
        }

        [Test]
        public void TwoDebuffsStackAndUnwindExactly()
        {
            var mob = new Mob();
            var a = Swarm(25);
            var b = Swarm(19); // Diminish Senses, the Vampiir line
            var ea = new OnTarget(a, mob);
            var eb = new OnTarget(b, mob);
            a.OnEffectStart(ea);
            b.OnEffectStart(eb);
            Assert.That(mob.Effectiveness, Is.EqualTo(0.75 * 0.81).Within(1e-9));
            a.OnEffectExpires(ea, false);
            b.OnEffectExpires(eb, false);
            Assert.That(mob.Effectiveness, Is.EqualTo(1.0).Within(1e-9));
        }
    }
}
