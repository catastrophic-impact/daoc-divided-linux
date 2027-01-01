#!/usr/bin/env python3
"""bonedancer_lines.py <world db> - writes deploy/world-updates/bonedancer-3.json and lists it in ours.json.

Owner 2027-01-01 (bonedancer-spells.csv): six Bonedancer lines. Each extra line's spells move into its parent and the
emptied line is deleted. Spells, levels and names are unchanged. The database is only read.
"""
import hashlib
import json
import sqlite3
import sys
from pathlib import Path

UPDATES = Path(__file__).resolve().parents[2] / "deploy" / "world-updates"
MERGES = {
    "Bone Army": ["Bone Army (Commanders)", "Bone Army (1.130)"],
    "Bone Warriors": ["Bone Warriors (1.130)", "Bone Warriors (Commands)", "Bone Army (Summons)"],
    "Bone Mystics": ["Bone Mystics (Totems)"],
    "Suppression": ["Suppression (1.130)"],
    "Bone Guardians": ["Bone Guardians (1.130)", "Bone Guardians (Totems)", "Bone Guardians (Commands)"],
}

db = sqlite3.connect(f"file:{sys.argv[1]}?mode=ro", uri=True)


def columns(table):
    return [r[1] for r in db.execute(f"PRAGMA table_info({table})")]


spell_cols, line_cols = columns("LineXSpell"), columns("SpellLine")
moved, dropped = [], []
for parent, extras in MERGES.items():
    for extra in extras:
        rows = db.execute("SELECT * FROM LineXSpell WHERE LineName=?", (extra,)).fetchall()
        assert rows, extra
        for row in rows:
            new = list(row)
            new[spell_cols.index("LineName")] = parent
            moved.append({"Old": list(row), "New": new, "Set": ["LineName"]})
        line = db.execute("SELECT * FROM SpellLine WHERE KeyName=?", (extra,)).fetchall()
        assert len(line) == 1, extra
        dropped.append(list(line[0]))

doc = {"NewTables": [], "NewColumns": [], "IgnoreColumns": ["LastTimeRowUpdated"], "Tables": [
    {"Table": "LineXSpell", "Columns": spell_cols, "Key": ["LineXSpell_ID"], "Insert": [], "Update": moved, "Delete": []},
    {"Table": "SpellLine", "Columns": line_cols, "Key": ["KeyName"], "Insert": [], "Update": [], "Delete": dropped}]}
data = json.dumps(doc, separators=(",", ":")).encode()
(UPDATES / "bonedancer-3.json").write_bytes(data)
index = json.loads((UPDATES / "ours.json").read_text())
index["Steps"] = [s for s in index["Steps"] if s["File"] != "bonedancer-3.json"] + [
    {"Version": "DDL-bonedancer-3", "File": "bonedancer-3.json", "Sha256": hashlib.sha256(data).hexdigest().upper()}]
(UPDATES / "ours.json").write_text(json.dumps(index, indent=1) + "\n")
print(len(moved), "spells moved,", len(dropped), "lines removed")
