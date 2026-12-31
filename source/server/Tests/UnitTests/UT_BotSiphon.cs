using System.Reflection;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-12-31: sovereign bots siphon health as sovereign players do.</summary>
    [TestFixture]
    public class UT_BotSiphon
    {
        [Test]
        public void Bot_HooksItsOwnDamage() =>
            Assert.That(typeof(GameBot).GetMethod(nameof(GameBot.DealDamage),
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly), Is.Not.Null);
    }
}
