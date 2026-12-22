using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// DR-011, night 2026-12-02: Druid pet procs (Touch/Clutch/Embrace of Nature, 119 of 250 BOT_BUFF_RECAST_LOOP lines)
    /// were recast on the pet right after finishing. A finished pet buff is now left alone on that pet for the retake window.
    /// </summary>
    [TestFixture]
    public class UT_BotPetBuffFinishes
    {
        private const long Window = DOL.AI.Brain.BotBrain.GroupBuffRetakeMilliseconds;

        [Test]
        public void AFinishedPetBuffIsHeldOnThatPetForTheWindow()
        {
            var finishes = new BotPetBuffFinishes();
            object pet = new();
            finishes.Note(77079, pet, 1_000);
            Assert.Multiple(() =>
            {
                Assert.That(finishes.Within(77079, pet, 1_000, Window), Is.True, "right after finishing");
                Assert.That(finishes.Within(77079, pet, 1_000 + Window - 1, Window), Is.True);
                Assert.That(finishes.Within(77079, pet, 1_000 + Window, Window), Is.False, "the window is over");
            });
        }

        [Test]
        public void ANewPetOrAnotherBuffIsNotHeld()
        {
            var finishes = new BotPetBuffFinishes();
            object pet = new();
            finishes.Note(77079, pet, 1_000);
            Assert.Multiple(() =>
            {
                Assert.That(finishes.Within(77079, new object(), 2_000, Window), Is.False, "a resummoned pet gets its buffs");
                Assert.That(finishes.Within(77075, pet, 2_000, Window), Is.False, "another proc of the line");
                Assert.That(finishes.Within(77079, null, 2_000, Window), Is.False);
            });
        }

        [Test]
        public void TheRetakeWindowIsShorterThanTheProcs()
        {
            // Druid pet procs and Healer Eir procs last 20 minutes, Cleric group procs 10: the hold never outlasts them.
            Assert.That(Window, Is.LessThan(600_000));
        }
    }
}
