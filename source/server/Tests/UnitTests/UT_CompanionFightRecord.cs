using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>/bots report: what a bot did over a fight, and when a new fight starts.</summary>
    [TestFixture]
    public class UT_CompanionFightRecord
    {
        [Test]
        public void AFightAddsUpSwingsCastsAndTurns()
        {
            var record = new CompanionFightRecord();
            record.Turn(1_000, true, "fsm", false);
            record.Swing(1_500, true, true);
            record.Swing(2_000, true, false);
            record.Cast(2_500, true, CompanionCastKind.Heal, "Minor Heal");
            record.Cast(3_000, true, CompanionCastKind.Cure, "Cure Mesmerize");
            record.Turn(3_500, true, "waiting-for-pull", true);
            CompanionFightRecord.Fight fight = record.Latest;
            Assert.That((fight.Swings, fight.Hits, fight.Heals, fight.Cures, fight.Turns, fight.MezzedTurns), Is.EqualTo((2, 1, 1, 1, 2, 1)));
            Assert.That(fight.Gates["waiting-for-pull"], Is.EqualTo(1));
        }

        [Test]
        public void NothingOutOfCombatIsRecorded()
        {
            var record = new CompanionFightRecord();
            record.Turn(1_000, false, "fsm", false);
            record.Cast(1_000, false, CompanionCastKind.Other, "Buff");
            Assert.That(record.Latest, Is.Null);
        }

        [Test]
        public void AQuietGapStartsANewFightAndKeepsTheOldOne()
        {
            var record = new CompanionFightRecord();
            record.Swing(1_000, true, true);
            record.Swing(1_000 + CompanionFightRecord.NewFightGapMilliseconds + 1, true, false);
            Assert.That(record.Latest.Swings, Is.EqualTo(1));
            Assert.That(record.Previous.Swings, Is.EqualTo(1));
            Assert.That(record.Latest.Hits, Is.EqualTo(0));
        }

        [Test]
        public void CastsAreSortedIntoKinds()
        {
            Assert.That(CompanionFightRecord.Classify(false, true, true), Is.EqualTo(CompanionCastKind.Cure));
            Assert.That(CompanionFightRecord.Classify(false, true, false), Is.EqualTo(CompanionCastKind.Heal));
            Assert.That(CompanionFightRecord.Classify(true, false, false), Is.EqualTo(CompanionCastKind.Harmful));
            Assert.That(CompanionFightRecord.Classify(false, false, false), Is.EqualTo(CompanionCastKind.Other));
        }

        [Test]
        public void TheReportUsesTheWordsTheScenariosCheck()
        {
            var record = new CompanionFightRecord();
            record.Turn(1_000, true, "fsm", false);
            record.Turn(2_000, true, "resting", false);
            record.Cast(3_000, true, CompanionCastKind.Heal, "Minor Heal");
            string line = CompanionFightRecord.Describe("Ailidh", record.Latest, 4_000);
            Assert.That(line, Does.StartWith("Ailidh (2 s, fight going on)"));
            Assert.That(line, Does.Contain("fought: no (0 swings, 0 hits)").And.Contain("healed: yes (1)")
                .And.Contain("cured: no (0)").And.Contain("nuked: no (0)").And.Contain("spells: Minor Heal x1")
                .And.Contain("turns taken by: resting 50%"));
            Assert.That(CompanionFightRecord.Describe("Ailidh", record.Latest, 30_000), Does.Contain("fight ended 27 s ago"));
            Assert.That(CompanionFightRecord.Describe("Gwarp", null, 0), Is.EqualTo("Gwarp: no fight recorded yet."));
        }
    }
}
