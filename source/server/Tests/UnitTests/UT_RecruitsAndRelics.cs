using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests.Gameserver
{
    [TestFixture]
    public class UT_RecruitsAndRelics
    {
        [Test]
        public void GuildFull_AtTheCapOnly()
        {
            Assert.That(BotRecruits.GuildFull(24, 25), Is.False);
            Assert.That(BotRecruits.GuildFull(25, 25), Is.True);
            Assert.That(BotRecruits.GuildFull(100, 0), Is.False, "0 = no cap");
        }

        [Test]
        public void Holder_NeedsEveryRelicMountedAndOneRealm()
        {
            var all = new[] { (eRealm.Albion, true), (eRealm.Albion, true), (eRealm.Albion, true), (eRealm.Albion, true), (eRealm.Albion, true), (eRealm.Albion, true) };
            Assert.That(AllRelicsBonus.Holder(all), Is.EqualTo(eRealm.Albion));
            all[2] = (eRealm.Midgard, true);
            Assert.That(AllRelicsBonus.Holder(all), Is.EqualTo(eRealm.None));
            all[2] = (eRealm.Albion, false);
            Assert.That(AllRelicsBonus.Holder(all), Is.EqualTo(eRealm.None), "one is carried");
            Assert.That(AllRelicsBonus.Holder(System.Array.Empty<(eRealm, bool)>()), Is.EqualTo(eRealm.None));
        }

        [Test]
        public void Award_IsAQuarterOfTheSpanToTheNextRealmLevel()
        {
            long span = GamePlayer.REALMPOINTS_FOR_LEVEL[36] - GamePlayer.REALMPOINTS_FOR_LEVEL[35];
            Assert.That(AllRelicsBonus.Award(35, 25), Is.EqualTo(span / 4));
            Assert.That(AllRelicsBonus.Award(35, 0), Is.EqualTo(0));
            Assert.That(AllRelicsBonus.Award(GamePlayer.REALMPOINTS_FOR_LEVEL.Length - 1, 25), Is.EqualTo(0), "top rank");
        }
    }
}
