using System.Runtime.CompilerServices;
using DOL.Database;
using DOL.GS.Keeps;
using NUnit.Framework;

namespace DOL.GS.Tests
{
    // DR-674: /keepguard path save calls Patrol.InitialiseGuards() on a patrol that is already in Keep.Patrols.
    [TestFixture, NonParallelizable]
    public class UT_KeepPatrolPathSave
    {
        private sealed class Tower : GameKeepTower
        {
            public override int Height => 1;
        }

        // A guard that is not in the world, so the patrol only repositions and re-paths it.
        private sealed class StandingGuard : GuardFighter
        {
            public override bool IsAlive => false;
        }

        // The guard constructor needs a running server, so the guard is built without it (as UT_CrauchonResponseRoutes
        // does) and given only the parts the patrol code reads.
        internal static T Guard<T>(GameKeepComponent component, Patrol patrol) where T : GameKeepGuard
        {
            var guard = (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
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
        public void InitialisingARegisteredPatrolAgainKeepsOneRegistration()
        {
            using var server = new DOL.UnitTests.EpicTestServerScope();
            var tower = new Tower { DBKeep = new DbKeep { KeepID = 358, Level = 4, BaseLevel = 50, Realm = 3 } };
            var component = new GameKeepComponent { Keep = tower, ID = 0, Skin = (int)GameKeepComponent.eComponentSkin.NewSkinTower };
            var spawn = new DbKeepPosition
            {
                ClassType = typeof(Patrol).FullName,
                ComponentSkin = component.Skin,
                TemplateID = "Tower_Patrol_new",
                Height = 0
            };

            var patrol = new Patrol(component) { PatrolID = spawn.TemplateID, SpawnPosition = spawn };
            // A tower patrol has one guard and it is already out, so saving a path must not create another.
            var guard = Guard<StandingGuard>(component, patrol);
            patrol.PatrolGuards.Add(guard);
            tower.Patrols.Add(patrol.PatrolID, patrol);

            Assert.DoesNotThrow(() => patrol.InitialiseGuards());

            Assert.That(tower.Patrols, Has.Count.EqualTo(1));
            Assert.That(tower.Patrols[patrol.PatrolID], Is.SameAs(patrol));
            Assert.That(patrol.PatrolGuards, Is.EquivalentTo(new[] { guard }));
        }
    }
}
