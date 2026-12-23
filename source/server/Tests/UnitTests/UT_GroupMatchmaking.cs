using System;
using System.Linq;
using NUnit.Framework;

namespace DOL.GS.Tests
{
    /// <summary>
    /// Bot-to-bot PvE matchmaking (2026-10-27 run: 153 parties formed, 790 waits ran out): patience that relaxes with the
    /// wait, mid-fight recruits, four-man parties for long waits, and the bonds bots keep with each other.
    /// </summary>
    [TestFixture]
    public class UT_GroupMatchmaking
    {
        private static long Minutes(double m) => (long)(m * 60_000);

        [Test]
        public void PatienceGrowsWithTheWait()
        {
            Assert.That(AutonomousGroupMatchmakingPatience.Stage(0), Is.EqualTo(0));
            Assert.That(AutonomousGroupMatchmakingPatience.Stage(Minutes(5.9)), Is.EqualTo(0));
            Assert.That(AutonomousGroupMatchmakingPatience.Stage(Minutes(6)), Is.EqualTo(1));
            Assert.That(AutonomousGroupMatchmakingPatience.Stage(Minutes(12)), Is.EqualTo(2));
            Assert.That(AutonomousGroupMatchmakingPatience.Stage(Minutes(19)), Is.EqualTo(2));
            Assert.That(AutonomousGroupMatchmakingPatience.EagerAfter, Is.LessThan(AutonomousObjectiveAssignments.GroupMatchmakingTimeout),
                "The most patient stage comes well before the 20-minute timeout.");
        }

        [Test]
        public void APatientBotWalksFurtherAndTakesASmallerParty()
        {
            Assert.That(AutonomousGroupMatchmakingPatience.TravelMinutes(0), Is.EqualTo(AutonomousBotGroupCoordinator.MaximumPveRecruitmentMinutes));
            Assert.That(AutonomousGroupMatchmakingPatience.TravelMinutes(1), Is.GreaterThan(AutonomousGroupMatchmakingPatience.TravelMinutes(0)));
            Assert.That(AutonomousGroupMatchmakingPatience.TravelMinutes(2), Is.GreaterThan(AutonomousGroupMatchmakingPatience.TravelMinutes(1)));
            Assert.That(AutonomousGroupMatchmakingPatience.MinimumPartySize(0), Is.EqualTo(AutonomousBotGroupCoordinator.MinimumPveFormationSize));
            Assert.That(AutonomousGroupMatchmakingPatience.MinimumPartySize(1), Is.EqualTo(AutonomousBotGroupCoordinator.MinimumPveFormationSize));
            Assert.That(AutonomousGroupMatchmakingPatience.MinimumPartySize(2), Is.EqualTo(AutonomousBotGroupCoordinator.SmallestPveFormationSize));
            Assert.That(AutonomousGroupMatchmakingPatience.PairStage(0, 2), Is.EqualTo(2), "a long-waiting recruit walks to a fresh leader");
            Assert.That(AutonomousGroupMatchmakingPatience.PairStage(2, 0), Is.EqualTo(2));
        }

        [Test]
        public void FormationTakesABotMidFightButNotOnAHorseOrACorpseRun()
        {
            Assert.That(AutonomousBotGroupCoordinator.CanRecruitPveMember(false, false, true, true, true, 3, midFightAllowed: true), Is.True);
            Assert.That(AutonomousBotGroupCoordinator.CanRecruitPveMember(false, false, true, false, false, 3), Is.False,
                "Without the formation flag the old rule stands.");
            Assert.That(AutonomousBotGroupCoordinator.CanRecruitPveMember(true, false, false, false, false, 3, midFightAllowed: true), Is.False);
            Assert.That(AutonomousBotGroupCoordinator.CanRecruitPveMember(false, true, false, false, false, 3, midFightAllowed: true), Is.False);
            Assert.That(AutonomousBotGroupCoordinator.CanRecruitPveMember(false, false, false, false, false, 13, 14, true), Is.True);
            Assert.That(AutonomousBotGroupCoordinator.CanRecruitPveMember(false, false, false, false, false, 13, 8, true), Is.False);
            Assert.That(AutonomousBotGroupCoordinator.CanRecruitPveMember(false, false, false, false, false, 9999, 14, true), Is.False, "no route");
        }

        [Test]
        public void AFourManNeedsATankAHealerAndALongWait()
        {
            var cls = new[] { eCharacterClass.Cleric, eCharacterClass.Wizard, eCharacterClass.Scout };
            Assert.That(AutonomousBotGroupCoordinator.PveFormationSize(eCharacterClass.Armsman, cls), Is.EqualTo(0),
                "Four bots never made a party before, and still don't for a fresh leader.");
            Assert.That(AutonomousBotGroupCoordinator.PveFormationSizeAtLeast(4, eCharacterClass.Armsman, cls), Is.EqualTo(4));
            Assert.That(AutonomousBotGroupCoordinator.PveFormationSizeAtLeast(4, eCharacterClass.Wizard,
                eCharacterClass.Theurgist, eCharacterClass.Scout, eCharacterClass.Cleric), Is.EqualTo(0), "no tank");
            Assert.That(AutonomousBotGroupCoordinator.PveFormationSizeAtLeast(4, eCharacterClass.Hero,
                eCharacterClass.Eldritch, eCharacterClass.Ranger, eCharacterClass.Enchanter), Is.EqualTo(0), "no healer");
            Assert.That(AutonomousBotGroupCoordinator.PveFormationSizeAtLeast(4, eCharacterClass.Thane,
                eCharacterClass.Healer, eCharacterClass.Runemaster, eCharacterClass.Hunter, eCharacterClass.Savage), Is.EqualTo(5),
                "Five is still preferred to four.");
        }





        [Test]
        public void NonHealersQueueOnlyWhileHealersCanCarryThem()
        {
            Assert.That(AutonomousGroupSupply.RoomForNonHealer(0, 0), Is.True, "a queue can start before a healer comes");
            Assert.That(AutonomousGroupSupply.RoomForNonHealer(0, AutonomousGroupSupply.Slack), Is.False);
            Assert.That(AutonomousGroupSupply.RoomForNonHealer(2, 14), Is.True);
            Assert.That(AutonomousGroupSupply.RoomForNonHealer(2, 15), Is.False, "two healers carry ten others plus the slack");
            Assert.That(AutonomousGroupSupply.Bucket(50), Is.EqualTo(50));
            Assert.That(AutonomousGroupSupply.Bucket(49), Is.EqualTo(40));
            Assert.That(AutonomousGroupSupply.Bucket(7), Is.EqualTo(0));
            Assert.That(AutonomousGroupSupply.ShouldQueue(null), Is.True);
        }



    }
}
