#!/usr/bin/env python3
"""pets_owner_0101.py <world db> - writes deploy/world-updates/pets-5.json and lists it in ours.json.

Owner 2027-01-01: Bone Defender is a level 2 spell (level 1 has the commander only); Summon Dread Lord goes; the
Spirit Runemaster pet's nuke is the Spirit Hunter's spell, plus a Runemaster bolt (Sovereign Runebolt, 20 s recast).
The database is only read.
"""
import hashlib
import json
import sqlite3
import sys
from pathlib import Path

UPDATES = Path(__file__).resolve().parents[2] / "deploy" / "world-updates"
DEFENDER, DREAD_LORD, RUNEMASTER = 10054, 77280, 77914
OLD_NUKE, NEW_NUKE, BOLT = "1799111", "1799109", "2909"

db = sqlite3.connect(f"file:{sys.argv[1]}?mode=ro", uri=True)


def columns(table):
    return [r[1] for r in db.execute(f"PRAGMA table_info({table})")]


def one(table, where, value):
    rows = db.execute(f"SELECT * FROM {table} WHERE {where}", (value,)).fetchall()
    assert len(rows) == 1, (table, value, len(rows))
    return list(rows[0])


def table(name, key, update=(), delete=()):
    return {"Table": name, "Columns": columns(name), "Key": [key], "Insert": [], "Update": list(update),
            "Delete": list(delete)}


def change(name, old, column, value):
    new = list(old)
    assert new[columns(name).index(column)] != value
    new[columns(name).index(column)] = value
    return {"Old": old, "New": new, "Set": [column]}


defender = one("LineXSpell", "SpellID=?", DEFENDER)
lord = one("LineXSpell", "SpellID=?", DREAD_LORD)
runemaster = one("NpcTemplate", "TemplateId=?", RUNEMASTER)
spells = runemaster[columns("NpcTemplate").index("Spells")].split(";")
assert OLD_NUKE in spells and one("Spell", "SpellID=?", int(BOLT))
spells = [NEW_NUKE if s == OLD_NUKE else s for s in spells] + [BOLT]

doc = {"NewTables": [], "NewColumns": [], "IgnoreColumns": ["LastTimeRowUpdated"], "Tables": [
    table("LineXSpell", "LineXSpell_ID", [change("LineXSpell", defender, "Level", 2)], [lord]),
    table("NpcTemplate", "NpcTemplate_ID",
          [change("NpcTemplate", runemaster, "Spells", ";".join(spells))])]}

data = json.dumps(doc, separators=(",", ":")).encode()
(UPDATES / "pets-5.json").write_bytes(data)
index = json.loads((UPDATES / "ours.json").read_text())
index["Steps"] = [s for s in index["Steps"] if s["File"] != "pets-5.json"] + [
    {"Version": "DDL-pets-5", "File": "pets-5.json", "Sha256": hashlib.sha256(data).hexdigest().upper()}]
(UPDATES / "ours.json").write_text(json.dumps(index, indent=1) + "\n")
print("written")
