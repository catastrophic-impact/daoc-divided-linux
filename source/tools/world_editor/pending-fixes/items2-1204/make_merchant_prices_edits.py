"""items2 2026-12-04: merchant prices that are free or a few copper, in all three realms.

Most of these came from DR-586 (merchant-realm-2026-11-29), which pointed each merchant row at a realm-correct twin
of the same name but did not compare prices. Four rules, each per row and reported:

A. Coin merchants (DOL.GS.GameMerchant) selling an item priced 0 whose same-name, same-type twin has a price:
   copy the twin's price (and its charges, where the twin has more). Also the unsold twins of the same group, so
   the realm copies agree. Medallions of passage, market return tokens and the launch pet rewards have no priced
   twin and stay free (by design).
B. Bountycraft products (PackageID OfflineBountycraft, Price 0) sold for coin on the Pictslayer merchants. Their
   Price stays 0 (a craftable item with a coin value would turn Bounty Points into gold); each list row is pointed
   at a new shop copy `<id>_shop` priced like the rest of that list (the most common price of its other weapons).
C. Placeholder prices on coin merchants: items level 20+ (weapons, armor, jewelry) priced under 1,000 copper.
   Price = median of same-name twins priced 1,000+; else median of coin-merchant items with the same Object_Type
   and Item_Type within 2 levels. Charged stones / totems / crystals (100-400, the same in all realms) and poisons
   are left alone.
D. Darkness Falls Blood Seal Quartermasters (GameBountyMerchant, price = Bounty Points): every row is 5,000 BP in
   Albion; DR-586 twins made three Mid/Hib hauberks free and five Searing Fiend pieces 75,438 BP. Set those items
   to 5,000 (they are sold nowhere else). The Hibernian list's two hauberks are chain (Object_Type 35), which no
   Hibernian can wear; point them at the scale copies (`_all2`, Object_Type 38) at 5,000.

Usage: make_merchant_prices_edits.py <world.sqlite3.db> <out.edits.json> <report.json>
"""
import collections, json, sqlite3, statistics, sys

COIN = 'DOL.GS.GameMerchant'
SKIP_PREFIX = ('Serous_', 'Encrusted_', 'Polished_', 'Carved_', 'Embossed_', 'Smooth_', 'Imbued_', 'Luminescent_',
               'Pulsing_', 'Tiny_Crystal', 'Small_Crystal', 'Crystal_of', 'Precious_Crystal')
SKIP_WORDS = ('poison', 'venom', 'serum', 'essence of')
BP_TARGET = 5000


def main(db, out, report):
    c = sqlite3.connect(f'file:{db}?mode=ro', uri=True)
    cols = ['Id_nb', 'Name', 'Realm', 'Price', 'Level', 'Object_Type', 'Item_Type', 'PackageID', 'Charges',
            'MaxCharges']
    items = {r[0].lower(): dict(zip(cols, r)) for r in c.execute(f"select {','.join(cols)} from ItemTemplate")}
    twins = collections.defaultdict(list)
    for t in items.values():
        twins[((t['Name'] or '').lower().strip(), t['Object_Type'], t['Item_Type'])].append(t)
    list_cls = collections.defaultdict(set)
    for lst, cls in c.execute("""select lower(coalesce(nullif(m.ItemsListTemplateID,''),t.ItemsListTemplateID)), m.ClassType
            from Mob m left join NpcTemplate t on t.TemplateId=m.NPCTemplateID
            where coalesce(nullif(m.ItemsListTemplateID,''),nullif(t.ItemsListTemplateID,'')) is not null"""):
        list_cls[lst].add(cls)
    mrows = [dict(zip(['ItemListID', 'ItemTemplateID', 'PageNumber', 'SlotPosition', 'MerchantItem_ID'], r)) for r in
             c.execute("select ItemListID, ItemTemplateID, PageNumber, SlotPosition, MerchantItem_ID from MerchantItem")]
    coin_lists = {l for l, cl in list_cls.items() if COIN in cl}
    coin_sold = collections.defaultdict(set)
    for m in mrows:
        if m['ItemListID'].lower() in coin_lists:
            coin_sold[m['ItemTemplateID'].lower()].add(m['ItemListID'])

    item_set, rep = {}, collections.defaultdict(list)

    def set_item(idnb, **kw):
        t = items[idnb.lower()]
        changes = {k: v for k, v in kw.items() if t[k] != v}
        if changes:
            item_set.setdefault(t['Id_nb'], {}).update(changes)
        return changes

    edits = []
    # --- A: free items with a priced twin
    for key, t in items.items():
        if t['Price'] > 0 or key not in coin_sold or (t['PackageID'] or '') == 'OfflineBountycraft':
            continue
        group = twins[((t['Name'] or '').lower().strip(), t['Object_Type'], t['Item_Type'])]
        priced = [x for x in group if x['Price'] > 0]
        if not priced:
            rep['A_left_free_no_twin'].append(t['Id_nb'])
            continue
        price = int(statistics.median(x['Price'] for x in priced))
        best = max(priced, key=lambda x: x['MaxCharges'])
        for x in group:
            if x['Price'] <= 0:
                kw = {'Price': price}
                if x['MaxCharges'] > 0 and best['MaxCharges'] > x['MaxCharges']:
                    kw.update(Charges=best['MaxCharges'], MaxCharges=best['MaxCharges'])
                ch = set_item(x['Id_nb'], **kw)
                if ch:
                    rep['A_twin_price'].append({'item': x['Id_nb'], 'name': x['Name'], 'set': ch,
                                                'from': [p['Id_nb'] for p in priced]})

    # --- B: Bountycraft products sold for coin -> priced shop copies
    for m in mrows:
        lst = m['ItemListID'].lower()
        t = items.get(m['ItemTemplateID'].lower())
        if lst not in coin_lists or not t or t['Price'] > 0 or (t['PackageID'] or '') != 'OfflineBountycraft':
            continue
        mates = [items[x['ItemTemplateID'].lower()]['Price'] for x in mrows
                 if x['ItemListID'].lower() == lst and x['ItemTemplateID'].lower() in items
                 and items[x['ItemTemplateID'].lower()]['Price'] > 0
                 and items[x['ItemTemplateID'].lower()]['Object_Type'] not in (0, 41)]
        if not mates:
            rep['B_left_no_list_price'].append((m['ItemListID'], t['Id_nb']))
            continue
        price = collections.Counter(mates).most_common(1)[0][0]
        new = t['Id_nb'] + '_shop'
        if new.lower() not in items and not any(e.get('key') == new for e in edits):
            edits.append({'table': 'ItemTemplate', 'copy': t['Id_nb'], 'key': new,
                          'set': {'Price': price, 'Description': f"Shop copy of {t['Id_nb']} (items2 2026-12-04)"}})
        edits.append({'table': 'MerchantItem', 'key': m['MerchantItem_ID'], 'set': {'ItemTemplateID': new}})
        rep['B_shop_copies'].append({'list': m['ItemListID'], 'from': t['Id_nb'], 'to': new, 'price': price})

    # --- C: placeholder prices
    pool = collections.defaultdict(list)
    for key, t in items.items():
        if key in coin_sold and t['Price'] >= 1000:
            pool[(t['Object_Type'], t['Item_Type'])].append(t)
    by_name = {}  # same name in another realm gets the same price
    for key, t in sorted(items.items()):
        if key not in coin_sold or t['Level'] < 20 or not (0 < t['Price'] < 1000) or t['Object_Type'] == 0:
            continue
        if t['Id_nb'].startswith(SKIP_PREFIX) or any(w in (t['Name'] or '').lower() for w in SKIP_WORDS):
            continue
        group = [x for x in twins[((t['Name'] or '').lower().strip(), t['Object_Type'], t['Item_Type'])]
                 if x['Price'] >= 1000]
        nm = (t['Name'] or '').lower().strip()
        if nm in by_name:
            price, how = by_name[nm]
        elif group:
            price, how = int(statistics.median(x['Price'] for x in group)), 'twin ' + ','.join(x['Id_nb'] for x in group[:3])
        else:
            near = [x['Price'] for x in pool[(t['Object_Type'], t['Item_Type'])] if abs(x['Level'] - t['Level']) <= 2]
            if len(near) < 3:
                rep['C_left_no_reference'].append(t['Id_nb'])
                continue
            price, how = int(statistics.median(near)), f'median of {len(near)} coin-merchant items, same type, level +-2'
        by_name.setdefault(nm, (price, how))
        ch = set_item(t['Id_nb'], Price=price)
        if ch:
            rep['C_placeholder'].append({'item': t['Id_nb'], 'name': t['Name'], 'level': t['Level'],
                                         'was': t['Price'], 'price': price, 'how': how,
                                         'lists': sorted(coin_sold[key])[:4]})

    # --- D: DF blood seal BP stores
    for m in mrows:
        if not m['ItemListID'].lower().startswith('lv_store_df_blood_'):
            continue
        t = items.get(m['ItemTemplateID'].lower())
        if not t:
            continue
        hib = m['ItemListID'].lower().endswith('_hib')
        if hib and t['Object_Type'] == 35:  # chain: no Hibernian wears it
            scale = [x for x in twins[((t['Name'] or '').lower(), 38, t['Item_Type'])]]
            if len(scale) == 1:
                s = scale[0]
                edits.append({'table': 'MerchantItem', 'key': m['MerchantItem_ID'], 'set': {'ItemTemplateID': s['Id_nb']}})
                set_item(s['Id_nb'], Price=BP_TARGET)
                rep['D_hib_scale'].append({'row': m['MerchantItem_ID'], 'from': t['Id_nb'], 'to': s['Id_nb']})
                continue
            rep['D_hib_chain_left'].append(t['Id_nb'])
        if t['Price'] != BP_TARGET:
            other = [x for x in coin_sold.get(t['Id_nb'].lower(), ())]
            if other:
                rep['D_left_also_coin'].append((t['Id_nb'], other))
                continue
            ch = set_item(t['Id_nb'], Price=BP_TARGET)
            if ch:
                rep['D_bp_price'].append({'item': t['Id_nb'], 'name': t['Name'], 'was': t['Price']})

    for idnb, s in sorted(item_set.items()):
        edits.append({'table': 'ItemTemplate', 'key': idnb, 'set': s})
    json.dump(edits, open(out, 'w'), indent=1)
    json.dump(rep, open(report, 'w'), indent=1, default=str)
    print(f'{len(edits)} edits -> {out}')
    for k, v in rep.items():
        print(f'  {k}: {len(v)}')


if __name__ == '__main__':
    main(*sys.argv[1:4])
