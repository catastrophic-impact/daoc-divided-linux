#!/usr/bin/env python3
"""spirit_hunter.py <world db> - writes deploy/world-updates/pets-7.json and lists it in ours.json.

Owner 2027-01-01: the Spirit Hunter is an archer (a bow, no Spirit Arrow spell) with a wolf (template 1799200, called by
SpiritHunterBrain). Run after DDL-pets-6. The database is only read.
"""
import hashlib
import json
import sqlite3
import sys
from pathlib import Path

UPDATES = Path(__file__).resolve().parents[2] / "deploy" / "world-updates"
HUNTER, HOUND, WOLF, BOW_MODEL, WOLF_MODEL = 77913, 12224, 1799200, 564, "459"

db = sqlite3.connect(f"file:{sys.argv[1]}?mode=ro", uri=True)
cols = [r[1] for r in db.execute("PRAGMA table_info(NpcTemplate)")]


def row(template_id):
    rows = db.execute("SELECT * FROM NpcTemplate WHERE TemplateId=?", (template_id,)).fetchall()
    assert len(rows) == 1, template_id
    return dict(zip(cols, rows[0]))


hunter = row(HUNTER)
new = dict(hunter, EquipmentTemplateID=f"{hunter['EquipmentTemplateID']};13:{BOW_MODEL}",
           Spells=";".join(s for s in hunter["Spells"].split(";") if s != "1799109"))
assert not db.execute("SELECT 1 FROM NpcTemplate WHERE TemplateId=?", (WOLF,)).fetchone()
wolf = dict(row(HOUND), TemplateId=WOLF, Name="spirit wolf", Model=WOLF_MODEL, Flags=1, ClassType="",
            PackageID="DDL-pets", NpcTemplate_ID="ddl-pets-spirit-wolf")

doc = {"NewTables": [], "NewColumns": [], "IgnoreColumns": ["LastTimeRowUpdated"], "Tables": [
    {"Table": "NpcTemplate", "Columns": cols, "Key": ["NpcTemplate_ID"], "Insert": [[wolf[c] for c in cols]],
     "Update": [{"Old": [hunter[c] for c in cols], "New": [new[c] for c in cols],
                 "Set": ["EquipmentTemplateID", "Spells"]}], "Delete": []}]}
data = json.dumps(doc, separators=(",", ":")).encode()
(UPDATES / "pets-7.json").write_bytes(data)
index = json.loads((UPDATES / "ours.json").read_text())
index["Steps"] = [s for s in index["Steps"] if s["File"] != "pets-7.json"] + [
    {"Version": "DDL-pets-7", "File": "pets-7.json", "Sha256": hashlib.sha256(data).hexdigest().upper()}]
(UPDATES / "ours.json").write_text(json.dumps(index, indent=1) + "\n")
print("written")
