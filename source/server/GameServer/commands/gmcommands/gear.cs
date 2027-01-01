using System;
using System.Collections.Generic;
using System.Linq;
using DOL.Database;
using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
    /// <summary>
    /// daoc-divided-linux (owner 2027-01-01): an admin gears up for their class and level the way gamebots do, for testing.
    /// Merchant armour, weapon and shield below 50, droppable level-50 pieces at 50. Running it again redoes every slot:
    /// gear this command made is deleted, the admin's own goes to the backpack.
    /// </summary>
    [CmdAttribute("&gear", ePrivLevel.GM, "Equip gear for your class and level", "/gear")]
    public class GearCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        private const string Mark = "admin gear";

        public void OnCommand(GameClient client, string[] args)
        {
            GamePlayer player = client.Player;
            DbItemTemplate[] catalog = (player.Level >= 50
                    ? AutonomousStarterGear.DropCatalog(player.Realm)
                    : AutonomousStarterGear.RealmCatalog(player.Realm))
                .Where(t => GameServer.ServerRules.CheckAbilityToUseItem(player, t)).ToArray();

            DbInventoryItem held = player.Inventory.GetItem(eInventorySlot.RightHandWeapon);
            DbInventoryItem heldTwo = player.Inventory.GetItem(eInventorySlot.TwoHandWeapon);
            DbInventoryItem heldLeft = player.Inventory.GetItem(eInventorySlot.LeftHandWeapon);
            bool twoHanded = player.CharacterClass.ClassType == eClassType.ListCaster ||
                             heldTwo != null && (held == null || player.ActiveWeaponSlot == eActiveWeaponSlot.TwoHanded);
            eInventorySlot primary = twoHanded ? eInventorySlot.TwoHandWeapon : eInventorySlot.RightHandWeapon;

            // The weapon in hand decides the kind; bare-handed, the usable kind the player has trained most.
            DbInventoryItem current = twoHanded ? heldTwo : held;
            eObjectType type = current != null
                ? (eObjectType)current.Object_Type
                : catalog.Where(t => t.Item_Type == (twoHanded ? Slot.TWOHAND : Slot.RIGHTHAND) && BotWeaponStats.IsMeleeWeapon((eObjectType)t.Object_Type))
                    .Select(t => (eObjectType)t.Object_Type).Distinct()
                    .OrderByDescending(t => player.GetBaseSpecLevel(SkillBase.ObjectTypeToSpec(t))).ThenBy(t => t)
                    .FirstOrDefault();
            eObjectType offhand = heldLeft != null && BotWeaponStats.IsMeleeWeapon((eObjectType)heldLeft.Object_Type)
                ? (eObjectType)heldLeft.Object_Type : 0;

            var wants = AutonomousStarterGear.PlanSlots(_ => false, primary, type, offhand,
                offhand == 0 && player.HasAbility(Abilities.Shield), player.CharacterClass.ID == (int)eCharacterClass.Savage);
            var equipped = new List<string>();
            foreach (AutonomousStarterGear.SlotWant want in wants)
            {
                DbItemTemplate best = AutonomousStarterGear.PickBest(
                    catalog.Where(t => AutonomousStarterGear.FitsWant(t, want, player.Level)),
                    t => Math.Max(1, t.Level) * 1000 + t.DPS_AF * 10 + t.Quality, t => t.Id_nb);
                if (best == null)
                    continue;
                DbInventoryItem old = player.Inventory.GetItem(want.Slot);
                if (old != null)
                {
                    if (old.Creator == Mark)
                        player.Inventory.RemoveItem(old);
                    else
                    {
                        eInventorySlot free = player.Inventory.FindFirstEmptySlot(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                        if (free == eInventorySlot.Invalid || !player.Inventory.MoveItem(want.Slot, free, old.Count))
                        {
                            DisplayMessage(client, $"Your backpack is full: {old.Name} stays on.");
                            continue;
                        }
                    }
                }
                DbInventoryItem item = GameInventoryItem.Create(best);
                item.Creator = Mark;
                if (player.Inventory.AddItem(want.Slot, item))
                    equipped.Add(item.Name);
            }
            DisplayMessage(client, equipped.Count == 0
                ? "No gear found for your class and level."
                : $"Equipped {equipped.Count} pieces: {string.Join(", ", equipped)}.");
        }
    }
}
