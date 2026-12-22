"""Light navmesh island check for landing spots (one zone mesh loaded at a time).
usage: landing_check.py <navmesh dir> <navcomp dir> <zone> <x,y,z,label> ...
For each spot: the polygon component it stands on, that component's area, the zone's largest component, and
(if the spot is on a small island) the nearest points on the main component within 3000 units.
"""
import math
import sys

navdir, compdir, zone = sys.argv[1], sys.argv[2], int(sys.argv[3])
sys.path.insert(0, compdir)
from navcomp import NavAreas

m = NavAreas(f"{navdir}/zone{zone:03d}.nav")
areas = sorted(m.area.items(), key=lambda kv: -kv[1])
main_root, main_area = areas[0]
print(f"zone {zone}: {len(m.polys)} polys, {len(areas)} components, main area {main_area:,.0f}, next {[int(a) for _, a in areas[1:4]]}")


def where(x, y, z, tol=128):
    i = m.locate(x, y, z, tolerance=tol)
    if i is None:
        return None, None, None
    return i, m.root[i], m.height(i, x, y)


for spec in sys.argv[4:]:
    x, y, z, label = spec.split(",", 3)
    x, y, z = float(x), float(y), float(z)
    i, root, h = where(x, y, z)
    if i is None:
        i, root, h = where(x, y, z, 600)
    if i is None:
        print(f"  {label} ({x:.0f},{y:.0f},{z:.0f}): NOT ON MESH")
    else:
        tag = "MAIN" if root == main_root else f"ISLAND area {m.area[root]:,.0f}"
        print(f"  {label} ({x:.0f},{y:.0f},{z:.0f}): poly {i} floor {h:.0f} -> {tag}")
        if root == main_root:
            continue
    # nearest main-component points on a 64-unit ring search
    found = []
    for r in range(64, 3001, 64):
        steps = max(8, int(2 * math.pi * r / 64))
        for k in range(steps):
            a = 2 * math.pi * k / steps
            px, py = x + r * math.cos(a), y + r * math.sin(a)
            for dz in (0, 150, -150, 300, -300):
                j, rr, hh = where(px, py, z + dz, 96)
                if j is not None and rr == main_root:
                    found.append((r, int(px), int(py), int(hh)))
                    break
        if len(found) >= 3:
            break
    print(f"    nearest main-mesh points: {found[:4]}")
