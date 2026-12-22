"""Writes the World Workshop edits that put Atlantis land spawns back on the navmesh (DR-540, follows DR-441).

    python make_atlantis_spawn_edits.py <opendaoc.sqlite3.db> <server navmesh folder> <out.edits.json>

Writes two files: <out>.edits.json holds the small moves (Z only, at most BIG_DROP), <out>-big.edits.json the moves
over BIG_DROP or with a sideways nudge (mostly harpies on crags and siam-he devotees), so the owner can take the
safe part alone.

The 2026-11-25 and 11-29 overnight runs logged tens of thousands of NoPathFound chase failures for a few Atlantis
monster families (okypete/frightening harpies, desert scorpions, bolos statues, dust devils, sobekite khu ragers and
others). RunTelemetry's mob-path-failures events name the spawn point (to 100 units): every one of them is a spawn
that stands 100-500 units ABOVE the navmesh (World Workshop audit: "floating"), the same spot in all three realm
copies (regions 30 Albion, 73 Midgard, 130 Hibernia share X/Y/Z). A mob that starts off the mesh cannot path to its
target, so it stands still when pulled. None of them has the FLYING flag (Pathfinder.ShouldPath already skips
flying and swimming mobs, so a flyer never logs NoPathFound); harpies here are ground mobs.

The fix is DR-441's: put each spawn on the floor under it.

  floor   the navmesh straight below (within MAX_DROP) is a real walkable area (at least MIN_AREA): change Z only
  nudge   no usable floor straight below: move to the nearest point of a real area within MAX_MOVE, at the height
          found there (searching MAX_DROP down), the same way as DR-431's Labyrinth nudges
  leave   nothing within reach: listed, not changed

Every Mob row of the FAMILIES in REGIONS is checked, not only the ones the telemetry named, so all three realms get the
same fix. Rows already on the mesh, flying/swimming/statue rows and Atlantis water spawns are not touched. The
script is safe to run again: it only reads where each row is now.
"""
import json, math, sqlite3, sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import audit  # noqa: E402  World Workshop's navmesh audit

REGIONS = (30, 73, 130)  # Atlantis: Albion, Midgard, Hibernia copies of the same land
FAMILIES = (
    # DR-540 (overnight 2026-11-25)
    'okypete harpy', 'frightening harpy', 'harpy', 'desert scorpion', 'bolos statue', 'dust devil', 'sobekite khu rager',
    # the other land families with 50+ NoPathFound on 2026-11-29 (riverside crocodiles are DR-441's open river half)
    'gorgon maiden', 'windsurge janni', 'sobekite hulk', 'giant scorpion', 'blazing scarab', 'setian',
    'securas crocodile', 'icaculus', 'siam-he devotee', 'Yefeu',
    # owner pick 2026-12-05 ("both"): every Atlantis harpy family. Harpies with a floor under them drop to it (here);
    # the ones with no floor within reach are left, and navmesh's harpies-flying plan makes exactly those FLYING.
    'aello harpy', 'aerdarge harpy', 'amentia harpy', 'frustrated harpy', 'guardian harpy', 'nesting harpy',
    'odisse harpy', 'podarge harpy',
)
MAX_DROP = 800     # furthest a spawn is lowered (DR-441 went to 774)
MAX_RISE = 200     # furthest a sunk spawn is raised
MAX_MOVE = 160     # furthest a spawn may move sideways for a nudge
BIG_DROP = 400     # a larger change goes to the -big file
MIN_AREA = 250_000  # smallest connected walkable area (square units) a spawn may be put on: no mesh crumbs


def main(db_path, navmesh, out_path):
    con = sqlite3.connect(Path(db_path).resolve().as_uri() + '?mode=ro', uri=True)
    con.row_factory = sqlite3.Row
    world = audit.World(con, Path(navmesh))

    def floor_near(mesh, x, y, z, down, up):
        """(height, area size) of the walkable polygon at (x, y) between z-down and z+up nearest to z, or None."""
        best = None
        for tol in (64, 128, 256, 512, max(down, up)):
            p = mesh.locate(x, y, z, tolerance=tol)
            if p is None:
                continue
            h = mesh.height(p, x, y)
            if -down <= h - z <= up and mesh.area[mesh.root[p]] >= MIN_AREA:
                best = (h, mesh.area[mesh.root[p]])
                break
        if best is None:  # the nearest polygon may be a crumb or above: look below in steps
            for dz in range(64, down + 1, 64):
                p = mesh.locate(x, y, z - dz, tolerance=64)
                if p is not None and mesh.area[mesh.root[p]] >= MIN_AREA:
                    h = mesh.height(p, x, y)
                    if -down <= h - z <= up:
                        return h, mesh.area[mesh.root[p]]
        return best

    def nudge(mesh, x, y, z):
        for r in range(8, MAX_MOVE + 1, 8):
            hits = []
            for k in range(48):
                a = k * math.pi / 24
                px, py = round(x + r * math.cos(a)), round(y + r * math.sin(a))
                f = floor_near(mesh, px, py, z, MAX_DROP, 64)
                if f is not None:
                    hits.append((abs(f[0] - z), px, py, math.ceil(f[0])))
            if hits:
                return min(hits)[1:]
        return None

    names = ','.join('?' * len(FAMILIES))
    rows = con.execute(f'SELECT Mob_ID, Name, Region, X, Y, Z, Flags FROM Mob WHERE Region IN ({",".join(map(str, REGIONS))}) '
                       f'AND Name IN ({names}) ORDER BY Name, X, Y, Region', FAMILIES).fetchall()
    edits, left, counts = [], [], {}
    for r in rows:
        key, name, reg, x, y, z = r['Mob_ID'], r['Name'], r['Region'], r['X'], r['Y'], r['Z']
        if r['Flags'] & (audit.FLYING | audit.SWIMMING | audit.STATUE):
            continue
        zone = world.zone(reg, x, y)
        if audit.water_spawn(reg, zone, x, y, z):
            continue
        status, _ = world.classify(reg, x, y, z)
        if status not in ('floating', 'underground'):
            if status != 'ok':
                left.append(f'{name} [{key}] r{reg} ({x},{y},{z}): {status}')
            continue
        mesh = world.mesh(zone)
        down, up = (MAX_DROP, 0) if status == 'floating' else (0, MAX_RISE)
        f = floor_near(mesh, x, y, z, down, up)
        if f is not None:
            to, mode = (x, y, math.ceil(f[0])), 'floor'
        else:
            to, mode = (nudge(mesh, x, y, z) if status == 'floating' else None), 'nudge'
        if to is None or world.classify(reg, *to)[0] != 'ok':
            left.append(f'{name} [{key}] r{reg} ({x},{y},{z}): {status}, no real floor within reach')
            continue
        change = {c: v for c, v, old in zip(('X', 'Y', 'Z'), to, (x, y, z)) if v != old}
        moved = round(math.dist((x, y), to[:2]))
        edits.append({'table': 'Mob', 'key': key, 'set': change,
                      'why': f'{name} r{reg} {status}: ({x},{y},{z}) -> {to}, {mode}, {moved} sideways, '
                             f'{to[2] - z:+d} up (DR-540, Atlantis spawns off the navmesh)', '_dz': to[2] - z})
        counts[(name, mode)] = counts.get((name, mode), 0) + 1
        print(f'{name:<20} r{reg:<3} {key:<18} {mode:<5} ({x},{y},{z}) -> {to}  {moved} sideways, {to[2] - z:+d} up')
    small = [e for e in edits if set(e['set']) == {'Z'} and abs(e['_dz']) <= BIG_DROP]
    big = [e for e in edits if e not in small]
    big_path = out_path.replace('.edits.json', '-big.edits.json')
    for part, path in ((small, out_path), (big, big_path)):
        for e in part:
            e.pop('_dz', None)
        with open(path, 'w', encoding='utf-8') as fh:
            json.dump(part, fh, indent=1)
        print(len(part), 'edits ->', path)
    for (name, mode), n in sorted(counts.items()):
        print(f'  {n:>3} {name} ({mode})')
    print(len(left), 'left alone:')
    for s in left:
        print('  ', s)


if __name__ == '__main__':
    main(*sys.argv[1:])
