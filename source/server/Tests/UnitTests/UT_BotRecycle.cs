using System;
using System.Linq;
using DOL.GS;
using NUnit.Framework;
using OfflineDaoc.Configuration;

namespace DOL.UnitTests.Gameserver
{
    [TestFixture]
    public class UT_BotRecycle
    {
        private static readonly BotLevelSpread Spread = BotLevelSpread.Defaults; // 10 / 10 / 15 / 15 / 50

        [Test]
        public void OverQuota_OnlyWhenLevel50ExceedsItsShare()
        {
            Assert.That(BotRecycle.OverQuota(50, 100, Spread), Is.False, "exactly the share");
            Assert.That(BotRecycle.OverQuota(51, 100, Spread), Is.False, "one of slack");
            Assert.That(BotRecycle.OverQuota(52, 100, Spread), Is.True);
            Assert.That(BotRecycle.OverQuota(100, 0, Spread), Is.False, "empty roster");
            Assert.That(BotRecycle.OverQuota(100, 100, Spread with { Enabled = false }), Is.False, "spread off");
        }

        private static readonly int[] NoPlayers = Array.Empty<int>();

        [Test]
        public void PickTargetLevel_FillsTheLevelFurthestBelowItsShare()
        {
            int[] counts = new int[51];
            counts[50] = 100;
            int level = BotRecycle.PickTargetLevel(counts, 100, Spread, NoPlayers, 40, new Random(1));
            Assert.That(level, Is.InRange(1, 49));
            counts[level]++;
            counts[50]--;
            // Fill every level to its share: afterwards nothing is short by half a bot.
            for (int i = 0; i < 100 && level > 0; i++)
            {
                level = BotRecycle.PickTargetLevel(counts, 100, Spread, NoPlayers, 40, new Random(i));
                if (level > 0) { counts[level]++; counts[50]--; }
            }
            Assert.That(level, Is.EqualTo(-1));
            Assert.That(counts[50], Is.InRange(48, 52), "about half the roster stays at 50");
        }

        [Test]
        public void WantedShares_PlayersPullBotsTowardTheirLevels()
        {
            double[] none = BotRecycle.WantedShares(Spread, NoPlayers, 40);
            double[] with = BotRecycle.WantedShares(Spread, new[] { 30 }, 40);
            Assert.That(with[30], Is.GreaterThan(none[30] * 2));
            Assert.That(with[5], Is.LessThan(none[5]), "far levels give up share");
            Assert.That(with.Sum(), Is.EqualTo(none.Sum()).Within(1e-9), "total share unchanged");
            Assert.That(BotRecycle.WantedShares(Spread, new[] { 30 }, 0), Is.EqualTo(none), "weight 0 = spread only");
        }

        [Test]
        public void PickTargetLevel_FollowsAPlayer()
        {
            int[] counts = new int[51];
            counts[50] = 100;
            int level = BotRecycle.PickTargetLevel(counts, 100, Spread, new[] { 30 }, 100, new Random(1));
            Assert.That(level, Is.InRange(25, 35));
        }

        [Test]
        public void ResetRecord_MakesAFreshCharacterAndKeepsItsClass()
        {
            var record = new OfflineWorldBotRecord
            {
                BotId = 7, Name = "Old", Realm = 1, ClassId = 2, RaceId = 3, Gender = 1, Level = 50, Experience = 999, RealmPoints = 5000, MoneyCopper = 10_000,
                SerializedSpecs = "a|50", SerializedBuildPlan = "plan", SerializedAbilities = "x|1", CurrentCampId = "camp", ObjectiveKind = "RvR",
                RegionId = 163, X = 5, Y = 6, Z = 7, BindRegionId = 1, BindX = 10, BindY = 20, BindZ = 30,
            };
            BotRecycle.ResetRecord(record, 12, "New");
            Assert.That(record.Name, Is.EqualTo("New"));
            Assert.That(record.Level, Is.EqualTo(12));
            Assert.That(record.Experience, Is.Zero);
            Assert.That(record.RealmPoints, Is.Zero);
            Assert.That(record.SerializedSpecs, Is.Empty);
            Assert.That(record.SerializedBuildPlan, Is.Empty);
            Assert.That(record.SerializedAbilities, Is.Empty);
            Assert.That(record.CurrentCampId, Is.Empty);
            Assert.That(record.ObjectiveKind, Is.EqualTo("SoloPve"));
            Assert.That((record.RegionId, record.X, record.Y, record.Z), Is.EqualTo((1, 10, 20, 30)), "back at its bind point");
            Assert.That((record.ClassId, record.RaceId, record.Gender, record.Realm, record.BotId), Is.EqualTo((2, 3, 1, 1, 7L)));
            Assert.That(GameBot.NeedsTrainingOnArrival(record.SerializedAbilities, record.SerializedSpecs, (byte)record.Level), Is.True, "trains on its next login");
        }

        [Test]
        public void CoreIds_KeepsTheLowestIdsOfEachRealmAtLevel50()
        {
            var roster = new[]
            {
                new OfflineWorldBotRecord { BotId = 5, Realm = 1, Level = 50 }, new OfflineWorldBotRecord { BotId = 2, Realm = 1, Level = 50 },
                new OfflineWorldBotRecord { BotId = 1, Realm = 1, Level = 30 }, new OfflineWorldBotRecord { BotId = 9, Realm = 1, Level = 50 },
                new OfflineWorldBotRecord { BotId = 7, Realm = 2, Level = 50 },
            };
            var core = BotRecycle.CoreIds(roster, 2);
            Assert.That(core, Is.EquivalentTo(new long[] { 2, 5, 7 }), "the level 30 bot is no part of the core");
            Assert.That(BotRecycle.CoreIds(roster, 0), Is.Empty);
        }
    }
}
