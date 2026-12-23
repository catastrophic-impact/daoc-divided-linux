using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests.Gameserver
{
    [TestFixture]
    public class UT_BotLod
    {
        private static readonly BotLod.Spot[] Player = { new(1, 100_000, 100_000) };

        [Test]
        public void MatchesWho_FiltersLikeTheLiveBotLines()
        {
            Assert.That(BotLod.MatchesWho(new[] { "who" }, "Aelf", "Cleric", "Cotswold", 20, false), Is.True);
            Assert.That(BotLod.MatchesWho(new[] { "who", "20" }, "Aelf", "Cleric", "Cotswold", 20, false), Is.True);
            Assert.That(BotLod.MatchesWho(new[] { "who", "21", "30" }, "Aelf", "Cleric", "Cotswold", 20, false), Is.False);
            Assert.That(BotLod.MatchesWho(new[] { "who", "cle" }, "Aelf", "Cleric", "Cotswold", 20, false), Is.True);
            Assert.That(BotLod.MatchesWho(new[] { "who", "frontiers" }, "Aelf", "Cleric", "Cotswold", 20, false), Is.False);
            Assert.That(BotLod.MatchesWho(new[] { "who", "gm" }, "Aelf", "Cleric", "Cotswold", 20, false), Is.False);
        }

        [Test]
        public void FindSleepingByName_ExactThenSinglePrefix()
        {
            var list = new[] { new OfflineWorldBotRecord { Name = "Aelf" }, new OfflineWorldBotRecord { Name = "Aelfric" }, new OfflineWorldBotRecord { Name = "Bran" } };
            Assert.That(BotLod.FindSleepingByName(list, "aelf")?.Name, Is.EqualTo("Aelf"), "exact wins over a longer name");
            Assert.That(BotLod.FindSleepingByName(list, "br")?.Name, Is.EqualTo("Bran"));
            Assert.That(BotLod.FindSleepingByName(list, "ae"), Is.Null, "two prefix matches: ambiguous");
            Assert.That(BotLod.FindSleepingByName(list, ""), Is.Null);
        }

        [Test]
        public void AwayRealmPoints_OnlyForRvrBots_ScaleWithLevelAndAreCapped()
        {
            Assert.That(BotLod.AwayRealmPoints(50, true, 2 * 3600, 5, 12), Is.EqualTo(500L));
            Assert.That(BotLod.AwayRealmPoints(50, true, 100 * 3600, 5, 12), Is.EqualTo(3000L), "12 hours at most");
            Assert.That(BotLod.AwayRealmPoints(50, false, 3600, 5, 12), Is.EqualTo(0L));
            Assert.That(BotLod.AwayRealmPoints(50, true, -1, 5, 12), Is.EqualTo(0L));
        }

        [Test]
        public void BotNearAPlayer_IsWanted()
        {
            Assert.That(BotLod.WantsOnline(1, 110_000, 100_000, false, Player, 30_000, 40_000), Is.True);
        }

        [Test]
        public void BotFarFromEveryPlayer_IsNotWanted()
        {
            Assert.That(BotLod.WantsOnline(1, 200_000, 100_000, false, Player, 30_000, 40_000), Is.False);
        }

        [Test]
        public void BotInAnotherRegion_IsNotWanted()
        {
            Assert.That(BotLod.WantsOnline(2, 100_000, 100_000, false, Player, 30_000, 40_000), Is.False);
        }

        [Test]
        public void ABotInTheWorldStaysUntilTheSleepDistance_ButOneLoggedOutWakesAtTheWakeDistance()
        {
            Assert.That(BotLod.WantsOnline(1, 135_000, 100_000, true, Player, 30_000, 40_000), Is.True, "online, 35,000 away: inside the sleep distance");
            Assert.That(BotLod.WantsOnline(1, 135_000, 100_000, false, Player, 30_000, 40_000), Is.False, "logged out, 35,000 away: outside the wake distance");
            Assert.That(BotLod.WantsOnline(1, 145_000, 100_000, true, Player, 30_000, 40_000), Is.False, "online, 45,000 away: may leave");
        }

        [Test]
        public void ARecordWithNoSavedPosition_IsAlwaysWanted_SoAFreshBotCanBePlaced()
        {
            Assert.That(BotLod.WantsOnline(0, 0, 0, false, System.Array.Empty<BotLod.Spot>(), 30_000, 40_000), Is.True);
            Assert.That(BotLod.WantsOnline(1, 0, 0, false, System.Array.Empty<BotLod.Spot>(), 30_000, 40_000), Is.True);
        }

        [Test]
        public void NoPlayerAnywhere_MeansNobodyIsWanted()
        {
            Assert.That(BotLod.WantsOnline(1, 100_000, 100_000, true, System.Array.Empty<BotLod.Spot>(), 30_000, 40_000), Is.False);
        }

        [Test]
        public void AwayGain_IsAPercentOfTheLevelPerHour_AndStopsOneShortOfTheNextLevel()
        {
            // level span 1000 xp, 8% per hour, 5 hours = 400 xp, 100 copper per level per hour at level 10 = 5000 copper
            Assert.That(BotLod.AwayGain(10, 0, 5_000, 6_000, true, 5 * 3600, 8, 100, 12), Is.EqualTo((400L, 5_000L)));
            // already 700 into the level: room is 299
            Assert.That(BotLod.AwayGain(10, 5_700, 5_000, 6_000, true, 5 * 3600, 8, 100, 12).Experience, Is.EqualTo(299L));
        }

        [Test]
        public void AwayGain_IsCappedByTheMaximumAwayHours_AndNothingForLevel50OrNonPveBots()
        {
            Assert.That(BotLod.AwayGain(10, 0, 5_000, 6_000, true, 100 * 3600, 8, 100, 12).Experience, Is.EqualTo(960L), "12 hours at most");
            Assert.That(BotLod.AwayGain(50, 0, 5_000, 6_000, true, 3600, 8, 100, 12), Is.EqualTo((0L, 0L)));
            Assert.That(BotLod.AwayGain(10, 0, 5_000, 6_000, false, 3600, 8, 100, 12), Is.EqualTo((0L, 0L)));
            Assert.That(BotLod.AwayGain(10, 0, 5_000, 6_000, true, -5, 8, 100, 12), Is.EqualTo((0L, 0L)));
        }

        [Test]
        public void AGroupSleepsOnlyWhenEveryMemberIsFarAndNoHumanIsInIt()
        {
            Assert.That(BotLod.GroupMaySleep(true, false, false, new[] { false, false, false }), Is.True);
            Assert.That(BotLod.GroupMaySleep(true, false, false, new[] { false, true, false }), Is.False, "one member is near a player");
            Assert.That(BotLod.GroupMaySleep(true, true, false, new[] { false, false }), Is.False, "a human is in the group");
            Assert.That(BotLod.GroupMaySleep(true, false, true, new[] { false, false }), Is.False, "player-led group");
            Assert.That(BotLod.GroupMaySleep(false, false, false, new[] { false }), Is.False, "level-of-detail off");
        }

        [Test]
        public void Project_LooksAheadOnlyForFastSameRegionMovers()
        {
            var now = new BotLod.Spot(1, 10_000, 0);
            Assert.That(BotLod.Project(new BotLod.Spot(1, 7_000, 0), now, 3, 20), Is.EqualTo(new BotLod.Spot(1, 30_000, 0)), "1000 u/s, 20 s ahead");
            Assert.That(BotLod.Project(new BotLod.Spot(1, 9_900, 0), now, 3, 20), Is.Null, "walking: normal radius is enough");
            Assert.That(BotLod.Project(new BotLod.Spot(2, 7_000, 0), now, 3, 20), Is.Null, "changed region");
            Assert.That(BotLod.Project(null, now, 3, 20), Is.Null);
            Assert.That(BotLod.Project(new BotLod.Spot(1, 7_000, 0), now, 3, 0), Is.Null, "off");
            Assert.That(BotLod.Project(new BotLod.Spot(1, -90_000, 0), now, 3, 20)?.X, Is.EqualTo(10_000 + 90_000), "capped");
        }
    }
}
