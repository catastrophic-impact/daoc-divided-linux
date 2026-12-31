#!/usr/bin/env python3
"""arrival_fixes.py <world db> - writes deploy/world-updates/fixes-1.json and lists it in ours.json (owner 2026-12-30).

Grove Augur's heal shows a Hibernian heal effect instead of the summon's, and no monster stands within 1500 of the
arrival point of the three champion dungeons. The database is only read.
"""
import hashlib
import json
import sqlite3
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
UPDATES = ROOT / "deploy" / "world-updates"
ARRIVALS = [(340, 32171, 40855), (341, 31745, 40999), (339, 33825, 40420)]  # Helgardh, Cruachan, Brimstone
RADIUS = 1500

db = sqlite3.connect(f"file:{sys.argv[1]}?mode=ro", uri=True)
columns = [r[1] for r in db.execute("PRAGMA table_info(Mob)")]
mobs = []
for region, x, y in ARRIVALS:
    # Realm 0 only: the realm NPCs at the entrance stay
    mobs += db.execute("SELECT * FROM Mob WHERE Region=? AND Realm=0 AND Name<>'Farbjodr' "
                       "AND Name<>'Farbjodr' "
                       "AND (X-?)*(X-?)+(Y-?)*(Y-?)<=?",
                       (region, x, x, y, y, RADIUS * RADIUS)).fetchall()
assert mobs
doc = {"NewTables": [], "NewColumns": [], "IgnoreColumns": ["LastTimeRowUpdated"], "Tables": [
    {"Table": "Spell", "Columns": ["SpellID", "ClientEffect"], "Key": ["SpellID"], "Insert": [], "Delete": [],
     "Update": [{"Old": [77798, 11326], "New": [77798, 4881], "Set": ["ClientEffect"]}]},
    {"Table": "Mob", "Columns": columns, "Key": ["Mob_ID"], "Insert": [], "Update": [], "Delete": [list(m) for m in mobs]}]}

data = json.dumps(doc, separators=(",", ":")).encode()
(UPDATES / "fixes-1.json").write_bytes(data)
index = json.loads((UPDATES / "ours.json").read_text())
index["Steps"] = [s for s in index["Steps"] if s["File"] != "fixes-1.json"] + [
    {"Version": "DDL-fixes-1", "File": "fixes-1.json", "Sha256": hashlib.sha256(data).hexdigest().upper()}]
(UPDATES / "ours.json").write_text(json.dumps(index, indent=1) + "\n")
print(len(mobs), "monsters removed")
