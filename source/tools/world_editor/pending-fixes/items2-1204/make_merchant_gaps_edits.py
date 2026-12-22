"""items2 2026-12-04: merchant rows one realm has and another lacks (cross-realm check of capital and BP stores).

- Hibernian cloth dye list 77793019 (Tir na Nog) sells every cloth dye except dark blue; Alb and Mid sell it.
  Add dark_blue_cloth_dye3 (Realm 3, 165000, the same price as the others).
- Bounty Point jewelry stores: Albion sells 5 realm-0 cloaks at slots 25-29. Hibernia has none of them, Midgard
  lacks Cloak of the Arch Etheralist (its slot 25 is empty). Add them at the same slots.
- Darkness Falls Blood Seal store: Alb and Mid sell the realm-0 Basalt Buckler of Oblivion and Brimstone Shield
  of Chaos; Hibernia does not. Add them at slots 24-25.

Every row is only added if the list does not already have that item and the slot is free.
Usage: make_merchant_gaps_edits.py <world.sqlite3.db> <out.edits.json>
"""
import json, sqlite3, sys

ADD = [
    ('77793019', 'dark_blue_cloth_dye3', 0, 23),
    ('lv_store_bp_jewelry_hib', 'CloakoftheArchEtheralist', 0, 25),
    ('lv_store_bp_jewelry_hib', 'TornCloakofPower', 0, 26),
    ('lv_store_bp_jewelry_hib', "Cloak_of_Thor's_Favored", 0, 27),
    ('lv_store_bp_jewelry_hib', 'SpraggonDefendersCloak', 0, 28),
    ('lv_store_bp_jewelry_hib', 'TomteDefendersCloak', 0, 29),
    ('lv_store_bp_jewelry_mid', 'CloakoftheArchEtheralist', 0, 25),
    ('lv_store_df_blood_hib', 'bounty_basalt_buckler_of_oblivion_all', 0, 24),
    ('lv_store_df_blood_hib', 'bounty_brimstone_shield_of_chaos_all', 0, 25),
]


def main(db, out):
    c = sqlite3.connect(f'file:{db}?mode=ro', uri=True)
    edits = []
    for lst, item, page, slot in ADD:
        assert c.execute('select 1 from ItemTemplate where Id_nb=?', (item,)).fetchone(), item
        if c.execute('select 1 from MerchantItem where ItemListID=? and ItemTemplateID=?', (lst, item)).fetchone():
            print('already sold', lst, item)
            continue
        assert not c.execute('select 1 from MerchantItem where ItemListID=? and PageNumber=? and SlotPosition=?',
                             (lst, page, slot)).fetchone(), (lst, slot)
        edits.append({'table': 'MerchantItem', 'insert': {
            'MerchantItem_ID': f'items2-1204-{lst}-{slot}', 'ItemListID': lst, 'ItemTemplateID': item,
            'PageNumber': page, 'SlotPosition': slot}})
    json.dump(edits, open(out, 'w'), indent=1)
    print(f'{len(edits)} edits -> {out}')


if __name__ == '__main__':
    main(*sys.argv[1:3])
