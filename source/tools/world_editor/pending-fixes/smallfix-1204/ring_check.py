import math, sys
sys.path.insert(0, sys.argv[2])
from navcomp import NavAreas
m = NavAreas(f"{sys.argv[1]}/zone{int(sys.argv[3]):03d}.nav")
main = max(m.area.items(), key=lambda kv: kv[1])[0]
for spec in sys.argv[4:]:
    x, y, z = map(float, spec.split(","))
    res = []
    for r in (0, 190, 280, 400):
        for k in range(16 if r else 1):
            a = 2 * math.pi * k / 16
            px, py = x + r * math.cos(a), y + r * math.sin(a)
            i = m.locate(px, py, z, tolerance=160)
            res.append('M' if i is not None and m.root[i] == main else ('i' if i is not None else '.'))
    print(spec, ''.join(res))
