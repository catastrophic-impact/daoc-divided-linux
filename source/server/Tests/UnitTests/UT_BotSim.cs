using System;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests.Gameserver
{
    [TestFixture]
    public class UT_BotSim
    {
        [Test]
        public void Advance_MovesTowardTheTargetAndStopsThere()
        {
            double x = 0, y = 0;
            Assert.That(BotSim.Advance(ref x, ref y, 1000, 0, 100, 3), Is.EqualTo(700).Within(1e-9));
            Assert.That((x, y), Is.EqualTo((300.0, 0.0)));
            Assert.That(BotSim.Advance(ref x, ref y, 1000, 0, 100, 60), Is.EqualTo(0), "arrives, no overshoot");
            Assert.That((x, y), Is.EqualTo((1000.0, 0.0)));
            x = 0; y = 0;
            BotSim.Advance(ref x, ref y, 300, 400, 100, 2);
            Assert.That((x, y), Is.EqualTo((120.0, 160.0)).Within(1e-9), "along the line");
        }

        [Test]
        public void Cycle_FallsInTheFightAndRecoversInTheRest()
        {
            var start = BotSim.Cycle(0, 60, 30);
            var endOfFight = BotSim.Cycle(60, 60, 30);
            var back = BotSim.Cycle(90, 60, 30);
            Assert.That(start.Health, Is.EqualTo(1).Within(1e-9));
            Assert.That(endOfFight.Health, Is.LessThan(0.5));
            Assert.That(endOfFight.Mana, Is.LessThan(endOfFight.Health), "casters run low on power first");
            Assert.That(BotSim.Cycle(75, 60, 30).Health, Is.GreaterThan(endOfFight.Health));
            Assert.That(back.Health, Is.EqualTo(1).Within(1e-9), "a full cycle restarts");
            Assert.That(BotSim.Cycle(1234.5, 60, 30).Health, Is.InRange(0.4, 1.0));
        }

        [Test]
        public void FightEnded_TriggersOncePerCycleWhenTheFightPartIsPassed()
        {
            Assert.That(BotSim.FightEnded(50, 55, 60, 30), Is.False);
            Assert.That(BotSim.FightEnded(55, 65, 60, 30), Is.True);
            Assert.That(BotSim.FightEnded(65, 80, 60, 30), Is.False, "resting");
            Assert.That(BotSim.FightEnded(85, 95, 60, 30), Is.False, "new cycle started, still before the end of its fight");
            Assert.That(BotSim.FightEnded(85, 155, 60, 30), Is.True, "crossed the end of the next fight");
            Assert.That(BotSim.FightEnded(10, 10, 60, 30), Is.False);
        }

        [Test]
        public void Dies_FollowsThePercentage()
        {
            Assert.That(BotSim.Dies(0.0, 0), Is.False, "0 percent never");
            Assert.That(BotSim.Dies(0.02, 3), Is.True);
            Assert.That(BotSim.Dies(0.03, 3), Is.False);
            Assert.That(BotSim.Dies(0.99, 100), Is.True);
        }

        [Test]
        public void SkirmishDamage_ScalesWithTimeAndLevelRatio()
        {
            double equal = BotSim.SkirmishDamage(50, 50, 1, 0.5, 3);
            Assert.That(equal, Is.EqualTo(0.03).Within(1e-9));
            Assert.That(BotSim.SkirmishDamage(50, 50, 5, 0.5, 3), Is.EqualTo(equal * 5).Within(1e-9));
            Assert.That(BotSim.SkirmishDamage(50, 25, 1, 0.5, 3), Is.GreaterThan(equal));
            Assert.That(BotSim.SkirmishDamage(10, 50, 1, 0.5, 3), Is.LessThan(equal));
            Assert.That(BotSim.SkirmishDamage(50, 50, 1, 0.5, 0), Is.EqualTo(0));
        }

        [Test]
        public void SleepVoice_AnswersFromTheRecord()
        {
            Assert.That(BotSleepVoice.Reply("where r u?", "Camelot Hills", 30, "Cleric", false, false, 0.0), Does.Contain("Camelot Hills"));
            Assert.That(BotSleepVoice.Reply("what class", "x", 30, "Cleric", false, false, 0.0), Does.Contain("30 Cleric"));
            Assert.That(BotSleepVoice.Reply("wanna group?", "x", 30, "Cleric", false, false, 0.5), Does.Contain("inv"));
            Assert.That(BotSleepVoice.Reply("where r u?", "x", 30, "Cleric", true, false, 0.0), Does.Contain("dead").Or.Contain("died"));
            Assert.That(BotSleepVoice.Reply("zzz", null, 30, "Cleric", false, false, 0.99), Is.Not.Empty);
            Assert.That(BotSleepVoice.Reply("where", null, 30, "Cleric", false, false, 0.0), Does.Contain("world"));
        }

        [Test]
        public void Front_IsBetweenTheKeepsAndThePortalsOfAFrontierRegion()
        {
            Assert.That(BotSim.TryGetFront(1, out double x, out double y), Is.True);
            Assert.That(x, Is.InRange(528000, 656000));
            Assert.That(y, Is.InRange(293000, 478000));
            Assert.That(BotSim.TryGetFront(50, out _, out _), Is.False);
            var (sx, sy) = BotSim.FrontSpot(x, y, 12345, 1800);
            Assert.That(Math.Sqrt((sx - x) * (sx - x) + (sy - y) * (sy - y)), Is.LessThanOrEqualTo(1800));
            Assert.That(BotSim.FrontSpot(x, y, 12345, 1800), Is.EqualTo((sx, sy)), "stable per bot");
        }

        [Test]
        public void RegionChatLine_MatchesTheRecord()
        {
            Assert.That(BotSleepRegionChat.Line("SoloPve", 38, "Cleric", "Camelot Hills", 0.0), Does.Contain("38").And.Contain("cleric"));
            Assert.That(BotSleepRegionChat.Line("RvR", 50, "Paladin", "x", 0.5), Does.Contain("50").And.Contain("paladin"));
            Assert.That(BotSleepRegionChat.Line("GroupPve", 20, "Bard", null, 0.99), Is.Not.Empty);
        }

        [Test]
        public void TravelSpeed_HorseIsFasterThanTheUnmountedPveRun()
        {
            double walk = BotSim.TravelSpeed(30, false, 20, 135, 189);
            double horse = BotSim.TravelSpeed(30, true, 20, 135, 189);
            Assert.That(horse, Is.GreaterThan(walk));
            Assert.That(BotSim.TravelSpeed(10, true, 20, 135, 189), Is.EqualTo(walk), "below the horse level");
        }
    }
}
