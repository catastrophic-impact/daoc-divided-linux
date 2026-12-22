# Item live match, round 2: the set to apply (in this order)

Owner 2026-11-28: "do it all, in a way that makes sense". These eleven patches were planned one after another on
a copy of the test world (each planned against the copy with the earlier ones applied), so they are valid only in
this order. **Not applied to the test world.**

Proof on a fresh copy 2026-11-28: all eleven applied in order; 0 item spell ids without a Spell row; 0 loot rows
naming a missing item; all eleven undone newest-first; ItemTemplate, Spell, LineXSpell, SpellXCustomValues,
LootTemplate and MobXLootTemplate hash the same as before. No boot, no play.

| # | Patch | Row edits | What |
|---|---|---:|---|
| 01 | spells-missing | 56 | live abilities set on items whose live spell row exists (mostly `lvgg` imports) |
| 02 | barbs | 6 | spell 811077 becomes live's 5-minute self buff that procs a 70% snare + damage over time on attackers |
| 03 | worn-resist | 39 | +5% crush/slash/thrust while wielded, as three bonus lines |
| 04 | unlimited-use | 371 | items live prints no charge count for: MaxCharges -1 (reuse timer only) |
| 05 | object-type | 13 | weapon skill / armor class per live, realm, name and model checked |
| 06 | champion-weapons | 401 | level requirement 50, live bonus level |
| 07 | tradeable | 3,883 | old no-trade rows tradeable like live |
| 08 | atlas-orb-sets | 511 | orb-shop dragon / Darkspire / Labyrinth gear to live stats |
| 09 | old-versions | 401 | pre-revamp rows to the live version |
| 10 | missing-items | 59 | 21 new live items, 9 loot rows, 29 monster links |
| 11 | handed-over-rows | 6 | 5 jewelry slots per live, one DPS typo (15 -> 153) |

Sources: `..\leftovers\` (01-05, agent; generators and reports there), `..\match-live\` (06-09), `..\missing-items\`
(10, agent). Coordinator trims, made here in `final\` only:
- 01: spell 809638 (effectiveness debuff) and its 6 items left out: the only working handler affects players, not
  monsters. Needs a handler first.
- 10: the 3 Buddy-only weapons left out (no spell ids, so they would be proc-less copies); Goblinskin Jerkin
  (level 35) drops only from goblins and named monsters, not from cave bears, cave lions, phantoms and other
  common monsters Herald also lists.

## Apply (owner OK, test server stopped)

    for each NN-name.patch.json in order:
    python source/tools/world_editor/cli.py --profile modern apply pending-fixes/item-live-match-2026-11-27/final/NN-name.patch.json

Record all eleven undo ids; undo newest first. If any other patch touches items, spells or loot first, rerun the
generators and replan the whole chain on a copy.

## Still open after this set

- 14 live item spells with no numbers or no working handler (31 item rows wait on them); 104 `lvgg` / `lvbd` rows
  still lack an ability no source gives a spell id for.
- Worn resist: 29 rows without three free bonus slots, 13 champion rows, 27 rows standing for mixed live versions.
- Atlas sets: 54 rows and old versions: 21 rows that stand for live versions with different stats; 40 rows whose
  weapon skill / armor class differs from the live record; 14 rows where live's numbers are lower than ours.
- 18 of the 21 new items cannot be obtained yet (Sentry Coldor, Ifor, the dirges are not spawned; a quest reward;
  a store item).
- 9 realm-0 ToA staffs that stand for three realm versions with different bonus lines.
- Class locks live does not have (544 rows) and the 0.1 s speed ties were not part of this round.

## Applied

2026-11-28 08:42-08:43 to the test world with the owner's OK ("Yes, stop and apply"), server stopped, issue DR-571. Undo ids in `apply-log-20261128.txt` (undo newest first: 11 down to 01). After: 0 item spell ids without a Spell row, 0 loot rows naming a missing item, world lint counts unchanged. Not booted or played since.
