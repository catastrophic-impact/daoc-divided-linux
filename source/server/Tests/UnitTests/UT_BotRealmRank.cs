using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests.Gameserver
{
    [TestFixture]
    public class UT_BotRealmRank
    {
        [Test]
        public void RollLevel_SpansTheRangeWithTheTopRare()
        {
            Assert.That(BotRealmRank.RollLevel(0, 3), Is.EqualTo(4), "1L4 at the bottom");
            Assert.That(BotRealmRank.RollLevel(1, 3), Is.EqualTo(140), "14L0 at the top");
            int top = 0, n = 10_000;
            var random = new System.Random(7);
            for (int i = 0; i < n; i++)
                if (BotRealmRank.RollLevel(random.NextDouble(), 3) >= 100) top++;
            Assert.That(top / (double)n, Is.InRange(0.05, 0.16), "about one in nine reaches 10L0");
            Assert.That(BotRealmRank.RollLevel(0.5, 3), Is.InRange(15, 28), "the median is a low rank");
        }

        [Test]
        public void PointsFor_MatchesTheRankTable()
        {
            Assert.That(BotRealmRank.PointsFor(4), Is.EqualTo(GamePlayer.REALMPOINTS_FOR_LEVEL[4]));
            Assert.That(AutonomousBotRealmPointRewards.RealmLevelFor(BotRealmRank.PointsFor(57)), Is.EqualTo(57));
        }
    }
}
