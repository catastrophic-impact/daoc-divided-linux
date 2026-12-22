# Item live pass 2026-11-13: OTHER (non-equipment items + crafting recipes)

**Planned only. Nothing is applied to the test world, nothing booted, played or committed.**

| File | What |
|---|---|
| `make_other_edits.py` | generator (`python -I make_other_edits.py`); reads the world, `Research\Reference\reference.sqlite3` and the 2026-11-13 audit read-only |
| `other.edits.json` | 3,116 edits |
| `other.patch.json` | `cli.py --profile modern plan` of it: **3,087 row edits** |
| `spells-needed.json` | 15 Spell rows the new potions use (for the spells agent) |
| `store-items.json` | 109 items that need a store, drop or NPC source (for the stores agent) |
| `report.json` | all counts, skipped recipes and why, report-only lists |

Proof: the patch was applied to a copy of the world (`--db <copy> --client runtime\client-modern\app --state ws-state`),
then undone (`undo 20261113-221224-87bc83b3` on the copy). ItemTemplate, CraftedItem, CraftedXItem, MerchantItem and
Spell were compared with the real world, row by row and in any order: identical. The copy and its state were deleted.

## Patch contents

| Change | Rows |
|---|---:|
| CraftedItem (recipes) added | 530 |
| CraftedXItem (ingredient rows) added | 1,489 |
| ItemTemplate added | 335 |
| ItemTemplate fixed | 206 rows (235 fixes) |
| CraftedItem repointed | 3 |
| Poison recipes removed (CraftedItem 108 + their CraftedXItem 348) | 456 |
| Dye/enamel extra "ancient troll blood" ingredient removed | 36 |
| Poisons taken off merchant list `77793010` | 32 |

Recipes added by trade (client recipe id = CraftedItemID, client skill level):

- **Siegecraft 111** (+3 repointed, 6 were present = all 120 client recipes): 30 apparatus, 30 deploy recipes, 51
  ammunition/Infernal Engineering, 3 siege tent kits.
- **Alchemy 306**: 108 race costume + 2 monster costume potions, 90 weapon lusters, 66 Stat Buff Draughts,
  6 Greater/Superior Elixir of Enlightenment, 15 cauldrons, 9 special + 3 healing + 3 regen draughts, 3 reactive,
  1 stable charge; plus 1 recipe (Hib 14388) that had no ingredient rows.
- **Clothwork 15, Leatherwork 37, Metalwork 19, Woodwork 15** (conversions; 22 saddlebags).
- **Spellcraft 27**: 12 Dreaded Seal transmutations, 10 Wicked Primal Runes (Witchcraft), 3 faceted Magnetic gems,
  2 crushed diamond seal dust.

Items added (335): 30 siege apparatus, 30 siege engines (deploy products, Object_Type 80/81/83/84), 51 ammo /
Infernal Engineering, 3 tent kits, 96 draughts/cauldrons, 6 Dreaded Seals, 6 essences + Runed Demon Seal Fragment,
10 Wicked Primal Runes, 17 conversion products, 20 Hibernian saddlebags (own ore-bar ingredient list), 65 Herald
1.126 "Other" items (22 Worn tools, 24 Siege Hammers, 2 Crafter's Focus, 9 charms...; `lv<HeraldId>`).

Items fixed: 55 taxidermy (trophy) potions -> Object_Type 0; 90 lusters MaxCount 50 (and Mid/Hib Color copied from
Albion, they were 0 = no colour); 15 luster renames to client names; Weak_Elixir_of_Power3 charges 10/10; 34 tincture
fields from their same-named sibling (spell/model/level); 30 conversion stack sizes; 3 "facted" gem names; 3 "plain
wooded" furniture names; 4 Alb/Mid ice ball/stone shot models.

## Decisions

- **Ids:** `lvcr<client recipe id>` for products with no live item id, `lvci_<name>` for client ingredients,
  `lv<HeraldId>` for Herald items. Dreaded Seals use the ids the server already expects
  (`glowing_dreaded_seal`, `sanguine_dreaded_seal`, `lambent_dreaded_seal`, `lambent_dreaded_seal2`, `fulgent_...`,
  `effulgent_...`; ServerProperties + LootGeneratorDreadedSeals). `PackageID = DR live items 2026-11-13 other`.
- **Siege:** a deploy recipe's product has a siege Object_Type, so `SiegeCrafting.BuildCraftedItem` spawns the engine
  at the crafter (existing server path). Palintones are ballistas (no palintone class). Ammo is inert (the server
  has no siege ammo use). Infernal Engineering items and the siege tent kit have no server effect yet.
- **Recipe id collision:** client ids 20503/20509/20523 (Hib ballista bolts) pointed at a chaos rune, a chaos rune
  and Barrel of Combined Regens. None of those three has a 1.130 recipe, so the ids now point at the bolts; those
  three products lose that (wrong) recipe.
- **Trophy potions: no spell on purpose.** On live they are handed to a taxidermist with a mob's remains
  (Research\Sources\DAoC-Trophy-Mobs-2026-11-08); they never had a use spell. They become non-magical turn-in items.
  The taxidermist trade itself needs server code.
- **Weak Elixir of Power (Hib):** set to 10/10 like the Alb/Mid copies (1.110: 3-charge potions became 10), not 3.
- **Potion spells:** no live spell id exists for potions. As the world's Elixirs do (8090-8095), Draughts use the
  client spells.csv ids 8108-8116; the six special draughts use 870001-870006. Values from the 1.110/1.115b/1.125
  patch notes (38/38/38/50/57/57; Celerity 15% 10 min); charges 10/20/30 by tier, 30 special, 99 cauldrons.
- **Poisons:** recipes and merchant rows removed; the items stay (players may own them).
- Prices of new items are 0 (`crafting_adjust_product_price` is off); no Price touched on merchant-pass items.

## Art

Every model used exists in objects.csv; `dr art check` on all 26 model ids: 0 problems in the chain (checked with
dr art check, not seen in game). Inventory items render as the loot bag (normal). Apparatus use the siege engine
model as icon/ground model. Housing: all 272 audit "client art with no item" pieces already have items (the
2026-11-08 housing decor patch); the audit list was stale. 13 housing assets (lots, vault, bindstone, craft tools)
were left out on purpose.

## Not done / for other agents

- **Spells agent:** 15 rows in `spells-needed.json` (multi-buff draughts, Supremacy, Omni-Healing/Regen, Tenacity,
  Restoration have no live values).
- **Stores agent:** `store-items.json`: 31 base furniture pieces blocking 186 Woodwork recipes, essences,
  `respec_full` sold for 0, Herald items (quest rewards on live), Runed Demon Seal Fragment (Agramon ground spawn).
- **Owner decision:** Dreaded Seal drops (`LootGeneratorDreadedSeals` row) and Dreaded Seal Collector NPCs; until then
  the seals only come from crafting.
- **Not done:** 48 horse barding recipes (custom horses stay); Flask of Glacial Essence and stable harm turning
  tincture (no spell anywhere); crafting-tool bonuses on Herald items (no server support; listed in Description);
  Hib "duskwood wood" (Legendary bows) is the weapons agent's recipe, the material exists as duskwood wooden boards.
- **Report only:** 1,125 dead duplicates and 1,955 "Fly to" tickets (lists in `report.json`), not deleted.
