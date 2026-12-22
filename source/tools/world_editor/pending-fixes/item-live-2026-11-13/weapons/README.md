# Weapons: live 1.130 pass (2026-11-13)

Scope: every live weapon (melee, two-handed, polearm, staff, bow, crossbow, thrown, hand-to-hand, scythe, fist wrap,
Mauler staff) and instrument, all realms, as an ItemTemplate row with live stats, and the drops for monsters we spawn.
Skipped as owner custom: Stormforged / Sovereign / Regalia / CL15 blood weapons (the audit already leaves them out).
Nothing was applied to the real world. Nothing committed.

Rerun: `python -I make_weapons_edits.py [world.db] [reference.sqlite3]` (about 5 s). It reruns the read-only audit
(`Research\Audits\Item-Gaps-2026-11-13\weapons\weapons_audit.py`) in memory against the current world, then writes
every file here. Plans were made with `cli.py --profile modern plan`.

## Speed question: our value is wrong, mass-fixed

346 obtainable weapons (464 matched) had SPD_ABS slower than live, mostly by exactly 0.8 s (169) or 1.0 s (89).

**The server has no speed conversion:**
- `AttackComponent` uses SPD_ABS directly as the swing time in tenths of a second. Quickness, haste and melee speed
  scale it afterwards, at runtime.
- The same raw value feeds:
  - the slow-weapon damage modifier (`1 + (SPD_ABS - 20) * 0.003`)
  - proc chance (`SPD_ABS / 35`)
  - style endurance cost
- The delve the 1.130 client shows is built by the server (`GameInventoryItem.DelveWeaponStats`) as `SPD_ABS / 10`.

So a stored 40 is shown and played as 4.0 s. Live's 3.2 is the same unit (base weapon speed, before any
Quickness or haste), so this is not a before/after-haste difference.

**Where our values come from:**
- They match the DOL public database byte for byte (`src_dolpub_itemtemplate` / `src_eodb_ItemTemplate`).
  Examples: Snarg's Shank 40, Arcanium Cyclopean Cloud Driver 63, Praetorian Gladius 43.
- Most offset rows are ToA material variants from that import (177 Arcanium, 40 Duskwood).

**What the period sources say:**
- Snarg's Shank: Prima's Catacombs guide (2005, p.144) gives speed 3.2, the live value.
- Arcanite Cyclopean Cloud Driver: a ToA guide post from 2004 gives "16.5 dps, 5.3 Speed". Ours is 6.3.
- Arcanite Desert Venom Vanquisher: a 2004 post gives "16.5 dps 3.3 spd". Ours is 4.3. Live is 3.3, and our own
  `toa_desert_venom_vanquisher_hib` row already has 3.3.
- Thorn: a 2012 player template gives 3.2, the live value. Ours was 4.2.
- Herald 1.126, DAoC Buddy and DAoC.gg (1.130a) all agree with the live value.

**Also:**
- The DOL forum's own item-fix threads (2010) list "Fixed: Speed" on many of these same Arcanium / Arcanite / Duskwood
  rows. The import is known to be wrong there.
- The offset is item-specific, not a global unit error. The crafted tiers and the 4,000+ other matched weapons
  already agree with live.
- The 2026-11-08 stat-fix pass (`make_item_stat_fixes_edits.py`) already set live speeds on plain import rows. These
  rows were left over only because that pass skipped ToA named drops, own packages and other-level versions.

**Decision:** every matched row is set to the live speed (`weapons-2`), except the held-back rows listed below.

- **376 rows** changed.
- Deltas (ours minus live): +0.8 s on 161 rows, +1.0 s on 81, +0.2 s on 81, and small ones on the rest.

## Patches (apply in this order, after the spells agent's patch; undo newest first)

| File | Edits | What |
|---|---:|---|
| `weapons-1-new-items.patch.json` | 2,980 | New ItemTemplate rows `lv<HeraldId>` (2,862) / `lvgg<DaocGgId>` (118) |
| `weapons-2-stat-fixes.patch.json` | 921 | Existing rows set to live, plus sanity fixes |
| `weapons-3-models.patch.json` | 2,736 | **Optional:** existing rows' Model set to the live model (owner's call) |
| `weapons-4-drops.patch.json` | 342 | 164 LootOTD, 162 LootTemplate, 16 MobXLootTemplate |

**Checked on a copy:**
- All four were applied to a copy of the world (`--db` copy, `--client client-modern\app`, `--state ws-state`).
- On the applied copy, the audit found **0 missing** live weapon versions (was 2,980) and 512 major wrong-stat rows
  (was 1,216). The remainder is the held-back rows below, plus re-pairing noise from the new rows.
- The four patches were then undone in reverse. A hash of ItemTemplate / LootTemplate / MobXLootTemplate / LootOTD
  matched the original again.
- The copy and its snapshots were deleted. The real world's hash is unchanged.

**Hand note:** in this server **Hand 1 = two-handed** (`GamePlayer`, `GameLiving`: `Hand == 1 // 2h`). Hand 2 is
the left-hand-capable one-hander, and Hand 0 is right hand only. The task text said "2 for two-handed"; the server
code wins, so two-handed weapons, bows, staves and instruments get Hand 1.

## 1. New items (2,980): 990 Alb, 848 Mid, 912 Hib, 230 all-realm

Each row is a `copy` of a donor weapon row, preferring:
1. a row with the same live model
2. otherwise the same Object_Type, at the nearest level

The donor gives weight, colour, extension and salvage. Every live field is then set:

| Field | Value |
|---|---|
| Name, Realm | Live |
| Level | From DPS (`(dps - 1.2) / 0.3`, capped at 51). Instruments and other no-DPS items use the level requirement or monster level. |
| Quality | Live base quality |
| DPS_AF / SPD_ABS | DAoC.gg first, then Herald |
| Object_Type / Item_Type / Hand | From the live skill, two-handed, left-handed and range flags |
| Type_Damage | Live 1 / 2 / 3 |
| Bonus1-10 | Live lines through the 2026-11-08 converter |
| Procs / charges | 800000 + live spell id, with live MaxCharges and CanUseEvery = live use_duration |
| LevelRequirement | Live. No Champion Level, ever. |
| BonusLevel, AllowedClasses (usable_by) | Live |
| IsTradable / IsDropable | Live no_trade / no_drop flags |
| Model | Live model |
| Price | Live sell value x 2 |
| PackageID | `DR live items 2026-11-13 weapons` |

The Herald/DAoC.gg `icon` field is the model id: 435 of our matched rows carry exactly that number.

- **Levels:** 1-9: 471, 10s: 463, 20s: 420, 30s: 304, 40s: 453, 50-51: 869.
- **Abilities:** 1,515 new rows have a proc and 290 a charge.
- **ToA material templates:** 20 live records with DPS 3.0 and level requirement 40+ were made as the level 51,
  16.5 DPS weapon, the convention of the ToA patch.
- **Weapon glow (Effect):** live data has none. Only 2 rows got a glow, from a same-name DOL/EoD twin whose effect our
  world already uses. All other new rows have Effect 0.
- **Not fully live:**
  - 248 rows have a charge spell with no live charge count, so they get 30, as `herald_items.py` does.
  - 63 live "worn"/passive abilities (magic type 3/4) have no item column.
  - 3 rows lost bonus lines with no property (Death XP loss reduction).
  - 23 seasonal DAoC.gg-only items (Yuletide ...) have DPS 0 / speed 0 on live. They got the standard DPS for their
    level and the donor's speed.
  - 70 of the 118 `lvgg` rows have DAoC.gg abilities with no live spell id, because DAoC.gg-only records carry text
    only. Those procs/charges are missing. See `new-items.json` notes.

## 2. Fixes on existing rows (921)

| Field | Rows |
|---|---:|
| SPD_ABS | 376 |
| Bonus lines | 253 (lines kept in their slots, so the diff stays small) |
| Procs/charges | 179 (set to the live set when live has one ours lacks or has in the other column) |
| Hand | 134 (11 with Item_Type) |
| Type_Damage | 115 |
| BonusLevel | 111 |
| DPS_AF | 70 |

- **DPS:** changed only within 10% (or 3 points) of ours. ToA template records give 16.5.
- **Sanity, any weapon row:**
  - Melee Type_Damage 0 / 8 / 10-15 becomes the live value. Without a live match, crush by weapon kind or the most
    common live type for the object type (includes the Arcanite "Cloud Chaser/Driver/Troll Splitter" rows).
  - Two-handed types with Hand 0 become Hand 1.

Price is never changed, so there is no overlap with `merchant-pass-2026-11-13`.

**Held back** (listed in `unsure.json`, not changed):
- 171 Champion weapons (`DR_ChampionWeapons`): the champion pass set them, and the owner rule forbids CL-unlocked
  bonuses. Their live differences are mostly CL-tier procs/charges and resists.
- 57 Atlas orb gear (`atlas_orbs_item`, own system).
- 10 Bountycraft and 1 crafted 1.130 row.
- 8 Death Knight test rows.
- 123 rows whose live DPS is far from ours. Another level version, or a different item of the same name: whole row
  left.
- 24 rows matched by several live items (an all-realm row and realm versions).
- 15 object-type differences (would change the skill).
- 31 damage types never seen on live for the type, with no live match (thrust Blades, crush Swords ...).

## 3. Models (optional patch, 2,736 rows)

- Existing rows from import packages only (`Public_DB`, `dolpubdb`, `ClassicQuest`, none, `OfflineMissingDrops`,
  `OfflineToANamedDrops`).
- Model set to the live model. A sample looks right: "Old Iron Dagger" moves from a hand-axe model to a dagger, and
  "Arcanium Serpent-Blood War Axe" from a long sword to a war axe.
- It changes how 2,736 weapons look, so it is a separate patch for the owner to take or leave.

## Client art

- **Bulk check:** the `drkit.art` catalogue (objects.csv to items.csv to `items\<nif>`) against
  `client-modern\app`.
  - All 713 live models used are fine (0 problems).
  - Existing weapon/ammo rows: 1 problem. "Hammer of Forsaken Spirits" has Model 2133, with no objects.csv row.
- **`dr art check`:** models 3, 875 and 2973 report 0 problems. Seen in renders, not in game.
- **Effect ids** are not checked against a client table. Only Effect values already used by our world's weapons were
  set (2 rows).

## 4. Drops (monsters we spawn)

- 164 one-time drops go to LootOTD. MobName uses the world's exact spelling: the OTD loader selects `Name = MobName`.
- 162 normal drops go to the monster's own LootTemplate table. A MobXLootTemplate row links it where the monster
  already had other MobX rows (16).
- Chance rule as `make_missing_drops_edits.py`:
  - A named monster (1-2 spawns) gives one of them about 50% of kills; others about 20%.
  - Clamped to 1-15%.
- 166 items in all: 125 new ones and 41 existing rows nobody gave.
- Live drops from monsters we lack (454 + 47 OTD) or NpcTemplate-only monsters (69 + 24) got items but no drop rows.

## For other agents

- **Spells:** `spells-needed.json` lists the 299 live spell ids the weapon rows reference (800000 + id). 156 do not
  exist in the world today. Apply the spells patch first, or those procs/charges are dead ids until it lands.
- **Stores:** `store-items.json` has 1,669 entries:
  - 1,622 new rows: hub/quartermaster 423, Bounty Points 389, Aurulite 317, focus staves 281, Exemplar epic 49,
    battleground 51, Dragon 13, Master Level 6, other 93
  - 47 existing rows on lists no spawned NPC uses

  Each entry has the live store names and a currency guess. **Live store prices are not in any source** (Herald and
  DAoC.gg have no buy price), only the sell value.
- **Quests:** `quest-items.json` has 541 entries (522 new rows plus 19 existing). Their quests are mostly not in our
  world.
- **Ammo:** live has no arrow/bolt item records. Every client arrow/bolt recipe is present (audit). 25 of our 179 ammo
  rows cannot be obtained; they were left.

## Could not determine

- Proc chance: live records have none, so ProcChance stays 0 (server default 10%, scaled by speed).
- Weapon glows for almost all new items.
- Charge counts for 248 new rows.
- Abilities of 70 DAoC.gg-only items.
- Store prices.
- Whether the 123 far-DPS rows are a missing level version (the live version itself was created as a new row only when
  the audit saw it unmatched).

## Files

- `make_weapons_edits.py`: the generator.
- `weapons-N-*.edits.json` / `.patch.json`: the edits and the planned patches.
- `new-items.json`: per new row, its donor and notes.
- `stat-fixes.json`: per fixed row, before, after and why.
- `unsure.json`, `store-items.json`, `quest-items.json`, `spells-needed.json`, `art.json`, `summary.json`.
