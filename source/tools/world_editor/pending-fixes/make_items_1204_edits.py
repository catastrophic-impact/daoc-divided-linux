"""Items agent run 2026-12-04: builds items-1204-2026-12-04.edits.json from the world (read-only).

Three patterns, each checked across all realms and realm-0 rows:

1. LevelRequirement above 50 (nobody can use the item at the normal level cap; owner rule: no Champion Level
   style gates on items). 9 Arcanium/Arcanite hand and fist wraps (Alb, Mid, Hib) have 51 while every other
   level-51 crafted Arcanium/Arcanite item has 0/46-50; Stained Sanguinary Leggings (lv33540) has 59 from a
   Buddy import (its set siblings have 0/49). Set to 50.
2. Hibernian Bainshee staves stored as Realm 2 (Midgard) on the Hibernian staff list 77793006: 16 rows, so the
   only class that can use them (Bainshee) cannot equip them. Their elm/ironwood/oaken "of Magic" siblings on the
   same list are already Realm 3. Set Realm 3.
3. Weapons/armor that drop from monsters with 0 DPS, 0 speed, 0 AF or Model 0 (unusable or invisible).
   Values from live (DAoC Buddy/Herald via dr lookup) where present, else the world's usual value for that armor
   type and level (cloth AF = level, leather AF = 2 x level, absorb 10), or the same item's twin row's model.

Run:  python make_items_1204_edits.py [--db <opendaoc.sqlite3.db>]
"""
import argparse
import json
import sqlite3
from pathlib import Path

HERE = Path(__file__).resolve().parent
DEFAULT_DB = Path(r'C:/Users/natex/Desktop/DAoC Offline/Source/artifacts/modern-client-test/runtime/data/opendaoc.sqlite3.db')
OUT = HERE / 'items-1204-2026-12-04.edits.json'

# Pattern 3: hand-checked values (dr lookup item <id> --full, 2026-12-04)
ZERO_STAT_FIXES = {
    "Gatekeeper's_Large_Hammer": {'DPS_AF': 162, 'SPD_ABS': 49},          # live 16.2 DPS, 4.9 s
    'Greater_Drakoran_Longsword': {'SPD_ABS': 27},                        # live 2.7 s
    'Gloves_of_Quickness': {'DPS_AF': 34, 'SPD_ABS': 10},                 # live leather; world leather L17 = 34/10
    'Regal_Wove_Boots': {'DPS_AF': 18},                                   # live cloth; world cloth L18 = 18
    'Macabre_Leather_Leggings': {'DPS_AF': 32, 'SPD_ABS': 10},            # no live row; world leather L16 = 32/10
    'Silvered_Faded_Silksteel_Sleeves': {'DPS_AF': 37},                   # no live row; world cloth L37 = 37
    'lv20734': {'DPS_AF': 4},                                             # Dwarf Skullcap, cloth L4
    "Old_Noble's_Sleeves": {'Model': 425},                                # twin Old_Nobles_Sleeves model
}


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--db', type=Path, default=DEFAULT_DB)
    args = ap.parse_args()
    con = sqlite3.connect(f'file:{args.db}?mode=ro', uri=True)
    edits = []

    for id_nb, req in con.execute('SELECT Id_nb, LevelRequirement FROM ItemTemplate WHERE LevelRequirement > 50 ORDER BY Id_nb'):
        edits.append({'table': 'ItemTemplate', 'key': id_nb, 'set': {'LevelRequirement': 50},
                      '_why': f'LevelRequirement {req} > 50: unusable at the level cap'})

    rows = con.execute("""SELECT i.Id_nb FROM ItemTemplate i JOIN MerchantItem m ON m.ItemTemplateID = i.Id_nb
                          WHERE m.ItemListID = '77793006' AND i.Realm = 2 AND i.Name LIKE '%Bainshee%' ORDER BY i.Id_nb""")
    for (id_nb,) in rows:
        edits.append({'table': 'ItemTemplate', 'key': id_nb, 'set': {'Realm': 3},
                      '_why': 'Bainshee staff on Hibernian list 77793006 stored as Midgard'})

    for id_nb, values in ZERO_STAT_FIXES.items():
        row = con.execute('SELECT DPS_AF, SPD_ABS, Model FROM ItemTemplate WHERE Id_nb = ?', (id_nb,)).fetchone()
        if row is None:
            raise SystemExit(f'{id_nb} is gone from the world')
        edits.append({'table': 'ItemTemplate', 'key': id_nb, 'set': values,
                      '_why': f'dropped item with zero stat/model (was DPS_AF {row[0]}, SPD_ABS {row[1]}, Model {row[2]})'})

    # World Workshop takes only table/key/set; keep the reason in a side report.
    OUT.write_text(json.dumps([{k: v for k, v in e.items() if not k.startswith('_')} for e in edits], indent=1))
    (HERE / 'items-1204-2026-12-04.report.json').write_text(json.dumps(edits, indent=1, ensure_ascii=False))
    print(f'{len(edits)} edits -> {OUT.name}')


if __name__ == '__main__':
    main()
