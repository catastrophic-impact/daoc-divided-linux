using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>DR-044: a bot with coin and bare armor slots (the "+ Lv.25" bots: 50 gold, no armor) goes shopping.</summary>
    [TestFixture]
    public class UT_BotGearShopping
    {
        [TestCase(25, 6, true, 500_000L, false, true)]    // the launcher's level 25: 50 gold, nothing worn
        [TestCase(25, 1, false, 500_000L, false, false)]  // nearly dressed
        [TestCase(25, 0, true, 500_000L, false, true)]    // armored but no weapon
        [TestCase(25, 6, true, 9_999L, false, false)]     // under 1 gold
        [TestCase(4, 6, true, 500_000L, false, false)]    // new characters earn their first gear
        [TestCase(25, 6, true, 500_000L, true, false)]    // resting after a visit that found nothing
        public void ShoppingWish(int level, int emptyArmor, bool noWeapon, long coin, bool cooldown, bool wants) =>
            Assert.That(AutonomousBotEconomy.WantsGearShopping(level, emptyArmor, noWeapon, coin, cooldown), Is.EqualTo(wants));
    }
}
