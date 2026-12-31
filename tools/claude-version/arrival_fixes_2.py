#!/usr/bin/env python3
"""arrival_fixes_2.py <world db> - writes deploy/world-updates/fixes-2.json and lists it in ours.json (owner 2026-12-30).

Farbjodr (named) moves from beside the Halls of Helgardh arrival further in, and the other Grove healers' heals get
the healing effect fixes-1 gave Grove Augur's. The database is only read.
"""
import hashlib
import json
import sqlite3
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
UPDATES = ROOT / "deploy" / "world-updates"
HEALS = [77796, 77800, 77802, 77804]
SPOT = [31112, 43298, 14708]  # where an umbral hulk stands, so it is walkable ground; 2663 from the arrival

db = sqlite3.connect(f"file:{sys.argv[1]}?mode=ro", uri=True)
mob, *old = db.execute("SELECT Mob_ID,X,Y,Z FROM Mob WHERE Region=340 AND Name='Farbjodr'").fetchone()
doc = {"NewTables": [], "NewColumns": [], "IgnoreColumns": ["LastTimeRowUpdated"], "Tables": [
    {"Table": "Spell", "Columns": ["SpellID", "ClientEffect"], "Key": ["SpellID"], "Insert": [], "Delete": [],
     "Update": [{"Old": [s, 11326], "New": [s, 4881], "Set": ["ClientEffect"]} for s in HEALS]},
    {"Table": "Mob", "Columns": ["Mob_ID", "X", "Y", "Z"], "Key": ["Mob_ID"], "Insert": [], "Delete": [],
     "Update": [{"Old": [mob, *old], "New": [mob, *SPOT], "Set": ["X", "Y", "Z"]}]}]}

data = json.dumps(doc, separators=(",", ":")).encode()
(UPDATES / "fixes-2.json").write_bytes(data)
index = json.loads((UPDATES / "ours.json").read_text())
index["Steps"] = [s for s in index["Steps"] if s["File"] != "fixes-2.json"] + [
    {"Version": "DDL-fixes-2", "File": "fixes-2.json", "Sha256": hashlib.sha256(data).hexdigest().upper()}]
(UPDATES / "ours.json").write_text(json.dumps(index, indent=1) + "\n")
