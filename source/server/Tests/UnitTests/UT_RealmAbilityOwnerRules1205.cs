using System.Linq;
using DOL.Database;
using DOL.GS;
using DOL.GS.RealmAbilities;
using NUnit.Framework;

namespace DOL.UnitTests
{
    // Owner rules 2026-12-05: daoc.gg is the base, later provable patch notes win, Stormforged/Sovereign never lose
    // anything, and Dodger / Majestic Will come back with their Atlas values (DR-249).
    [TestFixture, NonParallelizable]
    public class UT_RealmAbilityOwnerRules1205
    {
        private ModernRaTestScope _scope;
        [SetUp] public void Setup() => _scope = new ModernRaTestScope();
        [TearDown] public void TearDown() => _scope.Dispose();
        private static DbAbility Def(string key) => new() { KeyName = key, Name = key, Description = key };

        [Test]
        public void DaocGgValuesReplaceOlder108ValuesWithoutALaterNote()
        {
            Assert.That(Enumerable.Range(1, 5).Select(ModernStrikePrediction.Amount), Is.EqualTo(new[] { 5, 10, 15, 20, 25 }));
            Assert.That(ModernCharge.DurationMs, Is.EqualTo(10000));
            Assert.That(Enumerable.Range(1, 5).Select(ModernStaticTempest.Duration), Is.EqualTo(new[] { 14, 19, 24, 29, 34 }));
            var melodies = new ModernAmelioratingMelodies(Def("am"), 1);
            Assert.That(Enumerable.Range(1, 5).Select(melodies.Amount), Is.EqualTo(new[] { 99, 174, 249, 324, 399 }));
        }

        [Test]
        public void StormforgedStaticTempestKeepsTheUncutDurationAndStun()
        {
            var own = new ModernSovereignStaticTempest(Def(ModernSovereignStaticTempest.Key), 5);
            Assert.That(Enumerable.Range(1, 5).Select(own.TempestSeconds), Is.EqualTo(new[] { 15, 20, 25, 30, 35 }));
            foreach (int rank in Enumerable.Range(1, 5))
                Assert.That(own.TempestSeconds(rank), Is.GreaterThanOrEqualTo(ModernStaticTempest.Duration(rank)));
            Assert.That(own.TempestStunSeconds, Is.EqualTo(3));
            Assert.That(own.LevelGated, Is.False);
        }

        [Test]
        public void TheThirteenDaocGgLevel40AbilitiesAreGatedAndOthersAreNot()
        {
            RealmAbility[] gated =
            {
                new ModernToughness(Def("t"), 1), new ModernMasteryOfFocus(Def("mof"), 1), new ModernVehementRenewal(Def("vr"), 1),
                new ModernAmelioratingMelodies(Def("am"), 1), new ModernAngerOfTheGods(Def("aog"), 1), new ModernFuryOfTheGods(Def("fog"), 1),
                new ModernWrathOfTheChampion(Def("woc"), 1), new ModernVolcanicPillar(Def("vp"), 1), new ModernDecimationTrap(Def("dt"), 1),
                new ModernNegativeMaelstrom(Def("nm"), 1), new ModernThornweedField(Def("tf"), 1), new ModernIchor(Def("ich"), 1),
                new ModernJuggernaut(Def("jug"), 1), new ModernDivineIntervention(Def("di"), 1),
            };
            foreach (var ability in gated.OfType<ModernGroupRealmAbility>())
                Assert.That(ability.LevelGated, Is.True, ability.GetType().Name);
            foreach (var ability in new ModernGroupRealmAbility[] { new ModernStaticTempest(Def("st"), 1), new ModernSpeedOfSound(Def("sos"), 1),
                new ModernStrikePrediction(Def("sp"), 1), new ModernBrilliantAura(Def("ba"), 1) })
                Assert.That(ability.LevelGated, Is.False, ability.GetType().Name);
            Assert.That(ModernRealmRanks.MinimumLevel, Is.EqualTo(40));
            Assert.That(ModernRealmRanks.MeetsMinimumLevel(null), Is.True);
            // Stormforged and the three Sovereign classes are exempt.
            Assert.That(new[] { 64, 65, 67 }.All(PendragonRules.IsSovereign), Is.True);
        }

        [Test]
        public void DodgerKeepsItsAtlasValues()
        {
            var dodger = new AtlasOF_Dodger(Def("AtlasOF_Dodger"), 5);
            Assert.That(dodger.MaxLevel, Is.EqualTo(5));
            Assert.That(Enumerable.Range(1, 5).Select(dodger.GetAmountForLevel), Is.EqualTo(new[] { 3, 6, 9, 12, 15 }));
            Assert.That(Enumerable.Range(0, 5).Select(dodger.CostForUpgrade), Is.EqualTo(new[] { 1, 3, 6, 10, 14 }));
        }

        [Test]
        public void MajesticWillKeepsItsAtlasValues()
        {
            var will = new AtlasOF_MajesticWill(Def("AtlasOF_MajesticWill"), 3);
            Assert.That(will.MaxLevel, Is.EqualTo(3));
            Assert.That(Enumerable.Range(0, 3).Select(will.CostForUpgrade), Is.EqualTo(new[] { 3, 6, 10 }));
            Assert.That(will.GetReUseDelay(3), Is.EqualTo(1800));
        }
    }
}
