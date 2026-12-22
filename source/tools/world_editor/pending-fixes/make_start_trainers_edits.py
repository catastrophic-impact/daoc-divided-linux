"""DR-599 (2026-11-29): class trainers EoD has in the home-realm zones that our world lacks.

For the three classic home regions (Albion 1, Midgard 100, Hibernia 200) every Mob with a Trainer ClassType is put
in its stock 1.130 client zone (src_c130_zones). A trainer class EoD (src_eodb_Mob) has in a zone and our world has
nowhere in that zone gets EoD's row(s) for that class in that zone, copied the way import_expansion_trainers.py
copied the expansion trainers: same columns and values as EoD, Mob_ID 'eod-trainer-<EoD Mob_ID>', NPCTemplateID 0,
our PackageID. EoD's generic RogueTrainer is our AlbionRogueTrainer / MidgardRogueTrainer (already present wherever
EoD has one). A row is held when its ClassType or EquipmentTemplateID does not exist in our world, its Mob_ID is
taken, or the spot has no navmesh floor near it (audit.World.classify; 'floating' within the wide band is kept and
reported, like the existing trainers).
Usage: make_start_trainers_edits.py <world.sqlite3.db> <reference.sqlite3> <navmesh dir> <out.edits.json> <report.json>
"""
import collections, json, sqlite3, sys
from pathlib import Path

REGIONS = (1, 100, 200)
PACKAGE = 'DR599-StartTrainers-EoD-2026-11-29'
ROGUE = {1: 'DOL.GS.Trainer.AlbionRogueTrainer', 2: 'DOL.GS.Trainer.MidgardRogueTrainer'}


def main(db, ref, navmesh, out, report):
    c = sqlite3.connect(f'file:{db}?mode=ro', uri=True)
    c.row_factory = sqlite3.Row
    r = sqlite3.connect(f'file:{ref}?mode=ro', uri=True)
    r.row_factory = sqlite3.Row
    sys.path.insert(0, str(Path(__file__).resolve().parent.parent))
    import audit
    nav = audit.World(c, Path(navmesh))

    boxes = collections.defaultdict(list)
    zname = {}
    for z in r.execute('select zone_id, region_id, name, offset_x, offset_y, width, height from src_c130_zones'):
        boxes[z['region_id']].append((z['zone_id'], z['offset_x'] * 8192, z['offset_y'] * 8192,
                                      (z['offset_x'] + z['width']) * 8192, (z['offset_y'] + z['height']) * 8192))
        zname[z['zone_id']] = z['name']

    def zone(reg, x, y):
        return next((z for z, a, b, cc, d in boxes.get(reg, ()) if a <= x < cc and b <= y < d), None)

    def ctype(row):
        t = row['ClassType'] or ''
        return ROGUE.get(row['Realm'], t) if t == 'DOL.GS.Trainer.RogueTrainer' else t

    q = "select * from {} where ClassType like '%Trainer%' and Region in (" + ','.join(map(str, REGIONS)) + ')'
    ours = collections.defaultdict(set)
    for m in c.execute(q.format('Mob')):
        ours[(m['Region'], zone(m['Region'], int(m['X']), int(m['Y'])))].add(m['ClassType'])
    eod = collections.defaultdict(lambda: collections.defaultdict(list))
    for m in r.execute(q.format('src_eodb_Mob')):
        eod[(m['Region'], zone(m['Region'], int(m['X']), int(m['Y'])))][ctype(m)].append(dict(m))

    columns = [x['name'] for x in c.execute('pragma table_info(Mob)')]
    classtypes = {x[0] for x in c.execute('select distinct ClassType from Mob')}
    equipment = {x[0] for x in c.execute('select distinct TemplateID from NPCEquipment')}
    ids = {x[0] for x in c.execute('select Mob_ID from Mob')}
    edits, rep = [], collections.defaultdict(list)
    for key in sorted(eod, key=lambda k: (k[0], k[1] if k[1] is not None else -1)):
        reg, zid = key
        for ct, rows in sorted(eod[key].items()):
            if ct in ours.get(key, set()):
                continue
            for e in rows:
                label = [reg, zid, zname.get(zid), ct.split('.')[-1], e['Name'], e['Mob_ID'], e['X'], e['Y'], e['Z']]
                new_id = f"eod-trainer-{e['Mob_ID']}"
                why = None
                if ct not in classtypes:
                    why = 'class type not in our world'
                elif e['EquipmentTemplateID'] and e['EquipmentTemplateID'] not in equipment:
                    why = 'equipment template missing: ' + e['EquipmentTemplateID']
                elif new_id in ids or e['Mob_ID'] in ids:
                    why = 'Mob_ID already used'
                status, floor = nav.classify(reg, int(e['X']), int(e['Y']), int(e['Z']))
                if why is None and status in ('no floor', 'underground'):
                    why = f'navmesh: {status} (floor {floor})'
                if why:
                    rep['held'].append(label + [why])
                    continue
                row = {k: e[k] for k in columns if k in e}
                row.update(Mob_ID=new_id, NPCTemplateID=0, PackageID=PACKAGE, ClassType=ct)
                edits.append({"table": "Mob", "insert": row})
                rep['added'].append(label + [status, None if floor is None or isinstance(floor, str) else round(floor)])
    json.dump(edits, open(out, 'w'), indent=1)
    json.dump(dict(rep), open(report, 'w'), indent=1)
    by = collections.Counter((x[0], x[2]) for x in rep['added'])
    print('added', len(rep['added']), dict(by), 'held', len(rep['held']))


if __name__ == '__main__':
    main(*sys.argv[1:6])
