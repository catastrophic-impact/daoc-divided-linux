"""Ellan Vannin spawns (2026-11-16, DR-445): the New Frontiers centre island had no mobs at all.

Owner 2026-11-16: "EV is completely empty", "the mile gates ... normally have mobs".

Live 1.119 (Research/Audits/Game-Rules-2026-11-08/patchnotes/1.119.txt):
  - "All mobs and existing encounters on the old Agramon zone have been moved to new homes on Ellan Vannin."
    EoD db-public's zone 163 rows are that Agramon roster (563 spawns, 26 kinds). Agramon's interior differs, so each
    row is put on the nearest ground of the 1.130 zone 163 navmesh (the surface, not the underground keep); rows with
    no ground near (sea), rows that cannot walk to a milegate (hilltops, rock pockets) and rows standing in a milegate,
    bridge or dock passage are left out.
  - Charmable mobs behind each realm's milegate: Albion grey-blue changelings and yellow-orange templars, Midgard
    wolfspiders and icestriders, Hibernia torcans and grannies; yellow-red padfoots near the Doppelganger lords'
    cubby-holes in each outskirt area; all neutral. Copied from the same-name NF rows our world already has. "Behind"
    is taken as the realm's own side: between the milegate and the realm's bridge. No source places the cubby-holes,
    so the padfoots go round each outskirt's ruined rebel town (client fixtures DR_A/M/H townwall).
Milegates, bridges, towns: stock 1.130 client frontiers/zones/zone163 fixtures.csv (world = zone offset + local).

usage: python -I make_ev_spawns_edits.py <world.sqlite3.db> <eod-db-public data dir> <zone163.nav> <out prefix>
writes <prefix>.edits.json, <prefix>.excluded.json, <prefix>.report.txt
"""
import ctypes as C
import json
import math
import random
import sqlite3
import sys
import uuid
from collections import Counter
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from make_catacombs_import_edits import HELPER_MODELS, HELPER_NAMES, PEACE, ROAM, load, remap_model  # noqa: E402

DETOUR = r'C:\Users\natex\Desktop\DAoC Offline\Source\artifacts\atlantis-navmesh\tool\base\lib\Detour.dll'
REGION = 163
BOX = (491520, 425984, 491520 + 65536, 425984 + 65536)          # zone 163, Ellan Vannin
# realm: (milegate, bridge, rebel town centre)
GATES = {
    1: ((548353, 471096, 10535), (552122, 488773, 7114), (545000, 445000, 10500)),   # albmilegate_new_f, SE bridge
    2: ((524690, 444183, 10512), (526971, 427440, 7342), (514000, 438400, 10200)),   # midmilegate_new_F, N bridge
    3: ((499891, 471072, 10509), (496013, 488850, 7131), (518500, 483800, 10600)),   # hibmilegate_new_F, SW bridge
}
DOCKS = [(496376, 451248), (552440, 453200)]                       # OCMPier
KEEP = (524702, 460345)                                            # agramonKeep01 (Knoc Meayll, underground)
# 5-outpost_tower x3 (plateau lookouts), B-RNDTW2 x2, aquatripleruined x2, OCMPier x2 (docks)
LANDMARKS = [(537094, 456824, 11008), (524472, 472157, 10975), (514236, 456635, 11017), (540924, 459996, 10554),
             (534123, 472745, 10502), (539180, 470298, 10860), (537534, 458096, 10862), (496376, 451248, 8028),
             (552440, 453200, 7956)]
HEIGHTS = (8200, 9000, 9800, 10400, 11000, 11600, 12400, 13200)   # search heights, lowest first
CLEAR = 700                                                        # keep spawns out of gate/bridge/dock passages
# name: (count, level low, level high)
CHARM = {
    1: {'mad changeling': (6, 28, 32), 'Templar': (5, 50, 53)},
    2: {'creeping wolfspider': (6, 28, 32), 'icestrider interceptor': (5, 50, 53)},
    3: {'torcan': (6, 28, 32), 'granny': (5, 50, 53)},
}
PADFOOTS = (5, 53, 56)
SKIP_CLASS_PREFIX = ('DOL.GS.Keeps.',)
SKIP_CLASSES = {'DOL.GS.HiberniaTeleporter', 'DOL.GS.MidgardTeleporter', 'DOL.GS.AlbionTeleporter',
                'DOL.GS.Scripts.FrontierTeleporter', 'DOL.GS.FrontierTeleporter'}
report = []


def say(*a):
    line = ' '.join(str(x) for x in a)
    print(line)
    report.append(line)


class Mesh:
    SUCCESS, PARTIAL = 0x40000000, 1 << 6

    def __init__(self, nav):
        d = self.d = C.CDLL(DETOUR)
        d.LoadNavMesh.argtypes = [C.c_char_p, C.POINTER(C.c_void_p)]
        d.LoadNavMesh.restype = C.c_bool
        d.CreateNavMeshQuery.argtypes = [C.c_void_p, C.POINTER(C.c_void_p)]
        d.CreateNavMeshQuery.restype = C.c_bool
        d.PathStraight.restype = C.c_uint
        d.FindClosestPoint.restype = C.c_uint
        m, q = C.c_void_p(), C.c_void_p()
        if not d.LoadNavMesh(str(nav).encode('mbcs'), C.byref(m)) or not d.CreateNavMeshQuery(m, C.byref(q)):
            raise SystemExit(f'navmesh load failed: {nav}')
        self.q = q
        self.filter = (C.c_ushort * 2)(0xFFFF ^ 0x10, 0)

    @staticmethod
    def rc(x, y, z):
        return (C.c_float * 3)(x / 32, z / 32, y / 32)

    @staticmethod
    def world(v):
        return round(v[0] * 32), round(v[2] * 32), round(v[1] * 32)

    def ground(self, x, y, z=11000, reach=(64, 64, 1500)):
        out = (C.c_float * 3)()
        st = self.d.FindClosestPoint(self.q, self.rc(x, y, z), self.rc(*reach), self.filter, out)
        return self.world(out) if st & self.SUCCESS else None

    def walks(self, a, b):
        n = C.c_int()
        buf = (C.c_float * (256 * 3))()
        flags = (C.c_ushort * 256)()
        st = self.d.PathStraight(self.q, self.rc(*a), self.rc(*b), self.rc(32, 32, 64), self.filter, 4, C.byref(n), buf, flags)
        if not st & self.SUCCESS or st & self.PARTIAL or n.value == 0:
            return False
        end = self.world(buf[(n.value - 1) * 3:n.value * 3])
        return math.dist(end[:2], b[:2]) < 64


def main():
    world, eod, nav, prefix = sys.argv[1:5]
    mesh = Mesh(nav)
    rng = random.Random(20261116)
    db = sqlite3.connect(f'file:{world}?mode=ro', uri=True)
    db.row_factory = sqlite3.Row
    cols = [r[1] for r in db.execute('PRAGMA table_info(Mob)')]
    have_ids = {r[0] for r in db.execute('SELECT Mob_ID FROM Mob')}
    have_ev = db.execute('SELECT COUNT(*) FROM Mob WHERE Region=? AND X>=? AND Y>=? AND X<? AND Y<?', (REGION, *BOX)).fetchone()[0]
    if have_ev:
        raise SystemExit(f'zone 163 already has {have_ev} spawns; this generator expects it empty')
    # walkable landmarks at their fixture height (ground level): milegates, towns, plateau lookouts, ruins, docks
    hubs = [mesh.ground(*h[:2], z=h[2], reach=(256, 256, 600)) for h in
            [g[0] for g in GATES.values()] + [g[2] for g in GATES.values()] + LANDMARKS]
    hubs = [h for h in hubs if h]

    def blocked(x, y):
        spots = [g[0][:2] for g in GATES.values()] + [g[1][:2] for g in GATES.values()] + DOCKS
        return any(math.dist((x, y), s) < CLEAR for s in spots)

    def reachable(p):
        near = sorted(hubs, key=lambda h: math.dist(h[:2], p[:2]))
        return any(mesh.walks(p, h) for h in near[:4]) or any(mesh.walks(p, h) for h in near[4:])

    def underground(p):
        return math.dist(p[:2], KEEP) < 4000 and p[2] < 9900

    def place(x, y, reach=(64, 64, 500)):
        """Lowest walkable surface above the underground keep that reaches a landmark (not a roof, hilltop or rock)."""
        seen = set()
        for z in HEIGHTS:
            p = mesh.ground(x, y, z=z, reach=reach)
            if p is None or p in seen or underground(p):
                continue
            seen.add(p)
            if reachable(p):
                return p, None
        return None, ('cannot walk to the island paths' if seen else 'no ground near')

    foot_cache = {}

    def foot(x, y):
        """Nearest reachable ground to (x, y), 300-2,500 units out, cached per 256-unit cell."""
        key = (x // 256, y // 256)
        if key not in foot_cache:
            foot_cache[key] = None
            for r in range(300, 2501, 300):
                ring = []
                for i in range(16):
                    a = i * math.pi / 8
                    p, _ = place(x + math.cos(a) * r, y + math.sin(a) * r)
                    if p and not blocked(*p[:2]):
                        ring.append(p)
                if ring:
                    foot_cache[key] = min(ring, key=lambda p: math.dist(p[:2], (x, y)))
                    break
        p = foot_cache[key]
        if p is None:
            return None
        # spread a camp round its new spot instead of stacking it on one point
        for _ in range(6):
            q, _ = place(p[0] + rng.uniform(-250, 250), p[1] + rng.uniform(-250, 250))
            if q and not blocked(*q[:2]) and abs(q[2] - p[2]) < 300:
                return q
        return p

    # ------------------------------------------------------------------ Agramon roster, moved onto Ellan Vannin
    rows, excluded, moved = [], [], []
    for m in load(eod, 'Mob'):
        if int(m.get('Region') or 0) != REGION:
            continue
        x, y, z = int(m['X']), int(m['Y']), int(m['Z'])
        if not (BOX[0] <= x < BOX[2] and BOX[1] <= y < BOX[3]):
            continue
        name = (m.get('Name') or '').lower()
        cls = m['ClassType'] or ''
        why = ('invisible helper' if cls == 'DOL.GS.GameNPC' and int(m['Model']) & 0x7FFF in HELPER_MODELS else
               'placeholder name' if name in HELPER_NAMES else
               'keep guard' if cls.startswith(SKIP_CLASS_PREFIX) else
               'realm teleporter' if cls in SKIP_CLASSES else
               'Mob_ID already used' if m['Mob_ID'] in have_ids else None)
        p = None
        if not why:
            p, why = place(x, y)
            if p is None and why == 'no ground near':
                p, why = place(x, y, reach=(512, 512, 500))
                why = why and why.replace('no ground near', 'no ground within 512 (sea)')
            if p is None and why.startswith('cannot'):
                # EV's hills and rock masses are cut off on the mesh: the camp moves to the nearest ground below
                p = foot(x, y)
                why = None if p else 'cut off, no reachable ground within 2,500'
            if p is not None and blocked(*p[:2]):
                why = 'in a milegate/bridge/dock passage'
        if why:
            excluded.append({'why': why, 'Mob_ID': m['Mob_ID'], 'Name': m['Name'], 'X': x, 'Y': y, 'Z': z})
            continue
        row = {c: m[c] for c in cols if c in m}
        row['X'], row['Y'], row['Z'] = p
        row['Model'] = remap_model(row['Model'], row.get('Name'), REGION)
        if (int(row.get('Realm') or 0) == 0 and row['ClassType'] == 'DOL.GS.GameNPC'
                and not int(row.get('Flags') or 0) & PEACE and int(row.get('RoamingRange') or 0) == 0):
            row['RoamingRange'] = ROAM
        rows.append(row)
        moved.append(math.dist((x, y), p[:2]))

    # ------------------------------------------------------------------ charmables behind the milegates, padfoots
    template = {}
    for r in db.execute('SELECT * FROM Mob WHERE Region=163'):
        template.setdefault(r['Name'], dict(r))
    for r in rows:                                   # names only the Agramon roster has (creeping wolfspider)
        template.setdefault(r['Name'], dict(r))

    def scatter(name, count, lo, hi, centre, towards, inner, outer, tag):
        t = template[name]
        base = math.atan2(towards[1] - centre[1], towards[0] - centre[0]) if towards else None
        placed, tries = [], 0
        while len(placed) < count and tries < 400:
            tries += 1
            ang = base + rng.uniform(-0.9, 0.9) if base is not None else rng.uniform(0, 2 * math.pi)
            dist = rng.uniform(inner, outer)
            p, _ = place(centre[0] + math.cos(ang) * dist, centre[1] + math.sin(ang) * dist)
            if (p is None or blocked(*p[:2]) or abs(p[2] - centre[2]) > 1200
                    or any(math.dist(p[:2], q[:2]) < 350 for q in placed)):
                continue
            placed.append(p)
            row = {c: t[c] for c in cols if c in t}
            row['Mob_ID'] = str(uuid.uuid5(uuid.NAMESPACE_URL, f'dr-ev-2026-11-16/{tag}/{name}/{len(placed)}'))
            row['X'], row['Y'], row['Z'] = p
            row['Heading'] = rng.randrange(4096)
            row['Level'] = rng.randint(lo, hi)
            row['Realm'] = 0
            row['RoamingRange'] = ROAM
            row['NPCTemplateID'] = -1
            rows.append(row)
        say(f'  {tag:12s} {name:24s} {len(placed)}/{count}')

    say('charmables behind each milegate (between the gate and the realm bridge):')
    for realm, mobs in CHARM.items():
        gate, bridge, _ = GATES[realm]
        for name, (n, lo, hi) in mobs.items():
            scatter(name, n, lo, hi, gate, bridge, 900, 3000, f'gate{realm}')
    say('padfoots round each outskirt rebel town:')
    for realm, (_, _, town) in GATES.items():
        scatter('padfoot', PADFOOTS[0], PADFOOTS[1], PADFOOTS[2], town, None, 600, 2200, f'town{realm}')

    # ------------------------------------------------------------------ report and files
    agramon = len(moved)
    say(f'Ellan Vannin spawns: {len(rows)} rows ({agramon} Agramon roster moved onto EV, {len(rows) - agramon} added)')
    say('excluded:', len(excluded), dict(Counter(e['why'] for e in excluded)))
    if moved:
        s = sorted(moved)
        say(f'Agramon rows moved: median {s[len(s) // 2]:.0f}, 90% {s[int(len(s) * .9)]:.0f}, max {s[-1]:.0f} units')
    say('names:', dict(Counter(r['Name'] for r in rows).most_common()))
    say('levels:', min(int(r['Level']) for r in rows), '-', max(int(r['Level']) for r in rows))
    out = lambda n, d: Path(f'{prefix}{n}').write_text(json.dumps(d, indent=0, ensure_ascii=False) + '\n', encoding='utf-8', newline='\n')
    out('.edits.json', [{'table': 'Mob', 'insert': r} for r in rows])
    out('.excluded.json', excluded)
    Path(f'{prefix}.report.txt').write_text('\n'.join(report) + '\n', encoding='utf-8', newline='\n')


if __name__ == '__main__':
    main()
