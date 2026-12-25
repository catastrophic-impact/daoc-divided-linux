using System;
using System.Linq;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Merged, crowded and dangerous camps, from Offline DAoC True 1.65 (shadowofze, its owner 2026-11-08).</summary>
    [NonParallelizable]
    [TestFixture]
    public class UT_CampEmptyAndMerged
    {
        [Test]
        public void OverlappingCampsOfOneMonsterMergeIntoTheBestSeed()
        {
            AutonomousCampDedupe.Candidate C(string id, int x, int y, int mobs, string name = "hill toad", bool mergeable = true) =>
                new(200, name, x, y, AutonomousCampDedupe.SourcePriority(id), mobs, mergeable, id);
            var camps = new[]
            {
                C("audited-live:201:hill toad:7:222:393", 334_406, 589_584, 2),
                C("audited-live:201:hill toad:6:223:393", 335_300, 589_900, 3),
                C("capnbry:200:7:9:hill toad", 333_800, 588_700, 1),
                C("audited-live:201:hill toad:8:222:390", 333_806, 585_765, 2),   // 2,900 from the seed: its own camp
                C("audited-live:201:feccan:7:222:393", 334_400, 589_600, 4, "feccan"),
                C("dungeon-live:x", 334_410, 589_590, 9, mergeable: false),
            };
            int[] seed = AutonomousCampDedupe.SeedOf(camps);
            Assert.Multiple(() =>
            {
                Assert.That(seed[0], Is.EqualTo(2), "the authored camp is the seed");
                Assert.That(seed[1], Is.EqualTo(2));
                Assert.That(seed[2], Is.EqualTo(2));
                Assert.That(seed[3], Is.EqualTo(3), "farther than the merge radius");
                Assert.That(seed[4], Is.EqualTo(4), "another monster never merges");
                Assert.That(seed[5], Is.EqualTo(5), "not a mergeable source");
                Assert.That(seed.Distinct().Count(), Is.EqualTo(4));
            });
        }

        [Test]
        public void ACampAmongMuchStrongerAggressiveMonstersIsOnlyForBotsItIsSafeFor()
        {
            Assert.Multiple(() =>
            {
                Assert.That(AutonomousCampThreatPolicy.IsDangerousFor(35, 8, 8, 1), Is.True, "spore seeds beside cniogcrag cutters");
                Assert.That(AutonomousCampThreatPolicy.IsDangerousFor(35, 8, 33, 1), Is.False, "a bot the cutters can't out-level");
                Assert.That(AutonomousCampThreatPolicy.IsDangerousFor(17, 8, 8, 1), Is.False, "under ten levels above the camp");
                Assert.That(AutonomousCampThreatPolicy.IsDangerousFor(30, 20, 26, 1), Is.True);
                Assert.That(AutonomousCampThreatPolicy.IsDangerousFor(30, 20, 26, 8), Is.False, "a full party copes");
                Assert.That(AutonomousCampThreatPolicy.IsDangerousFor(0, 8, 8, 1), Is.False);
            });
        }

        [Test]
        public void TheDrawSharesAMonstersWeightOverItsCampsAndShunsCrowdedSpots()
        {
            int alone = AutonomousCampSpread.Weight(6, 4, 0, 1);
            Assert.Multiple(() =>
            {
                Assert.That(AutonomousCampSpread.Weight(6, 4, 0, 16), Is.EqualTo(alone / 4), "16 camps of one monster share");
                Assert.That(AutonomousCampSpread.Weight(6, 4, 3, 1), Is.EqualTo(alone / 4), "three bots already there");
                Assert.That(AutonomousCampSpread.Weight(1, 1, 50, 100), Is.EqualTo(1), "never zero");
            });
        }

        [Test]
        public void BotsOnARetiredCampIdStillCountAtItsSpotAndPoolsAreNotAddedTwice()
        {
            const string old = "t1108:audited-live:201:hill toad:7:222:393", now = "t1108:audited-live:201:hill toad:6:223:393",
                far = "t1108:audited-live:201:hill toad:6:250:393";
            try
            {
                AutonomousCampCompetition.PublishCatalogWithPools([
                    (old, 200, 334_406, 589_584, "hill toad", 2, false, 13),
                    (now, 200, 335_300, 589_900, "hill toad", 3, false, 13),
                    (far, 200, 375_000, 589_900, "hill toad", 3, false, 4)]);
                // the next catalog no longer has the old id (its toads were dead at the capture)
                AutonomousCampCompetition.PublishCatalogWithPools([
                    (now, 200, 335_300, 589_900, "hill toad", 3, false, 13),
                    (far, 200, 375_000, 589_900, "hill toad", 3, false, 4)]);
                Assert.That(AutonomousCampCompetition.TryGetSpot(old, out _), Is.True, "a recent id keeps its spot");
                int before = AutonomousCampCompetition.Occupancy(now);
                AutonomousCampCompetition.NoteAssigned(old, 5);
                Assert.Multiple(() =>
                {
                    Assert.That(AutonomousCampCompetition.Occupancy(now) - before, Is.EqualTo(5),
                        "bots holding the retired id compete for the same toads");
                    Assert.That(AutonomousCampCompetition.Occupancy(far), Is.Zero);
                    Assert.That(AutonomousCampCompetition.SameSpawns(old, now), Is.True);
                    Assert.That(AutonomousCampCompetition.SharedLiveMobs(now, 3), Is.EqualTo(13), "the pool, not 2+3+... again");
                    Assert.That(AutonomousCampCompetition.Crowded(before + 5 + 2, 13), Is.True);
                });
            }
            finally
            {
                AutonomousCampCompetition.PublishCatalog([]);
            }
        }

        [Test]
        public void ACampWithItsOwnRuleIsNeverMerged()
        {
            const string spirit = "capnbry:1:1:3:spirit";
            Assert.That(AutonomousCampDedupe.IsMergeableSource(spirit), Is.False);
            Assert.That(AutonomousCampDedupe.IsMergeableSource("capnbry:1:1:4:spirit"), Is.True);
            var camps = new[]
            {
                new AutonomousCampDedupe.Candidate(1, "spirit", 500_000, 600_000, 3, 9, AutonomousCampDedupe.IsMergeableSource(spirit), spirit),
                new AutonomousCampDedupe.Candidate(1, "spirit", 500_500, 600_000, 2, 2, true, "audited-live:1:spirit:3:1:1"),
            };
            Assert.That(AutonomousCampDedupe.SeedOf(camps), Is.EqualTo(new[] { 0, 1 }));
        }
    }
}
