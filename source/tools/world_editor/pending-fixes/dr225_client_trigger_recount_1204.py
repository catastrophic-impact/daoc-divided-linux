import sqlite3, json, collections
DO='C:/Users/natex/Desktop/DAoC Offline/'
r=sqlite3.connect(f'file:{DO}Research/Reference/reference.sqlite3?mode=ro',uri=True)
w=sqlite3.connect(f'file:{DO}Source/artifacts/modern-client-test/runtime/data/opendaoc.sqlite3.db?mode=ro',uri=True)
# trigger list: same folder rule as client_layer
sec={}
for zid,folder in r.execute("select zone_id,folder from src_c130_sectors"):
    rank={'frontiers/zones':0,'zones':1}.get(folder,2)
    if zid not in sec or rank<sec[zid][0]: sec[zid]=(rank,folder)
zones={z:(reg,name,ox,oy) for z,reg,name,ox,oy in r.execute("select zone_id,region_id,name,offset_x,offset_y from src_c130_zones")}
regname={a:b for a,b in r.execute("select region_id,name from src_c130_regions")}
trig=collections.defaultdict(list)
allfolders=collections.defaultdict(set)
for folder,zid,jid,name,x1,y1,x2,y2,z1,z2,pid,extra in r.execute("select * from src_c130_zonejumps"):
    if pid is None or (x1==0 and y1==0 and x2==0 and y2==0): continue
    allfolders[(pid,zid)].add(folder)
    if zid not in sec or sec[zid][1]!=folder: continue
    reg,zn,ox,oy=zones.get(zid,(None,None,0,0))
    trig[(int(pid),reg)].append(dict(zone=zid,zname=zn,name=name,gx=ox*8192+(x1+x2)/2,gy=oy*8192+(y1+y2)/2,z1=z1,z2=z2,folder=folder))
zp=collections.defaultdict(list)
for row in w.execute("select Id,IFNULL(Realm,0),SourceRegion,SourceX,SourceY,TargetRegion,TargetX,TargetY,TargetZ,TargetHeading,ClassType from ZonePoint"):
    zp[row[0]].append(row)
spawns=collections.Counter(dict(w.execute("select Region,count(*) from Mob group by Region").fetchall()))
ourreg={a:b for a,b in w.execute("select RegionID,Description from Regions")}
out=[]
for (pid,reg),ts in sorted(trig.items()):
    rows=zp.get(pid,[])
    t=ts[0]
    out.append(dict(pid=pid,region=reg,regname=regname.get(reg),ourreg=ourreg.get(reg),zone=t['zone'],zname=t['zname'],name=t['name'],gx=int(t['gx']),gy=int(t['gy']),z1=t['z1'],z2=t['z2'],folder=t['folder'],
      rows=[list(x) for x in rows], realms_have=sorted({x[1] for x in rows}), same_src=[x[1] for x in rows if x[2]==reg]))
json.dump(out,open('triggers.json','w'),indent=0)
json.dump({str(k):v for k,v in spawns.items()},open('spawns.json','w'))
print(len(out),'(pid,region) triggers')
miss=[o for o in out if not o['rows']]
print('no row any realm:',len(miss),'distinct ids',len({o['pid'] for o in miss}))
part=[o for o in out if o['rows'] and not {0}&set(o['realms_have']) and set(o['realms_have'])!={1,2,3}]
print('some realms only:',len(part))
other=[o for o in out if o['rows'] and not o['same_src']]
print('rows but source region differs:',len(other))
