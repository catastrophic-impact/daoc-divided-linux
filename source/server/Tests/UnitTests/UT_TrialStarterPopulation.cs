using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using DOL.AI.Brain;
using DOL.Database;
using DOL.GS;
using DOL.GS.PropertyCalc;
using DOL.GS.ServerProperties;
using DOL.GS.ServerRules;
using DOL.GS.Trials;
using DOL.Logging;
using NUnit.Framework;

namespace DOL.UnitTests
{
    [TestFixture, NonParallelizable]
    public class UT_TrialStarterPopulation
    {
        [OneTimeSetUp]
        public void InitializeLogging() => LoggerManager.InitializeWithExplicitLibrary(null, LogLibrary.None);

        private sealed class Server : GameServer
        {
            protected override IServerRules ServerRulesImpl => new NormalServerRules();

            public void SetUpNpcs()
            {
                m_database = DispatchProxy.Create<IObjectDatabase, UT_UnobservedConcentration.EmptyReads>();
                NpcManager = new NpcManager(this);
            }
        }

        [TestCase((ushort)37)]
        [TestCase((ushort)80)]
        [TestCase((ushort)137)]
        public void TwilightClearsOnlyHostilesInRangeBeforeFirstZoneTick(ushort id)
        {
            // GameServerEvent.Started populates the trials before the first ZoneService tick.
            Assert.That(WorldMgr.Regions, Is.Empty, "Populate must only see our isolated trial region");
            GameServer previous = GameServer.Instance;
            var server = (Server)RuntimeHelpers.GetUninitializedObject(typeof(Server));
            var calculators = (IPropertyCalculator[])typeof(GameLiving)
                .GetField("m_propertyCalc", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
            IPropertyCalculator previousHealth = calculators[(int)eProperty.MaxHealth];
            IPropertyCalculator previousSpeed = calculators[(int)eProperty.MaxSpeed];
            short previousCon = Properties.MOB_AUTOSET_CON_BASE;
            // An earlier catalog test may have created TrialManager.Log before logging was initialized.
            FieldInfo logQueue = typeof(Logger).GetField("_queueProcessor", BindingFlags.Instance | BindingFlags.NonPublic);
            object previousQueue = logQueue.GetValue(TrialManager.Log);
            var region = new Region(new RegionData { Id = id, Name = "Twilight", Description = "Twilight", Mobs = [] });
            var created = new List<GameNPC>();
            try
            {
                GameServer.LoadTestDouble(server);
                if (previousQueue == null)
                    logQueue.SetValue(TrialManager.Log, logQueue.GetValue(LoggerManager.Create(typeof(TrialManager))));
                server.SetUpNpcs();
                calculators[(int)eProperty.MaxHealth] = new MaxHealthCalculator();
                calculators[(int)eProperty.MaxSpeed] = new MaxSpeedCalculator();
                Properties.MOB_AUTOSET_CON_BASE = 30; // Normal server default, including for level-one construction.
                WorldMgr.Regions.Add(id, region);
                region.Zones.Add(new Zone(region, id, "Twilight", 0, 0, 65536, 65536, id, false, 0, false, 0, 0, 0, 0, 0));
                TrialDefinition trial = TrialCatalog.Find("3.1");
                TrialPoint at = trial.Anchor;
                GameNPC Place(string name, int dx = 0, int dz = 0, int aggro = 100)
                {
                    var npc = new GameNPC(new StandardMobBrain { AggroLevel = aggro })
                    {
                        Name = name, Level = 65, CurrentRegion = region, X = at.X + dx, Y = at.Y, Z = at.Z + dz
                    };
                    created.Add(npc);
                    Assert.That(npc.AddToWorld(), Is.True);
                    Assert.That(npc.IsAlive, Is.True, $"{name} health {npc.Health}");
                    return npc;
                }

                GameNPC dismantler = Place("gorgon dismantler");
                GameNPC keeper = Place("gorgon keeper", trial.ClearRadius);
                GameNPC outside = Place("outside", trial.ClearRadius + 1);
                GameNPC floor = Place("other floor", dz: trial.ClearRadius + 1);
                GameNPC neutral = Place("passive", aggro: 0);
                Assert.That(TrialManager.ShouldClear(dismantler), Is.True);
                Assert.That(WorldMgr.GetNPCsFromRegion(id), Does.Contain(dismantler));
                Assert.That(WorldMgr.GetNPCsCloseToSpot(id, at.X, at.Y, at.Z, (ushort)trial.ClearRadius), Is.Empty);

                TrialManager.Populate();

                Assert.That(TrialManager.AllStarters.Any(s => s.CurrentRegion == region && s.Definition == trial), Is.True);
                Assert.That(WorldMgr.GetNPCsFromRegion(id).Where(created.Contains),
                    Is.EquivalentTo(new[] { outside, floor, neutral }));
                foreach (GameNPC removed in new[] { dismantler, keeper })
                {
                    Assert.That(removed.ObjectState, Is.EqualTo(GameObject.eObjectState.Deleted));
                    Assert.That(removed.SubZoneObject.DestinationSubZone, Is.Null, "No delayed insertion on the first tick");
                }
            }
            finally
            {
                try
                {
                    foreach (GameNPC npc in region.Objects.OfType<GameNPC>().Concat(created).Distinct().ToArray())
                    {
                        if (npc.ObjectState == GameObject.eObjectState.Active)
                            npc.Delete();
                        npc.SubZoneObject.OnSubZoneTransition();
                    }
                }
                finally
                {
                    WorldMgr.Regions.Remove(id);
                    ((List<TrialStarter>)TrialManager.AllStarters).RemoveAll(s => s.CurrentRegion == region);
                    calculators[(int)eProperty.MaxHealth] = previousHealth;
                    calculators[(int)eProperty.MaxSpeed] = previousSpeed;
                    Properties.MOB_AUTOSET_CON_BASE = previousCon;
                    logQueue.SetValue(TrialManager.Log, previousQueue);
                    GameServer.LoadTestDouble(previous);
                }
            }
        }
    }
}
