"""Dump the 1.130 client's item art chain (objects.csv -> items.csv -> items\\<NIF>) for every model id, read-only.

    DevKit\\.venv\\Scripts\\python.exe client_catalog.py <out.json> [client app folder]

Uses DevKit's `dr art check` code (drkit.art.catalog / find_file), so a model is "ok" here exactly when `dr art check`
would find its objects.csv row, items.csv row and NIF file. Output: {model id: {name, item, items_row, nif, nif_found}}.
make_accessories_edits.py reads it to pick models and to report art problems.
"""
import json
import sys
from pathlib import Path

sys.path.insert(0, r'C:\Users\natex\Desktop\DAoC Offline\DevKit')
from drkit import art  # noqa: E402

client = Path(sys.argv[2] if len(sys.argv) > 2 else
              r'C:\Users\natex\Desktop\DAoC Offline\Source\artifacts\modern-client-test\runtime\client-modern\app')
objects, items = art.catalog(client)
out = {}
for mid, o in objects.items():
    iid = o[2] if len(o) > 2 else ''
    it = items.get(iid)
    nif = it[2] if it else None
    f = art.find_file(client, 'items', nif) if nif else None
    out[mid] = {'name': o[1], 'item': iid, 'items_row': bool(it), 'nif': nif, 'nif_found': bool(f)}
json.dump(out, open(sys.argv[1], 'w'), indent=0)
print(len(out), 'models,', sum(1 for v in out.values() if v['nif_found']), 'with a NIF')
