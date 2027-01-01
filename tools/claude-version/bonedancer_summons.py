#!/usr/bin/env python3
"""bonedancer_summons.py <world db> - writes deploy/world-updates/bonedancer-1.json and lists it in ours.json.

Bonedancer pets (owner 2026-12-31): every subpet is in a Bone Army baseline line, so every Bonedancer gets it by
character level. The level 40+ commander follows the spec: Darkness Dread Lich, Suppression Dread Guardian (both
already there), Bone Army Dread Archer (40, new spell) and Dread Lord (50). Bone Army loses the Guardian and Lich.
The database is only read.
"""
import hashlib
import json
import sqlite3
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
UPDATES = ROOT / "deploy" / "world-updates"
BASELINE, SPEC, STAMP = "Bone Army (Commanders)", "Bone Army (Summons)", "2000-01-01 00:00:00"
MINIONS = [10054, 10056, 77276, 77277, 10156, 77278, 77279, 10006]   # Deadeye was in the "Bone Warriors" spec line
GUARDIAN, LICH = 77281, 77287
ARCHER, ARCHER_TOOLTIP, ARCHER_TEMPLATE = 1799130, 65315, 211

db = sqlite3.connect(f"file:{sys.argv[1]}?mode=ro", uri=True)
db.row_factory = sqlite3.Row


def columns(table):
    return [r[1] for r in db.execute(f"PRAGMA table_info({table})")]


spell_cols, line_cols = columns("Spell"), columns("LineXSpell")

moved = []
for spell_id in MINIONS:
    rows = db.execute("SELECT * FROM LineXSpell WHERE SpellID=?", (spell_id,)).fetchall()
    assert len(rows) == 1 and rows[0]["LineName"] in (SPEC, "Bone Warriors"), (spell_id, [dict(r) for r in rows])
    old = [rows[0][c] for c in line_cols]
    new = [BASELINE if c == "LineName" else rows[0][c] for c in line_cols]
    moved.append({"Old": old, "New": new, "Set": ["LineName"]})

removed = []
for spell_id in (GUARDIAN, LICH):
    row = db.execute("SELECT * FROM LineXSpell WHERE LineName=? AND SpellID=?", (SPEC, spell_id)).fetchone()
    removed.append([row[c] for c in line_cols])

assert not db.execute("SELECT 1 FROM Spell WHERE SpellID=? OR TooltipId=?", (ARCHER, ARCHER_TOOLTIP)).fetchone()
assert db.execute("SELECT 1 FROM NpcTemplate WHERE TemplateId=? AND Name='dread archer'", (ARCHER_TEMPLATE,)).fetchone()
archer = {**dict(db.execute("SELECT * FROM Spell WHERE SpellID=?", (GUARDIAN,)).fetchone()),
          "SpellID": ARCHER, "Name": "Summon Dread Archer", "Description": "Summons a Dread Archer commander.",
          "LifeDrainReturn": ARCHER_TEMPLATE, "Message1": "You are affected by Summon Dread Archer.",
          "Message2": "{0} is affected by Summon Dread Archer.", "Message3": "Summon Dread Archer ends.",
          "Message4": "Summon Dread Archer ends on {0}.", "PackageID": "DDL-bonedancer",
          "TooltipId": ARCHER_TOOLTIP, "Spell_ID": str(ARCHER), "LastTimeRowUpdated": STAMP}


def table(name, cols, key, insert=(), update=(), delete=()):
    return {"Table": name, "Columns": cols, "Key": key, "Insert": list(insert), "Update": list(update),
            "Delete": list(delete)}


doc = {"NewTables": [], "NewColumns": [], "IgnoreColumns": ["LastTimeRowUpdated"], "Tables": [
    table("Spell", spell_cols, ["SpellID"], [[archer[c] for c in spell_cols]]),
    table("LineXSpell", line_cols, ["LineXSpell_ID"],
          [[{"LineName": SPEC, "SpellID": ARCHER, "Level": 40, "LastTimeRowUpdated": STAMP,
             "LineXSpell_ID": f"ddl-bonedancer-{ARCHER}"}[c] for c in line_cols]],
          moved, removed)]}

data = json.dumps(doc, separators=(",", ":")).encode()
(UPDATES / "bonedancer-1.json").write_bytes(data)
index = json.loads((UPDATES / "ours.json").read_text())
index["Steps"] = [s for s in index["Steps"] if s["File"] != "bonedancer-1.json"] + [
    {"Version": "DDL-bonedancer-1", "File": "bonedancer-1.json", "Sha256": hashlib.sha256(data).hexdigest().upper()}]
(UPDATES / "ours.json").write_text(json.dumps(index, indent=1) + "\n")
print(len(moved), "minions moved,", len(removed), "spec summons removed, 1 added")
