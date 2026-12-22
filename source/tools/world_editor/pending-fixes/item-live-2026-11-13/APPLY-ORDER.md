# Item live pass 2026-11-13: apply order (owner OK first, test server stopped)

All paths relative to `source/tools/world_editor/pending-fixes/`. Run each with
`python -I ../cli.py --profile modern apply <patch>` and record every undo id. Undo newest first.

| # | Patch | Edits | What |
|---|---|---:|---|
| 1 | item-live-2026-11-13/spells/spells.patch.json | 617 | 271 item spells created, 48 fixed (AF charges, absorb types, omni-lifedrain) |
| 2 | item-live-2026-11-13/armor/armor.patch.json | 7,769 | 3,015 new armor/shields, 4,166 fixed (incl. 3,076 Model), 588 drop rows |
| 3 | item-live-2026-11-13/weapons/weapons-1-new-items.patch.json | 2,980 | new weapons |
| 4 | item-live-2026-11-13/weapons/weapons-2-stat-fixes.patch.json | 921 | speed 376, bonuses, procs, Hand, damage type, DPS |
| 5 | item-live-2026-11-13/weapons/weapons-3-models.patch.json | 2,736 | OPTIONAL: live Model on existing weapons |
| 6 | item-live-2026-11-13/weapons/weapons-4-drops.patch.json | 342 | drops |
| 7 | item-live-2026-11-13/accessories/accessories-1-create.patch.json | 1,508 | new accessories |
| 8 | item-live-2026-11-13/accessories/accessories-2-stats.patch.json | 373 | stat fixes |
| 9 | item-live-2026-11-13/accessories/accessories-3-charge-counts.patch.json | 72 | OPTIONAL: charges 10 -> 30 |
| 10 | item-live-2026-11-13/accessories/accessories-4-drops.patch.json | 600 | drops |
| 11 | item-live-2026-11-13/accessories/accessories-5-myth-dupes.patch.json | 33 | delete unreferenced mythirian twins |
| 12 | item-live-2026-11-13/other/other.patch.json | 3,087 | 530 recipes (all 120 Siegecraft), 335 items, 206 fixes, poisons off sale |
| 13 | item-live-2026-11-13/stores/stores-v2.patch.json | 10,059 | 123 merchants / 116 lists, prices on new rows (planned AFTER 1-12; `stores.patch.json` is the superseded base-world plan) |
| 14 | merchant-pass-2026-11-13.patch.json | 645 | 21 merchants (Dragonslayer, Champion BP, Labyrinth, Legendary, Pictslayer, potions), respec stones off Trishy/Brohd |
| 15 | item-live-2026-11-13/final/cleanup.patch.json | 168 | zero 166 item spell ids whose Spell row nobody could build, Augmented Mighty Mythirian CL 6 -> 0, 11 orphan recipe ingredient rows |

If 5 or 9 are skipped, the chain still applies (no other patch touches the same columns; checked).

## Checked 2026-11-13 on a copy of the test world
- All 15 applied in order with no error; then undone newest first: ItemTemplate, Spell, LineXSpell, SpellXCustomValues,
  LootTemplate, MobXLootTemplate, LootOTD, MerchantItem, Mob, CraftedItem, CraftedXItem matched the real world again.
- No two patches change the same column of a row; no duplicate inserts.
- After 1-15: 0 merchant/loot/OTD/recipe rows point at a missing item; 0 item spell ids point at a missing spell;
  `dr world lint` has no new finding except list 77793010 now empty (Poison Merchant / Roran sell nothing: item
  poisons don't work since 1.121 and the server refuses them).
- Newly free merchant items: 0 (the 255 free ones were free before).
- Not booted, not played, models not seen in game.

## Known gaps (not in any patch)
- 21 store rows dropped: items nobody creates (`stores/stores-v2-not-created.json`).
- 166 item spell refs zeroed (38 spells with no live numbers / no handler, e.g. Soul Power on 29 items) — list in
  `final/cleanup.edits.json`; restore when the spells exist.
- Aurulite never drops in our world, so the 18 Aurulite/Curse merchants can't be used yet.
- Monsters not spawned: ~2,600 live drops across categories (Labyrinth, ToA encounters, Catacombs, Darkspire...).
- Quest rewards (~1,450 items) wait for their quests. Store prices are estimates (no source has live prices).

## Applied to the test world 2026-11-14 06:05-06:06 (owner OK "apply all 15", server stopped)
Undo ids, oldest first (undo newest first): 1 20261114-060539-e40f0b68, 2 20261114-060543-996f6e7c,
3 20261114-060547-723848f2, 4 20261114-060550-676641ec, 5 20261114-060554-d5f7200c, 6 20261114-060557-3ce81b47,
7 20261114-060600-6015b8e4, 8 20261114-060604-d272bd6e, 9 20261114-060607-6dc7f84f, 10 20261114-060610-e3ddee89,
11 20261114-060614-7cf87b45, 12 20261114-060617-b8502639, 13 20261114-060621-125ad389, 14 20261114-060624-4686d2a0,
15 20261114-060627-e13991cf. Full output in `apply-log-20261114.txt`.
`dr world lint` after: no new findings; item spells -> Spell 0 (-1), MobXLootTemplate dangling 459 (-3). Not booted or played.

Recheck after apply: 1,176 live items (ref_items) still have no world row by name — test/GM-store-only items the
audits skipped, Buddy-only weapons (10 Starlight), and "Old ..." versions. Gap-fill in `gapfill/` (in progress).
25th Anniversary cloaks: all 12 present. Mythirians: every live name present.

## Gap-fill applied 2026-11-14 07:07 (owner OK "Yes, apply both", server stopped)
16 gapfill/gapfill-weapons.patch.json (68 items) undo 20261114-070739-63bc1624
17 gapfill/gapfill-armor.patch.json (71 items + Dwarf Skullcap drops, 77 edits) undo 20261114-070742-dfa76a42
The other ~1,040 "missing" names were already in the world (ToA material prefixes, our artifact names, punctuation).
Left: 4 ToA armor bonus mismatches (Vanjorndor's Helm, Hrundun's Jerkin), fewer artifact versions than live
(Eirene's 7/15, Nailah's 2/14), Renvek hat crafting bonuses need server code. Not booted or played.

## Follow-ups 2026-11-14 07:18-07:20
18 ../toa-cap-ablative-2026-11-14.patch.json (Arcanium/Tempered Vanjorndor's Helm + Hrundun's Jerkin: stat cap 201/202
   instead of 194/195, + PvE piece ablative 183 = 5) undo 20261114-071805-91b7e322.
Renvek's hat bonuses: server code 8fc641412 deployed 07:20 (backup gameserver-renvek-hats-20261114-072007). No charges.
Eirene's/Nailah's versions left on the owner's 2026-10-31 artifact design (by armor type and role, not live's per stat).
Not booted or played.
