#!/usr/bin/env python3
"""bonedancer_guard.py <world db> - writes deploy/world-updates/bonedancer-2.json and lists it in ours.json.

Owner 2026-12-31: the level 5 Bone Guard goes; it uses the same template as the level 1 Bone Defender.
Run on a world with DDL-bonedancer-1 applied. The database is only read.
"""
import hashlib
import json
import sqlite3
import sys
from pathlib import Path

UPDATES = Path(__file__).resolve().parents[2] / "deploy" / "world-updates"
GUARD = 10056

db = sqlite3.connect(f"file:{sys.argv[1]}?mode=ro", uri=True)
cols = [r[1] for r in db.execute("PRAGMA table_info(LineXSpell)")]
row = db.execute("SELECT * FROM LineXSpell WHERE LineName='Bone Army (Commanders)' AND SpellID=?", (GUARD,)).fetchone()
doc = {"NewTables": [], "NewColumns": [], "IgnoreColumns": ["LastTimeRowUpdated"], "Tables": [
    {"Table": "LineXSpell", "Columns": cols, "Key": ["LineXSpell_ID"], "Insert": [], "Update": [], "Delete": [list(row)]}]}

data = json.dumps(doc, separators=(",", ":")).encode()
(UPDATES / "bonedancer-2.json").write_bytes(data)
index = json.loads((UPDATES / "ours.json").read_text())
index["Steps"] = [s for s in index["Steps"] if s["File"] != "bonedancer-2.json"] + [
    {"Version": "DDL-bonedancer-2", "File": "bonedancer-2.json", "Sha256": hashlib.sha256(data).hexdigest().upper()}]
(UPDATES / "ours.json").write_text(json.dumps(index, indent=1) + "\n")
