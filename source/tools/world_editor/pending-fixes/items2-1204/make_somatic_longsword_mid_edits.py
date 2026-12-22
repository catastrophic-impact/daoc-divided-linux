"""items2 2026-12-04: Midgard recipe 13304 "Somatic Long Sword" has no CraftedItem row and no product.

The stock 1.130 client lists 12,547 recipes; every one of them has a CraftedItem row with the same id in the test
world except Midgard Weaponcraft 13304. DR-168's generator (discord-1123/make_dr168_items_edits.py) skipped it with
"no Legendary sibling for Long Sword" because the Midgard rows say "Longsword". The Midgard Entropic Longsword
(13303) was built from Lithic_Longsword; the Somatic one is the same item with the Somatic proc (92128), exactly as
every other Somatic/Entropic pair (e.g. Somatic_Double_Bladed_Axe_dr168_r2).

Ingredients are the client's recipe 13304: arcanium exceptional long sword x1, Otherworldly Ore x20, Pound of Flesh
x1, volatile Spirit arcanium weapon tincture x3, perfect fiery essence jewel x3, arcanium metal bars x40.

Usage: make_somatic_longsword_mid_edits.py <world.sqlite3.db> <out.edits.json>
"""
import json, sqlite3, sys, uuid

NS = uuid.UUID('7f1d9a52-5d0c-4f43-9a51-1204a11c0de2')
NEW = 'Somatic_Long_Sword_dr168_r2'
INGREDIENTS = [
    ('arcanium_exceptional_long_sword2', 1),
    ('otherworldly_ore', 20),
    ('pound_of_flesh', 1),
    ('volatile_spirit_arcanium_weapon_tincture2', 3),
    ('perfect_Fiery_Essence_Jewel2', 3),
    ('arcanium_metal_bars', 40),
]


def main(db, out):
    c = sqlite3.connect(f'file:{db}?mode=ro', uri=True)
    if c.execute("select 1 from CraftedItem where CraftedItemID='13304'").fetchone():
        raise SystemExit('recipe 13304 already exists')
    if c.execute("select 1 from ItemTemplate where Id_nb=?", (NEW,)).fetchone():
        raise SystemExit(f'{NEW} already exists')
    src = c.execute("select ProcSpellID, Realm from ItemTemplate where Id_nb='Entropic_Longsword_dr168_r2'").fetchone()
    assert src == (92127, 2), src
    for idnb, _ in INGREDIENTS:
        assert c.execute("select 1 from ItemTemplate where Id_nb=?", (idnb,)).fetchone(), idnb
    assert c.execute("select 1 from Spell where SpellID=92128").fetchone()
    edits = [
        {'table': 'ItemTemplate', 'copy': 'Entropic_Longsword_dr168_r2', 'key': NEW,
         'set': {'Name': 'Somatic Long Sword', 'ProcSpellID': 92128}},
        {'table': 'CraftedItem', 'insert': {'CraftedItemID': '13304', 'CraftedItem_ID': '13304', 'Id_nb': NEW,
                                            'CraftingLevel': 1099, 'CraftingSkillType': 1, 'MakeTemplated': 0}},
    ]
    for idnb, count in INGREDIENTS:
        edits.append({'table': 'CraftedXItem', 'insert': {
            'CraftedXItem_ID': str(uuid.uuid5(NS, f'{NEW}|{idnb}')), 'CraftedItemId_nb': NEW,
            'IngredientId_nb': idnb, 'Count': count}})
    json.dump(edits, open(out, 'w'), indent=1)
    print(f'{len(edits)} edits -> {out}')


if __name__ == '__main__':
    main(*sys.argv[1:3])
