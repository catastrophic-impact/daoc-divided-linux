# Edits files: the cheat sheet

Every world change (mobs, items, loot, merchants, spells, crafting, settings, paths, zone points, any content row)
is written as an **edits file** in `pending-fixes/<topic>-<yyyy-mm-dd>.edits.json`, then planned, checked, applied
and (if needed) undone. You never write SQL and never need a generator script for the usual jobs.

```
python cli.py --profile modern help [recipe]                 # this format, or one recipe's rules
python cli.py --profile modern schema ItemTemplate --samples # a table's columns, defaults, which take names
python cli.py --profile modern check  pending-fixes/storm-gear-2026-12-05.edits.json   # what it would do; writes nothing
python cli.py --profile modern plan   pending-fixes/storm-gear-2026-12-05.edits.json   # the patch file; applies nothing
python cli.py --profile modern apply  pending-fixes/storm-gear-2026-12-05.patch.json   # game and server closed
python cli.py --profile modern undo   <undo id>
```

Use `--game <install folder>` or `--db` + `--client` for another world (a scratch copy first when it matters).
The browser editor's **Import patch** loads a planned patch for review in the 3D view and Game data.

Version 1 files (a plain list of set / copy / insert / delete) still work and mean what they always meant.

## The file

```json
{
  "about": "Storm gear vendor in Jordheim, owner request 12-05",
  "issue": "DR-612",
  "vars": {"realm": "Midgard", "list": "dr_storm_gear"},
  "edits": [
    ...
  ]
}
```

`${name}` anywhere is replaced by `vars` (or by the item of an `each`). `about` and `issue` are copied into the
patch, so a patch always says where it came from.

## Recipes: one line per job

| Job | Recipe |
|---|---|
| new item from a similar one, bonuses by name | `{"recipe": "item", "id": "storm_cloak", "like": "cloak_25th_anniversary_midgard", "name": "Storm Cloak", "level": 50, "realm": "Midgard", "bonuses": {"Strength": 15, "Body Resist": 10}, "classes": ["Stormforged"], "price": 50000}` |
| change an item | `{"recipe": "item", "id": "storm_cloak", "bonuses": {"Dexterity": 5}, "keep_bonuses": true}` |
| items on a merchant list | `{"recipe": "merchant_list", "list": "dr_storm_gear", "items": ["storm_cloak", "storm_helm"], "prices": {"storm_helm": 20000}}` |
| a merchant NPC (list made too) | `{"recipe": "merchant", "name": "Ylva", "guild": "Storm Gear", "list": "dr_storm_gear", "items": ["storm_cloak"], "currency": "DiamondSeal", "near": "Ema", "offset": [150, 0]}` |
| monsters / NPCs | `{"recipe": "spawn", "like": "forest giant", "near": "Bjorn the Fisherman", "offset": [800, 0], "count": 4, "spread": 250}` or `"template": 12039, "at": [101, 35000, 30000, 8340, 0]` |
| a walk path | `{"recipe": "path", "mob": "<Mob_ID or name>", "type": "Loop", "points": [[1000, 2000, 300], [1200, 2000, 300]]}` |
| a drop | `{"recipe": "drop", "mob": "Lord of the Pit", "items": {"pit_sword": 10, "pit_shield": 5}}` |
| a drop from its own table | `{"recipe": "drop", "mob": "forest giant", "items": ["giant_tooth"], "chance": 25, "table": "giant parts"}` |
| a one-time drop | `{"recipe": "otd", "mob": "Lord of the Pit", "item": "pit_crown", "min_level": 45}` |
| spells on a line | `{"recipe": "spell_line", "line": "Stormcalling", "spells": {"64010": 20, "64011": 30}}` |
| a crafting recipe | `{"recipe": "craft", "item": "storm_cloak", "skill": "Tailoring", "level": 1000, "ingredients": {"heavy_leather_square": 20}}` |
| a server setting | `{"recipe": "setting", "key": "xp_rate", "value": 2}` |

`cli.py help <recipe>` prints each one's rules. What they take care of:

- **drop** follows the server's loot rules: a mob with MobXLootTemplate rows only reads the tables those rows name,
  so the recipe adds the row it needs; a mob whose spawns use an NPC template with its own loot rows is refused
  with the template to use instead; an item already in the table gets the new chance.
- **merchant_list** fills the next free slot of the 5 x 30 merchant pages, skips items already listed, warns when a
  price also changes another list, and sets or clears an item currency.
- **merchant** copies the look of a merchant in the same region and realm (or `like`), picks GameMerchant or
  GameCustomCurrencyMerchant, and stands it where you say.
- **spawn** with `count` places a ring; a copied mob's walk path is not copied (noted).
- Items, mobs and lines can be named by id or by their exact name; a near miss lists the similar ones.

## Plain edits

```json
{"table": "Mob", "key": "<Mob_ID>", "set": {"Level": 52}}
{"table": "Mob", "where": {"Name": "Old Wolf", "Region": 100}, "set": {"Level": {"add": 2}}, "expect": 14}
{"table": "ItemTemplate", "copy": "pit_sword", "key": "pit_sword_hib", "set": {"Realm": "Hibernia"}, "as": "hs"}
{"table": "ItemTemplate", "copy": true, "where": {"PackageID": "OfflineMissingDrops", "Realm": "Albion"},
 "key": "{Id_nb}_mid", "set": {"Realm": "Midgard", "Name": "{Name} of the North"}}
{"table": "MerchantItem", "insert": {"ItemListID": "x", "ItemTemplateID": "@hs"}, "unless": {"ItemListID": "x", "ItemTemplateID": "@hs"}}
{"table": "LootTemplate", "upsert": {"TemplateName": "wolf", "ItemTemplateID": "pelt", "Chance": 30}, "match": ["TemplateName", "ItemTemplateID"]}
{"table": "Mob", "delete": true, "where": {"Name": "New Mob", "Region": 1}, "expect": 2}
{"each": [{"r": "Albion"}, {"r": "Midgard"}], "do": {"table": "ZonePoint", "copy": true, "where": {"Id": 664, "Realm": 0}, "set": {"Realm": "${r}", "ZonePoint_ID": "zp664-${r}"}}}
```

**where** values: plain (equal; text ignores case), `{"like": "%guard%"}`, `{"in": [..]}`, `{"not": v}`,
`{"not_in": [..]}`, `{"between": [a, b]}`, `{">": n}` (and `>=`, `<`, `<=`), `{"null": true}`.
`"where_sql": "Level > 50 AND Realm = 1"` adds a raw condition (read-only).

**set** values: plain, or worked out per row: `{"add": n}`, `{"mul": 1.1}` (rounded for whole-number columns),
`{"min": n}` (at least n), `{"max": n}` (at most n), `{"replace": ["old", "new"]}`, `{"from": "OtherColumn"}`.

**Names for numbers**: Realm (`Albion`, `mid`, `hib`), Object_Type, Item_Type (`Helm`, `Two-handed`, `Ring` ...),
Type_Damage / MeleeDamageType / Spell DamageType (`Slash`, `Heat` ...), Bonus1Type..Bonus10Type / ExtraBonusType
(`Strength`, `Body Resist`, `Skill Sword` ...), CraftingSkillType (`Tailoring`, `Weaponcraft`), PathType (`Loop`),
class columns (`Warden`), AllowedClasses (`["Hero", "Champion"]`). They come from the server's own enums;
`cli.py schema <Table>` marks every column that takes names. Plans show the name next to each number.

**References**: `"as": "name"` on an insert / copy / upsert, then `"@name"` (its key) or `"@name.Column"` later
in the file, also in recipe fields and as keys of item maps (`{"@cloak": 10}`). `"@@text"` is the literal `@text`.

**Checks**: `"expect": 3` or `{"min": 1, "max": 5}` on any `where`; a `where` that matches nothing stops the plan
unless `"allow_none": true`. Every edit sees rows as they were before the file plus rows the file adds, so the
order of sets does not matter; one column set to two values stops the plan. Unknown fields are listed under the
plan as notes (`why`, `comment`, `reason`, `note` are quiet comment fields).

**New keys** (GUIDs, next free numbers, numeric text keys such as CraftedItemID) are worked out from the file name
and the edit's place, so planning the file again gives the same patch. That is how tools can tell a planned file was
applied.

**Big files** over 20,000 row edits are planned into `<name>.part1.patch.json`, `.part2` ..., applied in order.

## When to still write a script

When the rows come from outside data (a live export, a Herald dump, the reference database), keep the generator
script (`make_<topic>_edits.py`) next to the file, but let it write recipes and `where` edits instead of raw rows
where it can: the plan then checks them against the world as it is on the day you apply.
