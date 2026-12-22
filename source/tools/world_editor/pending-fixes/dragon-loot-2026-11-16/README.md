# Realm dragon loot to live (DR-442), 2026-11-16

Player report (Discord, BornToReignGamingYT): "the dragon loot is old loot". Confirmed.

## What was wrong
Golestandt, Gjalpinulva and Cuuldurach the Glimmer King each had about 50 LootTemplate rows in two tiers:
- 22% tier: mostly Atlas orb store rows (`PackageID atlas_orbs_item`, Atlas-era stats the 2026-11-13 item pass kept
  on purpose), weaker than live (3-4 bonuses, 1 proc), plus items that are not live dragon drops at all
  (Ancient Ebon Ring/Bracer, Ring of the Pumice/Obsidian, Cloak of the Maelstrom, Ram's Folly, Runic Giant Ring ...).
- 2-3% tier: the live versions.
Every item rolls on its own and up to DropCount 8 drop, and the per-player dragon reward is weighted by Chance, so
players almost always got the old tier. Golestandt's rows were already live stats; Midgard and Hibernia were not.

## Live target
On live the dragon itself drops the "dragon / ToA" version of each item (the same Herald id as Xanxicar, Amrateth and
the Dragon Scale stores), not the "Dragon Loot (Origins) - Kill Me" GM copies. Source: `ref_live_item_sources`,
source = the dragon's name, kind drop: Golestandt 40, Gjalpinulva 40, Cuuldurach 49 items.

## The patch (`dragon-loot-2026-11-16.patch.json`, 317 row edits)
- 37 new ItemTemplate rows `lv<HeraldId>` (17 Midgard, 20 Hibernia), PackageID `DR dragon loot 2026-11-16`: copied
  from the Atlas orb row of the same name (model, types, colour, weight, classes kept) with the live bonuses, procs
  and charges (Spell 800000 + live id, all exist), DPS/speed or AF/absorb, bonus level, level requirement 50.
  The Atlas orb rows are not changed (the orb store keeps selling them).
- Each dragon's LootTemplate list replaced: every live item at 20%, trophy row kept at 5%
  (removed 49 / 51 / 51 rows, added 40 / 40 / 49). DropCount stays 8, so about 8 items per kill as before.
- Not touched: Life Stone first-kill drop (LootOTD, already on Golestandt and Gjalpinulva, as live), MobXLootTemplate.
- `dragon-loot-report.json`: every live drop, the world row it uses, matched or created.

## Checked
On a copy of the test world: applied, then all 130 live dragon drops matched a world row exactly except 3 near
(Dirge of Sheeroe Hills and two others: bonus level or one proc slot), no loot row points at a missing item; then
undone and ItemTemplate / LootTemplate / MobXLootTemplate matched the real world again. Not booted, not played.

## Apply (owner OK, test server stopped)
    python -I ../../cli.py --profile modern apply dragon-loot-2026-11-16/dragon-loot-2026-11-16.patch.json
Reaches players only through the next release's world step.

## Left out
- Dragon Scale merchants (live sells these items for scales): separate planned patch from the item audit, not here.
- Proc chance uses the copied row's ProcChance (0 = server default), as the item-live pass did.

## Applied 2026-11-16 18:00 (owner OK, server stopped)
Undo id 20261116-180024-dfdeed06. `dr world lint`: no new findings. Not booted or played yet.
