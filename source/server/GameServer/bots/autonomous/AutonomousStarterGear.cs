using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using DOL.Database;

namespace DOL.GS
{
    /// <summary>
    /// Starter gear for an autonomous gamebot that arrives already trained above level 1 (Living Server 1.2; owner
    /// 2026-11-15, "Arrive with starter gear": "The launcher gives each bot common merchant-quality gear for its level, as if
    /// it had leveled normally"). Owner's PC, build 0026378, Thidranki 13:45-14:00: 183 of 410 bot deaths there had
    /// armorPieces=0, and storms of about 20 "+ Lv.20" bots (levels 20-24, no armour) all died before the keep gate.
    ///
    /// Once per bot, on the login that first sees it: each empty armour slot its class can wear, its build's empty weapon
    /// slot(s) and, for a sword-and-board build, an empty shield slot get the best plain item its own realm's merchants sell
    /// for coin at its level. The items are real merchant templates (no new templates, nothing magical, dropped or crafted),
    /// legal for the bot by the same rules its vendor upgrades use (AutonomousBotEconomy.CanUseEquipment), and free: its coin
    /// is not touched. Nothing it already wears is moved or replaced. Gamebots that start at level 1 still start without
    /// armour and earn it (owner's rule); companions (/spawn) and real players never reach this code.
    /// </summary>
    public static class AutonomousStarterGear
    {
        /// <summary>The token appended to offline_world_bots.SerializedAbilities once the gear was given.</summary>
        public const string MarkerKey = "starter-gear";

        /// <summary>The six armour slots, in the order the gear is chosen and logged.</summary>
        public static readonly eInventorySlot[] ArmorSlots =
        [
            eInventorySlot.TorsoArmor, eInventorySlot.LegsArmor, eInventorySlot.ArmsArmor,
            eInventorySlot.HeadArmor, eInventorySlot.HandsArmor, eInventorySlot.FeetArmor,
        ];

        /// <summary>One slot the gear may fill, and the item kind that slot takes.</summary>
        public readonly record struct SlotWant(eInventorySlot Slot, eObjectType WeaponType, bool Shield)
        {
            public bool IsArmor => WeaponType == 0 && !Shield;
        }

        public sealed record Result(bool Given, IReadOnlyList<(eInventorySlot Slot, DbItemTemplate Item)> Pieces, string Reason);

        /// <summary>
        /// Whether a gamebot gets its starter gear on this login. Pure.
        /// <para>Never twice (<paramref name="alreadyGiven"/>), never at level 1 (gamebots start without armour and earn
        /// it), and never while it wears any armour: gear it found or bought stays as it is.</para>
        /// <para>A bot that arrives trained on this login (<see cref="GameBot.ArrivesTrained"/>: never saved and made above
        /// level 1, i.e. the launcher's "+ Lv.20" or "+ Lv.50") qualifies. So does one saved before this rule existed that
        /// still wears no armour and is bound in its realm's capital: the launcher binds a bot it makes above level 1 there
        /// (and the server never rebinds a gamebot), while a "+ Lv.1" bot is bound in a Classic or Shrouded Isles starting
        /// area. Those are the "+ Lv.20" bots added before this build that have been fighting without armour.</para>
        /// </summary>
        public static bool Qualifies(int level, bool arrivesTrainedNow, bool alreadyGiven, int armorPiecesWorn,
            eRealm realm, int bindRegionId)
        {
            if (alreadyGiven || level <= 1 || armorPiecesWorn > 0)
                return false;
            return arrivesTrainedNow || bindRegionId != 0 && bindRegionId == LauncherCapitalRegion(realm);
        }

        /// <summary>The capital region the launcher starts and binds a bot made above level 1 in
        /// (MainForm.CapitalBotStartingLocation): Camelot, Jordheim, Tir na Nog. Pure.</summary>
        public static int LauncherCapitalRegion(eRealm realm) => realm switch
        {
            eRealm.Albion => 10,
            eRealm.Midgard => 101,
            eRealm.Hibernia => 201,
            _ => -1,
        };

        /// <summary>"…|starter-gear|1" in SerializedAbilities. Pure.</summary>
        public static bool HasMarker(string serializedAbilities)
        {
            string[] parts = serializedAbilities?.Split('|') ?? [];
            for (int i = 0; i + 1 < parts.Length; i++)
                if (parts[i].Equals(MarkerKey, StringComparison.OrdinalIgnoreCase))
                    return parts[i + 1] == "1";
            return false;
        }

        /// <summary>The marker as it is appended to SerializedAbilities ("" when not given). Pure.</summary>
        public static string MarkerSuffix(bool given) => given ? $"|{MarkerKey}|1" : string.Empty;

        /// <summary>Armour pieces in the six armour slots. Pure over the given items.</summary>
        public static int ArmorPiecesWorn(Func<eInventorySlot, DbInventoryItem> itemInSlot) =>
            itemInSlot == null ? 0 : ArmorSlots.Count(slot => itemInSlot(slot) != null);

        /// <summary>
        /// The slots the gear may fill. Pure. Armour first, then the build's primary weapon slot, then its offhand: the
        /// build's offhand weapon (dual wield, left axe) or a shield (a one-handed build whose class has the Shield
        /// ability). A Savage's weapons follow their own policy and keep coming from the server's starter weapon.
        /// Occupied slots are never wanted.
        /// </summary>
        public static IReadOnlyList<SlotWant> PlanSlots(Func<eInventorySlot, bool> occupied, eInventorySlot primarySlot,
            eObjectType primaryType, eObjectType offhandWeaponType, bool shieldBuild, bool savage)
        {
            ArgumentNullException.ThrowIfNull(occupied);
            var wants = new List<SlotWant>();
            foreach (eInventorySlot slot in ArmorSlots)
                if (!occupied(slot))
                    wants.Add(new SlotWant(slot, 0, false));
            if (savage)
                return wants;
            bool primaryFree = primarySlot is eInventorySlot.RightHandWeapon or eInventorySlot.TwoHandWeapon &&
                               primaryType != 0 && !occupied(primarySlot);
            if (primaryFree)
                wants.Add(new SlotWant(primarySlot, primaryType, false));
            bool oneHanded = primarySlot == eInventorySlot.RightHandWeapon;
            if (oneHanded && !occupied(eInventorySlot.LeftHandWeapon))
            {
                if (offhandWeaponType != 0)
                    wants.Add(new SlotWant(eInventorySlot.LeftHandWeapon, offhandWeaponType, false));
                else if (shieldBuild)
                    wants.Add(new SlotWant(eInventorySlot.LeftHandWeapon, 0, true));
            }
            return wants;
        }

        /// <summary>
        /// A plain merchant equipment item: priced in coin, armour, a shield or a melee weapon, and with no magical bonus,
        /// spell, proc, poison or charges. Pure.
        /// </summary>
        public static bool IsCommonMerchantGear(DbItemTemplate item)
        {
            if (item == null || item.Price <= 0)
                return false;
            var type = (eObjectType)item.Object_Type;
            bool equipment = type is >= eObjectType._FirstArmor and <= eObjectType._LastArmor ||
                             type == eObjectType.Shield || BotWeaponStats.IsMeleeWeapon(type);
            if (!equipment)
                return false;
            return item.Bonus == 0 && item.ExtraBonus == 0 &&
                   item.Bonus1 == 0 && item.Bonus2 == 0 && item.Bonus3 == 0 && item.Bonus4 == 0 && item.Bonus5 == 0 &&
                   item.Bonus6 == 0 && item.Bonus7 == 0 && item.Bonus8 == 0 && item.Bonus9 == 0 && item.Bonus10 == 0 &&
                   item.SpellID == 0 && item.SpellID1 == 0 && item.ProcSpellID == 0 && item.ProcSpellID1 == 0 &&
                   item.PoisonSpellID == 0 && item.Charges == 0 && item.Charges1 == 0;
        }

        /// <summary>Whether a template is the kind a wanted slot takes, at or below the bot's level. Pure (the class and
        /// build legality is checked separately on the live bot).</summary>
        public static bool FitsWant(DbItemTemplate item, SlotWant want, int level)
        {
            if (item == null || item.Level > level || item.LevelRequirement > level)
                return false;
            var type = (eObjectType)item.Object_Type;
            if (want.IsArmor)
                return type is >= eObjectType._FirstArmor and <= eObjectType._LastArmor && item.Item_Type == (int)want.Slot;
            if (want.Shield)
                return type == eObjectType.Shield && item.Item_Type == Slot.LEFTHAND;
            if (type != want.WeaponType)
                return false;
            return want.Slot switch
            {
                eInventorySlot.TwoHandWeapon => item.Item_Type == Slot.TWOHAND,
                // Hand=1 is two-handed and Hand=2 marks a left-hand weapon, which the bots keep out of the main hand.
                eInventorySlot.RightHandWeapon => item.Item_Type != Slot.TWOHAND && item.Hand == 0,
                // An offhand weapon must be one a character can hold in its left hand.
                eInventorySlot.LeftHandWeapon => item.Item_Type == Slot.LEFTHAND || item.Hand == 2,
                _ => false,
            };
        }

        /// <summary>The best candidate for a slot: the highest value (AutonomousBotEconomy.EquipmentValue for real items),
        /// ties broken by template id so the choice does not depend on merchant order. Pure.</summary>
        public static T PickBest<T>(IEnumerable<T> candidates, Func<T, int> value, Func<T, string> id) where T : class =>
            candidates?.OrderByDescending(value).ThenBy(id, StringComparer.Ordinal).FirstOrDefault();

        private static readonly ConcurrentDictionary<eRealm, DbItemTemplate[]> CatalogByRealm = new();

        /// <summary>
        /// Every plain equipment template the realm's own coin merchants sell in the Classic and Shrouded Isles world
        /// (housing, frontier teleport-medallion and siege lists excluded), once per realm and server run. An empty
        /// result is not kept, so a login before the merchants are loaded does not hide them for good.
        /// </summary>
        internal static DbItemTemplate[] RealmCatalog(eRealm realm)
        {
            if (CatalogByRealm.TryGetValue(realm, out DbItemTemplate[] cached))
                return cached;
            var templates = new Dictionary<string, DbItemTemplate>(StringComparer.OrdinalIgnoreCase);
            foreach (Region region in WorldMgr.GetAllRegions())
            {
                if (region == null || region.IsHousing ||
                    !AutonomousCapnBryGoalCatalog.IsClassicOrShroudedIslesExpansion(region.Expansion))
                    continue;
                foreach (GameMerchant merchant in region.Merchants)
                {
                    if (merchant?.TradeItems == null || merchant.Realm != realm || !AutonomousBotEconomy.SellsForCoin(merchant))
                        continue;
                    string list = merchant.TradeItems.ItemsListID;
                    if (FrontierSupplyMerchantPolicy.Label(list) != null || AutonomousSiegePolicy.IsSiegeMerchant(realm, list))
                        continue;
                    foreach (DbItemTemplate template in merchant.TradeItems.GetAllItems().Values.OfType<DbItemTemplate>())
                        if (IsCommonMerchantGear(template) && !string.IsNullOrWhiteSpace(template.Id_nb))
                            templates.TryAdd(template.Id_nb, template);
                }
            }
            DbItemTemplate[] catalog = templates.Values.ToArray();
            if (catalog.Length > 0)
                CatalogByRealm[realm] = catalog;
            return catalog;
        }

        /// <summary>
        /// Puts the chosen merchant items straight into the bot's empty slots (free; its coin is not touched). The caller
        /// refreshes item bonuses and saves the inventory. Never moves, replaces or removes an item.
        /// </summary>
        internal static Result Give(GameBot bot, IReadOnlyList<SlotWant> wants, double dropChance = 0)
        {
            if (bot?.Inventory == null || wants == null || wants.Count == 0)
                return new Result(false, [], "nothing to fill");
            DbItemTemplate[] catalog = RealmCatalog(bot.Realm);
            if (catalog.Length == 0)
                return new Result(false, [], "no merchant of its realm found");

            var given = new List<(eInventorySlot, DbItemTemplate)>();
            foreach (SlotWant want in wants)
            {
                if (bot.Inventory.GetItem(want.Slot) != null)
                    continue;
                if (dropChance > 0 && Random.Shared.NextDouble() < dropChance && PickDropPiece(bot, want) is DbInventoryItem dropPiece &&
                    bot.Inventory.AddItem(want.Slot, dropPiece))
                {
                    given.Add((want.Slot, dropPiece.Template));
                    continue;
                }
                DbInventoryItem best = BestMerchantPiece(bot, want, catalog);
                if (best == null)
                    continue;
                if (bot.Inventory.AddItem(want.Slot, best))
                    given.Add((want.Slot, best.Template));
            }
            return given.Count > 0
                ? new Result(true, given, string.Empty)
                : new Result(false, given, "no merchant item fits its class and level");
        }

        /// <summary>Whether this bot's slot gets a fresh merchant piece at this level (daoc-divided-linux): fixed per bot, slot and
        /// level, so logging in again doesn't roll again. Pure.</summary>
        public static bool LevelRollHits(long botId, eInventorySlot slot, int level, int chancePercent) =>
            BotHash.Mix(botId, (ulong)((int)slot * 100 + level)) % 100 < (ulong)Math.Clamp(chancePercent, 0, 100);

        /// <summary>
        /// At login and after a level-up (daoc-divided-linux): bots level with little fighting while nobody is near, so their loot falls behind. Each
        /// slot that wins its roll is offered the best merchant item for the bot's level; the usual upgrade rule decides whether it
        /// beats what is worn, so better earned items stay. Replaced merchant gear is destroyed, replaced loot goes to the backpack.
        /// </summary>
        public static void RollLevelGear(GameBot bot)
        {
            int chance = ServerProperties.Properties.BOT_LEVEL_GEAR_CHANCE_PERCENT;
            if (chance <= 0 || bot?.IsAutonomousWorldBot != true || bot.IsTemporaryGroupHelper || bot.IsEpicSpecialForce ||
                bot.Inventory == null || bot.Level < 2 || bot.Level >= 50)
                return;
            DbItemTemplate[] catalog = RealmCatalog(bot.Realm);
            foreach (SlotWant want in bot.LevelGearSlots())
            {
                if (!LevelRollHits(bot.DatabaseID, want.Slot, bot.Level, chance))
                    continue;
                DbInventoryItem best = BestMerchantPiece(bot, want, catalog);
                eInventorySlot free = bot.Inventory.FindFirstEmptySlot(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                if (best == null || free == eInventorySlot.Invalid || !bot.Inventory.AddItem(free, best))
                    continue;
                DbInventoryItem old = bot.Inventory.GetItem(want.Slot);
                if (!AutonomousBotEconomy.TryEquipOwnedUpgrade(bot, best, "level-roll"))
                    bot.Inventory.RemoveItem(best);
                else if (old != null && bot.Inventory.AllItems.Contains(old) && old.Template != null && IsCommonMerchantGear(old.Template))
                    bot.Inventory.RemoveItem(old);
            }
        }

        private static DbInventoryItem BestMerchantPiece(GameBot bot, SlotWant want, DbItemTemplate[] catalog) =>
            PickBest(
                catalog.Where(template => FitsWant(template, want, bot.Level))
                    .Select(GameInventoryItem.Create)
                    .Where(item => item != null && AutonomousBotEconomy.CanUseEquipment(bot, item) &&
                                   (want.IsArmor || want.Shield || BotWeaponStats.FitsConfiguredSlot(bot, item, want.Slot))),
                AutonomousBotEconomy.EquipmentValue, item => item.Id_nb ?? string.Empty);

        /// <summary>Chance, per slot, that a level-50 bot starts with a real top-end item instead of merchant gear (owner 2026-12-23, gear tiers):
        /// half from its realm rank (0..1 of the rank scale), half from a random draw that makes the top rare. Pure.</summary>
        public static double DropChance(double rankFraction, double roll) =>
            Math.Clamp(0.5 * Math.Clamp(rankFraction, 0, 1) + 0.5 * Math.Pow(Math.Clamp(roll, 0, 1), 2.5), 0, 1);

        /// <summary>A real equipment template a level-50 bot may start with: level 50, quality 99, droppable, armour, shield or melee weapon. Pure.</summary>
        public static bool IsDropCandidate(DbItemTemplate item)
        {
            if (item == null || item.Level != 50 || item.Quality < 99 || !item.IsDropable || item.IsStackable || string.IsNullOrWhiteSpace(item.Id_nb))
                return false;
            var type = (eObjectType)item.Object_Type;
            return type is >= eObjectType._FirstArmor and <= eObjectType._LastArmor || type == eObjectType.Shield || BotWeaponStats.IsMeleeWeapon(type);
        }

        private static readonly ConcurrentDictionary<eRealm, DbItemTemplate[]> DropCatalogByRealm = new();

        /// <summary>The realm's (and the realm-less) droppable level-50 quality-99 equipment, once per realm and server run.</summary>
        internal static DbItemTemplate[] DropCatalog(eRealm realm)
        {
            if (DropCatalogByRealm.TryGetValue(realm, out DbItemTemplate[] cached))
                return cached;
            DbItemTemplate[] catalog = DOLDB<DbItemTemplate>.SelectObjects(DB.Column("Level").IsEqualTo(50).And(DB.Column("Quality").IsGreaterOrEqualTo(99)))
                .Where(t => IsDropCandidate(t) && (t.Realm == (int)realm || t.Realm == 0)).ToArray();
            if (catalog.Length > 0)
                DropCatalogByRealm[realm] = catalog;
            return catalog;
        }

        /// <summary>
        /// Gear tiers for a bot that arrived with the launcher's level-50 kit (templates "offline50_..."): each kit piece in a wanted slot becomes a real
        /// top-end item when a draw fixed by the bot and the slot is under <paramref name="dropChance"/>. Pieces already swapped are no longer kit
        /// pieces, so this is safe on every login. Returns the pieces swapped.
        /// </summary>
        internal static int UpgradeKit(GameBot bot, IReadOnlyList<SlotWant> wants, double dropChance, long seed)
        {
            if (bot?.Inventory == null || wants == null || dropChance <= 0)
                return 0;
            int swapped = 0;
            foreach (SlotWant want in wants)
            {
                DbInventoryItem old = bot.Inventory.GetItem(want.Slot);
                if (old?.Id_nb == null || !old.Id_nb.StartsWith("offline50_", StringComparison.Ordinal))
                    continue;
                if (new Random(HashCode.Combine(seed, (int)want.Slot)).NextDouble() >= dropChance)
                    continue;
                DbInventoryItem piece = PickDropPiece(bot, want);
                if (piece == null || !bot.Inventory.RemoveItemWithoutDbDeletion(old))
                    continue;
                if (!bot.Inventory.AddItem(want.Slot, piece))
                {
                    bot.Inventory.AddItemWithoutDbAddition(want.Slot, old); // keep what it had
                    continue;
                }
                GameServer.Database.DeleteObject(old);
                swapped++;
            }
            return swapped;
        }

        /// <summary>One of the five best real items for this bot and slot, as a private untradable copy (a bot can never sell it to a player). Null if none fits.</summary>
        private static DbInventoryItem PickDropPiece(GameBot bot, SlotWant want)
        {
            var scored = new List<(DbItemTemplate Template, int Value)>();
            foreach (DbItemTemplate template in DropCatalog(bot.Realm))
            {
                if (!FitsWant(template, want, bot.Level))
                    continue;
                DbInventoryItem probe = GameInventoryItem.Create(template);
                if (probe == null || !AutonomousBotEconomy.CanUseEquipment(bot, probe) ||
                    !(want.IsArmor || want.Shield || BotWeaponStats.FitsConfiguredSlot(bot, probe, want.Slot)))
                    continue;
                scored.Add((template, AutonomousBotEconomy.EquipmentValue(probe)));
            }
            if (scored.Count == 0)
                return null;
            var pick = scored.OrderByDescending(c => c.Value).ThenBy(c => c.Template.Id_nb, StringComparer.Ordinal).Take(5)
                .OrderBy(_ => Random.Shared.Next()).First().Template;
            var copy = new DbItemUnique(pick) { IsTradable = false, IsDropable = false };
            return GameInventoryItem.Create(copy);
        }

        /// <summary>"Torso:Name(L20), RightHand:Name(L21), …" for the log line. Pure.</summary>
        public static string Describe(IEnumerable<(eInventorySlot Slot, DbItemTemplate Item)> pieces) =>
            string.Join(", ", (pieces ?? []).Select(piece =>
                $"{SlotName(piece.Slot)}:{(piece.Item?.Name ?? "?").Replace("\"", "'")}(L{piece.Item?.Level ?? 0})"));

        // eInventorySlot has aliases (MinEquipable is RightHandWeapon), so its ToString can name the wrong one.
        public static string SlotName(eInventorySlot slot) => slot switch
        {
            eInventorySlot.TorsoArmor => "Torso",
            eInventorySlot.LegsArmor => "Legs",
            eInventorySlot.ArmsArmor => "Arms",
            eInventorySlot.HeadArmor => "Head",
            eInventorySlot.HandsArmor => "Hands",
            eInventorySlot.FeetArmor => "Feet",
            eInventorySlot.RightHandWeapon => "RightHand",
            eInventorySlot.LeftHandWeapon => "LeftHand",
            eInventorySlot.TwoHandWeapon => "TwoHand",
            _ => ((int)slot).ToString(),
        };
    }
}
