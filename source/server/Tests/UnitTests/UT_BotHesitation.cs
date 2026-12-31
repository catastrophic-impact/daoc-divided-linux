using NUnit.Framework;

namespace DOL.GS.Tests
{
    /// <summary>Pure rules of the PvP hesitation, the crowd control memory and the Nearsight choice.</summary>
    [TestFixture]
    public class UT_BotHesitation
    {
        [Test]
        public void A_calm_bot_hesitates_one_time_in_five_for_up_to_a_second()
        {
            Assert.That(BotHesitation.Delay(false, 0.0, 0.0), Is.EqualTo(100));
            Assert.That(BotHesitation.Delay(false, 0.19, 0.999), Is.InRange(990, 1_000));
            Assert.That(BotHesitation.Delay(false, 0.20, 0.5), Is.Zero);
        }

        [Test]
        public void A_bot_under_attack_hesitates_more_often_and_longer()
        {
            Assert.That(BotHesitation.Delay(true, 0.39, 0.0), Is.EqualTo(500));
            Assert.That(BotHesitation.Delay(true, 0.0, 0.999), Is.InRange(1_490, 1_500));
            Assert.That(BotHesitation.Delay(true, 0.40, 0.5), Is.Zero);
        }

        [Test]
        public void Immunity_is_remembered_about_a_minute_past_the_end()
        {
            Assert.That(BotCcMemory.RememberMilliseconds(9_000, 0.0), Is.EqualTo(9_000 + 51_000).Within(1));
            Assert.That(BotCcMemory.RememberMilliseconds(9_000, 0.999_999), Is.EqualTo(9_000 + 69_000).Within(1));
            Assert.That(BotCcMemory.RememberMilliseconds(0, 0.5), Is.EqualTo(60_000).Within(1));
        }

        [Test]
        public void Nearsight_is_for_casters_and_archers()
        {
            Assert.That(DOL.AI.Brain.BotBrain.WorthNearsighting(eCharacterClass.Wizard), Is.True);
            Assert.That(DOL.AI.Brain.BotBrain.WorthNearsighting(eCharacterClass.Ranger), Is.True);
            Assert.That(DOL.AI.Brain.BotBrain.WorthNearsighting(eCharacterClass.Armsman), Is.False);
            Assert.That(DOL.AI.Brain.BotBrain.WorthNearsighting(eCharacterClass.Cleric), Is.False);
        }
    }
}
