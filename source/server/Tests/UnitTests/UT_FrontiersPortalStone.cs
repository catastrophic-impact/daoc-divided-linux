using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using DOL.Database;
using DOL.Events;
using DOL.GS;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;
using DOL.GS.PacketHandler.Client.v168;
using NUnit.Framework;

namespace DOL.UnitTests
{
    [TestFixture]
    public class UT_FrontiersPortalStone : RvrBotFixture
    {
        private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

        private sealed class Traveller : GamePlayer
        {
            private Traveller() : base(null, null) { }
            public GameClient Connection;
            public bool Fighting;
            public List<(ushort Region, int X, int Y, int Z)> Moves;
            public override bool InCombat => Fighting;
            public override bool MoveTo(ushort regionID, int x, int y, int z, ushort heading)
            {
                Moves.Add((regionID, x, y, z));
                return true;
            }
            public override GameClient Client => Connection;
            public override IPacketLib Out => Client.Out;
            public override eRealm Realm { get; set; }
            public override Region CurrentRegion { get; set; }
            public override int X => 67000;
            public override int Y => 67000;
            public override int Z => 100;
            public override void Notify(DOLEvent e, object sender, EventArgs args) { }
        }

        public class Packets : DispatchProxy
        {
            public List<string> Messages = [];
            public List<(eDialogCode, ushort)> Dialogs = [];

            protected override object Invoke(MethodInfo method, object[] args)
            {
                if (method.Name == "SendMessage")
                    Messages.Add((string)args[0]);
                if (method.Name == "SendDialogBox")
                    Dialogs.Add(((eDialogCode)args[0], (ushort)args[1]));
                return null;
            }
        }

        private static Traveller Visitor(FrontiersPortalStone stone, eRealm realm, out Packets packets)
        {
            var manager = new DefaultKeepManager();
            manager.FrontierRegionsList.Add(163);
            typeof(GameServer).GetField("m_keepManager", Hidden)!.SetValue(GameServer.Instance, manager);
            var client = (GameClient)RuntimeHelpers.GetUninitializedObject(typeof(GameClient));
            typeof(GameClient).GetField("<Account>k__BackingField", Hidden)!.SetValue(client, new DbAccount { PrivLevel = 1 });
            client.Version = GameClient.eClientVersion.Version1127;
            client.Out = DispatchProxy.Create<IPacketLib, Packets>();
            packets = (Packets)client.Out;
            var player = (Traveller)RuntimeHelpers.GetUninitializedObject(typeof(Traveller));
            player.Connection = client;
            player.Moves = [];
            player.CurrentRegion = stone.CurrentRegion;
            player.Realm = realm;
            return player;
        }

        private static FrontiersPortalStone Stone(ushort zone, eRealm zoneRealm = eRealm.None, ushort regionId = 163)
        {
            var region = new Region(new RegionData { Id = regionId, Name = "test", Description = "test", Mobs = [] });
            region.Zones.Add(new Zone(region, zone, "test", 65536, 65536, 65536, 65536, zone, false, 0, false, 0, 0, 0, 0, (byte)zoneRealm));
            return new FrontiersPortalStone { CurrentRegion = region, X = 67000, Y = 67000, Z = 100 };
        }

        // The standalone WorldObjects and their zones in the modern world both have realm 0.
        [TestCase((ushort)169, eRealm.Midgard, (ushort)2)]
        [TestCase((ushort)170, eRealm.Midgard, (ushort)2)]
        [TestCase((ushort)173, eRealm.Hibernia, (ushort)3)]
        [TestCase((ushort)174, eRealm.Hibernia, (ushort)3)]
        [TestCase((ushort)175, eRealm.Albion, (ushort)1)]
        [TestCase((ushort)176, eRealm.Albion, (ushort)1)]
        public void NeutralBorderStoneOpensTheHomeWarMapForAnOrdinaryPlayer(ushort zone, eRealm realm, ushort page)
        {
            var stone = Stone(zone);
            var visitor = Visitor(stone, realm, out var packets);
            Assert.That(stone.Interact(visitor), Is.True);
            Assert.That(packets.Dialogs, Is.EqualTo(new[] { (eDialogCode.WarmapWindow, page) }));
        }

        [Test]
        public void ExplicitZoneRealmWinsAndUnknownOrNonFrontierZonesStayNeutral()
        {
            Assert.That(Stone(169, eRealm.Hibernia).Realm, Is.EqualTo(eRealm.Hibernia));
            Assert.That(Stone(177).Realm, Is.EqualTo(eRealm.None));
            Assert.That(Stone(169, regionId: 1).Realm, Is.EqualTo(eRealm.None));
        }

        [Test]
        public void WrongRealmGetsAnExplanationInsteadOfASilentClick()
        {
            var stone = Stone(170);
            var visitor = Visitor(stone, eRealm.Albion, out var packets);
            Assert.That(stone.Interact(visitor), Is.False);
            Assert.That(packets.Dialogs, Is.Empty);
            Assert.That(packets.Messages, Has.One.Contains("realm"));
        }

        private static GameKeep Keep(FrontiersPortalStone stone, eRealm realm) => new()
        {
            CurrentRegion = stone.CurrentRegion,
            DBKeep = new DbKeep { BaseLevel = 50, Realm = (byte)realm, X = stone.X, Y = stone.Y, Name = "Test Keep" }
        };

        [Test]
        public void StandaloneStoneInsideACapturableKeepFollowsOwnershipAndTowerChanges()
        {
            var stone = Stone(175);
            var keep = Keep(stone, eRealm.Midgard);
            stone.CurrentRegion.AddArea(new KeepArea(keep));
            var visitor = Visitor(stone, eRealm.Midgard, out var packets);
            Assert.That(stone.Realm, Is.EqualTo(eRealm.Midgard));
            Assert.That(stone.Interact(visitor), Is.True);
            keep.Towers.Add(new GameKeepTower { DBKeep = new DbKeep { Realm = (byte)eRealm.Albion } });
            Assert.That(stone.Interact(visitor), Is.False);
            Assert.That(packets.Messages, Has.One.Contains("tower"));
            keep.Realm = eRealm.Albion;
            Assert.That(stone.Realm, Is.EqualTo(eRealm.Albion));
            Assert.That(stone.Interact(visitor), Is.False);
            Assert.That(packets.Dialogs, Has.Count.EqualTo(1));
        }

        private static void Teleport(GamePlayer player, int keepId, GameStaticItem[] nearby) =>
            typeof(WarmapShowRequestHandler).GetMethod("Teleport", BindingFlags.Static | BindingFlags.NonPublic)!
                .Invoke(null, [player, keepId, nearby]);

        // The Windows 1.130 Teleport button sends the map selection. The 1.127
        // project client sends the server keep ID, even when the same keep is shown.
        [TestCase(GameClient.eClientVersion.Version1130, 62, 50)]
        [TestCase(GameClient.eClientVersion.Version1130, 63, 51)]
        [TestCase(GameClient.eClientVersion.Version1130, 64, 52)]
        [TestCase(GameClient.eClientVersion.Version1130, 65, 53)]
        [TestCase(GameClient.eClientVersion.Version1130, 66, 54)]
        [TestCase(GameClient.eClientVersion.Version1130, 67, 55)]   // Caer Hurbury
        [TestCase(GameClient.eClientVersion.Version1130, 68, 56)]
        [TestCase(GameClient.eClientVersion.Version1130, 82, 75)]
        [TestCase(GameClient.eClientVersion.Version1130, 83, 76)]
        [TestCase(GameClient.eClientVersion.Version1130, 84, 77)]
        [TestCase(GameClient.eClientVersion.Version1130, 85, 78)]
        [TestCase(GameClient.eClientVersion.Version1130, 86, 79)]   // Glenlock
        [TestCase(GameClient.eClientVersion.Version1130, 87, 80)]   // Fensalir
        [TestCase(GameClient.eClientVersion.Version1130, 88, 81)]
        [TestCase(GameClient.eClientVersion.Version1130, 107, 100)]
        [TestCase(GameClient.eClientVersion.Version1130, 108, 101)]
        [TestCase(GameClient.eClientVersion.Version1130, 109, 102)]
        [TestCase(GameClient.eClientVersion.Version1130, 110, 103)]
        [TestCase(GameClient.eClientVersion.Version1130, 111, 104)]
        [TestCase(GameClient.eClientVersion.Version1130, 112, 105)] // Dun Scathaig
        [TestCase(GameClient.eClientVersion.Version1130, 113, 106)]
        [TestCase(GameClient.eClientVersion.Version1130, 79, 79)]
        [TestCase(GameClient.eClientVersion.Version1130, 106, 106)]
        [TestCase(GameClient.eClientVersion.Version1127, 79, 79)]
        [TestCase(GameClient.eClientVersion.Version1115, 106, 106)]
        [TestCase(GameClient.eClientVersion.Version1114, 86, 79)]
        [TestCase(GameClient.eClientVersion.Version190, 67, 55)]
        [TestCase(GameClient.eClientVersion.Version189, 79, 79)]
        public void MapSelectionUsesTheCorrectKeepForThisClient(GameClient.eClientVersion version, int selection, int keepId)
        {
            var stone = Stone(170);
            var visitor = Visitor(stone, eRealm.Midgard, out var packets);
            visitor.Client.Version = version;
            var destination = Keep(stone, visitor.Realm);
            destination.X = 82000;
            destination.Z = 400;
            GameServer.KeepManager.Keeps[keepId] = destination;

            Teleport(visitor, selection, [stone]);

            Assert.That(visitor.Moves, Is.EqualTo(new[] { ((ushort)163, 82000, 67000, 550) }));
            Assert.That(packets.Messages, Is.Empty);
        }

        [Test]
        public void WindowsSelectionChecksTheNewFrontiersKeepEvenWhenAnotherKeepHasTheSameNumber()
        {
            var stone = Stone(170);
            var visitor = Visitor(stone, eRealm.Midgard, out var packets);
            visitor.Client.Version = GameClient.eClientVersion.Version1130;
            // 82 selects Bledmeer on the map but is Grallarhorn in Old Frontiers.
            GameServer.KeepManager.Keeps[82] = Keep(Stone(1, regionId: 100), eRealm.Midgard);
            var bledmeer = Keep(stone, eRealm.Midgard);
            bledmeer.Towers.Add(new GameKeepTower { DBKeep = new DbKeep { Realm = (byte)eRealm.Albion } });
            GameServer.KeepManager.Keeps[75] = bledmeer;

            Teleport(visitor, 82, [stone]);
            Assert.That(packets.Messages, Has.One.Contains("tower"));
            Assert.That(visitor.Moves, Is.Empty);
        }

        [Test]
        public void WindowsBorderSelectionKeepsItsOriginalId()
        {
            var stone = Stone(170);
            var visitor = Visitor(stone, eRealm.Midgard, out var packets);
            visitor.Client.Version = GameClient.eClientVersion.Version1130;
            Teleport(visitor, 4, [stone]);
            Assert.That(visitor.Moves, Is.EqualTo(new[] { ((ushort)163, 715179, 365101, 9432) }));
            Assert.That(packets.Messages, Is.Empty);
        }

        [Test]
        public void OrdinaryPlayerCanPortToFriendlyKeepAndBackToBorder()
        {
            var stone = Stone(170);
            var visitor = Visitor(stone, eRealm.Midgard, out var packets);
            var destination = Keep(stone, eRealm.Midgard);
            destination.X = 82000;
            destination.Z = 400;
            GameServer.KeepManager.Keeps[75] = destination;
            Teleport(visitor, 75, [stone]);
            Assert.That(visitor.Moves, Is.EqualTo(new[] { ((ushort)163, 82000, 67000, 550) }));
            Teleport(visitor, 3, [stone]);
            Assert.That(visitor.Moves[1], Is.EqualTo(((ushort)163, 651460, 313758, 9432)));
            Assert.That(packets.Messages, Is.Empty);
        }

        [Test]
        public void DestinationWithAPortalStoneUsesItsPositionInsteadOfTheKeepCenter()
        {
            var stone = Stone(175);
            var visitor = Visitor(stone, eRealm.Albion, out var packets);
            var destination = Keep(stone, eRealm.Albion);
            destination.TeleportStone = new FrontiersPortalStone { X = 72000, Y = 80000, Z = 300 };
            GameServer.KeepManager.Keeps[50] = destination;
            Teleport(visitor, 50, [stone]);
            Assert.That(visitor.Moves, Has.Count.EqualTo(1));
            var move = visitor.Moves[0];
            Assert.That(move.X, Is.InRange(71850, 72150));
            Assert.That(move.Y, Is.InRange(79850, 80150));
            Assert.That(move.Z, Is.EqualTo(300));
            Assert.That(packets.Messages, Is.Empty);
        }

        [Test]
        public void DepartureRechecksSourceAndDestinationAfterMapOpens()
        {
            var stone = Stone(175);
            var visitor = Visitor(stone, eRealm.Midgard, out var packets);
            var origin = Keep(stone, eRealm.Midgard);
            var destination = Keep(stone, eRealm.Midgard);
            stone.Component = (GameKeepComponent)RuntimeHelpers.GetUninitializedObject(typeof(GameKeepComponent));
            stone.Component.Keep = origin;
            GameServer.KeepManager.Keeps[75] = destination;
            Assert.That(stone.Interact(visitor), Is.True);

            origin.Realm = eRealm.Albion;
            Teleport(visitor, 75, [stone]);
            Assert.That(packets.Messages[^1], Does.Contain("realm"));
            origin.Realm = eRealm.Midgard;
            origin.LastAttackedByEnemyTick = Math.Max(1, stone.CurrentRegion.Time);
            Teleport(visitor, 75, [stone]);
            Assert.That(packets.Messages[^1], Does.Contain("under attack"));
            origin.LastAttackedByEnemyTick = 0;
            destination.Towers.Add(new GameKeepTower { DBKeep = new DbKeep { Realm = (byte)eRealm.Hibernia } });
            Teleport(visitor, 75, [stone]);
            Assert.That(packets.Messages[^1], Does.Contain("tower"));
            destination.Realm = eRealm.Hibernia;
            Teleport(visitor, 75, [stone]);
            Assert.That(packets.Messages[^1], Does.Contain("realm"));
            Assert.That(visitor.Moves, Is.Empty);
        }

        [Test]
        public void TravellerMustBeNearAValidStoneOutOfCombatInNewFrontiersWithoutARelic()
        {
            var stone = Stone(173);
            var visitor = Visitor(stone, eRealm.Hibernia, out var packets);
            Teleport(visitor, 5, []);
            Assert.That(packets.Messages[^1], Does.Contain("near"));
            visitor.Fighting = true;
            Teleport(visitor, 5, [stone]);
            Assert.That(packets.Messages[^1], Does.Contain("combat"));
            visitor.Fighting = false;
            visitor.CurrentRegion = Stone(173, regionId: 1).CurrentRegion;
            Teleport(visitor, 5, [stone]);
            Assert.That(packets.Messages[^1], Does.Contain("New Frontiers"));
            visitor.CurrentRegion = stone.CurrentRegion;
            typeof(GameLiving).GetField("<TempProperties>k__BackingField", Hidden)!.SetValue(visitor, new PropertyCollection());
            visitor.TempProperties.SetProperty(GameRelic.PLAYER_CARRY_RELIC_WEAK, (GameRelic)RuntimeHelpers.GetUninitializedObject(typeof(GameRelic)));
            Assert.That(stone.Interact(visitor), Is.False);
            Teleport(visitor, 5, [stone]);
            Assert.That(packets.Messages, Has.Exactly(2).EqualTo(GameRelic.CarrierPortRefusal));
            Assert.That(visitor.Moves, Is.Empty);
        }
    }
}
