"""DR-586 (2026-11-29): merchants sell items a player of the merchant's realm cannot equip.

For each MerchantItem on a list whose NPCs all belong to one realm R, where the item's Realm is another realm:
  1. a same-name row with Realm R (or 0) and the same Object_Type/Item_Type exists (else the same slot in a type R
     can use) -> point the row at it (or delete the row when the list already sells that twin);
  2. no twin and the Object_Type is R-only (e.g. Hibernian Blades on a Hibernian list) -> the item row's Realm is
     wrong: set ItemTemplate.Realm = R;
  3. no twin and the Object_Type belongs to another realm only -> delete the MerchantItem row;
  4. anything else is reported, not changed.
The shared list lv_store_faction (one Faction Quartermaster per realm) is split into lv_store_faction_<realm>.
Usage: make_merchant_realm_edits.py <world.sqlite3.db> <out.edits.json> <report.json>
"""
import collections, json, sqlite3, sys

ONLY = {1: {2, 3, 4, 6, 7, 9, 10, 24, 36}, 2: {11, 12, 13, 14, 15, 16, 17, 25}, 3: {18, 19, 20, 21, 22, 23, 26, 37, 38}}
SUFFIX = {1: 'alb', 2: 'mid', 3: 'hib'}


def only_realm(ot):
    for r, s in ONLY.items():
        if ot in s:
            return r
    return None


def main(db, out, report):
    c = sqlite3.connect(f'file:{db}?mode=ro', uri=True)
    lists = collections.defaultdict(set)
    for lid, realm in c.execute("select lower(ItemsListTemplateID), Realm from Mob where coalesce(ItemsListTemplateID,'')<>''"):
        lists[lid].add(realm)
    for lid, realm in c.execute("select lower(t.ItemsListTemplateID), m.Realm from NpcTemplate t join Mob m on m.NPCTemplateID=t.TemplateId where coalesce(t.ItemsListTemplateID,'')<>''"):
        lists[lid].add(realm)
    items, byname = {}, collections.defaultdict(list)
    for idnb, name, realm, ot, it, lvl in c.execute("select Id_nb, Name, Realm, Object_Type, Item_Type, Level from ItemTemplate"):
        items[idnb.lower()] = (idnb, name, realm, ot, it, lvl)
        byname[(name or '').lower()].append((idnb, realm, ot, it, lvl))
    sells = collections.defaultdict(set)
    rows = list(c.execute("select lower(ItemListID), ItemTemplateID, MerchantItem_ID, PageNumber, SlotPosition from MerchantItem"))
    for lid, tid, *_ in rows:
        sells[lid].add(tid.lower())
    edits, rep, realm_fix = [], collections.defaultdict(list), {}
    for lid, tid, mid, page, slot in rows:
        rs = {r for r in lists.get(lid, ()) if r in (1, 2, 3)}
        key = tid.lower()
        if len(rs) != 1 or key not in items or lid == 'lv_store_faction':
            continue
        R = next(iter(rs))
        idnb, name, realm, ot, it, lvl = items[key]
        if realm in (0, None) or realm == R:
            continue
        twins = [t for t in byname[(name or '').lower()] if t[1] in (R, 0) and t[2] == ot and t[3] == it]
        if not twins:  # same name in the list realm's own weapon/armor type (Albion two-hander -> Midgard axe)
            twins = [t for t in byname[(name or '').lower()] if t[1] in (R, 0) and (t[3] == it or {t[3], it} <= {10, 11, 12}) and only_realm(t[2]) in (R, None)]
        twins.sort(key=lambda t: (t[1] != R, abs((t[4] or 0) - (lvl or 0))))
        if twins:
            to = twins[0][0]
            if to.lower() in sells[lid]:
                edits.append({"table": "MerchantItem", "delete": mid})
                rep['twin_already_sold_deleted'].append([lid, idnb, to])
            else:
                edits.append({"table": "MerchantItem", "key": mid, "set": {"ItemTemplateID": to}})
                sells[lid].add(to.lower())
                rep['swapped_to_twin'].append([lid, idnb, to])
            continue
        owner = only_realm(ot)
        if owner == R:
            realm_fix.setdefault(idnb, R)
            rep['item_realm_set'].append([lid, idnb, realm, R])
        elif owner is not None:
            edits.append({"table": "MerchantItem", "delete": mid})
            rep['other_realm_type_deleted'].append([lid, idnb, ot])
        else:
            rep['left_unchanged'].append([lid, idnb, name, realm, R, ot])
    for idnb, R in sorted(realm_fix.items()):
        edits.append({"table": "ItemTemplate", "key": idnb, "set": {"Realm": R}})
    # split the shared faction list
    fac = list(c.execute("select m.ItemTemplateID, m.PageNumber, m.SlotPosition, it.Realm from MerchantItem m join ItemTemplate it on lower(it.Id_nb)=lower(m.ItemTemplateID) where lower(m.ItemListID)='lv_store_faction' order by m.PageNumber, m.SlotPosition"))
    for R, suf in SUFFIX.items():
        new = f'lv_store_faction_{suf}'
        keep = [f for f in fac if f[3] in (0, R)]
        for n, (tid, *_r) in enumerate(keep):
            edits.append({"table": "MerchantItem", "insert": {"ItemListID": new, "ItemTemplateID": tid, "PageNumber": n // 30, "SlotPosition": n % 30, "MerchantItem_ID": f'dr586-{suf}-{n:03d}'}})
        for (mob,) in c.execute("select Mob_ID from Mob where lower(ItemsListTemplateID)='lv_store_faction' and Realm=?", (R,)):
            edits.append({"table": "Mob", "key": mob, "set": {"ItemsListTemplateID": new}})
        rep['faction_split'].append([new, len(keep)])
    json.dump(edits, open(out, 'w'), indent=1)
    json.dump({k: v for k, v in rep.items()}, open(report, 'w'), indent=1)
    print({k: len(v) for k, v in rep.items()}, 'edits', len(edits))


if __name__ == '__main__':
    main(*sys.argv[1:4])
