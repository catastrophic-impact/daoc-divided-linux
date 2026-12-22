using System.Linq;
using DOL.Database;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>DR-577 /buffme, DR-609 /wavestart, DR-576 /defstart (owner yes 2026-12-05): the rules that need no server.</summary>
    [TestFixture]
    public class UT_PlayerBattleCommands
    {
        private static Spell MakeSpell(int id, eSpellType type, double value, int level, int concentration = 0, int durationSeconds = 0,
            int frequency = 0, int effectGroup = 0) =>
            new(new DbSpell
            {
                SpellID = id, Name = $"spell {id}", Type = type.ToString(), Value = value, Concentration = concentration,
                Duration = durationSeconds, Frequency = frequency, Target = "Realm", EffectGroup = effectGroup,
            }, level);

        // ---- /buffme ----

        [Test]
        public void EveryRealmGetsTheSevenStatAndArmorBuffs()
        {
            string[] seven = ["Strength", "Constitution", "Dexterity", "Armor", "Strength/Constitution", "Dexterity/Quickness", "Spec armor"];
            foreach (eRealm realm in new[] { eRealm.Albion, eRealm.Midgard, eRealm.Hibernia })
            {
                var names = BuffMe.For(realm).Select(s => s.Name).ToArray();
                Assert.That(names, Is.SupersetOf(seven), realm.ToString());
                Assert.That(names, Does.Contain("Haste").And.Contain("Acuity").And.Contain("Power regeneration"), realm.ToString());
                Assert.That(BuffMe.For(realm).Single(s => s.Name == "Spec armor").Applied, Is.EqualTo(eSpellType.SpecArmorFactorBuff));
            }
        }

        [Test]
        public void ARealmlessCharacterTakesAlbionsBuffs() =>
            Assert.That(BuffMe.For(eRealm.None), Is.SameAs(BuffMe.For(eRealm.Albion)));

        [Test]
        public void ThePickIsTheStrongestLastingBuffALevel50Has()
        {
            var slot = BuffMe.For(eRealm.Midgard).Single(s => s.Name == "Haste");
            Spell[] line =
            [
                MakeSpell(1, eSpellType.CombatSpeedBuff, 17, 40, concentration: 14),
                MakeSpell(2, eSpellType.CombatSpeedBuff, 20, 50, concentration: 19),       // the concentration haste
                MakeSpell(3, eSpellType.CombatSpeedBuff, 37, 35, durationSeconds: 20),      // Pure Celerity: 20 s, not lasting
                MakeSpell(4, eSpellType.CombatSpeedBuff, 40, 51, concentration: 20),       // above level 50
                MakeSpell(5, eSpellType.CombatSpeedBuff, 30, 30, durationSeconds: 1200, frequency: 6000), // a pulse
                MakeSpell(6, eSpellType.StrengthBuff, 99, 50, concentration: 10),          // another kind
            ];
            Assert.That(BuffMe.Pick(slot, line)?.ID, Is.EqualTo(2));
        }

        [Test]
        public void ATenMinuteBuffCountsAsLasting()
        {
            var slot = BuffMe.For(eRealm.Albion).Single(s => s.Name == "Power regeneration");
            Assert.That(BuffMe.Pick(slot, [MakeSpell(7, eSpellType.PowerRegenBuff, 10, 41, durationSeconds: 600)])?.ID, Is.EqualTo(7));
            Assert.That(BuffMe.Pick(slot, [MakeSpell(8, eSpellType.PowerRegenBuff, 10, 41, durationSeconds: 599)]), Is.Null);
        }

        [Test]
        public void TheBuffIsAFreeFullStrengthSelfBuffOfAnHour()
        {
            var slot = BuffMe.For(eRealm.Hibernia).Single(s => s.Name == "Spec armor");
            Spell source = MakeSpell(75141, eSpellType.BaseArmorFactorBuff, 67, 44, concentration: 32, effectGroup: 1);
            Spell buff = BuffMe.Build(slot, source);
            Assert.Multiple(() =>
            {
                Assert.That(buff.SpellType, Is.EqualTo(eSpellType.SpecArmorFactorBuff));
                Assert.That(buff.EffectGroup, Is.EqualTo(2), "spec armor stacks with the base armor buff");
                Assert.That(buff.Value, Is.EqualTo(67));
                Assert.That(buff.Concentration, Is.EqualTo(0));
                Assert.That(buff.Power, Is.EqualTo(0));
                Assert.That(buff.CastTime, Is.EqualTo(0));
                Assert.That(buff.Duration, Is.EqualTo(BuffMe.DurationMinutes * 60_000));
                Assert.That(buff.Target, Is.EqualTo(eSpellTarget.SELF));
                Assert.That(buff.Level, Is.EqualTo(0), "level 0: full effectiveness whatever the caster's spec");
            });
        }

        [Test]
        public void AnOrdinaryBuffKeepsItsKindAndEffectGroup()
        {
            var slot = BuffMe.For(eRealm.Albion).Single(s => s.Name == "Strength");
            Spell buff = BuffMe.Build(slot, MakeSpell(1457, eSpellType.StrengthBuff, 50, 50, concentration: 19, effectGroup: 4));
            Assert.That((buff.SpellType, buff.EffectGroup, buff.Value), Is.EqualTo((eSpellType.StrengthBuff, 4, 50.0)));
        }

        // ---- shared ----

        [TestCase(eRealm.Albion, eRealm.Midgard, eRealm.Hibernia)]
        [TestCase(eRealm.Midgard, eRealm.Albion, eRealm.Hibernia)]
        [TestCase(eRealm.Hibernia, eRealm.Albion, eRealm.Midgard)]
        [TestCase(eRealm.None, eRealm.Midgard, eRealm.Hibernia)]
        public void TheEnemiesAreTheOtherTwoRealms(eRealm realm, eRealm first, eRealm second) =>
            Assert.That(PlayerEventArmy.EnemiesOf(realm), Is.EqualTo(new[] { first, second }));

        [TestCase("alb", eRealm.Albion)]
        [TestCase("Midgard", eRealm.Midgard)]
        [TestCase("HIB", eRealm.Hibernia)]
        [TestCase("caer", eRealm.None)]
        [TestCase(null, eRealm.None)]
        public void RealmNames(string text, eRealm realm) => Assert.That(PlayerEventArmy.ParseRealm(text), Is.EqualTo(realm));

        [Test]
        public void EventBotsAreFightersOfTheirRealmAndSomeCanCrewEngines()
        {
            foreach (var (realm, classes) in PlayerEventArmy.Classes)
            {
                Assert.That(classes.Select(c => PlayerEventArmy.ClassFor(realm, System.Array.IndexOf(classes, c))), Is.EqualTo(classes));
                Assert.That(classes.Count(AutonomousSiegeJobs.CanOperate), Is.GreaterThanOrEqualTo(4), realm.ToString());
                Assert.That(classes, Has.None.EqualTo(eCharacterClass.Cleric).And.None.EqualTo(eCharacterClass.Healer)
                    .And.None.EqualTo(eCharacterClass.Druid));
            }
            Assert.That(PlayerEventArmy.ClassFor(eRealm.Midgard, 6), Is.EqualTo(PlayerEventArmy.ClassFor(eRealm.Midgard, 0)));
        }

        [Test]
        public void EventBotIdsNeverMeetSpecialForcesOrTheRoster()
        {
            Assert.That(PlayerEventArmy.IsEventBotId(PlayerEventArmy.FirstBotId + 1), Is.True);
            Assert.That(PlayerEventArmy.IsEventBotId(AutonomousEpicSpecialForces.FirstBotId + 1), Is.False);
            Assert.That(PlayerEventArmy.IsEventBotId(4_500), Is.False);
            Assert.That(PlayerEventArmy.FirstBotId, Is.GreaterThan(AutonomousEpicSpecialForces.FirstBotId + 10_000_000));
        }

        // ---- /wavestart ----

        [TestCase(1, 4)]
        [TestCase(2, 8)]
        [TestCase(3, 12)]
        [TestCase(25, 100)]
        [TestCase(40, 100)]
        public void WavesGrowByFour(int wave, int size) => Assert.That(WaveSurvivalEvent.WaveSize(wave), Is.EqualTo(size));

        [Test]
        public void TheTwoEnemyRealmsTakeTurns()
        {
            eRealm[] enemies = [eRealm.Midgard, eRealm.Hibernia];
            Assert.That(Enumerable.Range(1, 4).Select(w => WaveSurvivalEvent.RealmFor(enemies, w)),
                Is.EqualTo(new[] { eRealm.Midgard, eRealm.Hibernia, eRealm.Midgard, eRealm.Hibernia }));
            Assert.That(WaveSurvivalEvent.RealmFor([eRealm.Albion], 7), Is.EqualTo(eRealm.Albion));
        }

        [TestCase(1, 0, false)]
        [TestCase(1, 3, false)]  // one still standing
        [TestCase(0, 1, true)]   // everyone at the spot is down
        [TestCase(0, 0, false)]  // nobody there (released): the away rule ends it instead
        public void OverrunWhenNoDefenderStands(int standing, int dead, bool overrun) =>
            Assert.That(WaveSurvivalEvent.Overrun(standing, dead), Is.EqualTo(overrun));

        // ---- /defstart ----

        [TestCase(200, 0, 40)]
        [TestCase(20, 0, 20)]    // the last of the army
        [TestCase(200, 80, 20)]  // at most 100 in the field
        [TestCase(200, 100, 0)]
        [TestCase(0, 10, 0)]
        public void DefenceWaves(int left, int alive, int next) => Assert.That(KeepDefenseEvent.NextWave(left, alive), Is.EqualTo(next));

        [Test]
        public void TheWholeArmyComesInFiveWavesWhenNoneFall() =>
            Assert.That(KeepDefenseEvent.ArmySize / KeepDefenseEvent.WaveSize, Is.EqualTo(5));

        [TestCase(eRealm.Hibernia, 120, 0, 40, false, "lost")]  // the attackers hold the keep
        [TestCase(eRealm.Albion, 0, 0, 0, false, "held")]       // all came, all fell
        [TestCase(eRealm.Albion, 0, 3, 0, false, null)]         // three still to be made
        [TestCase(eRealm.Albion, 0, 0, 1, false, null)]
        [TestCase(eRealm.Albion, 80, 0, 40, true, "held")]      // time is up
        public void DefenceOutcome(eRealm keepRealm, int left, int queued, int alive, bool timeUp, string outcome) =>
            Assert.That(KeepDefenseEvent.Outcome(keepRealm, eRealm.Hibernia, left, queued, alive, timeUp), Is.EqualTo(outcome));

        [TestCase(false, false, eRealm.None, eRealm.Albion, "No keep was found.")]
        [TestCase(true, false, eRealm.Albion, eRealm.Albion, "That keep cannot be besieged.")]
        [TestCase(true, true, eRealm.Midgard, eRealm.Albion, "You can only call an attack on a keep your realm holds.")]
        [TestCase(true, true, eRealm.Albion, eRealm.Albion, null)]
        public void OnlyAKeepOfYourRealm(bool exists, bool objective, eRealm keepRealm, eRealm playerRealm, string refusal) =>
            Assert.That(KeepDefenseEvent.Refusal(exists, objective, keepRealm, playerRealm), Is.EqualTo(refusal));

        [Test]
        public void TheSiegeCrewsAreTwoRamsATrebuchetACatapultAndABallista() =>
            Assert.That(Enumerable.Range(0, KeepDefenseEvent.CrewCount).Select(i => AutonomousSiegeJobs.SlotKind(i, true)),
                Is.EqualTo(new[] { BotSiegeKind.Ram, BotSiegeKind.Ram, BotSiegeKind.Trebuchet, BotSiegeKind.Catapult, BotSiegeKind.Ballista }));
    }
}
