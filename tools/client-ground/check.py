"""Navmesh floor vs the client's ground, per zone (read-only). Run from the repo root: python3 -I tools/client-ground/check.py <zone ids...>
Needs a built dist/ (Detour.so, navmesh/, data/) and the Bottles client; see docs/BOT-CLIENT-GROUND.md."""
import sys,ctypes,struct,sqlite3,subprocess,statistics as st,re
sys.path.insert(0,'tools/asset-tool'); import archive
C='/home/deck/.var/app/com.usebottles.bottles/data/bottles/bottles/dad_daoc/drive_c/Program Files (x86)/Electronic Arts/Dark Age of Camelot/zones'
def pcx(data):
    x0,y0,x1,y1=struct.unpack('<4H',data[4:12]);h=y1-y0+1;bpl=struct.unpack('<H',data[66:68])[0];out=bytearray();i=128;need=bpl*h
    while len(out)<need:
        b=data[i];i+=1
        if b>=0xC0: out+=bytes([data[i]])*(b&0x3F);i+=1
        else: out.append(b)
    return x1-x0+1,bpl,bytes(out)
lib=ctypes.CDLL('dist/daoc-divided/bin/lib/Detour.so')
lib.LoadNavMesh.argtypes=[ctypes.c_char_p,ctypes.POINTER(ctypes.c_void_p)];lib.LoadNavMesh.restype=ctypes.c_bool
lib.CreateNavMeshQuery.argtypes=[ctypes.c_void_p,ctypes.POINTER(ctypes.c_void_p)];lib.CreateNavMeshQuery.restype=ctypes.c_bool
lib.FindClosestPoint.argtypes=[ctypes.c_void_p]+[ctypes.c_void_p]*4;lib.FindClosestPoint.restype=ctypes.c_uint32
db=sqlite3.connect('file:dist/daoc-divided/data/opendaoc.sqlite3.db?mode=ro',uri=True)
F=(ctypes.c_uint16*2)(5,0x10)
def pct(v,p): v=sorted(v);return v[int(len(v)*p)]
for z in map(int,sys.argv[1:]):
    name,ox,oy,wd=db.execute('select Name,OffsetX,OffsetY,Width from Zones where ZoneID=?',(z,)).fetchone()
    raw=subprocess.run(['flatpak-spawn','--host','sh','-c',f'cat "{C}/zone{z:03d}/dat{z:03d}.mpk" || cat "{C}/ZONE{z:03d}/dat{z:03d}.mpk"'],capture_output=True).stdout
    _,ent=archive.read(raw);d={e.name.lower():e.data for e in ent}
    sec=d['sector.dat'].decode('latin1');sc=int(re.search(r'scalefactor=(\d+)',sec).group(1));of=int(re.search(r'offsetfactor=(\d+)',sec).group(1))
    w,tb,Tm=pcx(d['terrain.pcx']);_,ob,Om=pcx(d['offset.pcx'])
    m=ctypes.c_void_p();q=ctypes.c_void_p();lib.LoadNavMesh(f'dist/daoc-divided/navmesh/zone{z:03d}.nav'.encode(),ctypes.byref(m));lib.CreateNavMeshQuery(m,ctypes.byref(q))
    OX,OY=ox*8192,oy*8192;cell=wd*8192//w;diffs=[]
    for gy in range(1,w-1,5):
        for gx in range(1,w-1,5):
            h=sc*Tm[gy*tb+gx]+of*Om[gy*ob+gx];x=OX+gx*cell;y=OY+gy*cell
            c=(ctypes.c_float*3)(x/32,h/32,y/32);e=(ctypes.c_float*3)(2,4,2);o=(ctypes.c_float*3)()
            if lib.FindClosestPoint(q,c,e,F,o)&0x40000000 and abs(o[0]*32-x)<8 and abs(o[2]*32-y)<8: diffs.append(o[1]*32-h)
    if len(diffs)<20: print(z,name,'too few',len(diffs));continue
    print(f'zone {z:3} {name:24} n={len(diffs):4} median={st.median(diffs):5.1f} p10={pct(diffs,.1):5.1f} p90={pct(diffs,.9):5.1f} scale={sc}/{of}')
