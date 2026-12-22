"""Merchant pass 2026-11-13: put unsold merchant lists on NPCs.

Owner choices (2026-11-13): Dragonslayer gear for gold, Champion weapons for bounty points (no CL check),
Labyrinth + Legendary weapons on a stopgap gold merchant until the Labyrinth is populated.

Usage: python -I make_merchant_pass_edits.py <world.db> <out.edits.json>
Reads the world read-only and writes a World Workshop edits file.
"""
import json
import sqlite3
import sys
import uuid

GOLD = 10000  # copper per gold
PKG = "DR merchant pass 2026-11-13"

# Ring offsets around an anchor so NPCs don't stack.
RING = [(0, 0), (160, 0), (-160, 0), (0, 160), (0, -160), (115, 115), (-115, -115), (115, -115), (-115, 115)]

# Anchors: EoD Trishy / Brohd / Overseer Muircholaich spots; bounty merchants for Champion weaponsmiths.
ANCHOR = {1: (10, 35290, 28786, 8256), 2: (101, 34850, 33902, 8002), 3: (201, 31257, 33186, 7968)}
BP_ANCHOR = {1: (10, 31935, 27757, 8000), 2: (101, 31182, 27479, 8819), 3: (201, 33516, 37331, 8024)}
REALM_NAME = {1: "Albion", 2: "Midgard", 3: "Hibernia"}
SHORT = {1: "Alb", 2: "Mid", 3: "Hib"}


def main(db_path, out_path):
    c = sqlite3.connect(f"file:{db_path}?mode=ro", uri=True)
    items = {r[0]: {"Price": r[1], "Realm": r[2], "Name": r[3]} for r in
             c.execute("select Id_nb, Price, Realm, Name from ItemTemplate")}
    lower_items = {k.lower(): k for k in items}
    used_lists = {(r[0] or "").lower() for r in
                  c.execute("select ItemsListTemplateID from Mob union select ItemsListTemplateID from NpcTemplate")}
    lists = {}
    for l, i, p, s in c.execute("select ItemListID, ItemTemplateID, PageNumber, SlotPosition from MerchantItem"):
        lists.setdefault(l, []).append((i, p, s))
    sold_elsewhere = {(i or "").lower() for l, rows in lists.items() if l.lower() in used_lists for i, _, _ in rows}
    for l in ("trishy", "brohd"):
        assert l not in used_lists, l

    edits = []
    priced = {}

    def price(list_id, copper, only_zero=False):
        for i, _, _ in lists[list_id]:
            key = lower_items.get((i or "").lower())
            if not key or key.lower() in sold_elsewhere or key in priced:
                continue
            cur = items[key]["Price"] or 0
            if only_zero and cur > 0:
                continue
            if cur != copper:
                priced[key] = copper
                edits.append({"table": "ItemTemplate", "key": key, "set": {"Price": copper}})

    def models(region, realm):
        rows = c.execute("select Model from Mob where Region=? and Realm=? and ClassType like '%Merchant%' "
                         "and Model>0 limit 40", (region, realm)).fetchall()
        return [r[0] for r in rows] or [32]

    def npc(name, guild, cls, list_id, anchor, slot, realm):
        region, x, y, z = anchor
        dx, dy = RING[slot]
        m = models(region, realm)
        edits.append({"table": "Mob", "insert": {
            "Mob_ID": str(uuid.uuid5(uuid.NAMESPACE_URL, f"dr-merchant-pass/{list_id}/{name}")),
            "ClassType": cls, "Name": name, "Guild": guild, "Realm": realm, "Region": region,
            "X": x + dx, "Y": y + dy, "Z": z, "Heading": 0, "Model": m[slot % len(m)], "Size": 50,
            "Level": 50, "Speed": 0, "RespawnInterval": 0, "RoamingRange": 0, "AggroLevel": 0, "AggroRange": 0,
            "Flags": 16, "MeleeDamageType": 1, "Strength": 30, "Constitution": 30, "Dexterity": 30,
            "Quickness": 30, "Intelligence": 30, "Piety": 30, "Empathy": 30, "Charisma": 30,
            "ItemsListTemplateID": list_id, "PackageID": PKG, "BodyType": 0, "Race": 0, "Gender": 0,
        }})

    def add_rows(list_id, ids, start_count):
        n = start_count
        for key in ids:
            edits.append({"table": "MerchantItem", "insert": {
                "MerchantItem_ID": str(uuid.uuid5(uuid.NAMESPACE_URL, f"dr-merchant-pass/{list_id}/{key}")),
                "ItemListID": list_id, "ItemTemplateID": key, "PageNumber": n // 30, "SlotPosition": n % 30}})
            n += 1
        assert n <= 150, (list_id, n)

    # 1. Dragonslayer gear, gold.
    dragon = {1: ("AlbionDragonItems", "AlbionDragonWeapons"), 2: ("MidgardDragonItems", "MidgardDragonWeapons"),
              3: ("HiberniaDragonItems", "HiberniaDragonWeapons")}
    for realm, (armor, weap) in dragon.items():
        a = ANCHOR[realm]
        npc("Dragonslayer Armorer", "Order of Dragonslayers", "DOL.GS.GameMerchant", armor, a, 1, realm)
        npc("Dragonslayer Weaponsmith", "Order of Dragonslayers", "DOL.GS.GameMerchant", weap, a, 2, realm)
        price(armor, 50 * GOLD)
        price(weap, 100 * GOLD)

    # Trishy (Camelot) and Brohd (Jordheim), the EoD dragon raid gear merchants, now for gold.
    npc("Trishy", "Order of Dragonslayers", "DOL.GS.GameMerchant", "Trishy", ANCHOR[1], 0, 1)
    npc("Brohd", "Order of Dragonslayers", "DOL.GS.GameMerchant", "Brohd", ANCHOR[2], 0, 2)
    trishy_have = {i.lower() for i, _, _ in lists["Trishy"]}
    extra = [lower_items[i.lower()] for i, _, _ in lists["Alb_Dragon_Scale"]
             if i.lower() in lower_items and i.lower() not in trishy_have and i.lower() not in sold_elsewhere]
    extra = list(dict.fromkeys(extra))
    max_slot = max(p * 30 + s for _, p, s in lists["Trishy"]) + 1
    add_rows("Trishy", extra, max_slot)
    lists["Trishy"] += [(k, 0, 0) for k in extra]
    price("Trishy", 150 * GOLD)
    price("Brohd", 150 * GOLD)
    # EoD's dragon merchants also sold respec stones for scales; for gold at Price 0 they'd be free respecs.
    for (mid,) in c.execute("select MerchantItem_ID from MerchantItem where ItemListID in ('Trishy','Brohd') "
                            "and lower(ItemTemplateID) like 'respec%'"):
        edits.append({"table": "MerchantItem", "delete": mid})

    # 2. Champion weapons, bounty points (GameBountyMerchant: Price = BP; no Champion Level check).
    for realm, l in {1: "AlbChampWeapons", 2: "MidChampWeapons", 3: "HibChampWeapons"}.items():
        npc("Champion Weaponsmith", "Bounty Point Merchant", "DOL.GS.GameBountyMerchant", l, BP_ANCHOR[realm], 1,
            realm)
        price(l, 2500)

    # 3. Labyrinth + Legendary weapons, stopgap gold merchants.
    for realm, l in {1: "AlbLabWeaps", 2: "MidLabWeaps", 3: "HibLabWeaps"}.items():
        npc("Labyrinth Relic Trader", "Labyrinth Weapons", "DOL.GS.GameMerchant", l, ANCHOR[realm], 3, realm)
        price(l, 100 * GOLD)
    for realm in (1, 2, 3):
        new_list = f"LegendaryWeapons_{SHORT[realm]}"
        assert new_list not in lists
        ids = []
        for src in ("LegendaryHeatWeapons", "LegendaryMatterWeapons"):
            for i, _, _ in sorted(lists[src], key=lambda r: (r[1], r[2])):
                key = lower_items.get(i.lower())
                if key and items[key]["Realm"] == realm and key not in ids:
                    ids.append(key)
        add_rows(new_list, ids, 0)
        lists[new_list] = [(k, 0, 0) for k in ids]
        npc("Legendary Weaponsmith", "Legendary Weapons", "DOL.GS.GameMerchant", new_list, ANCHOR[realm], 4, realm)
        price(new_list, 325 * GOLD, only_zero=True)

    # 4. Pictslayer gear: EoD Overseer spots for Mid/Hib, beside the dragon merchants in Camelot.
    npc("Overseer Aldwyn", "Pictslayer Merchant", "DOL.GS.GameMerchant", "Pictslayer_Alb", ANCHOR[1], 5, 1)
    npc("Overseer Feredach", "Pictslayer Merchant", "DOL.GS.GameMerchant", "Pictslayer_Mid", (101, 29612, 27743, 8839),
        0, 2)
    npc("Overseer Muircholaich", "Pictslayer Merchant", "DOL.GS.GameMerchant", "Pictslayer_Hib", ANCHOR[3], 0, 3)
    for l in ("Pictslayer_Alb", "Pictslayer_Mid", "Pictslayer_Hib"):
        price(l, 100 * GOLD, only_zero=True)

    # 5. Hibernia strong elixirs, beside the Tir na Nog alchemist.
    npc("Apothecary Siofra", "Potions", "DOL.GS.GameMerchant", "SpecialPotions", (201, 32285, 35030, 7728), 1, 3)  # 160 E of Aslander was inside the wall (DR spawncheck 2026-11-17)

    # 6. Mythirians nobody can get: add to the shared Mythirians list (realm Mythirian merchants + drop generator).
    have = {i.lower() for i, _, _ in lists["Mythirians"]}
    acc = json.load(open(sys.argv[3])) if len(sys.argv) > 3 else {"live_matched": []}
    myth = []
    for r in acc.get("live_matched", []) + acc.get("ours_only_unobtainable", []):
        key = r.get("our_id_nb") or ""
        if r.get("slot") != "Mythirian" or " " in key or key.lower() in have or key.lower() in sold_elsewhere:
            continue
        if r.get("artifact"):
            continue
        k = lower_items.get(key.lower())
        if k and k not in myth:
            myth.append(k)
    max_slot = max(p * 30 + s for _, p, s in lists["Mythirians"]) + 1
    add_rows("Mythirians", myth, max_slot)
    lists["Mythirians"] += [(k, 0, 0) for k in myth]
    zero_myth = [k for k in myth if not items[k]["Price"]]
    paid = sorted(items[lower_items[i.lower()]]["Price"] for i, _, _ in lists["Mythirians"]
                  if i.lower() in lower_items and items[lower_items[i.lower()]]["Price"])
    median = paid[len(paid) // 2] if paid else 100 * GOLD
    for k in zero_myth:
        edits.append({"table": "ItemTemplate", "key": k, "set": {"Price": median}})

    json.dump(edits, open(out_path, "w"), indent=1)
    kinds = {}
    for e in edits:
        kinds[(e["table"], "insert" if "insert" in e else "set")] = kinds.get(
            (e["table"], "insert" if "insert" in e else "set"), 0) + 1
    print(json.dumps({str(k): v for k, v in kinds.items()}), "mythirians added", len(myth),
          "zero-price mythirians", len(zero_myth), "trishy extra", len(extra))


if __name__ == "__main__":
    main(sys.argv[1], sys.argv[2])
