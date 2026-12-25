"""Stops and camps for the bot travel network, from data the game already has (read only).

Per zone: town teleporters and their arrival points, stable masters and horse-ride ends, zone-border
crossings (navmesh/seams.json), keeps, and camps (groups of monsters). Also lists the horse rides and
teleport arrivals, which the network uses as fixed links. UT_TravelNetworkBuild draws the paths.

python travelstops.py <db> <navdir> <out.json> <zone ids, comma separated> [camp-points.txt]

With a server's data/camp-points.txt the camps are the ones its bots can pick (for the zones it lists); without it,
camps are guessed from the database.
"""
import json, os, sqlite3, sys
from collections import defaultdict

CAMP_CELL = 1536      # monsters in one square of this size form one camp
CAMP_MINIMUM = 3
SEAM_RUN_GAP = 192    # border samples closer than this belong to one crossing


def main():
    db, navdir, out = sys.argv[1], sys.argv[2], sys.argv[3]
    wanted = [int(z) for z in sys.argv[4].split(",")]
    con = sqlite3.connect(f"file:{db}?mode=ro", uri=True)
    zones = {z: {"region": r, "x": x * 8192, "y": y * 8192, "w": w * 8192, "h": h * 8192}
             for z, r, x, y, w, h in con.execute("select ZoneID, RegionID, OffsetX, OffsetY, Width, Height from Zones")}

    def zone_of(region, x, y):
        for z, d in zones.items():
            if d["region"] == region and d["x"] <= x < d["x"] + d["w"] and d["y"] <= y < d["y"] + d["h"]:
                return z
        return None

    stops = defaultdict(list)

    def add(kind, name, region, x, y, z):
        zone = zone_of(region, x, y)
        if zone in wanted:
            stops[zone].append({"kind": kind, "name": name, "x": int(x), "y": int(y), "z": int(z)})

    for name, region, x, y, z in con.execute("select Name, Region, X, Y, Z from Mob where ClassType like '%LiveTeleporter' and Realm>0"):
        add("porter", name, region, x, y, z)
    for name, region, x, y, z in con.execute("select TeleportID, RegionID, X, Y, Z from Teleport where Type=''"):
        add("arrival", name, region, x, y, z)
    for name, region, x, y, z in con.execute("select Name, Region, X, Y, Z from Keep"):
        add("keep", name, region, x, y, z)

    rides = []
    query = """select m.Name, m.Region, m.X, m.Y, m.Z, p.PathID, p.RegionID from Mob m
        join MerchantItem mi on mi.ItemListID = m.ItemsListTemplateID
        join ItemTemplate i on i.Id_nb = mi.ItemTemplateID and i.Item_Type = 40
        join Path p on p.PathID = i.Id_nb where m.ClassType like '%StableMaster'"""
    for name, region, x, y, z, path, path_region in con.execute(query).fetchall():
        points = con.execute("select X, Y, Z from PathPoints where PathID=? order by Step", (path,)).fetchall()
        if len(points) < 2:
            continue
        end = points[-1]
        add("stable", name, region, x, y, z)
        add("ride-end", path, path_region, *end)
        if zone_of(region, x, y) in wanted or zone_of(path_region, end[0], end[1]) in wanted:
            rides.append({"path": path, "master": name, "from": [region, x, y, z], "to": [path_region, *end]})

    seam_file = os.path.join(navdir, "seams.json")
    if os.path.exists(seam_file):
        seams = json.load(open(seam_file))["regions"]
        for region, borders in seams.items():
            for border in borders:
                zone = border["from"]
                if zone not in wanted:
                    continue
                data = zones[zone]
                vertical, line = border["vertical"], border["border"]
                middle = data["x"] + data["w"] / 2 if vertical else data["y"] + data["h"] / 2
                inward = 48 if middle > line else -48
                runs = []
                for point in sorted(border["points"]):
                    last = runs[-1][-1] if runs else None
                    if last and point[0] - last[0] <= SEAM_RUN_GAP and point[3] == last[3]:
                        runs[-1].append(point)
                    else:
                        runs.append([point])
                for run in runs:
                    along, height = run[len(run) // 2][:2]
                    x, y = (line + inward, along) if vertical else (along, line + inward)
                    add("seam", f"to zone {border['to']}", int(region), x, y, height)

    # Ways into a zone that has no teleporter or border crossing (dungeons).
    for target, region, x, y, z in con.execute("select Id, TargetRegion, TargetX, TargetY, TargetZ from ZonePoint where TargetX>0"):
        add("entrance", f"zone point {target}", region, x, y, z)

    bot_camps = defaultdict(set)  # zone -> the walkable points of the camps the server's bots know
    if len(sys.argv) > 5:
        for line in open(sys.argv[5]):
            f = line.split()
            if len(f) == 8 and f[0] == "a" and int(f[1]) in wanted:
                bot_camps[int(f[1])].add(tuple(round(float(v)) for v in f[5:8]))
    for zone, points in bot_camps.items():
        for x, y, z in sorted(points):
            stops[zone].append({"kind": "camp", "name": "camp", "x": x, "y": y, "z": z})

    camps = defaultdict(list)
    for name, region, x, y, z in con.execute("select Name, Region, X, Y, Z from Mob where Realm=0 and Level>0"):
        camps[(region, x // CAMP_CELL, y // CAMP_CELL)].append((name, x, y, z))
    for (region, _, _), mobs in sorted(camps.items()):
        if len(mobs) < CAMP_MINIMUM:
            continue
        cx = sum(m[1] for m in mobs) / len(mobs)
        cy = sum(m[2] for m in mobs) / len(mobs)
        name, x, y, z = min(mobs, key=lambda m: (m[1] - cx) ** 2 + (m[2] - cy) ** 2)  # a real floor spot
        if zone_of(region, x, y) not in bot_camps:
            add("camp", name, region, x, y, z)

    result = {"version": 1, "rides": rides,
              "zones": {str(z): {**zones[z], "stops": stops[z]} for z in wanted}}
    with open(out, "w") as f:
        json.dump(result, f, separators=(",", ":"))
    for z in wanted:
        counts = defaultdict(int)
        for s in stops[z]:
            counts[s["kind"]] += 1
        print(f"zone {z}: {dict(counts)}")
    print(f"{len(rides)} horse rides -> {out}")


if __name__ == "__main__":
    main()
