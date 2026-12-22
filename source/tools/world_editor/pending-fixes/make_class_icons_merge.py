"""Merge the three realm icon-fixes.csv files, dedupe, flag conflicts, check every proposed value resolves.
py -I merge_icon_fixes.py <world-snapshot.db>"""
import csv, sys, os, sqlite3, collections
HERE = os.path.dirname(os.path.abspath(__file__)); ROOT = os.path.dirname(HERE); GD = os.path.join(HERE, 'gamedata')
icons = {int(r[0]): r for r in list(csv.reader(open(os.path.join(GD, 'icons.csv'), encoding='latin1')))[2:] if r and r[0].isdigit()}
spl = {int(r[0]): r for r in csv.reader(open(os.path.join(GD, 'spells.csv'), encoding='latin1')) if r and r[0].strip().isdigit()}
sty = {int(r[0]): r for r in csv.reader(open(os.path.join(GD, 'styles.csv'), encoding='latin1')) if r and r[0].strip().isdigit()}
db = sqlite3.connect(f'file:{sys.argv[1]}?mode=ro', uri=True)
def pic(table, v):
    try: v = int(v)
    except: return None, 'not a number'
    if table == 'Spell' or table == 'SpellXCustomValues':
        r = spl.get(v)
        if not r: return None, f'no spells.csv row {v}'
        try: i = int(r[2])
        except: return None, f'spells.csv {v} has no Icon'
        return (i, f'spells.csv {v} {r[1]!r} -> icons {i}') if i in icons else (None, f'spells.csv {v} -> icons {i} missing')
    if table == 'Style':
        r = sty.get(v)
        if not r: return None, f'no styles.csv row {v}'
        i = int(r[2]); return (i, f'styles.csv {v} {r[1]!r} -> icons {i}') if i in icons else (None, f'styles.csv -> icons {i} missing')
    return (v, f'icons {v} {icons[v][1]!r}') if v in icons else (None, f'no icons.csv row {v}')
rows = []
for realm in ('albion', 'midgard', 'hibernia'):
    for r in csv.DictReader(open(os.path.join(ROOT, realm, 'icon-fixes.csv'), encoding='utf-8')):
        r['realm'] = realm; rows.append(r)
by = collections.defaultdict(list)
for r in rows: by[(r['table'].strip(), r['key'].strip().replace('StyleID=', ''), r['field'].strip())].append(r)
out, conflicts, bad, stale = [], [], [], []
rank = {'high': 3, 'medium': 2, 'low': 1}
for k, rs in by.items():
    props = {r['proposed'].strip() for r in rs}
    best = max(rs, key=lambda r: rank.get(r['confidence'].strip().lower(), 0))
    t, key, f = k
    cur_db = None
    try:
        if t == 'Spell': cur_db = db.execute(f'select "{f}" from Spell where SpellID=?', (int(key),)).fetchone()
        elif t == 'Style': cur_db = db.execute(f'select "{f}" from Style where StyleID=?', (int(key.replace('StyleID=', '')),)).fetchone()
        elif t == 'Ability': cur_db = db.execute(f'select "{f}" from Ability where KeyName=? or AbilityID=?', (key, key)).fetchone()
    except Exception as e: cur_db = ('ERR ' + str(e)[:40],)
    cur = str(cur_db[0]) if cur_db else 'ROW NOT FOUND'
    p, why = pic(t, best['proposed']) if t != 'code' else (1, 'code change')
    rec = dict(table=t, key=key, field=f, name=best['name'], classes='; '.join(sorted({r['class'] for r in rs})),
               realms='; '.join(sorted({r['realm'] for r in rs})), current_in_db=cur, current_listed=best['current'],
               proposed=best['proposed'], confidence=best['confidence'], resolves=why if p is not None else 'NO: ' + why,
               conflict='; '.join(f"{r['realm']}={r['proposed']}" for r in rs) if len(props) > 1 else '',
               evidence=best['evidence'])
    if len(props) > 1: conflicts.append(rec)
    if p is None: bad.append(rec)
    if t in ('Spell', 'Style', 'Ability') and cur != best['current'].strip(): stale.append(rec)
    out.append(rec)
with open(os.path.join(ROOT, 'icon-fixes-merged.csv'), 'w', newline='', encoding='utf-8') as fh:
    w = csv.DictWriter(fh, fieldnames=list(out[0])); w.writeheader(); w.writerows(sorted(out, key=lambda r: (r['table'], r['realms'], r['classes'], r['name'])))
print('input rows', len(rows), 'unique changes', len(out), 'by table', collections.Counter(r['table'] for r in out))
print('confidence', collections.Counter(r['confidence'] for r in out))
print('conflicts', len(conflicts)); [print('  ', c['table'], c['key'], c['name'], c['conflict']) for c in conflicts[:40]]
print('proposed does not resolve', len(bad)); [print('  ', c['table'], c['key'], c['name'], c['proposed'], c['resolves']) for c in bad[:30]]
print('current differs from snapshot', len(stale)); [print('  ', c['table'], c['key'], c['field'], c['current_listed'], 'db', c['current_in_db']) for c in stale[:20]]
