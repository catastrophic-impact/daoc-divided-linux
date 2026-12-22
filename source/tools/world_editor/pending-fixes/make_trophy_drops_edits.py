"""DR-663: trophy mobs drop the finished house trophy instead of remains (owner 2026-12-07).

Live: remains + a potion, taken to a Taxidermist, become a house trophy. The owner chose to skip that step: every
kill of a trophy mob drops its trophy (chance 100 = always, outside the mob's random drop count). Barracuda
(434 spawns) and Voracious Barracuda keep their old remains chance, as live's sea mobs did not always drop.

Reads the trophy-mob crosscheck (Research/Sources/DAoC-Trophy-Mobs-2026-11-08/crosscheck.py run against today's
world) and the world read-only; writes trophy-drops-2026-12-07.edits.json beside this file.

    python make_trophy_drops_edits.py <trophy-mobs.json> <opendaoc.sqlite3.db>
"""
import ast
import json
import re
import sqlite3
import sys
from pathlib import Path

# creature type -> (client model, Object_Type 50 wall / 51 floor), from objects.csv and the world's trophy items
TYPE_MODEL = {
    "ant": (1364, 51), "badger": (1365, 51), "wolf": (1366, 51), "boar": (1367, 51), "cockatrice": (1368, 51),
    "frog": (1369, 51), "lizard": (1370, 51), "skeleton": (1373, 51), "lion": (1376, 51),
    "sabertooth": (1436, 50), "wooly serpent head": (1437, 50), "gargoyle": (3025, 51),
    "barracuda": (2533, 50), "cyclops": (2568, 51), "octopus": (2569, 51), "gorgon": (2573, 50),
    "iaculus": (2574, 50), "uraeus": (2580, 50),
}
# single pixies by colour, and the ToA uniques
MOB_MODEL = {
    "Veviel": (1487, 50),                   # green pixie
    "Melancholic Fairy Queen": (1485, 50),  # blue pixie
    # no own trophy model: the generic nereid / triton lieutenant trophies (a guess, see the issue)
    "Hallea": (2576, 50), "Kosma": (2576, 50), "Zoea": (2576, 50), "Naxos Tidal Lord": (2579, 50),
    # the stock housing trophy of each
    "Ammut": (2532, 50), "Cetus": (2528, 50), "Chimera": (2534, 50), "Legendary Afanc": (2609, 50),
    "Medusa": (2535, 50), "Runihura": (2537, 50), "Talos": (2530, 51), "Typhon": (2531, 50),
}
SKIP = {"Glare": "pixie colour unknown", "Lefilam": "no trophy model known"}
KEEP_CHANCE = {"Barracuda", "Voracious Barracuda"}
LIKE = "Badger_Trophy2"  # a droppable, tradable trophy item (Item_Type 14, atlas_trophys)

REALM_OF_REGION = {1: "Albion", 100: "Midgard", 151: "Midgard", 160: "Midgard", 200: "Hibernia"}


def realm(regions):
    realms = {REALM_OF_REGION.get(r) for r in regions}
    return realms.pop() if len(realms) == 1 and None not in realms else None  # Atlantis, frontier, mixed: any realm


def slug(name):
    return re.sub(r"[^a-z0-9]+", "_", name.lower()).strip("_")


def main(mobs_json, db):
    data = json.load(open(mobs_json, encoding="utf-8"))
    world = sqlite3.connect(f"file:{db}?mode=ro", uri=True)
    edits, notes = [], []

    for m in sorted(data["mobs"], key=lambda m: m["name"]):
        w = m["world"]
        if isinstance(w, str):
            w = ast.literal_eval(w)
        name = m["name"]

        if w["status"] == "trophy drops":
            for table, item in sorted({(l.get("table") or l.get("template"), l.get("item") or l.get("id"))
                                       for l in w.get("loot", [])}):
                edits.append({"recipe": "drop", "mob": table, "table": table, "items": {item: 100}})
                row = world.execute("select Realm from ItemTemplate where Id_nb=?", (item,)).fetchone()
                want = realm(w.get("regions", []))
                if row and want and row[0] not in (0, {"Albion": 1, "Midgard": 2, "Hibernia": 3}[want]):
                    notes.append(f"{name}: {item} is realm {row[0]}, the mob lives in {want}")
            continue

        if w["status"] != "remains only":
            continue
        if name in SKIP:
            notes.append(f"{name}: skipped, {SKIP[name]}")
            continue
        model, object_type = MOB_MODEL.get(name) or TYPE_MODEL[m["type"]]

        rows = world.execute(
            "select TemplateName, ItemTemplateID, Chance from LootTemplate where ItemTemplateID in (%s)"
            % ",".join("?" * len(w["remains_items"])), [r["id"] for r in w["remains_items"]]).fetchall()
        if not rows:
            notes.append(f"{name}: no remains loot row found, skipped")
            continue

        item_id = f"dr_trophy_{slug(name)}"
        item = {"recipe": "item", "id": item_id, "like": LIKE, "name": f"{name} Trophy",
                "set": {"Model": model, "Object_Type": object_type}}
        r = realm(w.get("regions", []))
        if r:
            item["realm"] = r
        else:
            item["set"]["Realm"] = 0
        edits.append(item)

        for table, remains, chance in rows:
            edits.append({"recipe": "drop", "mob": table, "table": table,
                          "items": {item_id: chance if name in KEEP_CHANCE else 100}})
            edits.append({"table": "LootTemplate", "delete": True,
                          "where": {"TemplateName": table, "ItemTemplateID": remains}, "expect": 1})

    out = {
        "about": "DR-663 (owner 2026-12-07): trophy mobs drop their finished house trophy on every kill instead of "
                 "remains for a Taxidermist. New trophy items for the remains-only mobs, their remains rows removed; "
                 "mobs that already dropped a trophy at 5% now always drop it. Barracuda and Voracious Barracuda "
                 "keep their old chance. Made by make_trophy_drops_edits.py. " + " ".join(notes),
        "issue": "DR-663",
        "vars": {},
        "edits": edits,
    }
    target = Path(__file__).with_name("trophy-drops-2026-12-07.edits.json")
    target.write_text(json.dumps(out, indent=1, ensure_ascii=False) + "\n", encoding="utf-8")
    print(f"{len(edits)} edits -> {target}")
    for n in notes:
        print("note:", n)


if __name__ == "__main__":
    main(sys.argv[1], sys.argv[2])
