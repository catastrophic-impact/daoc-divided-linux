using DOL.Database;
using DOL.GS.Keeps;
using NUnit.Framework;

namespace DOL.GS.Tests
{
    [TestFixture, NonParallelizable]
    public class UT_KeepPatrolRefill
    {
        private sealed class Tower : GameKeepTower
        {
            public override int Height => 1;
        }

        [Test]
        public void DunBolgClaimReusesThePatrolAlreadyRegisteredAtSpawn()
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
            component.Positions[spawn.TemplateID] = new DbKeepPosition[] { spawn, null, null, null };

            // ChangeLevel refills a component after the tower's patrol is already in the world.
            var original = new Patrol(component) { PatrolID = spawn.TemplateID, SpawnPosition = spawn };
            tower.Patrols.Add(original.PatrolID, original);
            component.FillPositions();
            component.FillPositions();

            Assert.That(tower.Patrols, Has.Count.EqualTo(1));
            Assert.That(tower.Patrols[spawn.TemplateID], Is.SameAs(original));
            original.DeletePatrol();
            Assert.That(tower.Patrols, Is.Empty);
        }
    }
}
