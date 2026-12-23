using System.Collections.Generic;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests.Gameserver
{
    [TestFixture]
    public class UT_BotSimKeeps
    {
        private static Dictionary<eRealm, int> S(int a, int m, int h) => new() { [eRealm.Albion] = a, [eRealm.Midgard] = m, [eRealm.Hibernia] = h };

        [Test]
        public void PickAttacker_NeedsMinimumAndRatio()
        {
            Assert.That(BotSimKeeps.PickAttacker(S(12, 4, 3), 6, 150), Is.EqualTo(eRealm.Albion));
            Assert.That(BotSimKeeps.PickAttacker(S(5, 0, 0), 6, 150), Is.EqualTo(eRealm.None), "too few bots");
            Assert.That(BotSimKeeps.PickAttacker(S(12, 10, 0), 6, 150), Is.EqualTo(eRealm.None), "not clearly stronger");
            Assert.That(BotSimKeeps.PickAttacker(S(0, 0, 0), 6, 150), Is.EqualTo(eRealm.None));
            Assert.That(BotSimKeeps.PickAttacker(S(15, 10, 0), 6, 150), Is.EqualTo(eRealm.Albion), "exactly 1.5x counts");
        }

        [Test]
        public void PickKeep_NearestToTheFrontNotOwnedByAttacker()
        {
            var keeps = new[]
            {
                new BotSimKeeps.KeepSpot(1, eRealm.Albion, 0, 0),
                new BotSimKeeps.KeepSpot(2, eRealm.Midgard, 1000, 0),
                new BotSimKeeps.KeepSpot(3, eRealm.Hibernia, 5000, 0),
            };
            Assert.That(BotSimKeeps.PickKeep(keeps, eRealm.Albion, 100, 0), Is.EqualTo(2));
            Assert.That(BotSimKeeps.PickKeep(keeps, eRealm.Midgard, 900, 0), Is.EqualTo(1));
            Assert.That(BotSimKeeps.PickKeep(new[] { keeps[0] }, eRealm.Albion, 0, 0), Is.EqualTo(-1));
        }

        [Test]
        public void KeepsNeedEnoughAttackersForTheirGuards()
        {
            Assert.That(BotSimKeeps.RequiredBots(true, 0, 6, 2), Is.EqualTo(6), "an unupgraded tower");
            Assert.That(BotSimKeeps.RequiredBots(false, 0, 6, 2), Is.EqualTo(12), "a castle is twice that");
            Assert.That(BotSimKeeps.RequiredBots(false, 10, 6, 2), Is.EqualTo(32), "a level 10 castle");
            var keeps = new[]
            {
                new BotSimKeeps.KeepSpot(1, eRealm.Albion, 0, 0, 32),
                new BotSimKeeps.KeepSpot(2, eRealm.Albion, 5000, 0, 8),
            };
            Assert.That(BotSimKeeps.PickKeep(keeps, eRealm.Midgard, 0, 0, 10), Is.EqualTo(2), "too few for the near castle, enough for the far tower");
            Assert.That(BotSimKeeps.PickKeep(keeps, eRealm.Midgard, 0, 0, 5), Is.EqualTo(-1));
        }

        [Test]
        public void Defenders_CountOnlyTheOwnersBotsNearTheKeep()
        {
            var bots = new[] { (1, 100.0, 0.0), (1, 9000.0, 0.0), (2, 50.0, 0.0), (1, -100.0, 0.0) };
            Assert.That(BotSimKeeps.Defenders(bots, eRealm.Albion, 0, 0, 1000), Is.EqualTo(2));
        }
    }
}
