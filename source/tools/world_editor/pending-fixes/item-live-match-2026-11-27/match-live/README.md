# Item live match, round 2: existing rows brought to live

Owner 2026-11-28: "do it all, in a way that makes sense". Source: `Research\Audits\Item-Live-Match-2026-11-27`.
`make_match_live_edits.py` writes four edits files (disjoint rows, one undo each) and `report.json`.
**Planned 2026-11-28, not applied.** Proven on a scratch copy of the test world: all four applied, 0 item spell ids
without a Spell row, all four undone newest-first, ItemTemplate checksum identical to before. No boot, no play.

| Patch | Rows | What changes |
|---|---:|---|
| `1-champion-weapons` | 401 | LevelRequirement 0 -> 50 and BonusLevel 0 -> live value. Class locks kept. |
| `2-tradeable` | 3,883 | IsTradable 0 -> 1 on old rows whose official record has no no-trade flag |
| `3-atlas-orb-sets` | 511 | `atlas_orbs_item` rows: live bonuses, procs (both), 30 charges, reuse timer, level requirement, bonus level |
| `4-old-versions` | 401 | pre-revamp rows of an item live re-levelled: live level, DPS/AF, speed/absorb, quality, bonuses, spells, trade flags |

The "live stat set" is what the 2026-11-13 imports wrote for a new live item (`herald_items.item_set` plus level,
DPS/AF, speed/absorb, quality, level requirement). Name, model, realm, weapon skill / armor class, slot, hand, price,
class list and damage type are never touched.

## Kept out on purpose (counts in `report.json` -> `skipped`, lists in `left_out_level_gap`)

- A row standing for several live versions is changed only when every version gives the same values
  (Atlas sets 54 rows and old versions 21 rows left: ours may be any of the versions).
- Weapon skill / armor class differs from the live record (36 old rows, 4 Atlas rows): not the same kind of item.
- Live's base numbers are more than 3 levels below ours (14): ToA material template records (3.0 DPS on a level 50
  item) or another version. A row is never lowered on that evidence (e.g. Scythe of Xuthos stays at 16.5 DPS).
- The live version would be 10+ levels above every monster that drops the row here (1).
- A live proc / use spell with no Spell row yet: the row keeps its current spell in that slot.
- Artifacts, Bountycraft, Mithril store, fishing, mythirians, crafted rows, the `lv*` imports.

## What players will notice

- Champion weapons need level 50.
- Dragon / Darkspire / Labyrinth orb-shop gear needs level 49-50 instead of 45 and has live's bonuses and procs.
- About 400 old drops change stats under whoever holds them (mostly upward: 250 rows gain 5-15 item levels).
- 3,883 old items can be traded, sold on consignment and listed by bots.

## Apply (owner OK, test server stopped), in this order; undo newest first

    python source/tools/world_editor/cli.py --profile modern apply pending-fixes/item-live-match-2026-11-27/match-live/1-champion-weapons.patch.json
    ... 2-tradeable, 3-atlas-orb-sets, 4-old-versions

Replan each first if other item patches were applied since (the generator reads the world as it is).
