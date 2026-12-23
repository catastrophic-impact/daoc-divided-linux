using System.Linq;
using System.Runtime.CompilerServices;
using DOL.Database;
using DOL.GS.Keeps;
using NUnit.Framework;

namespace DOL.GS.Tests
{
    // DR-675: lowering a keep from level 5 to 4 drops one patrol guard, but its Keep.Guards entry stayed behind.
    [TestFixture, NonParallelizable]
    public class UT_KeepPatrolLowerLevel
    {
        // A guard that is not in the world. Delete only records the call: the real one needs a running server, and the
        // registry entry is the patrol's job (GameKeepGuard.Delete only removes hook point guards).
        private sealed class StandingGuard : GuardFighter
        {
            public bool Deleted;
            public override bool IsAlive => false;
            public override void Delete() => Deleted = true;
        }

        // The guard constructor needs a running server, so the guard is built without it (as UT_CrauchonResponseRoutes
        // does) and given only the parts the patrol code reads.
        private static StandingGuard Guard(GameKeepComponent component, Patrol patrol)
        {
            var guard = (StandingGuard)RuntimeHelpers.GetUninitializedObject(typeof(StandingGuard));
            guard.SpawnPoint = new Point3D();
            // GameNPC hides GameLiving's movementComponent field; the constructor sets both, so set both here.
            var movement = new NpcMovementComponent(guard);
            guard.movementComponent = movement;
            ((GameLiving)guard).movementComponent = movement;
            guard.Component = component;
            guard.PatrolGroup = patrol;
            return guard;
        }

        [Test]
        public void DroppingTheThirdPatrolGuardRemovesItFromTheKeepRegistry()
        {
            using var server = new DOL.UnitTests.EpicTestServerScope();
            var keep = new GameKeep { DBKeep = new DbKeep { KeepID = 50, Level = 5, BaseLevel = 50, Realm = 1 } };
            var component = new GameKeepComponent { Keep = keep, ID = 0 };
            var patrol = new Patrol(component) { PatrolID = "Keep_Patrol" };

            // A hook point guard of the same keep must stay registered.
            var postGuard = Guard(component, null);
            keep.Guards.Add("hookpoint", postGuard);

            // Level 5: three patrol guards, each registered under a random key as CreatePatrolGuard does.
            var patrolGuards = Enumerable.Range(0, 3).Select(_ => Guard(component, patrol)).ToList();
            foreach (var guard in patrolGuards)
            {
                patrol.PatrolGuards.Add(guard);
                keep.Guards.Add(DOL.Database.UniqueID.IdGenerator.GenerateID(), guard);
            }

            keep.DBKeep.Level = 4;
            patrol.ChangePatrolLevel();

            Assert.That(patrol.PatrolGuards, Is.EqualTo(patrolGuards.Take(2)));
            Assert.That(patrolGuards[2].Deleted, Is.True);
            Assert.That(keep.Guards.Values, Has.No.Member(patrolGuards[2]));
            Assert.That(keep.Guards.Values, Is.EquivalentTo(new GameKeepGuard[] { postGuard, patrolGuards[0], patrolGuards[1] }));
        }
    }
}
