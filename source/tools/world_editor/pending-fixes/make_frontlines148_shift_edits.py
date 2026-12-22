"""Write frontlines148-shift-2026-11-14.edits.json: move every Mob in region 148 (The Frontlines, Midgard Catacombs)
8192 units west (one zone width).

Why: the spawns sit one zone too far east of the 1.130 client's layout. Against the zone148 navmesh built with the
BuildNav SkyCity winding fix (artifacts/skycity-navmesh-2026-11-14), 175 of 792 spawns stand on the floor as they are
and 778 after X - 8192 (within 32 across / 64 up-down; a grid search of X -8400..-7600, Y -400..400 peaks here).
The zone-in points (ZonePoint 230, 233) already match the client and are not moved. Region 148 has no WorldObject,
Door, BindPoint or patrol path rows.

Usage: make_frontlines148_shift_edits.py <world.db>   (opens it read-only)
"""
import json
import os
import sqlite3
import sys

SHIFT = -8192
db = sys.argv[1]
con = sqlite3.connect(f"file:{db}?mode=ro", uri=True)
rows = con.execute("SELECT Mob_ID, X FROM Mob WHERE Region=148 ORDER BY Mob_ID").fetchall()
edits = [{"table": "Mob", "key": mid, "set": {"X": x + SHIFT}} for mid, x in rows]
out = os.path.join(os.path.dirname(os.path.abspath(__file__)), "frontlines148-shift-2026-11-14.edits.json")
with open(out, "w", encoding="utf-8") as f:
    json.dump(edits, f, indent=1)
print(f"{len(edits)} Mob rows -> {out}")
