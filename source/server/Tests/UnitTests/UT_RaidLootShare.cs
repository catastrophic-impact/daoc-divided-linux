using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests.Gameserver
{
    [TestFixture]
    public class UT_RaidLootShare
    {
        [TestCase(0, 0), TestCase(1, 25), TestCase(2, 50), TestCase(3, 75), TestCase(4, 100), TestCase(9, 100)]
        public void PlayersTotalPercent_AQuarterPerPlayerUpToAll(int players, int percent) =>
            Assert.That(RealmRaidLootOwner.PlayersTotalPercent(players), Is.EqualTo(percent));

        [Test]
        public void GivesToPlayers_StaysWithinOneOfTheShare_WhateverTheRolls()
        {
            foreach (double roll in new[] { 0.0, 0.5, 0.99 })
                foreach (int percent in new[] { 25, 50, 75 })
                {
                    int given = 0;
                    for (int dropped = 1; dropped <= 40; dropped++)
                    {
                        if (RealmRaidLootOwner.GivesToPlayers(given, dropped, percent, roll)) given++;
                        double share = dropped * percent / 100.0;
                        Assert.That(given, Is.InRange(System.Math.Floor(share), System.Math.Ceiling(share)), $"roll {roll} percent {percent} drop {dropped}");
                    }
                }
        }

        [Test]
        public void GivesToPlayers_AllOrNothingAtTheEnds()
        {
            Assert.That(RealmRaidLootOwner.GivesToPlayers(0, 1, 100, 0.99), Is.True);
            Assert.That(RealmRaidLootOwner.GivesToPlayers(0, 1, 0, 0.0), Is.False);
        }

        [Test]
        public void GivesToPlayers_IsRandomWithinTheBand()
        {
            Assert.That(RealmRaidLootOwner.GivesToPlayers(0, 1, 25, 0.1), Is.True, "low roll takes the first drop");
            Assert.That(RealmRaidLootOwner.GivesToPlayers(0, 1, 25, 0.9), Is.False, "high roll leaves it to the bots");
            Assert.That(RealmRaidLootOwner.GivesToPlayers(0, 4, 25, 0.9), Is.True, "but by the fourth drop they are owed one");
        }
    }
}
