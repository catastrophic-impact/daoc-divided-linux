using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests.Gameserver
{
    [TestFixture]
    public class UT_RealmRaidKingCall
    {
        [Test]
        public void Refusal_ChecksRealmLevelRaidsAndGold()
        {
            long cost = Money.GetMoney(0, 0, 200, 0, 0);
            Assert.That(RealmRaidKingCall.Refusal(50, true, 3, cost, cost), Is.Null);
            Assert.That(RealmRaidKingCall.Refusal(50, false, 3, cost, cost), Is.Not.Null, "other realm");
            Assert.That(RealmRaidKingCall.Refusal(49, true, 3, cost, cost), Is.Not.Null, "level");
            Assert.That(RealmRaidKingCall.Refusal(50, true, 0, cost, cost), Is.Not.Null, "no raid to call");
            Assert.That(RealmRaidKingCall.Refusal(50, true, 3, cost - 1, cost), Does.Contain("costs"), "gold");
            Assert.That(RealmRaidKingCall.Refusal(50, true, 3, 0, 0), Is.Null, "free when the cost is 0");
        }
    }
}
