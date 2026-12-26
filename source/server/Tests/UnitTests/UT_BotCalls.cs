using System;
using System.Collections.Generic;
using System.Linq;
using DOL.GS;
using NUnit.Framework;
using static DOL.GS.BotCallRoles;

namespace DOL.Tests.Unit.Gameserver
{
    [TestFixture]
    public class UT_BotCalls
    {
        [TestCase("lfg 30 cleric")]
        [TestCase("lf group")]
        [TestCase("lf a grp pls")]
        [TestCase("lfm")]
        [TestCase("anyone selling a tank shield")]
        public void NotACall(string line) => Assert.That(Parse(line), Is.Null);

        [Test]
        public void ARoleCallTakesMainHealersBeforeBackupOnes()
        {
            Call call = Parse("lf healer").Value;
            Assert.That(Matches(call, eCharacterClass.Cleric) && Matches(call, eCharacterClass.Healer) && Matches(call, eCharacterClass.Shaman));
            Assert.That(Matches(call, eCharacterClass.Wizard), Is.False);
            Assert.That(Rank(eCharacterClass.Druid, call.Role), Is.LessThan(Rank(eCharacterClass.Warden, call.Role)));
            Assert.That(SpecFor(eCharacterClass.Shaman, call), Is.EqualTo(eSpecType.MendShaman));
        }

        [TestCase("lf cursing warlock", eCharacterClass.Warlock, eSpecType.CursingWarlock)]
        [TestCase("LF1M mending healer!", eCharacterClass.Healer, eSpecType.MendHealer)]
        [TestCase("lf aug shaman for grp", eCharacterClass.Shaman, eSpecType.AugShaman)]
        [TestCase("lf buffer shaman", eCharacterClass.Shaman, eSpecType.AugShaman)]
        [TestCase("lf dps shaman", eCharacterClass.Shaman, eSpecType.SubtShaman)]
        [TestCase("lf hunter", eCharacterClass.Hunter, eSpecType.None)]
        [TestCase("lf a death knight", eCharacterClass.DeathKnight, eSpecType.None)]
        public void AClassCallNamesTheClassAndItsSpec(string line, eCharacterClass c, eSpecType spec)
        {
            Call call = Parse(line).Value;
            Assert.That(Matches(call, c), line);
            Assert.That(Matches(call, eCharacterClass.Cleric), Is.False, line);
            Assert.That(SpecFor(c, call), Is.EqualTo(spec), line);
        }

        [Test]
        public void ValkyrieAndWarlockAreDamageNotHealersOrTanks()
        {
            foreach (eCharacterClass c in new[] { eCharacterClass.Valkyrie, eCharacterClass.Warlock })
            {
                Assert.That(Fills(c, CallRole.Dps), c.ToString());
                Assert.That(Fills(c, CallRole.Tank) || Fills(c, CallRole.Healer), Is.False, c.ToString());
            }
            Assert.That(Fills(eCharacterClass.Thane, CallRole.Tank) && Fills(eCharacterClass.Skald, CallRole.Speed));
        }

        private static OfflineWorldBotRecord Bot(long id, int level, int realm = 1) => new() { BotId = id, Level = level, Realm = realm, Name = "b" + id };

        [Test]
        public void TheBotFurthestFromThePlayerIsBroughtNearFirst()
        {
            var roster = new List<OfflineWorldBotRecord> { Bot(1, 50), Bot(2, 30), Bot(3, 12), Bot(4, 1, 2) };
            var players = new List<(int, int)> { (1, 10) };
            (OfflineWorldBotRecord bot, int level) = BotRecycle.PickForPlayers(roster, players, 50, _ => true, new Random(1)).Value;
            Assert.That(bot.BotId, Is.EqualTo(1));
            Assert.That(level, Is.InRange(5, 15));
            Assert.That(BotRecycle.PickForPlayers(roster, players, 25, _ => true, new Random(1)), Is.Null, "1 of 3 is enough for 25%");
            Assert.That(BotRecycle.PickForPlayers(roster, players, 50, r => r.BotId == 2, new Random(1)).Value.Bot.BotId, Is.EqualTo(2));
            Assert.That(BotRecycle.NeededNearPlayer(roster, players, roster[2], 25), Is.True);
            Assert.That(BotRecycle.NeededNearPlayer(roster, players, roster[0], 25), Is.False);
        }

        [Test]
        public void ASummonedBotWalkingInIsNotPulledToThePlayerWhileItGetsCloser()
        {
            var walking = new PlayerLedStragglers.Separation();
            var other = new PlayerLedStragglers.Separation();
            bool otherStranded = false;
            for (int i = 0; i <= 8; i++)
            {
                Assert.That(walking.Observe(true, 30_000 - i * 1_000, i * 10_000, float.MaxValue), Is.False);
                otherStranded |= other.Observe(true, 30_000 - i * 1_000, i * 10_000);
            }
            Assert.That(otherStranded, Is.True);
        }
    }
}
