r"""DR-530: fill an empty Catacombs adventure wing with spawns (owner 2026-11-23: build them).

No source has these wings' spawn positions; Allakhazam lists which monsters lived there and their levels. This places
those monsters on the wing's own navmesh:
  * floor points every 192 units over the zone, kept when a full Detour path joins them to the entrance (the wing's
    ZonePoint target), spaced at least SPACING apart;
  * points ordered by walking distance from the entrance; the listed monsters, by level, fill them from the door
    inwards (low levels first), each monster on several points;
  * the named boss(es) with no world template stand at the farthest points;
  * every spawn copies a real spawn row of the same monster (any region; its NpcTemplate sets the stats) or, failing
    that, its NpcTemplate; a boss copies the strongest listed monster's row with its own name, level and 1.25x size,
    and no template (a template would overwrite the name).
Read-only on the world and reference DB; writes dr530-wing-<region>-2026-11-23.edits.json and a report next to itself.

    python -I make_wing_spawns_edits.py <world.db> <reference.sqlite3> <zone.nav> <region> "<zone name>" x,y,z [per_monster]
"""
import json, math, os, random, re, sqlite3, sys, uuid
from pathlib import Path

sys.argv_saved = list(sys.argv)
HERE = Path(__file__).resolve().parent
PROBE = Path(r"C:\Users\natex\Desktop\DAoC Offline\Source\artifacts\atlantis-navmesh")
sys.path.insert(0, str(PROBE))
db, ref, nav, region, zone_name, entrance = sys.argv[1:7]
per_monster = int(sys.argv[7]) if len(sys.argv) > 7 else 4
region = int(region)
ex, ey, ez = (float(v) for v in entrance.split(','))
sys.argv = ['x']
import detour_probe as dp  # noqa: E402

SPACING = 420
STEP = 192
random.seed(region)

world = sqlite3.connect(f'file:{db}?mode=ro', uri=True)
world.row_factory = sqlite3.Row
reference = sqlite3.connect(f'file:{ref}?mode=ro', uri=True)
TAG = os.environ.get('DR530_DATE', '2026-11-23')  # output file date; 2026-12-04 run: the 7 wings with no zone list
# Quest characters Allakhazam lists as Humanoid (Felena's Sorrow quest: talk to the toad, then Felena): not monsters.
QUEST_NPCS = {'felena', 'cursed toad', 'bowyn', "marik's forge"}  # Marik's Forge: the forge object


def zone_list(name):
    """Allakhazam's monsters for a wing. The zone page list (src_zam_zone_mobs) first; Allakhazam names some wings without
    their leading 'The' (Ritual Hall, Shaman's Inner Sanctum). Failing that, the monster pages' own zone lists
    (src_zam_mob_zones) with each monster's level range from its page (2026-12-04: the 7 wings the 11-23 run left out)."""
    names = [name] + ([name[4:]] if name.lower().startswith('the ') else [])
    for n in names:
        rows = reference.execute("SELECT name, level_min, level_max, type FROM src_zam_zone_mobs WHERE lower(zone)=lower(?) "
                                 "ORDER BY level_min, name", (n,)).fetchall()
        if rows:
            return rows
    for n in names:
        rows = reference.execute("SELECT z.mob, m.level_min, m.level_max, m.type FROM src_zam_mob_zones z "
                                 "JOIN src_zam_mobs m ON m.mob_id = z.mob_id WHERE lower(z.zone)=lower(?) AND m.level_min > 0 "
                                 "ORDER BY m.level_min, z.mob", (n,)).fetchall()
        if rows:
            return rows
    return []


listed = zone_list(zone_name)
# Allakhazam marks the realm copies of Labyrinth/Forge monsters 'Name (Mid)'; in game they are plain 'Name'.
_seen, _clean = set(), []
for _n, _lo, _hi, _k in listed:
    _n = re.sub(r'\s*\((?:Alb|Mid|Hib)\)$', '', _n)
    if _n.lower() not in _seen:
        _seen.add(_n.lower()); _clean.append((_n, _lo, _hi, _k))
listed = _clean
assert listed, f"Allakhazam lists no monsters for {zone_name}"
assert not world.execute("SELECT count(*) FROM Mob WHERE Region=?", (region,)).fetchone()[0], "region already has spawns"

mesh = dp.load(str(nav))
q = dp.query(mesh)
st, start = dp.closest(q, (ex, ey, ez), (200, 200, 400))
assert start, "entrance is not on the mesh"

# floor points, reachable from the entrance, with walking distance
cells = {}
for gx in range(0, 65536, STEP):
    for gy in range(0, 65536, STEP):
        s, f = dp.closest(q, (gx, gy, ez), (STEP / 2, STEP / 2, 4000))
        if f:
            cells[(int(f[0] // 96), int(f[1] // 96), int(f[2] // 128))] = f
points = []
for f in cells.values():
    s, nodes = dp.path(q, start, f)
    if (s & dp.SUCCESS) and not (s & dp.PARTIAL) and nodes:
        points.append((sum(math.dist(nodes[i], nodes[i + 1]) for i in range(len(nodes) - 1)), f))
points.sort()
spots = []
for d, f in points:
    if d < 300:
        continue  # leave the entrance clear
    if all(math.dist(f[:2], g[:2]) >= SPACING or abs(f[2] - g[2]) > 200 for _, g in spots):
        spots.append((d, f))


def source_row(name):
    row = world.execute("SELECT * FROM Mob WHERE lower(Name)=lower(?) AND NPCTemplateID>0 ORDER BY Region LIMIT 1", (name,)).fetchone()
    if row:
        return dict(row)
    t = world.execute("SELECT * FROM NpcTemplate WHERE lower(Name)=lower(?) LIMIT 1", (name,)).fetchone()
    if not t:
        return None
    base = dict(world.execute("SELECT * FROM Mob WHERE NPCTemplateID>0 AND Realm=0 LIMIT 1").fetchone())
    model = str(t['Model']).split(';')[0].split('-')[0]
    size = str(t['Size']).split('-')[0] if t['Size'] else '50'
    base.update(Name=name, NPCTemplateID=t['TemplateId'], Model=int(model), Size=int(size), Level=0,
                Race=t['Race'], BodyType=t['BodyType'], AggroLevel=t['AggroLevel'], AggroRange=t['AggroRange'])
    return base


def related_row(name):
    """A listed monster with no world row of its own: the world monster whose name is a word-run inside it
    ("Young Draugr Hound" -> "draugr hound"), longest first."""
    words = name.lower().replace("'s", "").split()
    for size in range(len(words) - 1, 0, -1):
        for start in range(len(words) - size + 1):
            part = ' '.join(words[start:start + size])
            if len(part) < 5: continue
            row = source_row(part)
            if row:
                return row
    return None


regular, unsourced, missing = [], [], []
for name, lo, hi, kind in listed:
    if kind == 'NPC' or (TAG != '2026-11-23' and name.lower() in QUEST_NPCS):
        continue  # quest or reward characters (Bowyn in Felena's Sorrow), not monsters
    row = source_row(name)
    if row:
        regular.append((name, lo, hi, row))
        continue
    row = related_row(name)
    if row:
        row = dict(row, NPCTemplateID=0, Name=name)  # its own name, the related monster's look; level set below
        regular.append((name, lo, hi, row))
    else:
        unsourced.append((name, lo, hi))
# Bosses (at most two): unsourced names that read as a named character first (one word, "X the Y", a title, a
# possessive), then the higher listed level. The rest stay unplaced and are reported.
TITLES = {'overseer', 'advisor', 'beastmaster', 'gladiator', 'tesserarius', 'high', 'lord', 'lady', 'king', 'queen',
          'captain', 'warden', 'chief', 'chieftain', 'master', 'forgemaster', 'hammerer', 'arch'}


def named(n):
    w = n.split()
    return len(w) == 1 or ' the ' in n.lower() or w[0].lower() in TITLES or "'s " in n


ranked = sorted(unsourced, key=lambda u: (not named(u[0]), -u[1]))
bosses = [u for u in ranked[:2] if named(u[0])] or (ranked[:1] if TAG == '2026-11-23' else
     # 12-04: a plain unsourced monster is the boss only if it outlevels every listed monster (Matlal Grymherre)
     [u for u in ranked[:1] if u[1] > max((r[2] for r in regular), default=0)])
missing = [u[0] for u in unsourced if u not in bosses]
# 12-04: a named character that has a world row of its own (High Shaman Arteg, Master Summoner Jhall) stands once, at the
# far end with the bosses, as its own row, instead of four times in the level bands.
named_rows = [r for r in regular if named(r[0]) and len(r[0].split()) > 1] if TAG != '2026-11-23' else []
regular = [r for r in regular if r not in named_rows]
need = len(regular) * per_monster
n_end = len(bosses) + len(named_rows)
boss_spots = spots[-n_end:] if n_end else []
field = spots[:len(spots) - len(boss_spots)]
if len(field) > need:  # spread evenly over the wing
    field = [field[int(i * len(field) / need)] for i in range(need)]

edits, report = [], []
mob_cols = [c[1] for c in world.execute("PRAGMA table_info(Mob)")]


def mob(row, name, level, x, y, z, size=None, template=None):
    r = {k: row[k] for k in mob_cols if k in row and k not in ('LastTimeRowUpdated',)}
    r.update(Name=name, Region=region, X=int(x), Y=int(y), Z=int(round(z)), Heading=random.randrange(4096), Level=level,
             PackageID=f'dr530-wing-{region}', RoamingRange=-1, PathID=None)
    if size: r['Size'] = size
    if template is not None: r['NPCTemplateID'] = template
    r['Mob_ID'] = str(uuid.uuid5(uuid.NAMESPACE_URL, f'dr530/{region}/{name}/{int(x)}/{int(y)}/{int(z)}'))
    return r


for i, (d, f) in enumerate(field):
    band = min(len(regular) - 1, int(i * len(regular) / max(1, len(field))))
    name, lo, hi, row = regular[band]
    level = 0 if (row.get('NPCTemplateID') or 0) > 0 and row.get('Level', 0) == 0 else random.randint(lo, max(lo, hi))
    edits.append({"table": "Mob", "insert": mob(row, name, level, *f)})
    report.append({"name": name, "at": [int(v) for v in f], "walk": int(d)})
strongest = max(regular + named_rows, key=lambda r: r[2])[3] if regular or named_rows else None
for (name, lo, hi, row), (d, f) in zip(named_rows, boss_spots[len(bosses):]):
    level = 0 if (row.get('NPCTemplateID') or 0) > 0 and row.get('Level', 0) == 0 else hi
    edits.append({"table": "Mob", "insert": mob(row, name, level, *f)})
    report.append({"name": name, "named": True, "at": [int(v) for v in f], "walk": int(d)})
for (name, lo, hi), (d, f) in zip(bosses, boss_spots):
    size = int(min(255, (strongest.get('Size') or 50) * 1.25))
    edits.append({"table": "Mob", "insert": mob(strongest, name, lo, *f, size=size, template=0)})
    report.append({"name": name, "boss": True, "level": lo, "at": [int(v) for v in f], "walk": int(d)})

out = HERE / f"dr530-wing-{region}-{TAG}.edits.json"
out.write_text(json.dumps(edits, indent=1) + "\n", encoding="utf-8")
(HERE / f"dr530-wing-{region}-{TAG}.report.json").write_text(json.dumps(
    {"zone": zone_name, "floor_points": len(points), "spots": len(spots), "spawns": len(edits), "bosses": [b[0] for b in bosses] + [r[0] for r in named_rows],
     "unplaced": missing, "deepest_walk": int(spots[-1][0]) if spots else 0, "spawn_list": report}, indent=1) + "\n", encoding="utf-8")
print(f"{zone_name}: {len(points)} reachable floor points, {len(spots)} spaced spots, {len(edits)} spawns "
      f"({len(regular)} monsters x up to {per_monster}, bosses {[b[0] for b in bosses] + [r[0] for r in named_rows]}, unplaced {missing}) -> {out.name}")
