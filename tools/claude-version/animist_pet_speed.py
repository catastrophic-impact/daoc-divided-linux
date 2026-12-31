#!/usr/bin/env python3
"""animist_pet_speed.py <world db> - writes deploy/world-updates/fixes-3.json and lists it in ours.json (owner 2026-12-30).

The walking Animist pets (SummonAnimistPet, DamageType 2) had MaxSpeed 0 in their templates. The server treats speed 0
as immobile: such a pet may only follow a target already in attack range, so it was left behind after a fight. They get
200 like every other class's pet. The database is only read.
"""
import hashlib
import json
import sqlite3
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
UPDATES = ROOT / "deploy" / "world-updates"

db = sqlite3.connect(f"file:{sys.argv[1]}?mode=ro", uri=True)
ids = [r[0] for r in db.execute(
    "SELECT DISTINCT t.TemplateId FROM Spell s JOIN NpcTemplate t ON t.TemplateId=s.LifeDrainReturn "
    "WHERE s.Type='SummonAnimistPet' AND s.DamageType=2 AND t.MaxSpeed=0 ORDER BY 1")]
assert ids
doc = {"NewTables": [], "NewColumns": [], "IgnoreColumns": ["LastTimeRowUpdated"], "Tables": [
    {"Table": "NpcTemplate", "Columns": ["TemplateId", "MaxSpeed"], "Key": ["TemplateId"], "Insert": [], "Delete": [],
     "Update": [{"Old": [i, 0], "New": [i, 200], "Set": ["MaxSpeed"]} for i in ids]}]}

data = json.dumps(doc, separators=(",", ":")).encode()
(UPDATES / "fixes-3.json").write_bytes(data)
index = json.loads((UPDATES / "ours.json").read_text())
index["Steps"] = [s for s in index["Steps"] if s["File"] != "fixes-3.json"] + [
    {"Version": "DDL-fixes-3", "File": "fixes-3.json", "Sha256": hashlib.sha256(data).hexdigest().upper()}]
(UPDATES / "ours.json").write_text(json.dumps(index, indent=1) + "\n")
print(len(ids), "templates")
