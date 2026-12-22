"""Read-only: every objects.csv model in the 1.130 test client and whether its art chain resolves, the way
`dr art check` follows it (objects.csv -> NIF item id col 2 + per-race helm ids cols 73-90 -> items.csv -> items\\<nif>).
Also records the armour slot columns (Body/Arms/Gloves/Legs/Boots/Helm, Shield) so a model can be checked against the
slot it is used on.

    <DevKit>\\.venv\\Scripts\\python.exe client_models.py [client app folder]

Writes client-models.json beside this script. Opens nothing for writing except that file.
"""
import json
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
DEVKIT = os.path.abspath(os.path.join(HERE, *(['..'] * 10), 'DevKit'))
sys.path.insert(0, DEVKIT)
from drkit import art  # noqa: E402

CLIENT = sys.argv[1] if len(sys.argv) > 1 else os.path.abspath(os.path.join(
    HERE, *(['..'] * 10), 'Source', 'artifacts', 'modern-client-test', 'runtime', 'client-modern', 'app'))
# dr art check reads columns 73-90; 73-78 hold small Cata variant numbers on body pieces (not items.csv ids), so
# only 79-90 (the per-race helm items, filled on every helm row) are followed here.
RACE_HELM_COLUMNS = range(79, 91)
SLOT_COLS = {'Body': 4, 'Body_2': 5, 'Arms': 6, 'Gloves': 7, 'Lbody': 8, 'Legs': 9, 'Boots': 10, 'Cloak': 11, 'Helm': 12,
             'Shield': 18}

objects, items = art.catalog(CLIENT)
out = {}
for mid, row in objects.items():
    problems = []
    ids = [('main', row[2])] + [(f'race col {i}', row[i]) for i in RACE_HELM_COLUMNS if i < len(row) and row[i].strip().isdigit()]
    for what, iid in ids:
        it = items.get(iid)
        if not it:
            problems.append(f'items.csv has no row {iid} ({what})')
            continue
        if not art.find_file(CLIENT, 'items', it[2]):
            problems.append(f'NIF {it[2]} missing ({what})')
    out[mid] = {'name': row[1], 'nif_item': row[2], 'race_ids': sum(1 for w, _ in ids if w != 'main'),
                'slots': {k: row[c] for k, c in SLOT_COLS.items() if c < len(row) and row[c] not in ('', '0')},
                'problems': problems}
json.dump({'client': CLIENT, 'models': out}, open(os.path.join(HERE, 'client-models.json'), 'w'), indent=0)
print(len(out), 'models,', sum(1 for v in out.values() if v['problems']), 'with problems')
