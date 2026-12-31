using DOL.GS;
using DOL.GS.Spells;
using NUnit.Framework;
using RealmAbilities = DOL.GS.AutonomousBotRealmAbilities;

namespace DOL.Tests.Units
{
    [TestFixture]
    public class UT_LifetapCap
    {
        // percent, castSpell, betweenPlayers, necromancer, concentrating, expected
        [TestCase(90, true, true, false, false, 25)]
        [TestCase(20, true, true, false, false, 20)]
        [TestCase(90, true, false, false, false, 90)] // a monster, or the caster's own pet
        [TestCase(60, true, true, true, false, 60)]   // Necromancer
        [TestCase(90, true, true, false, true, 90)]   // Mastery of Concentration
        [TestCase(90, false, true, false, false, 90)] // item or style effect
        public void CapsOnlyCastLifetapsBetweenPlayers(int percent, bool cast, bool pvp, bool necro, bool moc, int expected) =>
            Assert.That(LifetapRules.Capped(percent, 25, cast, pvp, necro, moc), Is.EqualTo(expected));

        [Test]
        public void ItemAndStyleLinesAreNotCastSpells()
        {
            Assert.That(LifetapRules.IsCastSpell("Item Effects"), Is.False);
            Assert.That(LifetapRules.IsCastSpell("Combat Style Effects"), Is.False);
            Assert.That(LifetapRules.IsCastSpell("Essence Manipulation"), Is.True);
        }

        [TestCase(true, 50, true, true)]
        [TestCase(true, 90, true, false)]
        [TestCase(true, 50, false, false)]
        [TestCase(false, 50, true, false)]
        public void SavesConcentrationForAnEnemyWhoHurts(bool combat, int health, bool attacked, bool wanted) =>
            Assert.That(RealmAbilities.ConcentrationWanted(combat, health, attacked), Is.EqualTo(wanted));
    }
}
