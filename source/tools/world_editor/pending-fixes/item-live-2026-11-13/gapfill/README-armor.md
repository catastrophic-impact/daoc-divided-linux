# Item live pass 2026-11-13: gap fill, armour side (armour, shields, jewelry, crafting hats)

Input: `missing-armor.json`, 474 live items whose name was in no world ItemTemplate row after the 15 item patches were
applied (2026-11-14 06:05-06:06). Planned against the current test world
`Source\artifacts\modern-client-test\runtime\data\opendaoc.sqlite3.db` (read-only). **Nothing is applied.**

| File | What |
|---|---|
| `make_gapfill_edits-armor.py` | generator (`python -I make_gapfill_edits-armor.py [world.db]`), reads only |
| `gapfill-armor.edits.json` | 77 edits |
| `gapfill-armor.patch.json` | the plan: **77 row edits** (71 ItemTemplate inserts, 2 LootTemplate, 4 MobXLootTemplate) |
| `report-armor.json` | every one of the 474: created (row facts, notes) or skipped (reason + the world row); art problems; items with no source here; spells referenced |
| `summary-armor.json`, `plan-armor.log`, `proof-armor.txt` | counts, plan output, proof on a copy |

Apply (owner OK first, after the weapons gap fill or before, they do not touch the same rows):
`python -I source\tools\world_editor\cli.py --profile modern apply source\tools\world_editor\pending-fixes\item-live-2026-11-13\gapfill\gapfill-armor.patch.json`

## Result: 71 created, 403 skipped

### Created (71) - `lv<HeraldId>`, PackageID `DR live items 2026-11-13 gapfill`

| Group | Rows | Notes |
|---|---|---|
| "Old ..." pre-revamp versions | 52 | Own live items. Live source: TL test-room stores only. 38 of them have the same stats as our current-name row (37 of those rows are Atlas orb gear, `atlas_orbs_item`, own system with Atlas-era stats on purpose; listed per item in `old_stats_also_on`). Those rows are left alone. |
| Renvek's crafting hats | 7 | Herald category 8 (helm slot). Cloth helm, AF 0, Str 15, level 5, no trade. **Their crafting bonuses (skill gain 100%, min quality 2%, speed 25%) have no server property and are left out**, so on our server they are Str 15 hats. Live source: quest "[For Renvek] Finders Seekers" (not in our world). |
| Dwarf Skullcap | 1 | Cosmetic helm, Con 6 / Hits 16. **Drops**: dwarf brawler, dwarf raider, nain dwarf (common table) and dwarf pillager (named table), 15% each (the 11-08 missing-drops rule, clamped). Dwarf Raider Leader is not spawned. |
| Test-room jewelry | 6 | Naxos Abalone Bracer, Ebon Hide Bracer, Sun Ruby/Diamond/Emerald, Cloak of the Outrider. Object_Type 41, live icon models (all resolve to a NIF). Cloak of the Outrider: live use ability 3793 with no charges, set -1/-1 + 90 s reuse (accessories convention). |
| Tester-store armour/shield | 3 | Sable Leggings of Dementia, Ebony Corrupt Gauntlets ("Albion Tester Armor, lvl 40"), Accursed Avernal Defender (Midgard; "Midgard Tester Weapons lvl 47"). |
| Archaic Assassin's Vest | 2 | lv63179 and lv64993: two live versions whose stats differ from our `Archaic_Assassin_Vest` (that row is Herald 63479/63679 exactly). Live source: "Albion Dragon Loot (Origins) - Kill Me" GM mobs. |

Why they were missed: the armour audit drops test/GM-store-only items (TEST_RE) and matches loose names ("Old X" paired
to "X"); the other agent skipped category Other + Helm slot (`make_other_edits.py` line 639); the accessories audit
dropped test-room jewelry the same way.

**70 of the 71 have no source in our world** (live sources are test rooms, tester stores, GM "Kill Me" mobs, or the
Renvek quest); only the Dwarf Skullcap drops. They exist as items (GM `/item`, merchants later); list in
`report-armor.json` -> `not_obtainable_here`. The stores agent's lists do not sell them.

### Skipped (403): the same live item is already in the world

| Reason | Count | Example |
|---|---|---|
| Live artifact; our ArtifactXItem artifact is the same artifact under our names | 57 | "Belt of Oglidarsh" = artifact 1040 `Oglidarshs_Belt` "Oglidarsh's Belt"; "Nailah's Robe"/"Nailah's Vest" = 1038; "Eirene's Chestpiece" = 1021 "Eirene's Hauberk"; Winged Helm 1058, Cycloptic Shield 1017 "Cyclops Eye Shield", Phoebus Harp Necklace 1042, Bracelet of Zo'arkat 1009, The Scorpions Tail 1046, A Healers Embrace 1032 |
| ToA template = our finished material row, same bonus lines and AF/DPS | 261 | "Snake Scale Hauberk" (Herald has only the unfinished drop) = `Arcanium_Snake_Scale_Hauberk` |
| ToA template = our finished material row, same bonus lines, other DPS | 75 | "Fiery Protector" = `Arcanium_Fiery_Protector` (DPS 15.9; the template rule would make 16.5) |
| ToA template = our finished material row, **bonus lines differ** | 4 | Vanjorndor's Helm x2, Hrundun's Jerkin x2 (Midgard): our Arcanium/Tempered rows have 194/195 where live has 183 + 201/202 cap. Left for an armour fix pass (see below). |
| Same stats, name differs only by punctuation | 6 | "Berserker's Gloves of Skill" = `cq_mid_berserker_gloves_of_skill` "Berserker Gloves of Skill"; "Avalon's / Recondite / Realm's Defender boots" = `cq_alb_*` ClassicQuest rows; Archaic Assassin's Vest 63479/63679 = `Archaic_Assassin_Vest` |

None of the 474 already had an `lv<id>` row. Matching rules are in the script (`same_in_world`, `artifact_twin`);
every skip names the world row in `report-armor.json`.

## Spells

No Spell rows inserted, none zeroed. The 71 rows reference 11 item spells, **all already in the Spell table**:
803771, 803775, 803787, 803788, 803789, 803793, 803820, 803823, 803852, 811955, 812921. After this patch no item points
at a missing spell (lint `ItemTemplate spells -> Spell` stays clean).

## Proof (on a scratch copy, deleted after)

- apply `20261114-061931-bb37845e` on the copy: ItemTemplate 51,940 -> 52,011, LootTemplate +2, MobXLootTemplate +4.
- `DevKit\dr.cmd world lint --db <copy> --no-save` before and after: identical output, no new findings.
- `dr art check` on all 43 models used: every chain resolves; the only "problems" are columns 73-75 on body pieces
  (Cata variant numbers, not items.csv ids, the known false positive noted in `..\armor\client_models.py`).
- undo on the copy: table fingerprints equal the original; the real world fingerprint was unchanged at the end.

## Unsure / for the owner

- **Dwarf Skullcap** uses its live model 540 "Skull", which has no Helm column in objects.csv: it shows in the bag but
  probably draws nothing on the head (live uses the same id).
- **Renvek's hats** lose their crafting bonuses (no server property). Making them work needs server code.
- **Old items** cannot be obtained in the world (no source). If the owner wants them obtainable, a test-room style merchant
  is the live way.
- **Four ToA rows with older bonus lines** (Arcanium/Tempered Vanjorndor's Helm, Arcanium/Tempered Hrundun's Jerkin)
  are the armour folder's to fix; not touched here.
- Artifact versions: live has 15 Eirene's Chestpiece and 14 Nailah's versions; our artifacts have 7 and 2 version rows.
  Adding versions is artifact-system work, not done here.
- The ClassicQuest rows that differ from live only by an apostrophe could be renamed to the live name; not done (quest
  scripts name them by Id_nb, so it would be safe, but it is a change to existing rows).
