# Item live pass 2026-11-13: armour and shields (ARMOR agent)

Nothing here has been applied to the real test world. Nothing was committed, and no server was started.

The patch was checked on a copy of the test world: it applied (7,769 row edits) and was undone, and the copy's ItemTemplate, LootTemplate, MobXLootTemplate, LootOTD and Spell tables then hashed the same as before. The copy and its backups were deleted afterwards.

## Files

| File | What it is |
|---|---|
| `make_armor_edits.py` | The generator. Run it with `python -I make_armor_edits.py [world.db]`. It reads only, and takes about 20 s. |
| `client_models.py` | Writes `client-models.json`: every objects.csv model in the 1.130 test client and whether its art chain resolves. Run it with `DevKit\.venv\Scripts\python.exe` (it uses `drkit.art`). |
| `armor.edits.json` | 7,769 edits, a single part (under 20,000). |
| `armor.patch.json` | The output of `cli.py --profile modern plan armor.edits.json --out armor.patch.json`. |
| `report-created.csv` | One line per new row: herald ids, source, set, model, spells and notes. |
| `report-fixed.csv` | One line per changed row, with its before and after values. |
| `left-unsure.json` | Matched rows that were left alone, with the reason and the change that would have been made. |
| `store-items.json` | Store items, handed to the stores agent. |
| `quest-items.json` | Quest-reward items. |
| `drops-pending.json` | Live drops whose monster is not hostile and spawned here. |
| `art-problems.json` | Live models that this pass could not use as they are. |
| `summary.json` | All the counts. |
| `audit-rerun\` | The armour audit (`Research\Audits\Item-Gaps-2026-11-13\armor\armor_gap_audit.py`), re-run unchanged against the current test world. Its counts are the same as the snapshot's: 9,348 live versions, 6,340 matched, 3,015 missing, 861 major and 1,262 minor. |

**How to apply, after the owner's OK and in the RULES order (spells, then armor, ...):**
`cli.py --profile modern apply pending-fixes\item-live-2026-11-13\armor\armor.patch.json`
Record the undo id it prints. If the world changes before then, re-run the generator and the plan first.

## Counts

| | Rows |
|---|---:|
| **New items** (`lv<HeraldId>`, `lvgg<id>`), package `DR live items 2026-11-13 armor` | **3,015** (Albion 1,025, Midgard 878, Hibernia 981, all-realm 131) |
| ... of which shields | 275 |
| ... by live source | store 2,025, monster we lack 374, monster we have 286, NpcTemplate-only monster 193, quest 134, none 3 |
| **Existing rows fixed** | **4,166** |
| ... Model set to live | 3,076 (Extension with it on 1,058) |
| ... bonus lines | 1,987 |
| ... Level | 1,719 |
| ... BonusLevel | 510 |
| ... spells and charges | 329 |
| ... AF or absorption, shield DPS or speed | 137 / 151 |
| ... shield size | 48 |
| Audit "wrong stats", major (861) | 391 fixed, 360 other level version, 14 several live versions, 93 protected, 3 other |
| Audit "wrong stats", minor (1,262) | 1,071 fixed, 171 protected, 19 different spell ids kept, 1 other |
| **Drops added** | 216 LootTemplate rows, 372 MobXLootTemplate rows (5 of them keep-own-table rows), 0 LootOTD rows. They cover 141 items on 367 hostile monsters. |
| Store items (`store-items.json`) | 2,091 (2,028 new rows and 63 existing rows that no merchant sells) |
| Quest items (`quest-items.json`) | 740 (599 new rows and 141 existing rows) |
| Drops pending (`drops-pending.json`) | 784 |
| Item spell ids referenced (800000 + live id) | 154, of which 68 are not yet in the Spell table and are for the spells agent (listed in `summary.json`) |

The 286 "monster we have" new items include about 146 one-time drops from friendly realm NPCs (for example Bouncer Corwin, Kekov and Mildrid). On live these are handed over rather than killed for, so they went to `drops-pending.json` with `friendly_or_other_realm_spawns` and not to LootOTD. 16 of the 17 audit items marked "add loot row" are the same case: ClassicQuest `cq_*` rows. Jerkin of Demonic Means got its loot row.

## How rows are built

### Live data

- **Sources, in order:**
  - The Herald 1.126 export.
  - The online Herald records for the 45 Bountycraft items.
  - DAoC.gg 1.130a. Its bonuses and type data replace Herald's wherever they differ (13 items).
  - DAoC.gg-only items become `lvgg<id>`: the 7 post-1.126 shields (Yuletide, Dominion).
- **Matching** is the audit's, unchanged. It is a loose match on name, realm, armour class and slot, one to one, choosing the smallest stat distance.
- **Bonus codes** are converted to eProperty ids with the audit's converter. This is the `herald_items.py` table plus the mythical codes: Mythical Stat and Cap sets both the stat and the mythical cap.
  - Up to 11 lines are used: Bonus1-10 and ExtraBonus.
  - A row whose bonuses contain a code with no property is never overwritten.
- **Spells:** `SpellID`, `SpellID1` (charges, with `CanUseEvery` from the use timer), `ProcSpellID` and `ProcSpellID1` (offensive and reactive procs) are set to 800000 + the live spell id.
  - 13 "worn" abilities (magic types 3 and 4) have no item column and are noted.
  - Existing rows get the live spells only when they have fewer spells than live. 19 rows whose own spell ids differ from live were kept and listed.

### New rows

- Each new row is a full insert. Nothing is inherited from an unrelated row.
- **Level:**
  - Armour: AF for cloth, AF / 2 for everything else.
  - Shields: (DPS - 1.2) / 0.3.
  - ToA material templates (83 rows) are level 51 with AF 102, or 51 for cloth, the same as the ToA named drops.
- **Stats:**
  - Quality is the live base quality.
  - AF and absorption, or shield DPS, speed and size, are the live values.
  - Condition and durability are 50000.
- **Class and level fields:**
  - AllowedClasses comes from live `usable_by` (Herald class ids are our ids).
  - BonusLevel is set.
  - LevelRequirement is the live level requirement. No Champion Level requirement is ever set.
- **Flags:**
  - IsTradable, IsDropable and IsIndestructible come from live `no_trade`, `no_drop` and `no_destroy`.
  - **CanDropAsLoot = 1 only when live has a monster source.** Otherwise the 2,000 store items would enter `LootGeneratorRandom`'s random loot.
- **Price** is the live sell value x 2. The merchant code pays Price / 2, so this matches the 11-08 missing-drops convention.
  - No existing row's Price is touched. The generator asserts it, and none of the 480 items in `merchant-pass-2026-11-13.patch.json` are affected.
- **Bonus (the "% bonus" byte)** is `AttackComponent.GetBonusCapForLevel` of the item level when the item has magic bonuses, and 0 otherwise. Live data has no such field.
- **Weight, Color, Effect and Emblem** come from the EoD db-public twin with the same name, realm and model, then from a world row of the same model, then from a donor row of the same type and slot.
- **Extension** comes from the same twin or row, else the most common Extension used with that model.
- **Model** is the live model, as described below.
- **All-realm studded or chain items** (15) are stored as studded or chain. They are noted, because Hibernia uses reinforced and scale.

### Existing rows

- **Same version only.** A row is changed only when it is the same level version as the live record: same AF or DPS, within 10% or 3 points, or within 2 levels. ToA templates always count as the same version, and their AF and level are never changed.
  - **360 rows that are another level's version were left alone and listed.**
  - **14 rows were also left:** live has several versions of that name and ours is more than 5 bonus points from the version it was paired with.
- **Rows that are never changed:**
  - Stormforged, Sovereign and Regalia rows.
  - Artifacts.
  - `atlas_orbs_item` rows (263: our own Atlas orb gear).
  - `drmed` rows (2).
  - Rows changed by hand in non-official World Workshop patches. These are 20261031-164445 (spell id fixes), 20261031-171123 (ToA stones), 20261110-173403 (atlas orb class lists), the 20261111 mauler wraps and the Regalia remakes.
- **Fields that are not changed:** Quality, AllowedClasses, flags and Price.

## Client art (1.130 test client, `client-modern\app`)

- **The live model is the Herald or DAoC.gg item "icon".** That field is the objects.csv model id. For example, Herald's Recruit's Chain Sleeves has icon 43, and objects.csv 43 is "Chain Arms"; the Norse version has 237, "Norse Chain Arms". The Astral pieces have 1685, "Aerus Plate Body(Alb)". On 882 of the 2,123 audit pairs our row already had exactly that model.
- **What is checked:** that the objects.csv row exists, that its NIF item resolves through items.csv to a file in `items\`, and that the per-race helm items resolve.
- **How a model is used:**
  - It is used only when its objects.csv row has a column for the item's slot: Helm (or per-race helm items), Body/Body_2/Lbody, Arms, Gloves, Legs, Boots, or Shield.
  - On existing rows a live model that fails this is not set, and the row keeps its own model.
  - On new rows the live model is kept and reported.
- **Missing or broken live models:** none. Every live armour and shield model exists in the client and resolves.
  - The Dragonsworn full helms (3861-3866) have NIF item 0, so they have no ground mesh. They are drawn through the Helm column, which is how the stock client ships them, and they are accepted.
- **143 slot mismatches** are listed in `art-problems.json`:
  - 13 on new rows.
  - 130 on existing rows, which kept their model.
  - Most are the old inventory-only helm models "Crown" (511), "circlet", "Albion Cloth Cap" (822) and "tiara", which have no Helm column and so show nothing on the head. Live uses them as they are.
  - There is also one "Possessed Hibernia studded/reinforced boots" model, on a new row.
- **`dr art check` reports false problems on body pieces.** It follows objects.csv columns 73-90 as per-race item ids. Columns 73-78 hold small Cata variant numbers on body pieces, for example `items.csv has no row 12 (race col 73)` on Aerus Plate Body 1685. Only columns 79-90 are per-race helm items (every helm row fills them), and `client_models.py` follows only those.
- **Spot checks:** `dr art check` ran on 1685, 3861, 2210 and 2514. Apart from the false problems above, the chains are good. None of this has been seen in game.

## Drops

- **Method:** the same as `make_missing_drops_edits.py`, for new and existing items whose live monster is hostile (Realm 0) and spawned here.
  - Monsters with the same list share one table, `official drops armor <hash>[ named]`. Each monster gets a MobXLootTemplate row with DropCount 1.
  - The chance is set so that one of these items drops in about 20% of kills of a common monster, and about 50% for a named one (1-2 spawns). It is never below 1% or above 15%.
  - Items a monster can already roll are skipped.
- **Five monsters got a keep row.** They had their own LootTemplate table and no MobX row, so each got a `MobXLootTemplate_ID = lv-keep-own-table|<mob>` row that keeps reading that table: erisus, high priest andania, duneyr, field marshal nebir, priest auleth.

## For other agents

- **stores:** `store-items.json` holds 2,091 items, each with its live store names and a currency guessed from the store name: bounty points 696, Aurulite 493, event 4, and unknown 946 (gold or quest-token hub stores). It also gives the live sell value and our Price.
  - **The live buy price is not in any source.** Herald, DAoC.gg and Buddy only give the sell value.
- **spells:** these item rows reference 154 spell ids (800000 + live id). 68 are not yet in the Spell table; they are listed in `summary.json`.
- **weapons, accessories and other:**
  - If you add drops to the five monsters above, do not add another `<mob> -> <mob>` MobX row. This patch adds it.
  - The armour drop tables are named `official drops armor ...`.
- **quests / owner:** `quest-items.json` and `drops-pending.json` need a quest or a spawned monster before those items can be obtained:
  - 193 items drop from monsters that exist only as an NpcTemplate. 99 of them are Labyrinth items from Zhulrathuul.
  - 374 items drop from monsters we do not have.
  - About 162 are hand-overs from friendly NPCs.
- **DevKit:** `dr art check` reads RACE_COLUMNS 73-90. It should be 79-90 (see Client art).

## Still not live / could not determine

- **The rows below were not changed.** Their full list is in `left-unsure.json`.
  - 360 matched rows that are another level's version of the live item.
  - 14 rows whose live version is ambiguous.
  - 263 Atlas orb rows.
- **Items that cannot be obtained yet:**
  - 2,028 new store items, until the stores agent puts them on merchants.
  - 599 quest items.
  - 784 drops whose monster is missing or friendly.
- **Live 1.127-1.130a changes** are covered only where DAoC.gg differs from Herald (13 items, plus the 7 DAoC.gg-only shields). The DAoC.gg-only shields have no spell ids (DAoC.gg gives ability names only), so none were set.
- **Levels:**
  - **Item level** is derived from AF or DPS. Herald has no item level.
  - **Level changes (1,719)** only change con colour and price on our server. AF is capped by the player's level, not by the item level.
- **Columns with no live source:**
  - Extension, Color, Weight and Effect have no live source. They come from twins and same-model rows as described above.
  - ProcChance is left at 0, which is the server default.
- **Not checked in game.** Nothing was booted or played. The art was checked with the client catalogues and a few `dr art check` renders only.
