#!/usr/bin/env python3
"""pet_tooltips.py <world db> - writes deploy/world-updates/regen-2.json and lists it in ours.json.

The client reads a spell's tooltip number as signed 16-bit, so one above 32767 gets no tooltip. Moves the tooltip numbers
of our DDL-pets and DDL-regen spells into a free block below that. The database is only read.
"""
import hashlib
import json
import sqlite3
import sys
from pathlib import Path

UPDATES = Path(__file__).resolve().parents[2] / "deploy" / "world-updates"
db = sqlite3.connect(f"file:{sys.argv[1]}?mode=ro", uri=True)
ours = db.execute("SELECT SpellID, TooltipId FROM Spell WHERE PackageID IN ('DDL-pets','DDL-regen') ORDER BY SpellID").fetchall()
used = {r[0] for r in db.execute("SELECT TooltipId FROM Spell")} | {r[0] for r in db.execute("SELECT SpellID FROM Spell")}
start = next(s for s in range(31000, 32700) if not used.intersection(range(s, s + len(ours))))
rows = [{"Old": [spell, old], "New": [spell, start + i], "Set": ["TooltipId"]} for i, (spell, old) in enumerate(ours)]
doc = {"NewTables": [], "NewColumns": [], "IgnoreColumns": ["LastTimeRowUpdated"], "Tables": [
    {"Table": "Spell", "Columns": ["SpellID", "TooltipId"], "Key": ["SpellID"], "Insert": [], "Update": rows, "Delete": []}]}
data = json.dumps(doc, separators=(",", ":")).encode()
(UPDATES / "regen-2.json").write_bytes(data)
index = json.loads((UPDATES / "ours.json").read_text())
index["Steps"] = [s for s in index["Steps"] if s["File"] != "regen-2.json"] + [
    {"Version": "DDL-regen-2", "File": "regen-2.json", "Sha256": hashlib.sha256(data).hexdigest().upper()}]
(UPDATES / "ours.json").write_text(json.dumps(index, indent=1) + "\n")
print(len(rows), "spells ->", start, "to", start + len(rows) - 1)
