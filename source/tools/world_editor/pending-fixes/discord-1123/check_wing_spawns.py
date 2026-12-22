# Light spawn check: one navmesh at a time. For each new spawn: nearest floor within 64 units horizontally,
# height difference to it, and a full Detour path from the wing entrance (landing point).
import json, sys, math
sys.path.insert(0, r"C:\Users\natex\Desktop\DAoC Offline\Source\artifacts\atlantis-navmesh"); sys.argv=['x']
import detour_probe as dp
B=r"C:/Users/natex/Desktop/DAoC Offline/Source/.claude/worktrees/wings-1204/source/tools/world_editor/pending-fixes/discord-1123/"
NAV=r"C:/Users/natex/Desktop/DAoC Offline/Source/artifacts/wing-navmesh-2026-12-04/"
edits=json.load(open(B+'dr530-wings8-2026-12-04.edits.json'))+json.load(open(B+'dr530-morewings-2026-12-04.edits.json'))
land={}
for e in edits:
    if e['table']=='ZonePoint':
        v=e.get('insert') or e.get('set'); land[v.get('TargetRegion',389)]=(v['TargetX'],v['TargetY'],v['TargetZ'])
import sqlite3
w=sqlite3.connect("file:C:/Users/natex/Desktop/DAoC Offline/Source/artifacts/modern-client-test/runtime/data/opendaoc.sqlite3.db?mode=ro",uri=True)
regions=sorted({e['insert']['Region'] for e in edits if e['table']=='Mob'})
tot=[0,0,0,0]
for r in regions:
    if r not in land:
        land[r]=w.execute('select TargetX,TargetY,TargetZ from ZonePoint where TargetRegion=? order by Realm limit 1',(r,)).fetchone()
    q=dp.query(dp.load(NAV+f"zone{r}.nav"))
    s,ent=dp.closest(q,land[r],(64,64,200))
    n=off=hi=unreach=0
    for e in edits:
        if e['table']!='Mob' or e['insert']['Region']!=r: continue
        m=e['insert']; n+=1
        s,f=dp.closest(q,(m['X'],m['Y'],m['Z']),(64,64,300))
        if not f: off+=1; continue
        if abs(m['Z']-f[2])>40: hi+=1
        s2,nodes=dp.path(q,ent,f)
        if not ((s2&dp.SUCCESS) and not (s2&dp.PARTIAL)): unreach+=1
    print(f"{r}: {n} spawns, landing on floor {bool(ent)}, off floor {off}, >40 above/below {hi}, unreachable from landing {unreach}")
    for i,v in enumerate((n,off,hi,unreach)): tot[i]+=v
print('total', tot)
