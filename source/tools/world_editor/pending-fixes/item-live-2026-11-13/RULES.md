# Item live pass 2026-11-13: shared rules for all six agents

Goal (owner): every live 1.130 item exists in the test world, with live stats, and is right for the 1.130 client
(model, icon, delve, spells). Six agents work in parallel; each writes ONLY in its own subfolder here.

| Folder | Owner agent | Owns |
|---|---|---|
| `armor/` | armor | ItemTemplate rows for armor + shields (create missing, fix stats, models) + their drop rows |
| `weapons/` | weapons | weapons, instruments, ammo + their drop rows |
| `accessories/` | accessories | jewel/cloak/neck/belt/bracer/ring/mythirian + their drop rows |
| `other/` | other | non-equipment items, crafting recipes (CraftedItem/CraftedXItem), consumables + their drop rows |
| `spells/` | spells | every `Spell` row items use (procs, charges, use, reactive, poison) |
| `stores/` | stores | merchant lists + merchant NPCs for store-only items (Aurulite, bounty, hub, epic stores, etc.) |

## Hard rules
- READ the world only. Never edit `opendaoc.sqlite3.db` directly, never `cli.py apply` on the real world,
  never start/stop a server, never commit, never touch files outside your folder.
- Produce: a generator script `make_<folder>_edits.py`, `<folder>.edits.json` (split into parts of <=20,000 edits if
  big), the planned `*.patch.json` from `cli.py --profile modern plan ... --out ...`, and `README.md` (counts,
  decisions, what is still not live, what you could not determine).
- Prove each patch: copy the world to your folder, `cli.py --db <copy> --client "<runtime>\client-modern"
  --state <your folder>\ws-state apply <patch>`, then `undo <id>`, and check the copy matches again. Delete the copy after.
- Plan against the current test world: `Source\artifacts\modern-client-test\runtime\data\opendaoc.sqlite3.db`
  (read-only). The audit snapshot `Research\Audits\Item-Gaps-2026-11-13\world-test-20261113.sqlite3.db` is the same data.

## Shared id conventions (so agents can reference each other's rows without waiting)
- **New item Id_nb** = `lv<HeraldLiveId>` (e.g. `lv59460`). DAoC.gg-only items: `lvgg<id>`; Buddy-only: `lvbd<id>`.
  Before creating, check no existing row matches the same live item (loose name + realm + level); if one does,
  FIX that row instead of creating a duplicate.
- **Item spells** = `SpellID 800000 + live spell id` (the convention of `make_item_spells_edits.py`; 706 rows
  already exist in 801064..863687). Item agents set SpellID/SpellID1/ProcSpellID/ProcSpellID1/PoisonSpellID to
  that number even if the row doesn't exist yet; the spells agent creates every one of them.
- **Merchant list ids** made by the stores agent start with `lv_store_`.
- **PackageID** on new rows: `DR live items 2026-11-13 <folder>`.

## Data rules
- Live authority, in order: DAoC.gg (1.130a planner data) > DAoC Buddy > Herald 1.126 export; all in
  `Research\Reference\reference.sqlite3` (read-only). Older items with several level versions: match the version by
  level; never overwrite a row with another level's numbers.
- Client: 1.130 client is `Source\artifacts\modern-client-test\runtime\client-modern` (stock reference copy also in
  `Desktop\OpenDAoC\DAoC Full Client`). Model ids must exist in objects.csv and resolve through items.csv to a NIF
  (`DevKit\dr art check` / the art-check skill). Spell Icon = a spells.csv id, ClientEffect must exist.
- Owner rules: no Champion Level requirement or CL-unlocked bonus on items; skip Stormforged / Sovereign /
  Regalia / CL15 blood weapons / fishing / horses / Delve Marks (custom, keep as they are).
- **Do not change `Price`** on items in `..\merchant-pass-2026-11-13.patch.json` (another pending patch sets them).
- Earlier item patches to know: 2026-11-08 damage types, stat fixes, missing drops (`md_*` items), item spells.
  Previous audit with full lists: `Research\Audits\Item-Gaps-2026-11-13\<category>\`.

## Planned apply order (owner OK first)
spells -> armor -> weapons -> accessories -> other -> stores -> merchant pass. If you must touch a row another
folder owns, don't: write it in your README under "for other agents".
