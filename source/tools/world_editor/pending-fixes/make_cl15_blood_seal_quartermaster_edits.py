"""Put the CL15 Darkness Falls weapons on each realm's Blood Seal Quartermaster too (DR-296, owner 2026-12-08).

Discord 12/08: the Blood Seal Quartermasters (lv_store_df_blood_alb/mid/hib, outside the capitals) sell only DF
armour; the reporter asked for the CL15 weapons there as well. They already sell for 25 Diamond Seals at the Blood
Weapon Merchants Cruo / Blodo / Fuilo (cl15_blood_weapons_<realm>, make_cl15_blood_weapons_edits.py), which stay.

The Quartermasters are GameBountyMerchants: ItemTemplate.Price is the bounty point cost, and the Diamond Seal
merchants read the same column as their seal count. So each weapon gets a copy (Id_nb + "_bloodseal") priced like
the rest of the Blood Seal gear (BP_PRICE), and the copies go on the Quartermaster of the same realm, in the order the
Blood Weapon Merchant lists them. No Champion Level requirement is added.

    python -I make_cl15_blood_seal_quartermaster_edits.py <world db> > cl15-blood-seal-quartermaster-<date>.edits.json
"""
import json
import sqlite3
import sys

BP_PRICE = 5000  # every other Blood Seal Quartermaster item costs 5000
SUFFIX = "_bloodseal"
REALM_TAG = ("alb", "mid", "hib")


def main(db):
    c = sqlite3.connect(f"file:{db}?mode=ro", uri=True)
    lists = {}
    for tag in REALM_TAG:
        lists[tag] = [r[0] for r in c.execute(
            "select ItemTemplateID from MerchantItem where ItemListID=? order by PageNumber, SlotPosition",
            (f"cl15_blood_weapons_{tag}",))]
    weapons = sorted({i for ids in lists.values() for i in ids})
    edits = [{"table": "ItemTemplate", "copy": True, "where": {"Id_nb": {"in": weapons}}, "key": "{Id_nb}" + SUFFIX,
              "set": {"Price": BP_PRICE}, "expect": len(weapons)}]
    for tag in REALM_TAG:
        edits.append({"recipe": "merchant_list", "list": f"lv_store_df_blood_{tag}",
                      "items": [i + SUFFIX for i in lists[tag]]})
    doc = {
        "about": "DR-296 (owner 2026-12-08, Discord BornToReignGamingYT): the CL15 Darkness Falls weapons also on each "
                 "realm's Blood Seal Quartermaster, as bounty-point copies at %d BP like the rest of its gear. The "
                 "25 Diamond Seal Blood Weapon Merchants stay. Made by make_cl15_blood_seal_quartermaster_edits.py."
                 % BP_PRICE,
        "issue": "DR-296",
        "vars": {},
        "edits": edits,
    }
    json.dump(doc, sys.stdout, indent=1)


if __name__ == "__main__":
    main(sys.argv[1])
