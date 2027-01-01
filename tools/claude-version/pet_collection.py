#!/usr/bin/env python3
"""pet_collection.py <world db with fixes-5> - writes deploy/world-updates/fixes-6.json and lists it in ours.json.

The Minstrel pet collection for Sorcerers, Mentalists and Hunters: Summon Pet on their lines, Mentalist charms become
permanent, Hunters keep one charm chain (beasts only, enforced by the server) and the Mentalist Adversary charms go.
The database is only read.
"""
import hashlib
import json
import sqlite3
import sys
from pathlib import Path

UPDATES = Path(__file__).resolve().parents[2] / "deploy" / "world-updates"
SUMMON = 131000  # CharmPets.SummonSpellId
MENTALIST = range(4211, 4217)
HUNTER_KEPT = [*range(3551, 3556), 75492]
REMOVED = [("Beastcraft", s) for s in [*range(3576, 3581), *range(75485, 75492)]] + \
          [("Illusions", s) for s in range(77723, 77726)]
SUMMON_LINES = [("Domination", 1), ("Illusions", 4), ("Beastcraft", 1)]  # with the line's first charm

db = sqlite3.connect(f"file:{sys.argv[1]}?mode=ro", uri=True)
db.row_factory = sqlite3.Row


def spell_updates(spells, changes):
    updates = []
    for spell in spells:
        old = db.execute(f"SELECT {','.join(changes)} FROM Spell WHERE SpellID=?", (spell,)).fetchone()
        updates.append({"Old": [spell, *old], "New": [spell, *changes.values()], "Set": list(changes)})
    return {"Table": "Spell", "Columns": ["SpellID", *changes], "Key": ["SpellID"], "Insert": [], "Delete": [],
            "Update": updates}


columns = [row[1] for row in db.execute("PRAGMA table_info(LineXSpell)")]
like = dict(db.execute("SELECT * FROM LineXSpell WHERE SpellID=?", (SUMMON,)).fetchone())
inserts = []
for line, level in SUMMON_LINES:
    row = {**like, "LineName": line, "Level": level, "LineXSpell_ID": f"divided-summon-pet-{line.lower()}"}
    inserts.append([row[c] for c in columns])
removed = [[row[c] for c in columns] for line, spell in REMOVED
           for row in db.execute("SELECT * FROM LineXSpell WHERE LineName=? AND SpellID=?", (line, spell))]

doc = {"NewTables": [], "NewColumns": [], "IgnoreColumns": ["LastTimeRowUpdated"], "Tables": [
    spell_updates(MENTALIST, {"Pulse": 0, "Frequency": 0, "Duration": 65535}),
    spell_updates(HUNTER_KEPT, {"AmnesiaChance": 0}),
    {"Table": "LineXSpell", "Columns": columns, "Key": ["LineXSpell_ID"], "Insert": inserts, "Delete": removed,
     "Update": []}]}

data = json.dumps(doc, separators=(",", ":")).encode()
(UPDATES / "fixes-6.json").write_bytes(data)
index = json.loads((UPDATES / "ours.json").read_text())
index["Steps"] = [s for s in index["Steps"] if s["File"] != "fixes-6.json"] + [
    {"Version": "DDL-fixes-6", "File": "fixes-6.json", "Sha256": hashlib.sha256(data).hexdigest().upper()}]
(UPDATES / "ours.json").write_text(json.dumps(index, indent=1) + "\n")
