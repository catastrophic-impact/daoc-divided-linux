"""Reconcile stores lists with the item agents' patches and store-items.json (read-only). Writes stores/reconcile.json."""
import json, glob, os, re, collections, sys
HERE = os.path.dirname(os.path.abspath(__file__)); ROOT = os.path.dirname(HERE)
created = {}
for p in glob.glob(os.path.join(ROOT, '*', '*.patch.json')):
    if os.sep + 'stores' + os.sep in p: continue
    for ch in json.load(open(p, encoding='utf-8'))['changes']:
        if ch['table'] == 'ItemTemplate' and ch['op'] == 'insert':
            created[ch['key'].lower()] = os.path.relpath(p, ROOT)
theirs = {}
for p in glob.glob(os.path.join(ROOT, '*', 'store-items.json')):
    d = json.load(open(p, encoding='utf-8'))
    items = d['items'] if isinstance(d, dict) else d
    for x in items:
        lid = x.get('live_id')
        if isinstance(lid, int):
            theirs[lid] = (x['Id_nb'], os.path.basename(os.path.dirname(p)))
L = json.load(open(os.path.join(HERE, 'stores-lists.json'), encoding='utf-8'))
mine = {}
for l in L:
    for r in l['rows']:
        mine[r['herald_id']] = (r['id_nb'], r['exists'], l['list_id'])
out = collections.defaultdict(list)
for h, (idnb, exists, lid) in mine.items():
    if not exists:
        if idnb.lower() in created: out['lv_created_by_item_agent'].append(idnb)
        else: out['lv_not_created_yet'].append((idnb, lid))
    t = theirs.get(h)
    if t and t[0].lower() != idnb.lower():
        out['id_differs'].append({'herald': h, 'stores': idnb, 'item_agent': t[0], 'agent': t[1], 'list': lid,
                                  'item_agent_row_created': t[0].lower() in created})
listed = {v[0].lower() for v in mine.values()}
for h, (idnb, agent) in theirs.items():
    if h not in mine and idnb.lower() not in listed:
        out['their_store_item_not_listed'].append((h, idnb, agent))
summary = {k: len(v) for k, v in out.items()}
print(json.dumps(summary, indent=1))
json.dump({'summary': summary, **out}, open(os.path.join(HERE, 'reconcile.json'), 'w', encoding='utf-8'), indent=1)
