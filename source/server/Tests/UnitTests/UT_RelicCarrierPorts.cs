using System.Reflection;
using System.Runtime.CompilerServices;
using DOL.Database;
using DOL.GS;
using DOL.GS.PacketHandler;
using DOL.GS.Scripts;
using NUnit.Framework;

namespace DOL.UnitTests
{
    [TestFixture]
    public class UT_RelicCarrierPortsAtDeparture : RvrBotFixture
    {
        private sealed class Traveler : GamePlayer
        {
            private Traveler() : base(null, null) { }
            public override IPacketLib Out => new BotDummyPacketLib();
            public bool AllowMove;
            public int Attempts;
            public System.Action DuringMove;
            public override bool MoveTo(GameLocation destination)
            {
                Attempts++;
                DuringMove?.Invoke();
                return AllowMove;
            }
        }

        private static void Depart(GamePlayer player, DbInventoryItem medallion)
        {
            var destination = new GameLocation("Midgard", 100, 704916, 738544, 5704);
            typeof(OFTeleporter).GetMethod("CompletePort", BindingFlags.Static | BindingFlags.NonPublic)!
                .Invoke(null, new object[] { player, medallion, destination });
        }

        private static Traveler InCircle(out DbInventoryItem medallion)
        {
            var player = (Traveler)RuntimeHelpers.GetUninitializedObject(typeof(Traveler));
            typeof(GameLiving).GetField("<TempProperties>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(player, new PropertyCollection());
            player.Inventory = new BotInventory();
            medallion = GameInventoryItem.Create(new DbItemTemplate
            {
                Name = "Home", Id_nb = "home_necklace", Item_Type = (int)eInventorySlot.Mythical
            });
            Assert.That(player.Inventory.AddItem(eInventorySlot.Mythical, medallion), Is.True);
            return player;
        }

        [Test]
        public void PickingUpRelicDuringCastKeepsMedallionUntilSuccessfulRetry()
        {
            Traveler player = InCircle(out var medallion);
            var relic = (GameRelic)RuntimeHelpers.GetUninitializedObject(typeof(GameRelic));
            player.TempProperties.SetProperty(GameRelic.PLAYER_CARRY_RELIC_WEAK, relic);
            player.AllowMove = true;
            Depart(player, medallion);
            Assert.That(player.Inventory.GetItem(eInventorySlot.Mythical), Is.SameAs(medallion));
            Assert.That(GameRelic.IsPlayerCarryingRelic(player), Is.True);
            Assert.That(player.Attempts, Is.Zero);

            player.TempProperties.RemoveProperty(GameRelic.PLAYER_CARRY_RELIC_WEAK);
            Depart(player, medallion);
            Assert.That(player.Attempts, Is.EqualTo(1));
            Assert.That(player.Inventory.GetItem(eInventorySlot.Mythical), Is.Null);
            Depart(player, medallion);
            Assert.That(player.Attempts, Is.EqualTo(1), "A follow-up callback cannot spend the same ticket again");
        }

        [Test]
        public void ChangingEquipmentDuringTransferCannotConsumeAReplacement()
        {
            Traveler player = InCircle(out var medallion);
            var replacement = GameInventoryItem.Create(new DbItemTemplate
            {
                Name = "Replacement", Id_nb = "city_necklace", Item_Type = (int)eInventorySlot.Mythical
            });
            player.AllowMove = true;
            player.DuringMove = () =>
            {
                player.Inventory.RemoveItem(medallion);
                player.Inventory.AddItem(eInventorySlot.Mythical, replacement);
            };
            Depart(player, medallion);
            Assert.That(player.Inventory.GetItem(eInventorySlot.Mythical), Is.SameAs(replacement));
        }

        [Test]
        public void RejectedMoveLeavesTheSameMedallionEquipped()
        {
            Traveler player = InCircle(out var medallion);
            Depart(player, medallion);
            Assert.That(player.Attempts, Is.EqualTo(1));
            Assert.That(player.Inventory.GetItem(eInventorySlot.Mythical), Is.SameAs(medallion));
        }
    }

    /// <summary>DR-289: every player teleport passes GamePlayer.MoveTo, which refuses a living relic carrier.</summary>
    [TestFixture]
    public class UT_RelicCarrierPorts
    {
        [Test]
        public void ACarrierCannotLeaveTheRegionOrJumpFar()
        {
            Assert.That(GameRelic.BlocksCarrierMove(true, true, true, 0), Is.True, "any region change");
            Assert.That(GameRelic.BlocksCarrierMove(true, true, false, 40_000), Is.True, "a same-region teleporter");
            Assert.That(GameRelic.BlocksCarrierMove(true, true, false, GameRelic.CarrierShortMoveLimit + 1), Is.True);
        }

        [Test]
        public void ShortStepsDeadCarriersAndEveryoneElseStillMove()
        {
            Assert.That(GameRelic.BlocksCarrierMove(true, true, false, 300), Is.False, "a keep door puts you through");
            Assert.That(GameRelic.BlocksCarrierMove(true, true, false, GameRelic.CarrierShortMoveLimit), Is.False);
            Assert.That(GameRelic.BlocksCarrierMove(true, false, true, 40_000), Is.False, "a dead carrier released already");
            Assert.That(GameRelic.BlocksCarrierMove(false, true, true, 40_000), Is.False, "no relic, no limit");
        }
    }
}
