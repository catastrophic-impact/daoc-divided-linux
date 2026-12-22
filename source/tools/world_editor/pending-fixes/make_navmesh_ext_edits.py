"""DR-622 / DR-623 (agent navmesh, 2026-12-04): spawn and landing moves for spots the navmesh cannot cover.

The client has no walkable surface at these spots (checked against BuildNav's .obj of each zone), so no mesh
rebuild can reach them; the fix is the spawn/landing data. Every move lands on a big walkable area
(250,000+ sq units) of the zone's mesh, same in every realm copy.

  python make_navmesh_ext_edits.py <out-dir>
writes navmesh-ext-aerus-2026-12-04.edits.json (DR-623 + zone point 143),
       navmesh-ext-atlantis-2026-12-04.edits.json (DR-622: sobekite khu rager nudge, 5 siam-he devotee spots dropped
       1,160-1,260 to the ground), navmesh-ext-labyrinth-flying-2026-12-04.edits.json (DR-431: drakoran guardians
       FLYING, their client model is a flying drakoran) and two optional FLYING files (Labyrinth ledge demons;
       Atlantis harpies with no floor under them, the exact complement of atlantis-1204's DR-540 drop plans, which the
       owner picked on 2026-12-05). Needs the atlantis-1204 worktree for the DR-540 keys.
"""
import json, math, sqlite3, sys
from pathlib import Path
SRC = Path(__file__).resolve().parents[4]
sys.path.insert(0, str(SRC / 'source/server/tools/navmesh_splice'))
from navcomp import NavAreas
ART = SRC.parents[2] / 'artifacts' if (SRC.parents[2] / 'artifacts').is_dir() else Path(r'C:\Users\natex\Desktop\DAoC Offline\Source\artifacts')
DB = ART / 'modern-client-test/runtime/data/opendaoc.sqlite3.db'
INSTALLED = ART / 'modern-client-test/runtime/server/navmesh'
AERUS = ART / 'aerus-navmesh-2026-12-04/navmesh/zone090.nav'   # not installed yet (DR-033); 47/147 are byte copies
BIG = 250_000

def place(m, x, y, z, up, down, side):
    """Nearest mesh floor: straight above/below first (within up/down), else sideways up to `side`, |dz| <= 64."""
    best = None
    for dz_tol in (max(up, down),):
        i = m.locate(x, y, z, tolerance=dz_tol)
        if i is not None and m.area[m.root[i]] >= BIG:
            h = m.height(i, x, y)
            if -down <= h - z <= up:
                return (x, y, round(h)), 0
    for r in range(8, int(side) + 1, 8):
        for k in range(24):
            a = 2 * math.pi * k / 24
            sx, sy = round(x + r * math.cos(a)), round(y + r * math.sin(a))
            i = m.locate(sx, sy, z, tolerance=64)
            if i is None or m.area[m.root[i]] < BIG:
                continue
            h = m.height(i, sx, sy)
            cand = (abs(h - z), (sx, sy, round(h)))
            if best is None or cand < best:
                best = cand
        if best:
            return best[1], r
    return None, None

def main(out):
    con = sqlite3.connect(DB.resolve().as_uri() + '?mode=ro', uri=True); con.row_factory = sqlite3.Row
    meshes = {}
    def mesh(p):
        if p not in meshes:
            meshes.clear(); meshes[p] = NavAreas(str(p))
        return meshes[p]
    aerus, atl = [], []
    def mob(edits, rows, nav, up, down, side, issue, label):
        for r in rows:
            m = mesh(nav)
            (pos, moved) = place(m, r['X'], r['Y'], r['Z'], up, down, side)
            if pos is None:
                print('NO PLACE', r['Name'], r['Region'], r['X'], r['Y'], r['Z']); continue
            s = {k: v for k, v in zip('XYZ', pos) if v != r[k]}
            if not s:
                continue
            edits.append({'table': 'Mob', 'key': r['Mob_ID'], 'set': s,
                          'why': f"{r['Name']} r{r['Region']} {label}: ({r['X']},{r['Y']},{r['Z']}) -> {pos}, {moved} sideways, "
                                 f"{pos[2] - r['Z']:+d} up ({issue}, old spot is off the mesh)"})
    q = lambda sql, *a: con.execute(sql, a).fetchall()
    # DR-623 City of Aerus
    for name, up, down, side, label in (('Advisor Timanthes', 0, 0, 256, 'under a small dais'),
                                        ('Advisor Anzelm', 0, 0, 256, 'under a small dais'),
                                        ('Council of Battle', 420, 0, 0, '386 under the upper floor'),
                                        ('isolationist armsman', 0, 0, 256, 'under a small platform'),
                                        ('elusive jinni', 64, 64, 128, 'on unmeshed steps'),
                                        ('sapphire simulacrum', 64, 64, 96, 'on a pedestal hole')):
        rows = q('SELECT * FROM Mob WHERE Name=? AND Region IN (47,90,147)', name)
        m = mesh(AERUS)
        bad = [r for r in rows if m.locate(r['X'], r['Y'], r['Z'], tolerance=64) is None]
        mob(aerus, bad, AERUS, up, down, side, 'DR-623', label)
    # zone point 143 Celestius -> Aerus lands in the air beside the city (all archives agree, but the 1.130 city has
    # no geometry within 200 of it): land in front of the Aerus -> Celestius portal (zonejump 142 trigger
    # 53072-53212, 38820-38976 region coords, z 11800-12050), 250 west of it, facing the city.
    m = mesh(AERUS)
    i = m.locate(52880, 38900, 11918, tolerance=64)
    assert i is not None and m.area[m.root[i]] >= BIG
    h = round(m.height(i, 52880, 38900))
    for r in q('SELECT * FROM ZonePoint WHERE Id=143 AND TargetRegion IN (47,90,147)'):
        aerus.append({'table': 'ZonePoint', 'key': r['ZonePoint_ID'], 'set': {'TargetX': 52880, 'TargetY': 38900, 'TargetZ': h},
                      'why': f"zone point 143 r{r['Realm']} Celestius -> region {r['TargetRegion']}: landing "
                             f"({r['TargetX']},{r['TargetY']},{r['TargetZ']}) is in the air beside the 1.130 city (no geometry within 200); "
                             f"now 250 west of the Aerus -> Celestius portal (zonejump 142) on its floor (DR-623)"})
    # DR-622 Atlantis
    khu = q("SELECT * FROM Mob WHERE Name='sobekite khu rager' AND Region IN (30,73,130) AND X=348316 AND Y=582012")
    mob(atl, khu, INSTALLED / 'zone074.nav', 0, 0, 96, 'DR-622', 'in a mesh hole')
    dev = q("SELECT * FROM Mob WHERE Name='siam-he devotee' AND Region IN (30,73,130) AND Z=10855")
    m = mesh(INSTALLED / 'zone084.nav')
    dev = [r for r in dev if m.locate(r['X'], r['Y'], r['Z'], tolerance=1000) is None]
    mob(atl, dev, INSTALLED / 'zone084.nav', 0, 1400, 0, 'DR-622', 'flat import height 10855, ground 1,150-1,270 below')
    # Flyers: the client has no surface within 600-4,400 below these spawns (open shafts / air beside the harpy
    # spires). FLYING (0x20) makes the server move them straight (Pathfinder.ShouldPath) and the audit ignore them.
    def fly(rows, why):
        return [{'table': 'Mob', 'key': r['Mob_ID'], 'set': {'Flags': (r['Flags'] or 0) | 0x20}, 'why': f"{r['Name']} r{r['Region']} ({r['X']},{r['Y']},{r['Z']}): {why}"}
                for r in rows if not (r['Flags'] or 0) & 0x20]
    lab = fly(q("SELECT * FROM Mob WHERE Region=245 AND Name='drakoran guardian'"),
              "client model 2274 is 'Labyrinth - Flying Undead Drakoran'; spawns hang 600-4,400 over the shaft floor (DR-431)")
    lab_opt = fly(q("SELECT * FROM Mob WHERE Region=245 AND (Name='ambient chaosian' OR Name='ambient succubus' OR (Name='succubus' AND Model=644 AND Z>24300 AND X>65000))"),
                  "hovers ~1,000 over the floor at the chaosian ledge (no surface at its height); models 605 Winged Demon / 2151 Red Demon / 644 Succubus (DR-431, optional)")
    # DR-622 Atlantis harpies, owner pick 2026-12-05 ("both"): the atlantis-1204 DR-540 plans drop every harpy that has
    # a walkable floor under it (make_atlantis_spawn_edits.py covers every harpy family). Every harpy still off the
    # mesh after them hangs beside/over a spire or crag with no floor within reach: FLYING. Built as the exact
    # complement of those two plans, so no row is in both.
    sys.path.insert(0, str(SRC / 'source/tools/world_editor'))
    import audit
    world = audit.World(con, INSTALLED)
    keys = set()
    atl_dir = SRC.parent / 'atlantis-1204/source/tools/world_editor/pending-fixes'
    for f in ('atlantis-spawns-2026-12-04.edits.json', 'atlantis-spawns-2026-12-04-big.edits.json'):
        assert (atl_dir / f).is_file(), f'needs the atlantis-1204 worktree for the DR-540 keys: {atl_dir / f}'
        keys |= {str(e['key']) for e in json.loads((atl_dir / f).read_text())}
    harp = []
    for r in q("SELECT * FROM Mob WHERE Region IN (30,73,130) AND Name LIKE '%harpy' ORDER BY Name, X, Y, Region"):
        if (r['Flags'] or 0) & (audit.FLYING | audit.SWIMMING | audit.STATUE) or str(r['Mob_ID']) in keys:
            continue
        zone = world.zone(r['Region'], r['X'], r['Y'])
        if audit.water_spawn(r['Region'], zone, r['X'], r['Y'], r['Z']):
            continue
        status, _ = world.classify(r['Region'], r['X'], r['Y'], r['Z'])
        if status in ('floating', 'no floor'):
            harp.append(r)
        elif status != 'ok':
            print('HARPY LEFT', status, r['Name'], r['Region'], r['X'], r['Y'], r['Z'])
    harp_opt = fly(harp, "Atlantis harpy off the mesh with no floor within reach (the DR-540 plans drop the harpies that have one): hangs beside/over a harpy spire or crag; FLYING (DR-622, owner pick 2026-12-05)")
    out = Path(out)
    (out / 'navmesh-ext-labyrinth-flying-2026-12-04.edits.json').write_text(json.dumps(lab, indent=1))
    (out / 'navmesh-ext-labyrinth-flying-optional-2026-12-04.edits.json').write_text(json.dumps(lab_opt, indent=1))
    (out / 'navmesh-ext-harpies-flying-optional-2026-12-04.edits.json').write_text(json.dumps(harp_opt, indent=1))
    print(len(lab), 'labyrinth flyers;', len(lab_opt), 'optional labyrinth flyers;', len(harp_opt), 'Atlantis harpy flyers (no floor)')
    (out / 'navmesh-ext-aerus-2026-12-04.edits.json').write_text(json.dumps(aerus, indent=1))
    (out / 'navmesh-ext-atlantis-2026-12-04.edits.json').write_text(json.dumps(atl, indent=1))
    print(len(aerus), 'aerus edits;', len(atl), 'atlantis edits')

if __name__ == '__main__':
    main(sys.argv[1] if len(sys.argv) > 1 else Path(__file__).parent)
