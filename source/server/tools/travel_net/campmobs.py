#!/usr/bin/env python3
"""campmobs.py <world.sqlite> <unreached.tsv> <out.tsv> - the monsters around each unreached camp, for the repair step."""
import math
import sqlite3
import sys

RANGE = 1500  # about how far a bot reaches from where it stands

world, unreached, out = sys.argv[1:4]
con = sqlite3.connect(f"file:{world}?mode=ro", uri=True)
region = dict(con.execute("SELECT ZoneID, RegionID FROM Zones"))
with open(out, "w") as report:
    for line in open(unreached):
        zone, x, y, z = line.split("\t")[:4]
        camp = (int(x), int(y), int(z))
        rows = con.execute("SELECT X, Y, Z FROM Mob WHERE Region = ? AND Realm = 0 AND X BETWEEN ? AND ? AND Y BETWEEN ? AND ?",
                           (region[int(zone)], camp[0] - RANGE, camp[0] + RANGE, camp[1] - RANGE, camp[1] + RANGE))
        for mob in rows:
            if math.dist(mob, camp) <= RANGE:
                report.write("\t".join(map(str, (zone, x, y, z, *mob))) + "\n")
