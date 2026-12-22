"""Plan: put back the live revamp spawns the five thinnest levelling zones lost (read-only generator).

The modern world's setup moved every post-legacy neutral GameNPC spawn into offline_classic165_removed_mobs
("Post-legacy generic neutral spawn excluded from the server 1.65 authority"). The 2026-11-08 zone survey and the
reference catalog (ref_zone_compare) show five classic levelling zones are now less than half populated compared
with EoD db-public and dolpubdb: East Svealand, Dartmoor, Sheeroe Hills, Cornwall, Lyonesse.

A removed row is chosen only when
  - it lies in one of those zones (our Zones table),
  - no spawn of that name is in the zone now (only missing names come back, never extra copies),
  - EoD db-public also has that name in the same zone (an independent capture backs it up),
  - its Mob_ID is not in Mob already, and its NPCTemplateID (if any) exists.
Rows are inserted unchanged (minus the archive's two bookkeeping columns).

usage: python -I make_thin_zone_spawns_edits.py <world.sqlite3.db> <eod-db-public data dir> <out.edits.json> [report.csv]
"""
import csv
import json
import sqlite3
import sys
from pathlib import Path

ZONES = {101: 'East Svealand', 4: 'Dartmoor', 216: 'Sheeroe Hills', 6: 'Cornwall', 10: 'Lyonesse'}


def zone_boxes(db):
    out = []
    for zid, rid, name, ox, oy, w, h in db.execute('SELECT ZoneID, RegionID, Name, OffsetX, OffsetY, Width, Height FROM Zones'):
        if int(zid) in ZONES:
            out.append((int(rid), int(ox) * 8192, (int(ox) + int(w)) * 8192, int(oy) * 8192, (int(oy) + int(h)) * 8192, int(zid)))
    return out


def zone_of(boxes, region, x, y):
    for rid, x0, x1, y0, y1, zid in boxes:
        if rid == int(region or -1) and x0 <= int(x or 0) < x1 and y0 <= int(y or 0) < y1:
            return zid
    return None


def eod_names(eod_dir, boxes):
    names = {}
    for p in sorted(Path(eod_dir).glob('Mob.*.json')):
        for r in json.loads(p.read_text(encoding='utf-8')):
            z = zone_of(boxes, r.get('Region'), r.get('X'), r.get('Y'))
            if z is not None and r.get('Name'):
                names.setdefault(z, set()).add(r['Name'].strip().lower())
    return names


def main():
    world, eod_dir, out = sys.argv[1], sys.argv[2], sys.argv[3]
    report = sys.argv[4] if len(sys.argv) > 4 else None
    db = sqlite3.connect(f'file:{world}?mode=ro', uri=True)
    db.row_factory = sqlite3.Row
    boxes = zone_boxes(db)
    mob_cols = [r[1] for r in db.execute('PRAGMA table_info(Mob)')]
    have_ids = {r[0] for r in db.execute('SELECT Mob_ID FROM Mob')}
    templates = {r[0] for r in db.execute('SELECT TemplateId FROM NpcTemplate')}
    now = {}
    for r in db.execute('SELECT Name, Region, X, Y FROM Mob'):
        z = zone_of(boxes, r['Region'], r['X'], r['Y'])
        if z is not None:
            now.setdefault(z, set()).add((r['Name'] or '').strip().lower())
    eod = eod_names(eod_dir, boxes)
    edits, rows, skipped = [], [], {}
    for r in db.execute('SELECT * FROM offline_classic165_removed_mobs ORDER BY Region, Name'):
        z = zone_of(boxes, r['Region'], r['X'], r['Y'])
        if z is None:
            continue
        name = (r['Name'] or '').strip().lower()
        why = ('name already in zone' if name in now.get(z, set()) else
               'not in EoD for this zone' if name not in eod.get(z, set()) else
               'Mob_ID already used' if r['Mob_ID'] in have_ids else
               'NPC template missing' if r['NPCTemplateID'] not in (None, '', 0, -1) and r['NPCTemplateID'] not in templates else None)
        if why:
            skipped[why] = skipped.get(why, 0) + 1
            continue
        edits.append({'table': 'Mob', 'insert': {c: r[c] for c in mob_cols if c in r.keys()}})
        rows.append(dict(zone=ZONES[z], name=r['Name'], level=r['Level'], region=r['Region'], x=r['X'], y=r['Y'], z=r['Z'], mob_id=r['Mob_ID']))
    Path(out).write_text(json.dumps(edits, indent=1), encoding='utf-8')
    if report:
        with open(report, 'w', newline='', encoding='utf-8') as f:
            w = csv.DictWriter(f, fieldnames=list(rows[0]) if rows else ['zone'])
            w.writeheader()
            w.writerows(rows)
    per = {}
    for r in rows:
        k = (r['zone'])
        per.setdefault(k, [0, set()])
        per[k][0] += 1
        per[k][1].add(r['name'])
    for k, (n, names) in sorted(per.items()):
        print(f'{k}: {n} spawns, {len(names)} names')
    print('total', len(edits), 'skipped', skipped)


if __name__ == '__main__':
    main()
