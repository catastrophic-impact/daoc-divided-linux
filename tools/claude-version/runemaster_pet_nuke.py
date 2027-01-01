#!/usr/bin/env python3
"""runemaster_pet_nuke.py <world db> - writes deploy/world-updates/pets-6.json and lists it in ours.json.

Owner 2027-01-01: the Spirit Runemaster pet keeps its own cold nuke (Spirit Frost), drawn with the effect of the
Hunter's spell (307); it must not cast a spell named Spirit Arrow. Run after DDL-pets-5. The database is only read.
"""
import hashlib
import json
import sqlite3
import sys
from pathlib import Path

UPDATES = Path(__file__).resolve().parents[2] / "deploy" / "world-updates"
db = sqlite3.connect(f"file:{sys.argv[1]}?mode=ro", uri=True)


def change(table, key, where, value, column, new_value):
    cols = [r[1] for r in db.execute(f"PRAGMA table_info({table})")]
    old = list(db.execute(f"SELECT * FROM {table} WHERE {where}=?", (value,)).fetchone())
    new = list(old)
    new[cols.index(column)] = new_value(old[cols.index(column)])
    assert new != old, (table, column)
    return {"Table": table, "Columns": cols, "Key": [key], "Insert": [],
            "Update": [{"Old": old, "New": new, "Set": [column]}], "Delete": []}


doc = {"NewTables": [], "NewColumns": [], "IgnoreColumns": ["LastTimeRowUpdated"], "Tables": [
    change("Spell", "SpellID", "SpellID", 1799111, "ClientEffect", lambda old: 307),
    change("NpcTemplate", "NpcTemplate_ID", "TemplateId", 77914, "Spells",
           lambda old: old.replace("1799109", "1799111"))]}
data = json.dumps(doc, separators=(",", ":")).encode()
(UPDATES / "pets-6.json").write_bytes(data)
index = json.loads((UPDATES / "ours.json").read_text())
index["Steps"] = [s for s in index["Steps"] if s["File"] != "pets-6.json"] + [
    {"Version": "DDL-pets-6", "File": "pets-6.json", "Sha256": hashlib.sha256(data).hexdigest().upper()}]
(UPDATES / "ours.json").write_text(json.dumps(index, indent=1) + "\n")
