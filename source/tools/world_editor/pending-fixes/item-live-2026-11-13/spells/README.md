# Item live pass 2026-11-13: spells

Every `Spell` row a live 1.130 item uses, as **SpellID 800000 + live spell id**. Nothing is applied. Apply first in
the pass (spells -> armor -> weapons -> accessories -> other -> stores -> merchant pass), with the owner's OK.

Regenerate (reads only):

    python -I make_spells_edits.py "<runtime>\data\opendaoc.sqlite3.db" "Research\Reference\reference.sqlite3" ^
        "Research\Sources\Herald-Item-Database-1.126\daoc_item_database_combined.zip" . ^
        "Research\Sources\Herald-Item-Database-1.126\online-herald-bountycraft-2026-11-08.json"
    python -I source/tools/world_editor/cli.py --profile modern plan <this folder>\spells.edits.json --out <this folder>\spells.patch.json

## Files

| File | What |
|---|---|
| `make_spells_edits.py` | Generator. Uses `../../herald_items.py` (the 2026-11-08 rules) through a subclass that adds artifacts, DAoC.gg delves, Buddy text and the rules below. |
| `spells.edits.json` / `spells.patch.json` | 617 row edits: Spell 319 (271 inserts, 48 updates), LineXSpell 281, SpellXCustomValues 17. |
| `needed-by-items.json` | Spell id -> live name, status (created / fixed / exists / not built + why), use (proc, reactive, charge, worn), the live items (Herald id, name, realm) and the world items that point at it. Includes the potion ids below. |
| `report.json` | Every created row, fix, difference left alone, unbuilt spell, art fix and dangling reference. |
| `summary.json` | Counts. |

## Counts

868 live spell ids are used by live items (Herald 1.126 export incl. artifacts and the online Herald records, and DAoC
Buddy; DAoC.gg has no spell ids, its abilities are joined by item + ordinal for names and delves).

| Status | Spells |
|---|---:|
| Already in the world and match live | 408 |
| Fixed here | 47 |
| Exist, differ, not changed (below) | 19 |
| Exist, no live numbers to check them against | 47 |
| **Created** | 252 (+ 9 sub spells 85xxxx/86xxxx/87xxxx) |
| Not built | 95 (38 on normal items, 57 artifact-only) |

Plus 10 alchemy draught spells for the `other` agent (below).

## Decisions

- **AF charges ("Function: shield")**: 803850, 803851, 803852, 810167, 810168, 812202 were AblativeArmor (an absorb
  shield) with the AF number as the shield size. Live delve: "Increases your armor factor (AF) by 75/45/35", 10 min.
  Now **SpecArmorFactorBuff** (Value kept, Damage 0), as Atlas 31131 "75 AF Buff": item AF charges take the spec-AF
  slot, so they stack with base AF buffs but not with spec AF. The three ToA rows of the same live function (810166,
  810463, 810850, BaseArmorFactorBuff) are moved to the same type so all "shield" charges behave alike. Item Effects
  spells get no caster-spec scaling (SingleStatBuff), so the value is exact. If the owner prefers the base-AF slot,
  change `AF_TYPE` in the generator to `BaseArmorFactorBuff` and replan.
- **Absorb shields**: the other 31 AblativeArmor item rows are real health buffers on live (all checked against the
  delve). The live text says what they absorb: "physical" stays AblativeArmor, "magical" -> **MagicAblativeArmor**
  (803403, 812911), "physical and magical" -> **BothAblativeArmor** (802092, 803423, 803429, 803478, 803685,
  811985-811987, 813417). Those handlers exist (AblativeArmorSpellHandler.cs). 806097 / 806172 (Loyal cloaks) and the
  "damage type specified" rows (808680, 808686) say neither, left as physical.
- **Omni-lifedrain** (802093, 808735, 812912, 812921-812923, and every new one): the handler returns health =
  LifeDrainReturn % of damage and power / endurance = ResurrectMana / ResurrectHealth % of that. The old rows returned
  100% health + 60% power + 40% endurance; live is 20/20/20 (8735: 7/7/7), now LifeDrainReturn 20, ResurrectMana 100,
  ResurrectHealth 100.
- **DamageType 0** (Natural, unresisted) on damage procs whose live delve names the element: set (807709, 807713,
  807824, 809510, 809577, 812051, 813784). Essence damage is stored as Energy (12), the world's existing convention.
- **Cast time / PBAE radius** from the live delve where the row had none (16 rows, e.g. 803403 3.0 s, Boon of Kings
  radius, PBAE direct damage 350).
- New rows take visuals (Icon, ClientEffect, messages) from a world row of the same type (item rows first), or the
  client spells.csv row with the same name as the live ability when there is exactly one. Name = the live (DAoC.gg)
  ability name. All are in the `Item Effects` line. PackageID `DR live items 2026-11-13 spells`.
- **Estimated, flagged in needed-by-items.json**: 812933-812935 (Confound: fumble + to-hit, no numbers on any source)
  copy 811075 (fumble 5%, 15 s; the to-hit half is left out); the 16 "summon elemental" procs/charges use live range,
  duration and cast time but the world's 805887 elemental NPC template 12837, since live names none.
- Rules added beyond herald_items: single-stat enhancement, endurance drain / regen, omni-lifedrain, damage shield,
  bladeturn, resist-debuff nuke, buff shear, stun, melee crit chance, water breathing, cure poison / nearsight /
  disease, HoT, bolt, damage+snare, fumble, power transfer, crit skill buff, disarm, damage return, damage reduction,
  reset quickcast, speed enhancement/decrease, defensive proc with disease, attack speed / snare / ABS debuff procs from
  the Buddy text.

## Client art (Icon and ClientEffect must be 1.130 spells.csv ids)

Checked for every spell any ItemTemplate uses and every 800000-899999 row (0 = no icon / no visual, as live instant
procs). One fixed: 31198 "11.3 Dmg Add 30 sec" 31198 -> 1560 (4 items). Every created row resolves. Three invalid ones
have no valid row of their type to copy and are left: 30102 Minion's of Zo'arkat (ZoSummon, icon 451, effect 30102),
805891 Call of the Wild (CharmableDecoy, 4320), 806171 Ward of Health (DiseaseWard, 4320).

## Dangling references

One in the whole ItemTemplate table: `Flute_of_rebels` SpellID 32140 (no Spell row, not in EoD db-public or dolpubdb,
not a live item spell). Left; the weapons agent owns the item (set SpellID 0, or name the spell).

## Not built (38 on normal items)

No numbers on any live source, or no handler: 800001 Path of Earth, 801985/807876/813631/816684 RP-BP reward bonus,
803427 debuff-resist chance, 803430 Weariness (all-stat penalty + melee vulnerability), 804014 summon turret,
807670 Underhill pet buff, 807673 100% melee reflect (no duration), 807682 remove stat debuffs, 807700/807701/807704
(speed / melee damage / damage reduction with no duration), 807707 resist enhancement (no type), 807711 Arcane
Leadership aura, 807717 and 813604-813606 illusions, 807721 effective-level debuff, 807723 self "stun", 808558 cost
reduction, 808770 Protection of the Stars, 808969 pet damage, **809568 Soul Healing (worn HoT, 14 items)**, 809609
Soothing Wisp, 809611 Dispel Enhancements, 809638 combat effectiveness debuff (only an ML shout handler), 809653 stat
steal, **809722 Enter the Storm (10 items)**, 810534/810577 speed enhancement with no value, **810537 Soul Power
(worn "Curse Weapon", 29 items)**, 810672 Soul Stone curse, 811441 resurrection-sickness cure, **812833 The Blood
Stone omni heal (13 items, no percent on any source)**, 813780 armor wither (no numbers).

57 artifact-only spells (Create Item, Realm Lore, shape changes, stat drains, Recovery, Weight of a Feather, ...) are
not built: artifacts use the artifact pass's own spells 826001-826147, which work. List in report.json.

## Existing rows that differ and were left (19)

Builder disagreements, not proven errors: Boon of Kings 802849/806968 (group BaseArmorFactorBuff 50 vs live 4-5%
AF+HP), 803371/803464 (value), AllMeleeResistsBuff vs CrushSlashThrustBuff (same handler), 808705 HoT vs
HealAllOverTime, 808753 debuff stat pair, 808759/810163/810164 percent sign, 808764 Disarm used directly as the proc,
808767, 810535 cast time, 811085 target, 806083 frequency, 806962/808760 range. Each is in report.json.

## Potions for the other agent (no live spell id)

Created as the client's spells.csv ids, copying the Elixir rows (8090-8095: EffectGroup, 3 s, 1200 s), in the
`Potions` and `Item Effects` lines: 8111-8116 Draughts of Strength/Fortitude/Dexterity 38, Enlightenment 50,
Might/Deftness 57; 8108 Courage (8111 + MultipleSubSpells 8112, 8113), 8109 Superior Courage (8114 + 8115, 8116),
8110 Heroism (all six); 870005 Draught of Celerity (CombatSpeedBuff 15% for 10 min, the 1.12x notes).
**Not built**: 870001 Supremacy, 870002 Omni-Healing, 870003 Omni-Regen, 870004 Tenacity (no numbers on any source)
and 870006 Restoration (resurrection-sickness cure has no handler). Values for 8108-8116 are the other agent's
patch-note numbers; durations are assumed equal to the Elixirs.

No live source we hold has potion, poison or consumable spells (the Herald/Buddy/DAoC.gg item data has no
consumables), so no other PoisonSpellID or potion row could be checked against live.

## For other agents

Their edits reference spells this pass cannot make (the columns would point at nothing; the server ignores a missing
spell, but the delve shows nothing): armor 21 ids / 70 refs (812833, 813604-813606, 808770, 809653, 807670-807723,
804014, 808969, 803427, 809568), weapons 18 ids (808722, 809722, 813780, 806947 and other Create Item artifact spells,
810672, 809638, 808738, 806971), accessories 9 ids (809611, 803430, 807876, 800001, 810577, 801985, 813631, 816684,
809609), other: 870001-870004, 870006. Each id's reason is in needed-by-items.json.

## Proof

Applied to a copy of the test world (`cli.py --db <copy> --client client-modern\app --state <here>\ws-state apply`):
617 row edits, Spell 9058 -> 9329, LineXSpell 6876 -> 7157, SpellXCustomValues 296 -> 313; then `undo`: Spell,
LineXSpell, SpellXCustomValues and ItemTemplate contents identical to before (row hashes). Copy and ws-state deleted.
Every spell type used exists in the installed GameServer.dll. Not booted, not played.
