using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>The /bots adds (clear adds) habit: parsing, saving, and which monster a damage companion takes first.</summary>
    [TestFixture]
    public class UT_CompanionClearAdds
    {
        private static ClearAddsCandidate Mob(bool copy = false, bool sameTrial = false, bool attacks = false, bool inCombat = false,
            bool trial = true, bool controlled = false, bool untouchable = false, int health = 100, int distance = 300, bool current = false) =>
            new(copy, sameTrial, attacks, inCombat, trial, controlled, untouchable, health, distance, current);

        [TestCase("on", CompanionClearAdds.On)]
        [TestCase(" ALWAYS ", CompanionClearAdds.On)]
        [TestCase("off", CompanionClearAdds.Off)]
        [TestCase("auto", CompanionClearAdds.Auto)]
        [TestCase("trials", CompanionClearAdds.Auto)]
        public void HabitWordsParse(string word, CompanionClearAdds expected)
        {
            Assert.That(CompanionOrders.TryParseClearAdds(word, out CompanionClearAdds habit), Is.True);
            Assert.That(habit, Is.EqualTo(expected));
        }

        [Test]
        public void UnknownHabitWordIsRefused() => Assert.That(CompanionOrders.TryParseClearAdds("maybe", out _), Is.False);

        [Test]
        public void AutoClearsTrialAddsOnlyOnClearsAnyOffNone()
        {
            Assert.That(CompanionOrders.ClearsAdd(CompanionClearAdds.Auto, trialMonster: true), Is.True);
            Assert.That(CompanionOrders.ClearsAdd(CompanionClearAdds.Auto, trialMonster: false), Is.False, "default: open world keeps the assist train");
            Assert.That(CompanionOrders.ClearsAdd(CompanionClearAdds.On, trialMonster: false), Is.True);
            Assert.That(CompanionOrders.ClearsAdd(CompanionClearAdds.Off, trialMonster: true), Is.False);
        }

        [Test]
        public void HabitIsSavedWithTheOtherOrders()
        {
            string text = CompanionOrders.Encode(null, null, CompanionRole.Auto, CompanionClearAdds.On);
            Assert.That(text, Is.EqualTo("adds=on"));
            Assert.That(CompanionOrders.DecodeClearAdds(text), Is.EqualTo(CompanionClearAdds.On));
            Assert.That(CompanionOrders.DecodeClearAdds("stance=passive;adds=off"), Is.EqualTo(CompanionClearAdds.Off));
            Assert.That(CompanionOrders.DecodeClearAdds("stance=passive;role=heal"), Is.EqualTo(CompanionClearAdds.Auto), "older rows");
            Assert.That(CompanionOrders.Encode(null, null, CompanionRole.Auto, CompanionClearAdds.Auto), Is.Empty);
            Assert.That(CompanionOrders.Decode("stance=passive;adds=on").Stance, Is.EqualTo(CompanionStance.Passive), "old reader skips the new part");
        }

        [Test]
        public void OrdersAndListNameTheHabit()
        {
            Assert.That(CompanionOrders.Summary("Gwarp", CompanionStance.Aggressive, false, null, false, CompanionRole.Auto, CompanionClearAdds.On),
                Does.EndWith("following you, clears adds first"));
            Assert.That(CompanionOrders.Summary("Gwarp", CompanionStance.Aggressive, false, null, false),
                Does.EndWith("following you"), "the default is told once under /bots orders");
            Assert.That(CompanionOrders.ClearAddsWords(CompanionClearAdds.Auto), Is.EqualTo("clears adds in ML trials"));
        }

        [Test]
        public void CopiesOfTheBossAreTakenTheMostHurtFirst()
        {
            // 4.6 Ghillan: Oukesson's clones carry his name; 5.3 Hapy: her echoes carry hers.
            var mobs = new[] { Mob(copy: true, health: 80), Mob(copy: true, health: 35, distance: 900), Mob(copy: true, health: 35, distance: 400) };
            Assert.That(CompanionClearAddsRules.Pick(mobs, CompanionClearAdds.Auto), Is.EqualTo(2));
        }

        [Test]
        public void TheCurrentAddIsKeptSoTheyDoNotFlipFlop()
        {
            var mobs = new[] { Mob(copy: true, health: 10), Mob(copy: true, health: 90, current: true) };
            Assert.That(CompanionClearAddsRules.Pick(mobs, CompanionClearAdds.On), Is.EqualTo(1));
        }

        [Test]
        public void MezzedOrRootedMonstersAreNeverWoken()
        {
            var mobs = new[] { Mob(attacks: true, controlled: true, health: 5), Mob(copy: true, controlled: true) };
            Assert.That(CompanionClearAddsRules.Pick(mobs, CompanionClearAdds.On), Is.EqualTo(-1));
        }

        [Test]
        public void ImmuneObjectivesAndIdleStrangersAreLeftAlone()
        {
            Assert.That(CompanionClearAddsRules.IsAdd(Mob(copy: true, untouchable: true), CompanionClearAdds.On), Is.False, "immune split phase");
            Assert.That(CompanionClearAddsRules.IsAdd(Mob(sameTrial: true, inCombat: false), CompanionClearAdds.On), Is.False,
                "a sleeping add of the same trial is not pulled");
            Assert.That(CompanionClearAddsRules.IsAdd(Mob(sameTrial: true, inCombat: true), CompanionClearAdds.On), Is.True);
            Assert.That(CompanionClearAddsRules.IsAdd(Mob(trial: false), CompanionClearAdds.On), Is.False, "nothing to do with the fight");
        }

        [Test]
        public void OpenWorldAttackersNeedTheHabitOn()
        {
            var attacker = Mob(attacks: true, inCombat: true, trial: false);
            Assert.That(CompanionClearAddsRules.IsAdd(attacker, CompanionClearAdds.Auto), Is.False);
            Assert.That(CompanionClearAddsRules.IsAdd(attacker, CompanionClearAdds.On), Is.True);
            Assert.That(CompanionClearAddsRules.IsAdd(Mob(copy: true), CompanionClearAdds.Off), Is.False);
        }
    }
}
