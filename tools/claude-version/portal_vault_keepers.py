#!/usr/bin/env python3
"""portal_vault_keepers.py <world db> - writes deploy/world-updates/fixes-4.json and lists it in ours.json.

DividedRealms DR-712: Castle Sauvage's two vault keepers stood inside the gate wall, out of reach; Svasud Faste and
Druim Ligen had no account vault keeper (copies of the realm's Cathal Valley one). The database is only read.
"""
import hashlib
import json
import sqlite3
import sys
import uuid
from pathlib import Path

UPDATES = Path(__file__).resolve().parents[2] / "deploy" / "world-updates"
MOVES = {"a3c09be1-dda5-4afa-af0c-65003785090f": [584061, 488111, 2186],   # Earl Grael
         "cb64fd44-b62c-4713-a485-b335e580e7a0": [583941, 488111, 2186]}   # Virsha
COPIES = [("cvmid10", "svasud", [100, 765295, 674302, 6570, 100]),
          ("330c0dc7-ddb0-48f6-aba8-2970f822b886", "ligen", [200, 334794, 421172, 6016, 3629])]

db = sqlite3.connect(f"file:{sys.argv[1]}?mode=ro", uri=True)
updates = []
for mob, new in MOVES.items():
    old = db.execute("SELECT X,Y,Z FROM Mob WHERE Mob_ID=?", (mob,)).fetchone()
    updates.append({"Old": [mob, *old], "New": [mob, *new], "Set": ["X", "Y", "Z"]})
columns = [row[1] for row in db.execute("PRAGMA table_info(Mob)")]
inserts = []
for like, name, (region, x, y, z, heading) in COPIES:
    row = dict(zip(columns, db.execute("SELECT * FROM Mob WHERE Mob_ID=?", (like,)).fetchone()))
    row.update(Mob_ID=str(uuid.uuid5(uuid.NAMESPACE_URL, f"daoc-divided-linux/{name}-account-vault")),
               Region=region, X=x, Y=y, Z=z, Heading=heading)
    inserts.append([row[c] for c in columns])
doc = {"NewTables": [], "NewColumns": [], "IgnoreColumns": ["LastTimeRowUpdated"], "Tables": [
    {"Table": "Mob", "Columns": ["Mob_ID", "X", "Y", "Z"], "Key": ["Mob_ID"], "Insert": [], "Delete": [], "Update": updates},
    {"Table": "Mob", "Columns": columns, "Key": ["Mob_ID"], "Insert": inserts, "Delete": [], "Update": []}]}

data = json.dumps(doc, separators=(",", ":")).encode()
(UPDATES / "fixes-4.json").write_bytes(data)
index = json.loads((UPDATES / "ours.json").read_text())
index["Steps"] = [s for s in index["Steps"] if s["File"] != "fixes-4.json"] + [
    {"Version": "DDL-fixes-4", "File": "fixes-4.json", "Sha256": hashlib.sha256(data).hexdigest().upper()}]
(UPDATES / "ours.json").write_text(json.dumps(index, indent=1) + "\n")
