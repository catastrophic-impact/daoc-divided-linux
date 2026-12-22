using System;
using DOL.Database;

namespace DOL.GS
{
    /// <summary>Equipment eligibility only; never changes the combat damage formula.</summary>
    public static class BotWeaponStats
    {
        // The normal weapon DPS reference, stored in tenths, expressed exactly
        // in integers. This is an equipment invariant, not a damage multiplier.
        public static int NormalDps(int itemLevel) => 12 + 3 * Math.Clamp(itemLevel, 0, 51);

        public static bool IsMeleeWeapon(eObjectType type) => type is
            eObjectType.CrushingWeapon or eObjectType.SlashingWeapon or eObjectType.ThrustWeapon or
            eObjectType.TwoHandedWeapon or eObjectType.PolearmWeapon or eObjectType.Staff or
            eObjectType.Sword or eObjectType.Hammer or eObjectType.Axe or eObjectType.LeftAxe or
            eObjectType.Spear or eObjectType.HandToHand or eObjectType.Blades or eObjectType.Blunt or
            eObjectType.Piercing or eObjectType.LargeWeapons or eObjectType.CelticSpear or
            eObjectType.Flexible or eObjectType.Scythe or eObjectType.MaulerStaff or eObjectType.FistWraps;

        private static bool HasDamageFields(DbItemTemplate item, int minimumDps) =>
            item.DPS_AF >= minimumDps && item.SPD_ABS > 0 &&
            item.Quality > 0 && item.MaxCondition > 0;

        // Earned loot retains its authored level/stats. Reject only unusable
        // melee data, including sub-1-DPS outliers; normal training weapons
        // are level zero / 1.2 DPS and must remain valid.
        public static bool HasFunctionalMeleeStats(DbItemTemplate item) => item != null &&
            (!IsMeleeWeapon((eObjectType)item.Object_Type) || HasDamageFields(item, 10));

        public static bool HasFunctionalMeleeStats(DbInventoryItem item) => item?.Template != null &&
            HasFunctionalMeleeStats(item.Template) &&
            (!IsMeleeWeapon((eObjectType)item.Object_Type) || item.Condition > 0);

        /// <summary>
        /// Runtime melee-slot validation shared by autonomous and temporary
        /// bots.  Merely occupying a weapon slot is not enough: old generated
        /// loadouts can contain a focus staff or another class-incompatible
        /// item, which made a Savage select it instead of closing with a legal
        /// axe or hand-to-hand weapon.
        /// </summary>
        public static bool IsConfiguredMeleeWeapon(GameBot bot, DbItemTemplate item)
        {
            if (bot == null || item == null || !IsMeleeWeapon((eObjectType)item.Object_Type))
                return false;

            BotSpec spec = bot.BotSpec;
            // An account companion uses what its player gives it (Discord 2026-11-18, DR-391): any melee weapon it is
            // trained for. Matching its build plan's rolled weapon type made a Paladin holding a crush hammer on a slash
            // plan refuse to swing, or make and wield a starter weapon of the plan's type instead.
            if (spec == null || bot.IsAccountCompanion || spec.WeaponOneType == 0 && spec.WeaponTwoType == 0)
                return HasConfiguredWeaponProficiency(bot, item);

            eObjectType type = (eObjectType)item.Object_Type;
            return MatchesBuild(spec, type);
        }

        /// <summary>
        /// Every class can equip a small shield, but a staff or two-handed build never has a hand free for one.
        /// </summary>
        public static bool ShieldFitsBuild(GameBot bot) => bot?.BotSpec is not { Is2H: true };

        public static bool MatchesBuild(BotSpec spec, eObjectType type)
        {
            if (type == spec.WeaponOneType && type != 0) return true;
            if (type != spec.WeaponTwoType || type == 0) return false;
            if (spec.SpecType == eSpecType.LeftAxe && type is eObjectType.Axe or eObjectType.LeftAxe) return true;
            string line = SkillBase.ObjectTypeToSpec(type);
            foreach (BotSpecLine planned in spec.SpecLines)
                if (planned.Spec == line && planned.SpecCap > 1) return true;
            return false;
        }

        public static bool CanUseMelee(GameBot bot, DbInventoryItem item) =>
            bot != null && item?.Template != null &&
            IsConfiguredMeleeWeapon(bot, item.Template) &&
            HasFunctionalMeleeStats(item) &&
            MeetsLevelRequirement(bot, item) &&
            HasConfiguredWeaponProficiency(bot, item.Template);

        /// <summary>
        /// DR-580: a player swings a weapon whose "level required" is above its level (the requirement only gates the
        /// weapon's procs, charges and bonuses), so an account companion does too. A level 40 Blademaster handed level
        /// 45-50 drops held them and stood idle in every fight. World bots keep the gate: it drives their gear picks.
        /// </summary>
        public static bool MeetsLevelRequirement(GameBot bot, DbInventoryItem item) =>
            bot != null && item != null && (bot.IsAccountCompanion || item.LevelRequirement <= bot.Level);

        /// <summary>
        /// Reavers can have a real Flexible specialization while their
        /// generated ability list is still catching up after a persisted
        /// build is loaded.  The server's normal item check keys off the
        /// ability object, so that short load window made a legal one-handed
        /// flexible weapon look unusable and caused repeated starter-weapon
        /// warnings.  Keep the normal ability gate for every other class and
        /// accept Flexible only when the Reaver has actually trained the line.
        /// </summary>
        public static bool HasConfiguredWeaponProficiency(GameBot bot, DbItemTemplate item)
        {
            if (bot == null || item == null)
                return false;
            if (bot.HasAbilityToUseItem(item))
                return true;
            return bot.CharacterClass?.ID == (int)eCharacterClass.Reaver &&
                   (eObjectType)item.Object_Type == eObjectType.Flexible &&
                   bot.GetModifiedSpecLevel(Specs.Flexible) > 0;
        }

        // Midgard spears and Mauler staves are two-handed too: spear Valkyries and Storm Sovereigns and staff
        // Maulers otherwise got their one-handed fallback as the starter and never used their two-handed styles.
        public static eObjectType PrimaryType(eObjectType first, eObjectType second, bool twoHanded) =>
            twoHanded && second is eObjectType.TwoHandedWeapon or eObjectType.PolearmWeapon or
                eObjectType.LargeWeapons or eObjectType.CelticSpear or eObjectType.Scythe or
                eObjectType.Spear or eObjectType.MaulerStaff ? second :
                first != 0 ? first : second;

        /// <summary>The class rule players get (no class = test or legacy NPC: allowed).</summary>
        public static bool CanWieldOffhandWeapon(GameBot bot) => bot?.CharacterClass?.CanUseLefthandedWeapon != false;

        public static bool FitsConfiguredSlot(GameBot bot, DbInventoryItem item, eInventorySlot slot)
        {
            if (!CanUseMelee(bot, item)) return false;
            if (slot is eInventorySlot.RightHandWeapon or eInventorySlot.LeftHandWeapon &&
                (item.Item_Type == Slot.TWOHAND || item.Hand == 1)) return false;
            // DR-580: a player may keep a one-hander in the two-hand slot and swing it from there; an account companion
            // whose player did so used to hold it and never swing.
            if (slot == eInventorySlot.TwoHandWeapon && item.Item_Type != Slot.TWOHAND &&
                !(bot.IsAccountCompanion && item.Item_Type is Slot.RIGHTHAND or Slot.LEFTHAND)) return false;
            // Only dual-wield classes swing an offhand weapon. Bards, Druids and Champions put
            // left-hand-capable loot there and lost their shield slot to a weapon they never used.
            if (slot == eInventorySlot.LeftHandWeapon && !CanWieldOffhandWeapon(bot)) return false;
            if (slot == eInventorySlot.LeftHandWeapon && bot.BotSpec?.SpecType == eSpecType.LeftAxe)
                return item.Object_Type is (int)eObjectType.Axe or (int)eObjectType.LeftAxe;
            // DR-489: an account companion swings the main-hand weapon its player gave it, of any type it can use.
            if (slot is eInventorySlot.RightHandWeapon or eInventorySlot.TwoHandWeapon &&
                bot.BotSpec?.SpecType == eSpecType.LeftAxe && !bot.IsAccountCompanion)
                return item.Object_Type == (int)bot.BotSpec.WeaponOneType;
            return true;
        }

        /// <summary>
        /// Identifies only the old GameBot-generated inventory rows whose
        /// unique template was never persisted.  Their relation loads as the
        /// blank DbItemTemplate placeholder and can occupy a weapon slot while
        /// being impossible to equip.  Earned loot and valid unique items are
        /// deliberately excluded.
        /// </summary>
        public static bool IsBrokenGeneratedFallback(DbInventoryItem item) =>
            item != null &&
            string.Equals(item.Creator, nameof(GameBot), StringComparison.Ordinal) &&
            !string.IsNullOrWhiteSpace(item.UTemplate_Id) &&
            string.IsNullOrWhiteSpace(item.ITemplate_Id) &&
            item.Template is not DbItemUnique;

        public static bool NeedsCompanionDamageStats(eObjectType type) =>
            IsMeleeWeapon(type) || BotRangedCombat.IsRangedWeaponType(type);

        public static bool IsNormalCompanionWeapon(DbItemTemplate item) => item != null &&
            (!NeedsCompanionDamageStats((eObjectType)item.Object_Type) ||
                (HasDamageFields(item, NormalDps(item.Level)) && item.SPD_ABS >= 20 &&
                    item.Quality >= 85 && item.MaxDurability > 0));
    }
}
