# Item live pass 2026-11-13: accessories

Jewel, cloak, necklace, belt, bracer, ring and mythirian slots, all realms. Nothing has been applied to the real test
world. The patches were planned against `runtime\data\opendaoc.sqlite3.db` at 22:16 on 2026-11-13. That world is the same
data as the audit snapshot. The last applied patch was 20261113-193329-e489586c.

Rebuild everything:

    python -I make_accessories_edits.py
    DevKit\.venv\Scripts\python.exe client_catalog.py client-catalog.json

`client_catalog.py` is needed only when the client changes.

The generator runs the audit `Research\Audits\Item-Gaps-2026-11-13\accessories\audit_accessories.py` in memory, with
its file dumps cut off. Its matching is therefore exactly the audit's. The generator also reads
`Research\Reference\reference.sqlite3` and the world, both read-only.

## Patches (apply in this order, undo newest first)

| Patch | Rows | What |
|---|---:|---|
| `accessories-1-create.patch.json` | 1,508 | 1,501 new ItemTemplate rows plus 7 non-wearable twins fixed (see below) |
| `accessories-2-stats.patch.json` | 373 | Live stats on existing rows |
| `accessories-3-charge-counts.patch.json` | 72 | MaxCharges and Charges set to live (all 10 -> 30) where ours keeps the same spell. This is an owner decision: skip this patch to keep the 10-charge convention |
| `accessories-4-drops.patch.json` | 600 | 336 LootOTD, 182 LootTemplate and 82 MobXLootTemplate rows. Needs patch 1 |
| `accessories-5-myth-dupes.patch.json` | 33 | Deletes 33 unreferenced duplicate mythirian rows |

Each patch was checked on a copy of the world: `cli.py --db <copy> --client runtime\client-modern\app --state ws-state`.
All five applied, and undo in reverse order put the copy back exactly. The proof compares sorted-row SHA-256 of
ItemTemplate, LootTemplate, LootOTD and MobXLootTemplate; it is in `proof\`. The copy and ws-state have been deleted.

While all five were applied, the audit was rerun on the copy (`proof\audit-after-apply.txt`):
- **Missing:** 0 (it was 1,508). All 4,969 live accessories now match a row.
- **What is left among the major stat differences:**
  - 214 rows only need Spell rows from the spells agent: either the spell id does not exist yet, or it is the 800000+live id with the wrong Type (the AF "Shield" spells).
  - 82 rows are held Atlas/Bountycraft rows.
  - 46 are DAoC.gg/Buddy rows. The audit compares these with its own rougher live record.
  - 16 are rows matched by several level versions.
  - 3 are explained below.

## 1. Created (1,501 rows + 7 fixed twins)

- **Id_nb and package:** `lv<HeraldId>` (1,432 rows). DAoC.gg-only rows are `lvgg<id>` and DAoC Buddy-only rows are `lvbd<id>` (69 in all). PackageID is `DR live items 2026-11-13 accessories`.
- **By realm:** All 1,229, Albion 80, Midgard 86, Hibernia 106.
- **By slot:** Jewel 326, Cloak 289, Belt 209, Ring 195, Bracer 195, Necklace 162, Mythirian 125.
- **Stats:**
  - Bonuses use the audit's converter, the same one `herald_items.py` uses, with the mythical stat+cap (75) and resist+cap (68) pairs. More than 10 lines go into ExtraBonus.
  - Charges/uses: SpellID/SpellID1 = 800000 + live spell, with live MaxCharges. A live "use" with no charges gets -1/-1 plus CanUseEvery = live use_duration, the world's artifact convention.
  - Other columns: LevelRequirement, BonusLevel, AllowedClasses (Herald usable_by), IsDropable/IsTradable (Herald flags), and Quality (base_quality, else 100).
  - No Champion Level requirement on any row.
- **Level:** the live level requirement, else the bonus level, else the monster's level, else 50 for mythirians and 1 otherwise.
- **Price:** the live sell value x 2 when known, else 100 x level² copper. The stores agent sets real store prices.
- **Model:** the Herald icon, which is the objects.csv id (it matches our Model on 2/3 of the matched pairs). Fallbacks are the DAoC.gg icon, then the Buddy icon, then the dolpub twin. Color, Weight and Effect come from the dolpub twin when one exists.
- **Rough rows (`rough-items.json`):** the 69 DAoC.gg/Buddy-only items (1.127+).
  - DAoC.gg rows carry the DAoC.gg bonus list.
  - The 21 Buddy rows carry Buddy's bonus list.
  - Neither source gives spell ids, so **no charges are set on them**. This affects, for example, the 25th Anniversary cloaks, Greater Stardrop, and the Fragment necklaces' abilities (see `created-notes.json`).
- **Non-wearable twins fixed instead of duplicated:** `cq_ebony_collar_of_the_dead`, `cq_ring_av_den_dode`, `cq_cursed_ring`, `cq_embellished_rat_tooth_belt`, `UnholyBracerOfTheDevout` and `Cunnart_Gem` (Item_Type 40 -> wearable, live bonuses), and `Augmented_Mighty_Mythirian` (Item_Type 47 -> 37). The all-realm quest rows keep Realm 0.

## 2. Stat fixes (373 rows in patch 2, 72 in patch 3)

By kind (rows):

| Kind | Rows |
|---|---:|
| Bonuses set to live | 204 |
| Realm lock removed (live all-realm, ours one realm, no other copy, no class list) | 142 |
| Charges/uses set to live | 72 |
| Level requirement | 17 |

- **Bonuses:** this includes 45 DF seal rows (Searing/Gatekeeper/Fiend/Demon), the Vigilant epic sashes and belts, the dragon/raid "drmed" jewelry (55) and 26 Mythirians.
- **Power and death XP:** "Power % of pool" now uses PowerPool 196 instead of flat MaxMana. The live death-XP-loss bonus has no property, so its PieceAblative (183) stand-in is dropped.
- **Charges/uses:** a charge or use is replaced only when it is missing, or when our spell does something else and is not 800000+live. `Searing Fiend Necklace` loses two procs (40005, 803824) because live has two charges there instead.

Never changed: Price, artifacts (ArtifactXItem or 826xxx spells), Stormforged/Sovereign/Regalia rows, and the abilities of the Cloak of the Loyal cloaks.

**Held, not changed (`held-stat-fixes.json`, 156 rows):**

| Reason | Rows |
|---|---:|
| `atlas_orbs_item`: Atlas orb gear, its own stats on purpose | 129 |
| `OfflineBountycraft` products | 20 |
| Rows matched by two live level versions with different numbers | 7 |

The 7 two-version rows are Zahur's Necklace, Bracer of the Deep, toa_arxem_s_wristguard_all, Preserved Crocodile Eye, Necklace of the Twilight, Choker of the Zephyr and Choker of Thunder. A row gets no numbers from another level version. The owner should decide about the Atlas and Bountycraft rows.

Also left:
- `dragon_armor_mythirian`: live has 19 bonus lines, which do not fit.
- `Kobil`s Flawless Fiery Seal`: the level requirement went to its twin.
- `Bracer_Of_Zoarkat`: an artifact.

## 3. Mythirian duplicates (patch 5)

There are 32 duplicate name groups (65 rows), not the ~155 the audit estimated. Every reference was checked:
- MerchantItem, LootTemplate, LootOTD
- Inventory (ITemplate/UTemplate)
- DataQuest rewards, steps and collect items
- CraftedItem, CraftedXItem
- ArtifactXItem, StarterEquipment
- offline_level50_loadouts, ItemUnique
- the merchant-pass patch's Mythirians inserts
- server source strings

Results:
- In every group exactly one row is referenced: the `Mythirians` merchant list, or the merchant-pass patch for 22 underscore rows.
- The 33 unreferenced rows are deleted. They are 26 space-named rows plus the 7 unreferenced `Protectors_*_Mythirian` (`Mythirians` package) twins of the referenced `protector's_*` rows.
- No group had both rows referenced. Details are in `mythirian-duplicates.json`.
- No merchant rows are added here; the merchant pass already adds its 57.

## 4. Drops (patch 4)

There are 271 items newly dropping from 89 spawned monsters: 191 new rows and 80 rows we already had that nobody could get.
- **One-time drops:** LootOTD (336).
- **Normal drops, mob with MobXLootTemplate rows:** a table `lv accessories <mob>` plus a MobX row.
- **Normal drops, mob without MobX rows:** rows go into the mob's own table (the one LootGeneratorTemplate reads).
- **Chance:** the 11-08 missing-drops rule. A common mob gives one new item in about 20% of kills, a named one (≤2 spawns) about 50%, clamped to 1-15%.

**Other drops (`unspawned-drops.json`, 893):** their live monster is not spawned in our world.

| Area | Items |
|---|---:|
| Unknown area | 308 |
| Classic | 142 |
| Catacombs | 123 |
| ToA | 104 |
| SI | 69 |
| RvR | 47 |

## 5. Art

- **Client chain check:** every Model on a new or fixed row was checked against the 1.130 client (`client-catalog.json`, built with the DevKit `dr art check` code). There are 77 distinct models, and `dr art check <model>` reports 0 problems for each (`art-check-models.txt`).
- **Shared models:** jewelry uses shared models (597 belt, 103 ring, 598 bracer, 101 necklace, 115 gem ...), whose NIF is the `loot` bag. Cloaks use their live cloak ids (57, 96, 443, 4924-4926 anniversary ...).
- **Existing rows:** every existing accessory row's model resolves.
- **Missing art:** the 6 Buddy-only "Fragment" necklaces (Cauldron of Dagda, Excalibur's Scabbard, Horn of Valhalla, Thor's Hammer, Lug's Spear, Merlin's Staff) have no live icon. They use the slot default model (necklace 101).
- **Not seen in game:** "checked with dr art check, not seen in game".

## For other agents

- **Spells:**
  - The new and fixed rows use 138 item spells (800000+id), listed in `spells-needed.json`. 53 of them are not in the world yet.
  - The 214 rows above also need the spells agent's Type fixes, including the 6 AF "Shield" spells.
  - No Spell row is edited here.
- **Stores:** `store-items.json` lists 500 rows (395 of them new) whose live source is a store, with Id_nb, live store names, currency guess and slot.

| Store | Rows |
|---|---:|
| Bounty-point | 154 |
| Hub | 95 |
| Mythirian store | 77 |
| Aurulite | 60 |
| Event | 31 |
| Darkspire legacy | 30 |
| Epic | 19 |
| Paragon | 14 |
| Gem jewelry | 12 |

  Live prices are not in Herald or DAoC.gg, so `price` is null.
- **Quests:** `quest-items.json` lists 166 quest-reward items. Only 7 of their live quests exist in our world: Silverlaced Bracer, the Beartooth Pendants and the Crystallized Heart set.
- **Loot tables:** for 7 mobs with no MobX rows, accessory drops go into the mob's own table. If another agent adds the first MobXLootTemplate row to one of those mobs, it must also add `mob -> mob`. Otherwise the own table stops being read. The 7 mobs are the `plan` mobs without "lv accessories" tables in patch 4.

## Not determined

- **1.127-1.130 items:** live data stops at Herald 1.126, so these come from DAoC.gg/Buddy only. They have rough stats and no spell ids (69 rows).
- **No live source:** 360 created items have none, mostly the class-named belts, cloaks, rings and jewels. They exist now but nobody can get them.
- **Store items:** prices and currency amounts are unknown.
