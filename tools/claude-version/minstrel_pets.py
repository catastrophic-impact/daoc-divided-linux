#!/usr/bin/env python3
"""minstrel_pets.py <world db> - writes deploy/world-updates/fixes-5.json and lists it in ours.json.

Minstrel pet collection: Melodies capture permanently and take any creature type, the new Summon Pet spell calls a saved
pet, and the Harmony charms leave the Instruments line. The database is only read.
"""
import hashlib
import json
import sqlite3
import sys
from pathlib import Path

UPDATES = Path(__file__).resolve().parents[2] / "deploy" / "world-updates"
SUMMON = 131000  # MinstrelPets.SummonSpellId
MELODIES = range(1151, 1157)
HARMONIES = range(77726, 77729)

db = sqlite3.connect(f"file:{sys.argv[1]}?mode=ro", uri=True)
db.row_factory = sqlite3.Row

changes = {"Pulse": 0, "Frequency": 0, "Duration": 65535, "AmnesiaChance": 0}
updates = []
for spell in MELODIES:
    old = db.execute(f"SELECT {','.join(changes)} FROM Spell WHERE SpellID=?", (spell,)).fetchone()
    updates.append({"Old": [spell, *old], "New": [spell, *changes.values()], "Set": list(changes)})

columns = [row[1] for row in db.execute("PRAGMA table_info(Spell)")]
summon = dict(db.execute("SELECT * FROM Spell WHERE SpellID=1151").fetchone())
summon.update(changes, SpellID=SUMMON, Spell_ID="divided-summon-pet", TooltipId=31000, SpellGroup=SUMMON,
              Name="Summon Pet", Description="Summon a pet from your list of captured creatures.",
              Message2="{0} answers your call.", PackageID="divided-minstrel-pets")

line_columns = [row[1] for row in db.execute("PRAGMA table_info(LineXSpell)")]
line = dict(db.execute("SELECT * FROM LineXSpell WHERE SpellID=1151").fetchone())
line.update(SpellID=SUMMON, LineXSpell_ID="divided-summon-pet")
removed = [[row[c] for c in line_columns] for spell in HARMONIES
           for row in db.execute("SELECT * FROM LineXSpell WHERE SpellID=? AND LineName='Instruments'", (spell,))]

doc = {"NewTables": [], "NewColumns": [], "IgnoreColumns": ["LastTimeRowUpdated"], "Tables": [
    {"Table": "Spell", "Columns": ["SpellID", *changes], "Key": ["SpellID"], "Insert": [], "Delete": [], "Update": updates},
    {"Table": "Spell", "Columns": columns, "Key": ["SpellID"], "Insert": [[summon[c] for c in columns]], "Delete": [], "Update": []},
    {"Table": "LineXSpell", "Columns": line_columns, "Key": ["LineXSpell_ID"],
     "Insert": [[line[c] for c in line_columns]], "Delete": removed, "Update": []}]}

data = json.dumps(doc, separators=(",", ":")).encode()
(UPDATES / "fixes-5.json").write_bytes(data)
index = json.loads((UPDATES / "ours.json").read_text())
index["Steps"] = [s for s in index["Steps"] if s["File"] != "fixes-5.json"] + [
    {"Version": "DDL-fixes-5", "File": "fixes-5.json", "Sha256": hashlib.sha256(data).hexdigest().upper()}]
(UPDATES / "ours.json").write_text(json.dumps(index, indent=1) + "\n")
