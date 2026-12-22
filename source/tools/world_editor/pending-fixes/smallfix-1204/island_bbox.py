import sys
sys.path.insert(0, sys.argv[2])
from navcomp import NavAreas
m = NavAreas(f"{sys.argv[1]}/zone{int(sys.argv[3]):03d}.nav")
x, y, z = map(float, sys.argv[4].split(","))
i = m.locate(x, y, z, tolerance=128)
r = m.root[i]
ps = [p for k, p in enumerate(m.polys) if m.root[k] == r]
bb = [min(p[2][0] for p in ps), min(p[2][1] for p in ps), max(p[2][2] for p in ps), max(p[2][3] for p in ps), min(p[2][4] for p in ps), max(p[2][5] for p in ps)]
print("polys", len(ps), "area", int(m.area[r]), "bbox x %.0f-%.0f y %.0f-%.0f z %.0f-%.0f" % (bb[0], bb[2], bb[1], bb[3], bb[4], bb[5]))
print("tiles", sorted({p[0] for p in ps})[:20])
