using System;
using System.Linq;
using System.Reflection;
using DOL.GS;
using DOL.GS.Spells;
using NUnit.Framework;

namespace DOL.UnitTests
{
    [TestFixture]
    public class UT_ArmorFactorRegistration
    {
        [Test]
        public void AbstractArmorFactorBaseIsNotRegisteredAsACastableSpell()
        {
            Assert.That(typeof(ArmorFactorBuff).GetCustomAttributes<SpellHandlerAttribute>(false), Is.Empty);
        }

        [TestCase(typeof(BaseArmorFactorBuff), eSpellType.BaseArmorFactorBuff)]
        [TestCase(typeof(SpecArmorFactorBuff), eSpellType.SpecArmorFactorBuff)]
        [TestCase(typeof(PaladinArmorFactorBuff), eSpellType.PaladinArmorFactorBuff)]
        public void ConcreteArmorFactorHandlersRemainConstructible(Type handler, eSpellType spellType)
        {
            Assert.That(handler.IsAbstract, Is.False);
            Assert.That(handler.GetCustomAttributes<SpellHandlerAttribute>(false).Select(a => a.SpellType),
                Does.Contain(spellType));
            Assert.That(handler.GetConstructor([typeof(GameLiving), typeof(Spell), typeof(SpellLine)]), Is.Not.Null);
        }
    }
}
