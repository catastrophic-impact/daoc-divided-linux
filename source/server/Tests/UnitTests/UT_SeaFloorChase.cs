using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using DOL.Database;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// DR-030: a sea monster chasing a player on the sea floor swam up to the surface. The follow step snapped its
    /// chase point to the navmesh, and the Atlantis seas are meshed only as a sheet on the surface (sandbox seafloor,
    /// 2026-12-04: the Atlantis Tablet's triton zenes at z3912 chasing a player at z3912 swam to z7997).
    /// </summary>
    [TestFixture, NonParallelizable]
    public class UT_SeaFloorChase
    {
        private static readonly IObjectDatabase Empty = DispatchProxy.Create<IObjectDatabase, UT_UnobservedConcentration.EmptyReads>();
        private sealed class Server : GameServer { protected override IObjectDatabase DataBaseImpl => Empty; }
        private GameServer _previous;

        [SetUp] public void SetUp() { _previous = GameServer.Instance; GameServer.LoadTestDouble((Server) RuntimeHelpers.GetUninitializedObject(typeof(Server))); }
        [TearDown] public void TearDown() => GameServer.LoadTestDouble(_previous);

        private class Mob : GameNPC
        {
            public override eFlags Flags { get; set; }
        }

        private static Zone SeaZone(ushort id)
        {
            var region = new Region(new RegionData { Id = 73, Name = "test", Description = "test", Mobs = [] });
            var zone = new Zone(region, id, "test", 0, 0, 65536, 65536, id, false, 0, false, 0, 0, 0, 0, 0);
            region.Zones.Add(zone);
            return zone;
        }

        private static Pathfinder For(GameNPC.eFlags flags, int spawnZ)
        {
            var mob = (Mob) RuntimeHelpers.GetUninitializedObject(typeof(Mob));
            mob.Flags = flags;
            mob.SpawnPoint = new Point3D(1000, 1000, spawnZ);
            return new Pathfinder(mob);
        }

        [TestCase(GameNPC.eFlags.SWIMMING, 3912, true)]   // an artifact encounter's sea monster
        [TestCase(GameNPC.eFlags.FLYING, 9000, true)]
        [TestCase((GameNPC.eFlags) 0, 1306, true)]        // a sea-floor spawn without the flag (Staff of the Gods sharks)
        [TestCase((GameNPC.eFlags) 0, 8040, false)]       // an island monster still uses the mesh
        public void SeaMonstersNeverUseTheMesh(GameNPC.eFlags flags, int spawnZ, bool offMesh)
        {
            Assert.That(For(flags, spawnZ).MovesOffMesh(SeaZone(74)), Is.EqualTo(offMesh));
        }

        [Test]
        public void TheChaseSkipsTheMeshSnapForThem()
        {
            string source = File.ReadAllText(Path.Combine(TestContext.CurrentContext.TestDirectory,
                "..", "..", "..", "..", "GameServer", "ECS-Components", "NpcMovementComponent.cs"));
            Assert.That(source, Does.Contain("if (!_pathfinder.MovesOffMesh(Owner.CurrentZone) && !TrySnapToMesh(ref destination))"));
        }
    }
}
