#!/usr/bin/env python3
"""pet_vigor.py <world db> - writes deploy/world-updates/vigor-1.json and lists it in ours.json.

Owner 2026-12-31: one support pet per main pet class gives an endurance buff (Sapphire Simulacrum, Underhill Ally,
Spirit Shaman). The server sets its value by pet level (GameNPC.PetVigorValue). The database is only read.
"""
import hashlib
import json
import sqlite3
import sys
from pathlib import Path

UPDATES = Path(__file__).resolve().parents[2] / "deploy" / "world-updates"
SPELL_ID, TOOLTIP, LIKE, STAMP = 1799131, 65316, 1799102, "2000-01-01 00:00:00"   # like the old Simulacrum Vigor
PETS = [8, 33, 77915]   # Sapphire Simulacrum, Underhill Ally, Spirit Shaman

db = sqlite3.connect(f"file:{sys.argv[1]}?mode=ro", uri=True)
db.row_factory = sqlite3.Row
columns = [r[1] for r in db.execute("PRAGMA table_info(Spell)")]
assert not db.execute("SELECT 1 FROM Spell WHERE SpellID=? OR TooltipId=?", (SPELL_ID, TOOLTIP)).fetchone()
row = {**dict(db.execute("SELECT * FROM Spell WHERE SpellID=?", (LIKE,)).fetchone()),
       "SpellID": SPELL_ID, "Name": "Pet Vigor", "Value": 7.0, "Duration": 1200, "PackageID": "DDL-vigor",
       "Description": "Target regenerates extra endurance during the duration of the spell.",
       "TooltipId": TOOLTIP, "Spell_ID": str(SPELL_ID), "LastTimeRowUpdated": STAMP}
updates = []
for pet in PETS:
    old = db.execute("SELECT Spells FROM NpcTemplate WHERE TemplateId=?", (pet,)).fetchone()[0]
    updates.append({"Old": [pet, old], "New": [pet, f"{old};{SPELL_ID}"], "Set": ["Spells"]})


def table(name, cols, key, insert=(), update=()):
    return {"Table": name, "Columns": cols, "Key": key, "Insert": list(insert), "Update": list(update), "Delete": []}


doc = {"NewTables": [], "NewColumns": [], "IgnoreColumns": ["LastTimeRowUpdated"], "Tables": [
    table("Spell", columns, ["SpellID"], [[row[c] for c in columns]]),
    table("NpcTemplate", ["TemplateId", "Spells"], ["TemplateId"], update=updates)]}

data = json.dumps(doc, separators=(",", ":")).encode()
(UPDATES / "vigor-1.json").write_bytes(data)
index = json.loads((UPDATES / "ours.json").read_text())
index["Steps"] = [s for s in index["Steps"] if s["File"] != "vigor-1.json"] + [
    {"Version": "DDL-vigor-1", "File": "vigor-1.json", "Sha256": hashlib.sha256(data).hexdigest().upper()}]
(UPDATES / "ours.json").write_text(json.dumps(index, indent=1) + "\n")
for u in updates:
    print(u["Old"][0], u["Old"][1], "->", u["New"][1])
