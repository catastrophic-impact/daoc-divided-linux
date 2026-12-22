using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// DR-629: the relic weighed 1000 (100 lb), so a level 50 Healer who picked up Merlin's Staff got "You are encumbered"
    /// and max speed 0. A carried relic now weighs nothing; everything else about the carried item is unchanged.
    /// </summary>
    [TestFixture]
    public class UT_RelicCarriedWeight
    {
        [Test]
        public void ACarriedRelicWeighsNothing()
        {
            var template = GameRelic.CarriedItemTemplate("Merlin's Staff", 630);
            Assert.That(template.Weight, Is.EqualTo(0));
        }

        [Test]
        public void TheRestOfTheCarriedItemIsUnchanged()
        {
            var template = GameRelic.CarriedItemTemplate("Merlin's Staff", 630);
            Assert.Multiple(() =>
            {
                Assert.That(template.Name, Is.EqualTo("Merlin's Staff"));
                Assert.That(template.Model, Is.EqualTo(630));
                Assert.That(template.Id_nb, Is.EqualTo("GameRelic"));
                Assert.That(template.ClassType, Is.EqualTo("DOL.GS.GameInventoryRelic"));
                Assert.That(template.IsDropable, Is.True);
                Assert.That(template.IsPickable, Is.False);
                Assert.That(template.IsTradable, Is.False);
                Assert.That(template.Level, Is.EqualTo(99));
                Assert.That(template.Object_Type, Is.EqualTo((int) eObjectType.Magical));
            });
        }
    }
}
