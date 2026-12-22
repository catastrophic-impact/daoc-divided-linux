"""items3 2026-12-04, DR-617: give the two unsourced crafting ingredients a source.

Two separate edits files, so the owner can take one and not the other:

dr617-diamond-seal-2026-12-04.edits.json
  cleansed diamond seal (`cleansed_diamond_seal`) is the only missing input of crushed diamond seal dust (spellcraft
  801; recipes 4821 Alb / 11701 Mid / 18741 Hib), which feeds etched aquamarine eye (1009). No live source exists
  (the row's own Description is "Non Public"; no Herald/DAoC Buddy/daoc.gg row). Its other inputs (bewitched
  hammer, arcane etching acid, flawless aquamarine) are sold on the shared Alchemist apprentice list `fadeb120-...`,
  which stands in all three realms' housing zones (24 NPCs: regions 2, 102, 202). So:
    - sell the seal on that same list (page 1, slot 6, the first free slot after Stardust), one row = all realms;
    - Realm 3 -> 0, so the row is neutral like the hammer/acid/aquamarine it sits beside (cross-realm rule);
    - Price 0 -> 4904, the same as the dust it makes (no live price exists; keeps the sell-back chain safe:
      dust and eye prices already equal the sum of their bought inputs without the seal).

dr617-demon-fragment-merchant-2026-12-04.edits.json   (owner's option B; live used ground spawns, see items3.md)
  Runed Demon Seal Fragment (`lvci_runed_demon_seal_fragment`) is the only input of the 9 Infernal Engineering
  siegecraft recipes (4093-4095, 9531-9533, 20799-20801). Live (patch 1.90, Grab Bag 2008-09-26): slow random
  ground spawns all over Agramon (our Ellan Vannin, zone 163), anyone may pick up/trade, destroyed on logout.
  The world has no ground-item spawner, so the data-only stand-in is the shared New Frontiers siege-material list
  `c3c8d32b-...` (Lenadariel Alb, Kharne Mid, Elsendra Hib), page 1 slot 3, price 50000 (5g, beside the frosted
  gem of condensation 50880). Note: the 9 products are inert items today (Object_Type 0, no ClassType/spell).

Every insert is only made if the list does not already sell the item and the slot is free.
Usage: make_dr617_seal_sources_edits.py <world.sqlite3.db> <out-folder>
"""
import json, os, sqlite3, sys

SEAL = 'cleansed_diamond_seal'
FRAG = 'lvci_runed_demon_seal_fragment'
ALCH = 'fadeb120-b4a0-4b27-8d77-0c483d01064d'
SIEGE = 'c3c8d32b-e5e3-43c6-9dd5-55ad97ac30e4'


def insert(c, lst, item, page, slot, tag):
    if c.execute('select 1 from MerchantItem where ItemListID=? and ItemTemplateID=?', (lst, item)).fetchone():
        print('already sold', lst, item)
        return []
    assert not c.execute('select 1 from MerchantItem where ItemListID=? and PageNumber=? and SlotPosition=?',
                         (lst, page, slot)).fetchone(), (lst, page, slot)
    return [{'table': 'MerchantItem', 'insert': {
        'MerchantItem_ID': f'items3-1204-{tag}-{page}-{slot}', 'ItemListID': lst, 'ItemTemplateID': item,
        'PageNumber': page, 'SlotPosition': slot}}]


def main(db, outdir):
    c = sqlite3.connect(f'file:{db}?mode=ro', uri=True)
    for item in (SEAL, FRAG):
        assert c.execute('select 1 from ItemTemplate where Id_nb=?', (item,)).fetchone(), item
    for lst in (ALCH, SIEGE):
        assert c.execute('select count(*) from Mob where ItemsListTemplateID=?', (lst,)).fetchone()[0] > 0, lst

    seal = [{'table': 'ItemTemplate', 'key': SEAL, 'set': {'Realm': 0, 'Price': 4904}}]
    seal += insert(c, ALCH, SEAL, 1, 6, 'dr617-seal')

    frag = [{'table': 'ItemTemplate', 'key': FRAG, 'set': {'Price': 50000}}]
    frag += insert(c, SIEGE, FRAG, 1, 3, 'dr617-frag')

    for name, edits in (('dr617-diamond-seal-2026-12-04', seal),
                        ('dr617-demon-fragment-merchant-2026-12-04', frag)):
        out = os.path.join(outdir, name + '.edits.json')
        json.dump(edits, open(out, 'w'), indent=1)
        print(f'{len(edits)} edits -> {out}')


if __name__ == '__main__':
    main(*sys.argv[1:3])
