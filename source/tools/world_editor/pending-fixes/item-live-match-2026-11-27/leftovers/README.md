# Item live match: five leftovers (drafted 2026-11-28)

Follow-up to `..\README.md` (the 342-row patch applied this morning, undo `20261128-072946-bbd50d8b`).
**Drafted and planned, nothing applied.** Five edits files, each applies and undoes on its own.

| # | File | Row edits | What |
|---|---|---:|---|
| 1 | `spells-missing` | 64 | 1 new item spell (+ its line row), 62 item rows get a live proc / use spell |
| 2 | `barbs` | 6 | Spell 811077 becomes the live self buff; 2 new sub spells, 2 line rows, 1 custom value |
| 3 | `worn-resist` | 39 | +5% crush / slash / thrust lines on 39 item rows |
| 4 | `unlimited-use` | 371 | 461 use columns from 30 / 10 charges to -1 / -1; reuse timer set on 9 rows |
| 5 | `object-type` | 13 | weapon skill / armor class on 13 of the 21 reviewed rows |

Per file: `make_<name>_edits.py` (generator, reads only) -> `<name>.edits.json` + `<name>.report.json` (every row
changed and every row left, with the reason) -> `<name>.patch.json` (planned against the test world as it is now,
after this morning's patch). `common.py` holds the shared readers. New Spell rows carry PackageID
`DR item leftovers 2026-11-28`.

Rows not touched anywhere: `atlas_orbs_item`, Bountycraft, Mithril store, fishing, horses, Stormforged / Sovereign /
Regalia, artifacts (`ArtifactXItem`), and `DR_ChampionWeapons` item rows (none of the 485 item rows edited is in
that package; `barbs` changes a Spell row seven items use, six of them champion weapons, without editing the items).

## Proof (scratch copy of the test world, deleted afterwards)

Applied all five in the order above with `cli.py --db <copy> --client client-modern\app --state <scratch>\ws apply`:
64 + 6 + 39 + 371 + 13 row edits. After: 0 ItemTemplate spell ids without a Spell row, 0 `MultipleSubSpells` values
without a Spell row, no new proc spell pointing at nothing (one old one, 25669 -> 25670, was there before).
Undone newest first; ItemTemplate (52,677), Spell (9,342), LineXSpell (7,151) and SpellXCustomValues (326) hash the
same as before, and the real test world hashes the same as the copy did before the applies.
Six item rows are in two files (different columns); they applied and undid cleanly in sequence.

Not done: no server boot, no play. Everything about in-game behaviour below is read from server code.

## 1. spells-missing

**A. Spells never built.** 22 live spell ids are wanted by item rows and have no 800000 + id row (31 rows outside
Bountycraft, list in `spells-missing.report.json` -> `A_not_built`). One is built:

- **809638 "Swarm of Insects"**: live "The target's combat effectiveness is reduced by 25%", 10 s, range 2500.
  Type `VampiirEffectivenessDeBuff` (Value 25, Duration 10). Set as ProcSpellID on `lv37416`, `lv37457`, `lv37469`,
  `lv60224` (the four Astral ... of Swarms; column was 0).
  Why that type: `EffectivenessDebuff` (the Banelord shout) keeps its work in the old `OnEffectStart` and gets a
  plain ECS effect, so it would show an icon and do nothing. The Vampiir handler has the same effect and goes
  through `LegacySpellECSEffect`. **It only changes players and player-class bots (`GamePlayer.Effectiveness`); on
  a mob it is an icon.** If that is not wanted, drop this spell and its four rows.

Not built, and why (rows waiting, outside Bountycraft):

| Live spell | Rows | Why |
|---|---:|---|
| 9722 Enter the Storm | 9 | live text only, no numbers |
| 10672 Curse of the Soul Stone | 4 | "pierce enemy defenses in PvE", text only |
| 13780 Mordant Strike (armor wither) | 4 | `ArmorReducingEffectiveness` exists (AF + absorb debuff by Value) but live prints no amount |
| 8770 Protection of the Stars | 2 | text only |
| 9611 Dispel Enhancements | 2 | no strength, range or radius |
| 9653 Celestial Toll (stat steal 60) | 2 | `DexStrConQuiTap` exists but is inert (legacy `OnEffectStart`, plain ECS effect). Needs code |
| 3430 Weariness | 1 | all stats -35 and melee vulnerability 5%: no handler |
| 1985 / 7876 / 13631 Reward Bonus | 3 | no coin / RP / BP bonus handler |
| 9568 Soul Healing | 1 | worn heal over time: no item column for a worn spell |
| 9609 Soothing Wisp, 10577 Great Crescendo, 1 Path of Earth | 3 | no numbers |

The 13 Bountycraft-only ids (3427, 4014, 7670-7723, 8558, 8969, 10534, 11441, 12833, 13604-13606) are custom rows.

**B. `lvgg` / `lvbd` rows imported without abilities.** DAoC.gg gives the item's full delve but no spell id. A spell id
is taken only when the delve block (every line and the trigger line) equals the block of exactly one live spell id
across the 22,903 official Herald records, DAoC.gg's ability name (where it is a real name) is one that id carries,
and the Spell row exists. 58 rows get 59 columns: 48 proc, 1 reactive, 10 use (9 unlimited as -1 / -1 with live's
timer, 1 with live's 30 charges). Only 2 rows are complete; 56 still lack another ability.

Left: 52 blocks whose delve belongs to several live ids (e.g. "replenish power 50%" is 10+ ids, the 20% resist
debuffs 4 ids each); 58 blocks no official record has (post-1.126 abilities: Vision of Malice, 50 resist debuffs);
4 blocks that are 9722 / 13780; 16 `lvbd` rows (Buddy has ability text only, no delve). 104 rows in all.

## 2. barbs (Spell 811077)

Live 11077 (Herald, DAoC.gg, Buddy agree): self buff, 5:00 min, "Triggers the following spell with a 15% chance when
being attacked": speed decrease 70%, 25 s, range 200, Body; "Also casts" 30 Body damage every 5 s for 25 s, range 150.

| Spell | After |
|---|---|
| 811077 (changed in place) | `DefensiveProc`, Self, 300 s, Frequency 1500, Value 851077, icon / effect 11238 as 805884 |
| 851077 (new) | `SpeedDecrease` 70%, 25 s, range 200, Body: the old 811077 numbers |
| 861077 (new) | `DamageOverTime` 30 Body, Frequency 50, 25 s, range 150 |
| SpellXCustomValues | 851077 `MultipleSubSpells` = 861077 |

Same shape as the world's 805884 -> 855884 and 803657 -> 853657. Items using 811077 (all as second use spell, none
edited): `Conquering_Cleric_Stone_Render` (10 charges) and six `DR_ChampionWeapons` rows: `champion_ansuz_healer_hammer_v2`,
`champion_ansuz_healer_two_handed_hammer_v2`, `champion_cleric_dextera_mace_v2`, `champion_dochar_druid_blade_v2`,
`champion_dochar_druid_hammer_v2`, `champion_draiocht_harp_v2`. Those are the seven live holders of 11077.
The custom value takes CustomParamID max + 1 (870114 today): **replan if another patch adds custom values first.**

## 3. worn-resist

Live source: Herald ability magic type 3 / 4, spell 11083 (5%), and it must equal the DAoC.gg delve block
("Resist crush/slash/thrust: 5 ... active when the item is wielded"). 205 live items have it; ten DAoC.gg-only items
have 3% (spell 6981). 152 matched rows already carry it. 39 rows get lines 13 / 17 / 19 = 5 in free Bonus1..10
slots (25 `lv` weapons, 12 old rows, 2 `dolpubdb`). All 5%; no 3% row qualified.

Left (89): 29 with fewer than three free slots (Night / Spell / Stone Ward shields, DocharHero* ...); 27 rows that
stand for several live versions of which only some have it (champion `_v3` rows, by name only); 18 old /
closest-version rows; 13 `DR_ChampionWeapons` rows that lack it (`champion_dochar_hero_*`, `champion_mauler_*`:
for the champion-weapon patch, since only spell columns were allowed here); 1 custom; 1 source disagreement
(`lvgg35687`).

## 4. unlimited-use

Live evidence: of 3,748 official use abilities, 1,143 have no `max_charges`; the 1,142 of them DAoC.gg has a delve
block for all print "Magical Ability:" with no "- N Charges / - N Max" lines. Of the 2,605 with charges, the 2,588
with a block all print "Charged Magic Ability / Item:" with the lines. No mixed case.
Our imports stored such an ability as 30 charges (`herald_items.ability_set`); older rows have 10.

A column is switched only if every live item the row stands for is unlimited, our spell is 800000 + the live spell,
Herald and the DAoC.gg delve agree, and live prints a reuse timer. 371 rows, 461 columns (378 from 30 charges, 83
from 10). `Charges` = `MaxCharges` = -1, the form the champion weapons and the 11-13 accessories use. CanUseEvery was
already live's on 362 rows and is set on 9 (60 / 0 -> 900 or 90). No row ends up with one unlimited and one charged
use.

Left (columns): 185 custom (175 Bountycraft, 10 Atlas orb), 56 old / closest-version rows, 10 whose spell is an old
shared one (31104, 31130, 31136, 31137), 5 where live prints no reuse timer (unlimited would have no brake:
`lv18408`, `lv32092`, `lv61262`, `Malevolent_Darkspire_Bracing_Sword`, one Bountycraft).

## 5. object-type

13 changed, 8 left; reasons per row in `object-type.report.json` and in `DECISIONS` in the generator.

- Changed, model already right for the new type: `3Dragonsworn_Dagger_Hib` -> Piercing, `Azure Crusher` -> Blunt,
  `Boglach's_Blade` -> Blades, `Conquering_Armsman_Stone_Render` and `Conquering_Heretic_Stone_Render` -> Crush,
  `Cuiseags_Steel` and `Venom_Veil_Dagger` -> Piercing, `LightfootBoots` -> Leather, `Maleficent_Darkspire_Shortbow`
  -> Shortbow, `Staff of the Icesplinter` -> Mauler Staff, `Succor_Lab` -> Staff.
- Changed with a new model: `Bow of the Stonewatch` -> Longbow, Model 569 "Briton shortbow" -> 132 "briton longbow"
  (35 Longbow rows use it); `cq_alb_gloves_of_prestidigitation` -> Studded with SPD_ABS 10 -> 19 and Model 39 "Hard
  Leather Gloves" -> 85 "Studded Studs Gloves" (what `lv4706`, the import of the same live item, uses).
- Left: four wrong matches across realms (`Iapetuss_Lab_Alb`, `k109_recruits_short_sword`, `recruits_dirk`,
  `recruits_short_sword`), `boots_of_shadow` (Realm 0, leather numbers; the live boots exist as `lv30370`),
  `Apocalypse Spaulders` (the chain piece under the plate name; `lv58112` is the plate one),
  `Arcanium_Kirkleiss_Helm` and `Arcanium_Mysterium_Gantelet1` (chain numbers, other bonuses: whole-row cases).

`dr art check`: the ten weapon models in use after the patch (132, 455, 457, 460, 569, 3666, 3838, 3897, 3927, 3974)
resolve with 0 problems. The armor models 85 and 133 report "items.csv has
no row" for a race column, as worn armor models do in that tool; both are in use by 34 and 49 rows.

## Server code read (bot-ai-trips source; types confirmed present in the installed GameServer.dll by name)

- `GamePlayer.cs` 7053-7054: a use is refused when `Charges < 1 && MaxCharges > -1` (second ability: `Charges1` /
  `MaxCharges1`). -1 passes. 7375-7381: a charge is taken only when `MaxCharges > 0`. 7175-7193: the reuse timer is
  `CanUseEvery` per item and ability, plus the 10 s lockout (`ChargedItemLockoutMs`, 6525).
- `DbInventoryItem.cs` 355-356: a new item copy starts with `Charges > 0 ? Charges : MaxCharges`, so -1 / -1.
- `Recharger.cs` 90, 288: `Charges == MaxCharges` -> "fully charged", no cost. A copy a player already owns keeps its
  own count (say 12) with the template's -1: usable for ever, and the recharger offers a 0-coin recharge that sets -1.
- `GameInventoryItem.cs` 702, 818 and `DetailDisplayHandler.cs` 1561: the "Charges / Max" delve lines show only when
  `MaxCharges > 0`. Line 741 (and DetailDisplayHandler 1600) test `MaxCharges` for the *second* ability too, a small
  display bug that no row here triggers.
- No selling or pricing code reads charges.
- `ProcSpellHandler.cs` 26-27, 257-285: `DefensiveProc` casts the spell whose id is its `Value` at the attacker
  (Target Enemy) with `Frequency / 100` percent chance on a melee hit. `SpellHandler.cs` 2080-2096: after a spell
  lands, `MultipleSubSpells` are cast on the same target; the `SubSpellID` column is skipped by that path.
- `GamePlayer.cs` 7325-7395 `UseItemCharge`: casts the item's spell from the Item Effects line (a Self buff works).
- `VampiirEffectivenessDeBuff.cs` 31-34, 44-58: uses `LegacySpellECSEffect`, scales `GamePlayer.Effectiveness` by
  `1 - Value / 100`, players only. `Banelord.cs` 339 `EffectivenessDebuff` and `CommonAstralSpells.cs` 14
  `DexStrConQuiTap` have no `CreateECSEffect` override (`SpellHandler.cs` 308 gives a plain effect).
- `GameLiving.cs` 851-870, 965-966: `ProcSpellID1` fires on its own, with `ProcSpellID` 0.

## Apply (owner OK, test server stopped), in this order

    python source/tools/world_editor/cli.py --profile modern plan  pending-fixes/item-live-match-2026-11-27/leftovers/<name>.edits.json --out .../<name>.patch.json
    python source/tools/world_editor/cli.py --profile modern apply pending-fixes/item-live-match-2026-11-27/leftovers/<name>.patch.json

Replan each file first if the parallel item patches (old versions, Atlas orb rows, champion weapons, IsTradable)
were applied in between. Record the five undo ids. Undo newest first.

## Open questions

1. 809638 as a players-only debuff: keep, or wait for a real handler?
2. The 13 `DR_ChampionWeapons` rows without the worn resist: add in the champion-weapon patch?
3. The 29 rows with no room for three lines: ExtraBonus was ruled out; a combined "crush/slash/thrust" property
   would need server code.
4. 9653 and the plain `EffectivenessDebuff` need a `LegacySpellECSEffect` override before their spells can be built.
5. Copies players already hold keep their old charge count on screen until recharged (cosmetic).
6. `Boglachs_Blade` (Public_DB, Staff with model 468 "Celtic staff") is the twin of a row fixed here and was not in
   the review list.
