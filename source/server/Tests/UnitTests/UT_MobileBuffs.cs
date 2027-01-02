using DOL.Database;
using DOL.GS;
using NUnit.Framework;

namespace DOL.Tests.UnitTests
{
    [TestFixture]
    public class UT_MobileBuffs
    {
        [TestCase(eSpellType.StrengthBuff, 600, 0, ExpectedResult = true)]
        [TestCase(eSpellType.BaseArmorFactorBuff, 0, 5, ExpectedResult = true)]
        [TestCase(eSpellType.DamageAdd, 600, 0, ExpectedResult = true)]
        [TestCase(eSpellType.Heal, 0, 0, ExpectedResult = false)]
        [TestCase(eSpellType.HealOverTime, 30, 0, ExpectedResult = false)]
        [TestCase(eSpellType.SummonDruidPet, 600, 0, ExpectedResult = false)]
        [TestCase(eSpellType.SpeedEnhancement, 30, 0, ExpectedResult = false)]
        public bool LastingBuffsCastOnTheMove(eSpellType type, int duration, int concentration) =>
            new Spell(new DbSpell { Type = type.ToString(), Target = "Realm", Duration = duration, Concentration = concentration }, 1).IsMobileBuff;
    }
}
