# Item live match: the "missing" items (2026-11-27 audit)

**Planned, not applied.** Source: `Research\Audits\Item-Live-Match-2026-11-27\<realm>\missing.json` (1,267 records).
Checked against the test world as it is on 2026-11-28 (after the 342-row patch `20261128-072946-bbd50d8b`).

**Result: 24 items are really missing and are created here. The other 1,243 are not gaps.** 878 are already in
the world (mostly ToA drops stored under a material name such as "Arcanium ..." / "Duskwood ..."), 233 are tester /
GM-store items, 99 are artifacts, 26 are an existing row that needs a fix instead of a twin.

| File | What |
|---|---|
| `make_missing_items_edits.py` | Generator, rerunnable, reads only. `python -I make_missing_items_edits.py [world.db]` (about 30 s) |
| `missing-items.edits.json` | 75 inserts: ItemTemplate 24, LootTemplate 9, MobXLootTemplate 42. No Spell rows needed. |
| `missing-items.patch.json`, `plan.log` | Plan against the test world (nothing applied) |
| `report.json` | Every one of the 1,267 records with its class, the world row it matched and why; `no_obtain_path`, `drops_held`, `for_the_coordinator`, `art_problems` |
| `summary.json`, `proof.txt` | Counts; the apply / check / undo run on a scratch copy |

The generator loads the two 2026-11-13 gap-fill generators up to their main loop and calls their functions (row
building, bonus converters, donor rows, client model check, the 11-13 audits' matching). It can run the 11-13 spells
generator for missing item spells, but no new item needed one. PackageID `DR live items 2026-11-27 missing`,
ids `lv<HeraldId>` / `lvbd<BuddyId>`, `Description` = `Live item <id>`.

## Every audit record, by class

| Class | All | Albion slice | Midgard slice | Hibernia slice |
|---|---:|---:|---:|---:|
| **Create** (no row of the name: 3; a version of a name we have that is absent: 21) | **24** | 8 | 5 | 11 |
| Already present, same stats | 852 | 71 | 413 | 368 |
| Already present, differs a little (weapons, up to two bonus lines or the realm column) | 26 | 6 | 9 | 11 |
| Existing row needs a fix, no twin made | 26 | 5 | 11 | 10 |
| Tester / "Kill Me" GM store only | 233 | 96 | 62 | 75 |
| Artifact (out of scope) | 99 | 66 | 18 | 15 |
| Custom content of ours | 2 | 2 | 0 | 0 |
| No usable live data | 4 | 1 | 2 | 1 |
| Not an item we can build | 1 | 0 | 0 | 1 |
| Total | 1,267 | 255 | 520 | 492 |

Created by item realm: Hibernia 11, Albion 7, Midgard 5, all-realm 1. By kind: armour 15, weapons 9.

### Why so few
- **Present (878).** The Midgard and Hibernia audits matched by exact name, so the ToA encounter drops (Jomandur,
  Medusa, Cyrek, ...) looked absent. They are in the world as `Arcanium_...`, `Arcanite_...`, `Duskwood_...`,
  `Silksteel_...`, `Tempered_...` rows with the right realm, type, DPS/AF and bonus lines. This is the same finding
  as the 11-14 gap-fill. A row counts as present only when the realm fits and the stats match. Of the 852: 472
  weapons with the same type, DPS, speed and bonus lines (distance 0 of the 11-13 audit measure), 260 armour /
  shield / jewelry rows with the same bonus lines and AF/DPS under a close name, 58 material versions with the same
  bonus lines, 60 with the same name and stats, 2 others.
- **Tester / GM store (233).** Every live source is a tester store, a "Kill Me" loot dummy or a test quest
  ("Albion Tester Armor lvl 47", "Midgard Dragon Loot - Kill Me", "Woody's Test Quest"). Hibernia's audit flagged 74
  of these; the same rule on the other two slices gives 96 and 62.
- **Artifacts (99).** Not created or changed.
- **Custom (2).** Icebrand 21896 / 21900: our rows of that name are the Death Knight weapon set.
- **No data (4).** Cursed Life Gauntlets 30195 (DAoC.gg only, event store) and the three Dominion shields
  100900 / 100901 / 100903 (Buddy only): no type data to build from. "standard staff" 64706 is not a wearable item.

## The 24 new rows

| Id_nb | Name | Realm | What | Obtain |
|---|---|---|---|---|
| lv13656 | Tribunus Staff of the Damned | Alb | 13.8 DPS staff, the "all spell lines 44" version | drop: dux, praefectus, tribune, magister, tribunus laticlavicus |
| lv15603 | Goblinskin Jerkin | Alb | AF 70 leather, level 35 version | drop: 29 monsters Herald names (goblins and others, see open questions) |
| lv19930 | Banded Coral Sleeves | Alb | AF 86 chain, level 43 version | drop: Danaoin sailor |
| lv20729 | Rotting Robes | Alb | AF 22 cloth, level 22 version | drop: mindless minion |
| lv41182 | Crackling Ebony Sunderer | Alb | 15.6 DPS Friar staff (the real drop; our old row is the tester version) | drop: Shade of Uther Pendragon, Shade of Ambrosius Aurelianus, Wizard Lichas |
| lv20717 | Cursed Wanderer's Staff | Mid | 4.5 DPS, Hexing / Cursing 11 | drop: nordic dirge, Vasjus |
| lv20709 | Wanderer's Spirit Staff | Mid | 9.6 DPS, focus 25 | none: haunting dirge, wailing dirge not spawned |
| lv34376 | Exceptional Maligned Avernal Great Hammer | Mid | 10.8 DPS version | none: live store "Mid Emerald Weapons" |
| lv17076 | Driftwood Staff | All | 4.5 DPS quest staff | none: quests Leg Cracker, Rock Claw |
| lv48058 | Ifor's Headband | Alb | second live stat set (Qui / Pie / Dex 4) | none: Ifor, Islwyn not spawned |
| lv41528, lv41598 | Jewel Dusted Gloves, Robe | Hib | level 45 versions (AF 45) | none: Sentry Coldor not spawned |
| lv41533-lv41536 | Jeweled Rigid Sleeves, Gloves, Boots, Helm | Hib | level 45 versions (AF 90) | none: Sentry Coldor |
| lv41538, lv41540-lv41542 | Jewel Spiked Leggings, Gauntlets, Boots, Helm | Hib | level 45 versions (AF 90) | none: Sentry Coldor |
| lv41547 | Loyalist Scalemail Boots | Hib | level 45 version (AF 90) | none: Sentry Coldor |
| lvbd100303 | Frost | Mid | 16.5 DPS two-handed sword, Buddy-only record | none: no live source known |
| lvbd100700, lvbd100905 | Dark Hallowed Claymore | Alb, Mid | 16.5 DPS, Buddy-only records | none: no live source known |

**Exists, cannot be obtained yet: 18** (list with reasons in `report.json` -> `no_obtain_path`). 6 items get drops.

The three Buddy-only weapons have no procs: Buddy gives the ability text but no spell id (the DAoC.gg siblings made
on 11-13 have none either). Their model is the look of the same-named row of another realm (3332 for Frost, 3259
for the Claymore) because Buddy has no model either.

## Drops
- 9 LootTemplate rows in 9 new tables `official drops 2026-11-27 missing <hash>[ named]`, 42 MobXLootTemplate rows
  (41 monsters; 1 row keeps Vasjus's own table readable). Chance 15% each, the 11-13 rule (about 50% per kill for a
  named monster's set, 20% for a common one, capped at 15% per item).
- **Held (2):** Goblinskin Jerkin from "cave bear cub" and "fisher hatchling": our spawns of those names start at
  level 16-17, the jerkin is level 35.
- The Goblinskin Jerkin list is long because Herald names 30+ monsters for it. See open questions.

## Spells
New items reference 1 item spell, 803822 (absorb shield 50 / 50%, on the Jerkin and the Sunderer). Its Spell row
exists. **Built: 0. Not built: 0. Columns set 0: 0.**

## For the coordinator (existing rows to fix, nothing here changes them)
Full list with reasons: `report.json` -> `for_the_coordinator` (52 records).

- **Wrong slot, stats right (5):** `Chitinous_Joint` (Item_Type 24, live bracer 33), `cq_hib_bracer_of_valor_hib`
  (32, live 33), `Rhodons_Bane` (26, live jewel 24), `Miner_Klins_Forgotten_Gem` (29, live 24), `Chain_of_Cerberus`
  (29, live belt 32).
- **Wrong weapon skill:** `Arcanite_Astral_Blade_of_Illusions` is Object_Type 20 (Blunt); live 37462 is Blades (19).
- **`Crackling_Ebony_Sunderer`** (Public_DB, the tester version): DPS_AF 15, should be 153.
- **ToA staffs and rods whose row stands for three realm versions (14 records):** `Duskwood_Rod_of_Kepa`,
  `Duskwood_Staff_of_the_Whispering_Wind`, `Duskwood_Rod_of_Desert_Shadow`, `Duskwood_Twisted_Rod_of_Magma`,
  `Duskwood_Staff_of_the_Heavens`, `Duskwood_Staff_of_the_Squall`, `Duskwood_Staff_of_Blood`: one realm-0 row, the
  live realm versions differ in a focus line or two. Also `Arcanium_Sobekhoteps_Greave`.
- **`pictslayer_dirge`**: one realm-0 row for the Albion and Hibernia instruments; bonus lines differ from both.
- **`Silksteel` / `Tempered Gebbo's Sleeves`**: bonus lines differ from live 44036 / 44037.
- **Atlas orb rows:** `Fine_Steel_Long_Sword_Alb`, `Virulent_Soul_Sapper` (live 63670 / 63672).
- **26 weapons that differ a little** (one or two bonus lines): the Duskwood Magus / Comet / Shadows staffs,
  `dragonsworn_fist_wrap_mid`, `md_dragonmight_mid`, `Dragonfire`, five `lvgg` Starlight / Frost / Ghostly rows.
- Live record 30824 (Rod of Desert Shadow, Hibernia) is garbled on every source (27 DPS, 0.4 s); counted present.

## Verified
- **On a scratch copy of the test world** (`proof.txt`): apply 75 edits; 24 new items; 0 item spell ids without a
  Spell row (new rows and whole table); 0 LootTemplate rows naming a missing item; every new MobX row has its table
  and a spawned monster; no duplicate Id_nb; no Model 0. Undo: ItemTemplate, Spell, LineXSpell,
  SpellXCustomValues, LootTemplate, MobXLootTemplate, LootOTD checksums equal the original. Copy deleted.
- **By hand:** all 24 new rows read against the DAoC.gg delve (the 3 Buddy rows against Buddy's numbers); 7
  "present" matches read against the delve (Hrundun's Hauberk, Club of Detonation, Golden Shield, Thunder Skin,
  Boots of the Cryth, Soul Glimmer, Adribard Sentinel's Boots).
- **By script only:** the other 871 "present" matches, the tester rule, model resolution (`objects.csv` ->
  `items.csv` -> NIF; `dr art check` run on 7 of the models).
- Not booted, not played, no model seen in game.

## Open questions
1. **Goblinskin Jerkin drop list.** Herald lists 30+ monsters, including common names ("goblin" 103 spawns,
   "cave lion" 54, "cave bear", "red dwarf youth") and "phantom" (our spawns are level 47-51 in region 20) and
   "Juggernaut". All 29 that pass the level check get the 15% row, as the 11-13 rule does. Trim to the named
   goblins in region 24?
2. **Tester-store versions.** 233 skipped. For about 70 of them our row of that name is another version (for
   example our `Jewel_Dusted_Gloves` is the level 39 tester version and `lv41528` here is the real level 45 drop).
   Nothing is lost, but some old rows now sit beside the real version.
3. **Buddy-only weapons without procs** (Frost Mid, Dark Hallowed Claymore Alb / Mid): keep as created, or wait
   for a source with spell ids?
4. **Ifor's Headband**: live icon 109 is "Dog Collar" with no helm mesh; model 822 "Albion Cloth Cap" of our two
   older rows is used.
5. **One realm-0 row for three realm versions** (the ToA staffs above): split into realm rows, or leave?

## Commands (owner OK first, test server stopped)

    cd Source\.claude\worktrees\bot-ai-trips
    python -I source/tools/world_editor/pending-fixes/item-live-match-2026-11-27/missing-items/make_missing_items_edits.py
    python -I source/tools/world_editor/cli.py --profile modern plan source/tools/world_editor/pending-fixes/item-live-match-2026-11-27/missing-items/missing-items.edits.json --out source/tools/world_editor/pending-fixes/item-live-match-2026-11-27/missing-items/missing-items.patch.json
    python -I source/tools/world_editor/cli.py --profile modern apply source/tools/world_editor/pending-fixes/item-live-match-2026-11-27/missing-items/missing-items.patch.json

Only inserts, so it does not collide with patches that change existing ItemTemplate rows. Replan if another patch
adds rows to the same monsters' loot first. Record the undo id.
