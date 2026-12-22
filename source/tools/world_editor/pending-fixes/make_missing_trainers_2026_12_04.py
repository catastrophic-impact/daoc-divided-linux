"""Classes run 2026-12-04: class trainers that db-public (OpenDAoC public DB) or EoD place in a town and our world lacks.

Reads the reference database's copies (src_dolpub_mob first, then src_eodb_Mob) and our test world, read-only, and
writes missing-trainers-2026-12-04.edits.json: one Mob insert per source trainer row when
  - it is not in the tutorial region 27 (empty on our side, see tutorial-zones-scope),
  - our world has no trainer of the same class (Albion/Midgard/Hibernia Mauler and Rogue variants count as one)
    within 4000 units in that region,
  - no Mob row of that name exists anywhere (so nothing that was moved on purpose comes back), and
  - our NpcTemplate with the row's NPCTemplateID has the same name (so the template does not rename it).
ClassType comes from our template (realm-specific Rogue/Mauler trainer classes); Race 0 like every trainer here.
Mostly the New Frontiers border-keep trainers (Region 163) and the Hibernian town of the 342k,592k cluster.
"""
import json, sqlite3
from pathlib import Path

DO = Path(__file__).resolve().parents[8]
WORLD = DO / 'Source/artifacts/modern-client-test/runtime/data/opendaoc.sqlite3.db'
REF = DO / 'Research/Reference/reference-test.sqlite3'

c = sqlite3.connect(f'file:{WORLD.as_posix()}?mode=ro', uri=True)
c.execute('attach database ? as ref', (f'file:{REF.as_posix()}?mode=ro',))
cols = [r[1] for r in c.execute('pragma table_info(Mob)') if r[1] != 'LastTimeRowUpdated']


def kind(class_type):
    k = class_type.split('.')[-1]
    for realm in ('Albion', 'Midgard', 'Hibernia'):
        k = k.replace(realm, '')
    return k


ours = [(kind(ct), reg, x, y) for ct, reg, x, y in
        c.execute("select ClassType, Region, X, Y from Mob where ClassType like '%Trainer.%Trainer'")]
names = {n for (n,) in c.execute('select Name from Mob')}
edits, seen = [], set()
for src in ('ref.src_dolpub_mob', 'ref.src_eodb_Mob'):
    src_cols = {r[1] for r in c.execute(f'pragma {src.split(".")[0]}.table_info({src.split(".")[1]})')}
    pick = [col for col in cols if col in src_cols]
    for row in c.execute(f"select {','.join(pick)} from {src} where ClassType like '%Trainer.%Trainer' and Region<>27"):
        r = dict(zip(pick, row))
        k = kind(r['ClassType'])
        if r['Name'] in names or r['Name'] in seen:
            continue
        if any(ok == k and oreg == r['Region'] and abs(ox - r['X']) < 4000 and abs(oy - r['Y']) < 4000
               for ok, oreg, ox, oy in ours):
            continue
        t = c.execute('select ClassType from NpcTemplate where TemplateId=? and Name=?',
                      (r['NPCTemplateID'], r['Name'])).fetchone()
        if not t or c.execute('select 1 from Mob where Mob_ID=?', (r['Mob_ID'],)).fetchone():
            continue
        ins = {key: v for key, v in r.items() if v is not None}
        ins.update(ClassType=t[0], Race=0)
        edits.append({'table': 'Mob', 'insert': ins})
        seen.add(r['Name'])
out = Path(__file__).with_name('missing-trainers-2026-12-04.edits.json')
out.write_text(json.dumps(edits, indent=1), encoding='utf-8')
print(len(edits), 'inserts ->', out.name)
for e in edits:
    i = e['insert']
    print(' ', i['Region'], i['Realm'], i['ClassType'].split('.')[-1], i['Name'], i['X'], i['Y'])
