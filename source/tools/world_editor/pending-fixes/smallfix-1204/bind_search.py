import math, sys
sys.path.insert(0, sys.argv[2])
from navcomp import NavAreas
m = NavAreas(f"{sys.argv[1]}/zone{int(sys.argv[3]):03d}.nav")
main = max(m.area.items(), key=lambda kv: kv[1])[0]
cx, cy, cz, maxr = map(float, sys.argv[4].split(","))
best = []
for dx in range(-int(maxr), int(maxr) + 1, 64):
    for dy in range(-int(maxr), int(maxr) + 1, 64):
        if dx * dx + dy * dy > maxr * maxr: continue
        x, y = cx + dx, cy + dy
        for z in (cz, cz - 123, cz + 123):
            i = m.locate(x, y, z, tolerance=80)
            if i is None or m.root[i] != main: continue
            h = m.height(i, x, y)
            ok = 0
            for r in (190, 280):
                for k in range(16):
                    a = 2 * math.pi * k / 16
                    j = m.locate(x + r * math.cos(a), y + r * math.sin(a), h, tolerance=160)
                    ok += j is not None and m.root[j] == main
            best.append((ok, -int(math.hypot(dx, dy)), int(x), int(y), int(h)))
            break
best.sort(reverse=True)
print(best[:8])
