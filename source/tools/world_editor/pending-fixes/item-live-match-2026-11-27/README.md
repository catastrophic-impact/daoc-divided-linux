# Item live match: clear-cut fixes (2026-11-27 audit)

Source: `Research\Audits\Item-Live-Match-2026-11-27` (three realm agents, merged list of 20,006 differences).
This patch holds only the fixes that need no owner decision. **Planned, not applied.**

- `make_item_live_match_edits.py` -> `item-live-match.edits.json` + `report.json`
- `item-live-match.patch.json`: planned against the test world 2026-11-28 (build 59fba8f7d), 342 ItemTemplate rows.
- Proven on a scratch copy of the test world: apply, 0 item spell ids without a Spell row, exact undo (same
  ItemTemplate checksum before and after). No boot, no play.

## Rule

A fix is in only when a realm agent flagged the row **and** this generator gets the same value from the official
Herald record through `herald_items.py` (the converter the 2026-11-13 live imports used). Bonus lines also need
DAoC.gg to list the same bonuses as Herald.

## What it changes (rows; a row can be in more than one group)

| Fix | Rows |
|---|---:|
| Hand / slot (left-hand usable <-> one hand, invalid Hand 4 / 11, jewelry and glove slots) | 148 |
| Proc spell set to the live spell (missing, wrong, or an extra one live does not have) | 137 |
| Use spell set to the live spell, with live's 30 charges and reuse timer | 59 |
| Bonus lines (one to three lines missing, extra or of the wrong kind) | 48 |
| Damage type (bows carrying their proc's element, a few melee weapons) | 22 |

By realm slice: Albion 156, Midgard 98, Hibernia 88. Mostly old rows (no package 170, Public_DB 147).
It includes the Dragonsworn weapons that proc "Blazing Wave" (70013) where live has a 95 direct damage, and the
items on the shared old spell 31104 "150 ABS Proc" whose live spell exists as an 800000+ row.

## Left out (see `report.json` -> `skipped`)

- No official Herald record (DAoC.gg / Buddy only): 103 rows. Nothing to cross-check against.
- Matched to the closest of several live versions: 97. Bonuses mostly differ (another version): 45.
- Live spell row not built yet: 32. Spell removal while live lists some ability: 20.
- Weapon skill / armor class (`Object_Type`): 21 rows where both readings agree, listed in
  `report.json` -> `object_type_review`. Needs the model and realm checked (some are matched across realms).
- One-handed <-> two-handed switches: 6.
- Everything that is an owner decision: old pre-revamp versions, Atlas orb-shop sets, champion weapons, the
  no-trade flag, quality, bonus level, level requirement, class lists, speed, unlimited-use charges
  (the imports give 30 charges when live prints none; the server needs MaxCharges -1 for a use without charges).
- Spell rows: 31104 itself (shared by other items), 811077 "Barbs" (live is a self buff that procs the snare; needs
  a new spell pair).

## Apply (owner OK, test server stopped)

    python source/tools/world_editor/cli.py --profile modern plan pending-fixes/item-live-match-2026-11-27/item-live-match.edits.json --out pending-fixes/item-live-match-2026-11-27/item-live-match.patch.json
    python source/tools/world_editor/cli.py --profile modern apply pending-fixes/item-live-match-2026-11-27/item-live-match.patch.json

Replan first if other item patches were applied since. Record the undo id. Reaches players only through the next
release's world step.

## Applied

2026-11-28 07:29 to the test world with the owner's OK ("Yes, apply it"): 342 row edits, undo id `20261128-072946-bbd50d8b`, issue DR-562. Server was stopped; not booted or played since.
