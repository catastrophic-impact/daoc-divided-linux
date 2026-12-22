# Missing item spells: patch notes

Status: planned only. Nothing has been applied, and none of this has been tested in game or at boot.

Files, all in this folder:
- `item-spells.edits.json`: the edits
- `item-spells.patch.json`: the planner's output, ready for `apply` if the owner agrees

Planned against `Source/artifacts/modern-client-test/runtime/data/opendaoc.sqlite3.db`. The database was opened read-only.

## What the patch does

106 row edits: 103 new Spell rows and 3 ItemTemplate updates. It adds no LineXSpell rows, changes no existing Spell row and deletes nothing.

| Change | Rows | Why |
|---|---|---|
| New Spell rows named by a LineXSpell row | 97 | Clears 97 of the 119 boot errors |
| New Spell rows reached through those spells | 6 | 25618, 25619, 30138, 30140, 30160, 30198 |
| Item points at a real spell instead of a missing one | 3 | Frenzy_Axe, Ancient Vitriolic Fang, Accursed Hat |

The 103 spells are copied from eod-db-public `Spell.json`, with `Spell_ID` set to `db-public-item-<id>`. LastTimeRowUpdated, PackageID, TooltipId and null values were skipped. Every SpellID was checked as free in the live table.

The six chain spells need no LineXSpell row. Sub-spells and proc spells are looked up by ID from the full Spell table.

## Counts re-derived from the database

- LineXSpell rows pointing at a missing spell: 119 (115 Item Effects, 4 Potions), matching the brief
- Of those, in db-public: 97. Not in db-public: 22, the same 22 IDs as the brief
- ItemTemplate references to a missing spell, across SpellID, SpellID1, ProcSpellID, ProcSpellID1 and PoisonSpellID: 6 spell IDs on 7 item rows, because Ring of Dance exists twice ("Ring of Dance" and "Ring_of_Dance")
- ItemUnique has no missing references, and StyleXSpell has none

After the patch, if it applies as planned:
- 22 LineXSpell rows are still missing their spell, so 22 boot errors should remain
- 1 item reference is still missing: Flute_of_rebels to 32140
- 0 live spells point at a missing sub-spell

## Item changes and their evidence

These three go beyond a plain copy. Each can be removed from the edits file on its own (they are the last three entries) and the patch re-planned.

The evidence comes from the official item export, the file the earlier spell repair used: `dl-items/items.zip`, in the f93dff4b session's temp scratchpad. It sits outside database-research and could be cleaned up at any time.

**Frenzy_Axe (Shimmering Frenzy Axe): SpellID 5100923 to 510092.**
- The official Frenzy Axe has bonuses matching this item and a charge that does 95 Spirit damage at range 1500 with a 3 second cast.
- Live spell 510092, "95 Damage Spirit DD", has those exact values.
- The sister item Thrusting_Frenzy already uses 510092, and officially both items use the same spell.
- 5100923 looks like 510092 with a stray digit. That part is a guess.
- The item keeps its CanUseEvery of 69; official is 60. Left alone.

**Ancient Vitriolic Fang: SpellID 4075 to 0, ProcSpellID 0 to 32117.**
- The official item has an offensive proc doing 77 Cold at range 1500, and bonuses matching this item.
- Live spell 32117, "ProcDirectDamageCold40", has Damage 77, Cold, range 1500.
- Its ClientEffect is 4075, so 4075 looks like a visual effect number entered as a spell ID. That part is also a guess.
- Moving SpellID to ProcSpellID follows the earlier repair, which did the same to Superior_Accursed_Avernal_Fist_Wrap.
- Official lists 30 charges on the proc. The item still has Charges 10, which do nothing once SpellID is 0.
- The earlier repair marked this item "mismatch" and left it, so the owner may want to look at this one.

**Accursed Hat: SpellID 32233 to 31130.**
- The official hat's first charge is Acuity 75 on self for 10 minutes, and its bonuses match this item.
- Live spell 31130, "75 Acuity", has those values. The earlier repair mapped the same official spell to 31130 on Accursed Leggings.
- Only the first ability was fixed. The official second charge is "Shield", Armor Factor 75. Its live row, 812202, is an AblativeArmor estimate, not an AF buff, so it was not added.
- The hat's ProcSpellID 803787, "Heal (3787)", came from an earlier inference. The official hat has no heal, so it is probably wrong. Left alone.
- Official also has CanUseEvery 90 and 30 charges. The item has 0 and 10. Left alone.

Spell 32233 itself stays unknown, so its LineXSpell row stays.

## Rows of concern

**20 of the new spells do nothing yet.** Their Type is in the eSpellType enum, so they load and the boot error goes. But the server has no handler for that type, so casting one logs "Couldn't find spell handler for spell type X" and has no effect.

| ID | Name | Type |
|---|---|---|
| 30102 | Minion's of Zo'arkat | ZoSummon |
| 30120 | Arch Magery | Traldor |
| 30127 | Shield Debuff | GoVAF |
| 30136 | Curse of the Scarab | ScarabProc |
| 30143 | Weight of a Feather | CloudsongFall |
| 30148 | Stupefy | AllStatsDebuff |
| 30151 | Arcane Leadership | ZahurAura |
| 30152 | Efficient Endurance | ZahurEnduProc |
| 30154 | Conversion | CrocodileTearsProc |
| 30162 | Ring of Unyielding will aura | UnyeldingProc |
| 30165 | Bedazzlement | ZoAura |
| 30166 | Dazzler | Bedazzlement |
| 30170 | Baleful Shape Change | StarsProc2 |
| 30175 | Might of Oglidarsh | StrengthConstitutionDrain |
| 30184 | Kalare Regeneration | PowerHealthEnduranceRegenBuff |
| 30187 | Recovery | YouthIllness |
| 30195 | Shape Change (Black Lion - Group) | DreamGroupMorph |
| 30201 | Mesmerize Feedback | CeremonialBracerMezz |
| 30202 | Stun Feedback | CeremonialBracerStun |
| 30205 | Great Shade Form. | TraitorsDaggerProc |

Some of these have handlers in upstream OpenDAoC-Core under `GameServer/spells/Artifacts`, for example ZoSummon, Bedazzlement, ScarabProc, StarsProc2, CeremonialBracerMezz and Stun, CloudsongFall, DreamGroupMorph, Traldor, AllStatsDebuff, StrengthConstitutionDrain and TraitorsDaggerProc. Porting them is source work and is not part of this patch.

**This affects two of the six item references.** Ring of Dance (both rows) points at 30165, and Arcanium Astral Mace of Illusions points at 30102. Both spells are in the patch, but neither has a handler.
- From reading the code, the item stops pointing at nothing, and the effect still will not happen.
- The weapon proc path and the item delve check for a null handler, so neither should crash.
- The Mace swaps a silent miss for an error line in the log on each proc. The server does not remember a failed handler lookup, so each proc rescans its types.
- The Mace has no merchant or drop row. Ring_of_Dance has one merchant row.
- The Ring's rows have Charges 0 and use spells the official item does not. The official Ring of Dances has Stealth Lore and Lore Debuff, not ZoAura.
- The official Astral Mace has a summon plus a 50 Essence DoT.

So if the Ring and Mace should really work, they need a handler port or a re-point.

**2 rows use a type with an abstract handler:** 32161 "Armor Factor Proc" and 55448 "Shield", both ArmorFactorBuff. The ArmorFactorBuff class is abstract, so they probably cannot be cast. An earlier import changed such rows to BaseArmorFactorBuff. They were copied as they are here because the brief said to copy. No item uses them. To fix, set `"Type": "BaseArmorFactorBuff"` on both.

**DirectDamage check:** 7 DirectDamage rows in the patch, all with Duration 0. None need listing.

**Smaller things, all copied unchanged:**
- 30143 has ClientEffect 0, so no visual.
- 8 damage rows have Icon 0: 32127, 32210, 40012, 45000, 55445, 55449, 65527, 65537.
- 30137 "Scarab Armor" has Duration 65335 and 30110's sub-spell is spelled "ArmorAbsorbtionBuff" in its name. Both are as in db-public.
- 65537 "ProcDirectDamageCold331" has DamageType 11 (Cold) in eod-db-public and 12 (Energy) in dol-db-public. The eod value was used, which agrees with the name.
- 32175, 32176, 32178, 32185 and 32187 came from a db-public package called ChampWeapSpell. They are plain spells with no Champion Level requirement. No item in this patch gains a CL requirement.

**Almost all of the 103 spells are used by nothing.** Only 30165 and 30102 are referenced by an item, plus the chain spells by their parents. The other rows mainly stop the boot errors.

## Chains found

| Parent | Through | Target | Result |
|---|---|---|---|
| 30106 Shadow Curse | SubSpellID | 30140 Dex/Qui Buff | imported |
| 30110 Dark Sundering | SubSpellID | 30198 ArmorAbsorbtionBuff | imported |
| 30131 Dmg-Over-Time | SubSpellID | 49821 Pet Disease Proc | already live, same name |
| 30136 Curse of the Scarab | SubSpellID | 30138 NearSight | imported |
| 30138 NearSight | SubSpellID | 30135 Snare | already live |
| 30162 Ring of Unyielding will aura | Value | 30160 heal over time | imported |
| 30162 Ring of Unyielding will aura | Damage | 30161 Dmg-Over-Time | in the 97 |
| 30195 Shape Change | SubSpellID and Value | 30196 Dream Sphere Aura | in the 97 |
| 30196 Dream Sphere Aura | Value (OffensiveProc) | 25618 Accuracy bonus | imported |
| 25618 Accuracy bonus | SubSpellID | 25619 Dmg-Over-Time | imported |

30162 is an UnyeldingProc, not an OffensiveProc or DefensiveProc. Its Value and Damage are clearly spell IDs, so 30160 was imported under the same rule. Nothing in the chains was missing from db-public.

## Not fixed: the 22 unknown spell IDs

None of the 22 is in any Spell.json or LineXSpell.json under database-research, in either eod-db-public or dol-db-public. These spells have no known values, so they get no edit, and each should keep logging one boot error.

"Later pointed at" below means db-public items used this ID, and the earlier repairs moved the same items in the live world to these spells. It shows what the ID meant on those items, not one true value.

| ID | Line | db-public items | Later pointed at | Live item uses it now? |
|---|---|---|---|---|
| 4075 | Item Effects | 3 | 32121 Cold proc, 803787 Heal; probably a visual ID | No, after this patch |
| 8052 | Potions | none | no data | No |
| 9067 | Item Effects | 2 | 810183 Endurance Drain | No |
| 9175 | Item Effects | 5 | 31107 20 Power Restore | No |
| 30115 | Item Effects | 17 | 826003 Boon of Kings (Spear of Kings) | No |
| 30125 | Item Effects | 1 | 826127 Khaos (Shield of Khaos) | No |
| 31053 | Item Effects | none | no data | No |
| 31054 | Item Effects | none | no data | No |
| 31055 | Potions | none | no data | No |
| 31056 | Potions | none | no data | No |
| 31057 | Potions | none | no data | No |
| 32140 | Item Effects | 1 (the Flute) | no data | **Yes: Flute_of_rebels** |
| 32156 | Item Effects | 22 | Health Regen 803786 and others | No |
| 32162 | Item Effects | 8 | Ablative 150 | No |
| 32179 | Item Effects | 52 | 811081 heal over time, 80 | No |
| 32191 | Item Effects | 11 | Stat buffs, 75 | No |
| 32211 | Item Effects | 51 | 31126 65 Lifetap | No |
| 32231 | Item Effects | 1 | 803812 Health Regen | No |
| 32233 | Item Effects | 7 | Mostly Damage Shield, about 5 | No, after this patch |
| 32280 | Item Effects | 4 | 810180 Attack Speed Decrease | No |
| 33333 | Item Effects | 1 | 33512 17% Haste Charge | No |
| 34000 | Item Effects | none | no data | No |

Other searches:
- The dol and eod toa-mobs JSON files also contain these numbers, but only as X and Z coordinates.
- SpellXCustomValues has nothing for the imported spells.
- The C# server code has no spell use of these IDs. Matches there are coordinates or a ClientEffect of 4075.

**Flute_of_rebels (32140) is the one unresolved item.** Neither the official export nor db-public describes this spell, and the official export has no Flute of rebels at all. It has no merchant or drop row. Its charge will stay empty.

**Possible follow-up, not in this patch:** 21 of these 22 LineXSpell rows would be used by nothing after this patch, and the 22nd only by the Flute. Deleting the rows would silence the boot errors without changing play, but the brief said no edit for unknown spells, so that is the owner's call.

## Before applying

- Owner OK is needed, per project rules.
- A `opendaoc.sqlite3.db-wal` file sits beside the database, so the editor may refuse `apply` if the server is running.
- `potion-fix.edits.json` in this folder does not touch these SpellIDs. That was checked against its Spell inserts only.
- This is not yet in any release world update.
