using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using DOL.GS;
using NUnit.Framework;
using static DOL.UnitTests.DutyLeaseTestKit;

namespace DOL.UnitTests
{
    [TestFixture, NonParallelizable]
    public class UT_FormationBudget : DutyLeaseFixture
    {
        [Test]
        public void SimultaneousPassesRunOnSeparateTicksAndKeepTheirOwnCadence()
        {
            long pve = 0, rvr = 0;
            Assert.That(AutonomousBotGroupCoordinator.TakeDueFormation(100, ref pve, ref rvr), Is.EqualTo(eAutonomousObjectiveKind.GroupPve));
            Assert.That((pve, rvr), Is.EqualTo((15_100L, 0L)));

            // A slow PvE route must leave the RvR pass due immediately, without another 15-second wait.
            Assert.That(AutonomousBotGroupCoordinator.TakeDueFormation(855, ref pve, ref rvr), Is.EqualTo(eAutonomousObjectiveKind.RvR));
            Assert.That((pve, rvr), Is.EqualTo((15_100L, 15_855L)));
            Assert.That(AutonomousBotGroupCoordinator.TakeDueFormation(15_099, ref pve, ref rvr), Is.Null);
            Assert.That(AutonomousBotGroupCoordinator.TakeDueFormation(15_100, ref pve, ref rvr), Is.EqualTo(eAutonomousObjectiveKind.GroupPve));
            Assert.That(AutonomousBotGroupCoordinator.TakeDueFormation(15_855, ref pve, ref rvr), Is.EqualTo(eAutonomousObjectiveKind.RvR));
        }

        [Test]
        public void OldestOverduePassWinsEvenWhenBothHaveWaitedALongTime()
        {
            long pve = 2_000, rvr = 1_000;
            Assert.That(AutonomousBotGroupCoordinator.TakeDueFormation(30_000, ref pve, ref rvr), Is.EqualTo(eAutonomousObjectiveKind.RvR));
            Assert.That(AutonomousBotGroupCoordinator.TakeDueFormation(46_010, ref pve, ref rvr), Is.EqualTo(eAutonomousObjectiveKind.GroupPve));
            Assert.That(AutonomousBotGroupCoordinator.TakeDueFormation(46_020, ref pve, ref rvr), Is.EqualTo(eAutonomousObjectiveKind.RvR));
            Assert.That(AutonomousBotGroupCoordinator.TakeDueFormation(46_030, ref pve, ref rvr), Is.Null);
        }

        private static Group Party(params GameBot[] bots)
        {
            var group = new Group(bots[0]);
            var members = (List<GameLiving>)typeof(Group).GetField("_groupMembers", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(group)!;
            foreach (GameBot bot in bots)
            {
                bot.ObjectState = GameObject.eObjectState.Active;
                members.Add(bot);
                bot.Group = group;
            }
            return group;
        }

        private static bool Attempt(Group group, GameBot leader, Func<long> elapsed)
        {
            var start = typeof(AutonomousBotGroupCoordinator).GetMethod("StartFormation", BindingFlags.Static | BindingFlags.NonPublic)!;
            object[] args = { group, leader, 2, eAutonomousObjectiveKind.GroupPve, elapsed, false };
            Assert.That(start.Invoke(null, args), Is.Null, "these probes have no reachable meeting point");
            return (bool)args[5];
        }

        [Test]
        public void ADeferredPartyKeepsItsAssignmentAndCanRetryWithAFreshBudget()
        {
            Bot leader = Gamebot(20, eRealm.Midgard, "GroupPve");
            Bot other = Gamebot(20, eRealm.Midgard, "GroupPve");
            leader.PersistentRecord.ObjectiveAssignmentId = "waiting";
            leader.Region = 101;
            leader.CurrentRegion = (Region)RuntimeHelpers.GetUninitializedObject(typeof(Region));
            Group first = Party(leader, other);
            // Jordheim has a fixed first anchor. Spend the budget between starting the search and projecting it.
            int reads = 0;
            Assert.That(Attempt(first, leader, () => ++reads == 1 ? 299L : 300L), Is.True);
            Assert.That(reads, Is.EqualTo(2));
            Assert.That(first.MemberCount, Is.Zero);
            Assert.That(AutonomousObjectiveAssignments.IsAwaitingGroupMatchmaking(leader), Is.True);
            Assert.That(AutonomousObjectiveAssignments.IsAwaitingGroupMatchmaking(other), Is.True);
            Assert.That(leader.PersistentRecord.ObjectiveAssignmentId, Is.EqualTo("waiting"));

            // With time left, an actual failure is handed back to the ordinary unmatched-party path.
            leader.CurrentRegion = null;
            Group retry = Party(leader, other);
            try
            {
                Assert.That(Attempt(retry, leader, () => 299L), Is.False);
                Assert.That(retry.MemberCount, Is.EqualTo(2));
            }
            finally
            {
                retry.DisbandGroup();
            }
        }

        [Test]
        public void AnAlreadySpentPassSkipsTheSearchAndReleasesBothBots()
        {
            Bot leader = Gamebot(20, objective: "GroupPve");
            Bot other = Gamebot(20, objective: "GroupPve");
            Group group = Party(leader, other);
            Assert.That(Attempt(group, leader, () => 2817L), Is.True);
            Assert.That(leader.Group, Is.Null);
            Assert.That(other.Group, Is.Null);
        }
    }
}
