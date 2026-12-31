#!/usr/bin/env python3
"""regen_buffs.py <world db> - writes deploy/world-updates/regen-1.json and lists it in ours.json.

Endurance and power regeneration sources (owner 2026-12-30): Battle Vigor for Armsman, Warrior and Hero, Runic
Wellspring for the Runemaster, a power buff for three caster pets; the Sapphire Simulacrum loses its endurance buff.
The database is only read; it gives the icons, power costs and the pets' current spell lists.
"""
import hashlib
import json
import sqlite3
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
UPDATES = ROOT / "deploy" / "world-updates"
FIRST_ID, FIRST_TOOLTIP, STAMP = 1799115, 64815, "2000-01-01 00:00:00"
RANKS = ["Minor ", "Lesser ", "", "Greater ", "Superior "]
TANKS, RUNEMASTER = [2, 22, 44], 29          # Armsman, Warrior, Hero
POWER_PETS = [7, 32, 77914]                  # Ruby Simulacrum, Underhill Companion, Spirit Runemaster
SAPPHIRE, VIGOR = 8, "1799102"

db = sqlite3.connect(f"file:{sys.argv[1]}?mode=ro", uri=True)
db.row_factory = sqlite3.Row
columns = [r[1] for r in db.execute("PRAGMA table_info(Spell)")]
template = dict(db.execute("SELECT * FROM Spell WHERE SpellID=1799102").fetchone())
spells = []


def spell(name, like, kind, value, target, power):
    source = db.execute("SELECT ClientEffect, Icon, Message1, Message2, Message3, Message4 FROM Spell WHERE SpellID=?",
                        (like,)).fetchone()
    spell_id = FIRST_ID + len(spells)
    word = "endurance" if kind == "EnduranceRegenBuff" else "power"
    row = {**template, **dict(source), "SpellID": spell_id, "Name": name, "Type": kind, "Value": float(value),
           "Description": f"Target regenerates {value} extra {word} during the duration of the spell.",
           "Target": target, "Range": 2000, "Power": power, "CastTime": 3.0, "Duration": 1200, "Frequency": 0,
           "SpellGroup": 0, "EffectGroup": 0 if word == "endurance" else 60, "PackageID": "DDL-regen",
           "TooltipId": FIRST_TOOLTIP + len(spells), "Spell_ID": str(spell_id), "LastTimeRowUpdated": STAMP}
    assert not db.execute("SELECT 1 FROM Spell WHERE SpellID=? OR TooltipId=?", (spell_id, row["TooltipId"])).fetchone()
    spells.append([row[c] for c in columns])
    return spell_id


lines = []
for line, levels, values, likes, kind in [
        ("Battle Vigor", [2, 12, 22, 32, 42], [3, 4, 5, 6, 7], [1081, 1082, 1083, 1084, 1085], "EnduranceRegenBuff"),
        ("Runic Wellspring", [5, 15, 21, 30, 41], [2, 4, 6, 8, 10], [976, 977, 978, 979, 980], "PowerRegenBuff")]:
    for rank, level, value, like in zip(RANKS, levels, values, likes):
        power = 0 if kind == "EnduranceRegenBuff" else db.execute("SELECT Power FROM Spell WHERE SpellID=?", (like,)).fetchone()[0]
        lines.append([line, spell(rank + line, like, kind, value, "Group", power), level, STAMP, f"ddl-regen-{FIRST_ID + len(spells) - 1}"])
# pets cast it on one ally at a time, as the Sapphire did; the value scales with the pet's level
pet_spell = spell("Spirit Wellspring", 980, "PowerRegenBuff", 10, "Realm", 0)


def table(name, cols, key, insert=(), update=()):
    return {"Table": name, "Columns": cols, "Key": key, "Insert": list(insert), "Update": list(update), "Delete": []}


pet_updates = []
for pet in POWER_PETS + [SAPPHIRE]:
    old = db.execute("SELECT Spells FROM NpcTemplate WHERE TemplateId=?", (pet,)).fetchone()[0]
    new = ";".join(s for s in old.split(";") if s != VIGOR) if pet == SAPPHIRE else f"{old};{pet_spell}"
    assert new != old
    pet_updates.append({"Old": [pet, old], "New": [pet, new], "Set": ["Spells"]})

specs = [("Battle Vigor", "DOL.GS.LiveGiftSpecialization", TANKS),
         ("Runic Wellspring", "DOL.GS.LiveCareerSpecialization", [RUNEMASTER])]
doc = {"NewTables": [], "NewColumns": [], "IgnoreColumns": ["LastTimeRowUpdated"], "Tables": [
    table("Spell", columns, ["SpellID"], spells),
    table("Specialization", ["KeyName", "Name", "Icon", "Description", "Implementation", "LastTimeRowUpdated"], ["KeyName"],
          [[name, name, 0, name, impl, STAMP] for name, impl, _ in specs]),
    table("SpellLine", ["KeyName", "Name", "Spec", "IsBaseLine", "ClassIDHint", "LastTimeRowUpdated"], ["KeyName"],
          [[name, name, name, 1, 0, STAMP] for name, _, _ in specs]),
    table("LineXSpell", ["LineName", "SpellID", "Level", "LastTimeRowUpdated", "LineXSpell_ID"], ["LineXSpell_ID"], lines),
    table("ClassXSpecialization", ["ClassID", "SpecKeyName", "LevelAcquired", "LastTimeRowUpdated"], ["ClassID", "SpecKeyName"],
          [[class_id, name, -1, STAMP] for name, _, classes in specs for class_id in classes]),
    table("NpcTemplate", ["TemplateId", "Spells"], ["TemplateId"], update=pet_updates)]}

data = json.dumps(doc, separators=(",", ":")).encode()
(UPDATES / "regen-1.json").write_bytes(data)
index = json.loads((UPDATES / "ours.json").read_text())
index["Steps"] = [s for s in index["Steps"] if s["File"] != "regen-1.json"] + [
    {"Version": "DDL-regen-1", "File": "regen-1.json", "Sha256": hashlib.sha256(data).hexdigest().upper()}]
(UPDATES / "ours.json").write_text(json.dumps(index, indent=1) + "\n")
for u in pet_updates:
    print(u["Old"][0], u["Old"][1], "->", u["New"][1])
print(len(spells), "spells")
