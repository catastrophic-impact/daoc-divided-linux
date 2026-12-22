# Gap-fill 2026-11-14: weapons and instruments

Input: `missing-weapons.json` (702 live weapons/instruments whose exact name is on no world ItemTemplate row, after
the 15 item patches were applied 2026-11-14 06:05-06:06).
Generator: `make_gapfill_weapons_edits.py` (read-only; reruns the weapons audit in memory against the current world,
logic copied from `..\weapons\make_weapons_edits.py`, which is not changed or imported).
Patch: `gapfill-weapons.patch.json` — **68 row edits, all ItemTemplate inserts**, planned against the real test
world with `cli.py --profile modern plan`. Nothing applied to the real world.

## Counts

| | Items |
|---|---:|
| Listed | 702 |
| Created | **68** |
| - Herald items the audit dropped as test/GM-store-only | 58 |
| - DAoC Buddy-only (Worked/Woven Starlight) | 10 |
| Skipped: same live item already in the world under a loose name | 634 |

### Created (68)
- 15 Accursed weapons (Midgard Tester Weapons lvl 47 store), `lv11937`-`lv11955`.
- 15 "Old ..." / TL Test Room items: Old Tuscar's War Axe/Sword/War Hammer/Moon Claw/Bow, Old Warlord's Golden
  Glaive/Flayer/War Mace/Flail, Old Apocalypse, Old Olcasgean Barbed Claw / Warped Branch, Old Mace of the Under
  Forest, Old Bruadar Speal, Old Fine Steel Long Sword. Each is its own row `lv<id>` with the Old record's stats;
  the current versions are not touched.
- Drums of War, Olcasgean Root Drum (TL Test Room instruments); Kinetic Whip, Staff of Swarms, Mace of Illusions
  (TL Test Room ToA template records, made as level 51 / 16.5 DPS like the weapons pass does).
  Mace of Illusions: `Arcanium_Mace_of_Illusions` exists with other numbers (speed 3.8); kept as a separate version.
- 23 Mauler Test Store items (Fist Wrap of Decay ... Tree Bark Wrap, `lv59101`-`lv59132`), realm All.
- 10 Buddy-only `lvbd<id>`: Woven Starlight Spear; Worked Starlight Sword, Hunting Bow, Hammer, Axe, Great Axe,
  Hatchet, Fist Wrap, Mauler Staff, Arch Hammer.

Per item: level/DPS/speed/damage type/hand from live (DAoC.gg numbers over Herald), bonuses converted with the
audit's converter, PackageID `DR live items 2026-11-13 gapfill`, Description `Live item <id> (<source>)`,
LevelRequirement = live level requirement, no CL requirement, Price = live sell value x2 where the record has one.
Every Model resolves objects.csv -> items.csv -> NIF in the 1.130 client (checked by the generator via `drkit.art`).
Full list with donor and notes: `gapfill-weapons-report.json`.

### Skipped (634)
- **633: the audit already matches them to a world row** — ToA material-prefixed rows (`Arcanium_...`,
  `Duskwood_...`, `Arcanite_...`, `tempered_...`) or a plural/possessive difference (`Song_of_the_Isle`,
  `Staff of the Gods`). The recheck compared exact names, so it called them missing. 5 of the 633 are live
  records with the same stats as a matched record (Astral Mace of Illusions x2, Astral Conflagrant Short Sword,
  Astral Divine Light, Staff of the God 55419). The matched row for each is in the report (`our_ids`).
  - 13 of these matches still differ from live (mostly staff speed, e.g. Duskwood Rod of Desert Shadow live
    speed 0.4 = bad live data; Staff of the God realm versions all on one `SOTG_Caster`/`SOFG_Melee` row).
    The weapons pass held those back on purpose; not changed here.
- **1: Conflagrant Short Sword (37305, TL Test Room)** — same stats as `Arcanium_Conflagrant_Short_Sword`.

## Buddy-only items
DAoC Buddy has no model (icon 0) and no spell ids for these.
- **Bonuses:** where a DAoC.gg sibling of the same family has the identical Buddy bonus list, its DAoC.gg bonuses
  are used (Sword/Hammer/Axe/Great Axe/Fist Wrap from Worked Starlight Great Hammer 38833; Mauler Staff from Worked
  Starlight Staff 38838, which adds the All Focus 50 line Buddy omits). Spear, Hunting Bow, Hatchet, Arch Hammer
  have no such sibling: their Buddy bonuses are converted through the Buddy->DAoC.gg bonus name table (all lines mapped).
- **Models:** the client's Starlight "spirit" set (objects.csv 4836-4887): Sword 4836, Hunting Bow 4837, Hammer
  4838, Axe 4839, Great Axe 4840, Hatchet 4843, Fist Wrap 4887 (Lab Midgard mainhand wrap, like Alb 4885 / Hib
  4883), Mauler Staff 4847 (Mid staff, as Alb/Hib Mauler Staffs reuse their staff), Arch Hammer 4838 (as Baton/Sap
  reuse mace/club), Woven Spear 4852. **Unsure:** chosen by name/slot; not seen in game.
- **Procs left out (0):** both live procs of each item have only text in Buddy; the DAoC.gg Starlight siblings
  already in the world have no procs either. Texts are in the report notes.
- Great Axe: Buddy says one-handed; 6.0 speed great axe made two-handed (Hand 1).

## Spells
19 item spell ids used, **all already exist** in the Spell table (803771, 803772, 803778, 803788, 803792, 803821,
803825, 803828, 803833, 803838, 803839, 803840, 803842, 803846, 803850, 803884, 808686, 809618, 809625).
**No Spell rows inserted, none zeroed.** List with users: `spells-needed-weapons.json`.

## Drops
None: every created item's only live source is a test store or nothing (Buddy). No LootTemplate/MobXLootTemplate rows.
These items are now in the world but nothing gives them yet (stores agent / owner's call).

## Proof (on a copy, 2026-11-14)
- Copy of `runtime\data\opendaoc.sqlite3.db` (same sha256 as the real one) -> `apply` 68 edits, undo id
  20261114-061438-cc2c5630 (copy only).
- `dr world lint --db <copy> --no-save` before/after: identical output (no new finding; 46 checks, 13 with
  pre-existing findings). 0 new rows point at a missing spell.
- `undo` -> all 147 tables row-for-row identical to the real world. Copy deleted.

## Notes / unsure
- Midgard one-handed axes come out Hand 2 / Item_Type 11 (Herald `left_handed`), the same rule as the weapons pass.
- Old/test-store items are made tradable/droppable as the Herald flags say; no merchant sells them.
- Not booted, not played, models not looked at in game.
