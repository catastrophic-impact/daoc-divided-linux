using DOL.Database;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>DR-533: a Warlock companion cast Spellbinder's Torrent into monster packs, where it never hits.</summary>
    [TestFixture]
    public class UT_BotWarlockTorrent
    {
        private static Spell Make(string type, int damage) =>
            new(new DbSpell { SpellID = 99_533, Type = type, Target = "Enemy", Damage = damage, Radius = 300, CastTime = 3 }, 50);

        [Test]
        public void TorrentOnlyHurtsRealmTargets()
        {
            Spell torrent = Make("WarlockTorrent", 365);
            Assert.That(BotCasterPriority.CanHurt(torrent, targetIsRealmTarget: false), Is.False);
            Assert.That(BotCasterPriority.CanHurt(torrent, targetIsRealmTarget: true), Is.True);
        }

        [Test]
        public void OrdinaryNukesHurtMonsters()
        {
            Assert.That(BotCasterPriority.CanHurt(Make("DirectDamage", 325), targetIsRealmTarget: false), Is.True);
            Assert.That(BotCasterPriority.CanHurt((Spell)null, targetIsRealmTarget: false), Is.False);
        }
    }
}
