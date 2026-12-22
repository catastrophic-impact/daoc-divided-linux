"""DR-587 (2026-11-29): spawned merchants whose merchant list has no MerchantItem rows.

For every spawned GameMerchant-type Mob of realm R (1-3) whose effective list (Mob.ItemsListTemplateID, else its
NpcTemplate's) is empty in our world:
  1. source list S = the EoD (src_eodb_*) rows of that same list id; else the list the same Mob_ID uses in EoD;
     else the list the same-name, same-guild merchant in the same region uses in EoD; else, for a poison merchant (guild says
     Poison/Toxins), the standard EoD 32-poison list (9704f11f, the list most EoD poison merchants use); else held.
  2. each source item is mapped to the realm-R row of our world: same name and Object_Type, Realm R preferred,
     then Realm 0 (poisons have one row per realm: minor_lethal_poison / ...2 / ...3). Any item without such a row
     holds the whole list (no list is filled half way).
  3. if S already has rows in our world and they are all Realm 0/R, the Mob is pointed at S (no new rows).
     Else, if every spawned user of the empty list is realm R and gets the same item set, the list is filled in
     place. Otherwise a per-realm list is made (dr587-<set>-<alb|mid|hib>) and the Mob is pointed at it, so a
     list never sells another realm's rows (same rule as make_merchant_realm_edits.py, DR-586).
Realm-0 merchants on these lists are held (no realm to pick rows for).
Also: Quartermaster Dreiki's NpcTemplate names list 'c61a2db1-...ba9bh' (typo; EoD has the same typo) where the
other two throne-room quartermasters use '...ba9b' (15 realm-0 horses): the template is pointed at the real list.
Also (DR-586 residue): the filled list 9704f11f (Albion poison rows) is still used by 2 Hibernian and 2 Midgard
poison merchants; they are pointed at the realm's dr587-poisons-all list.
Usage: make_empty_merchants_edits.py <world.sqlite3.db> <reference.sqlite3> <out.edits.json> <report.json>
"""
import collections, json, sqlite3, sys

SUF = {1: 'alb', 2: 'mid', 3: 'hib'}
DEFAULT_POISON = '9704f11f-6082-47b6-bd9e-99fc72f27237'
SETS = {'ee8d9f86-cdab-4345-b734-e07437056daf': 'poisons-low', 'b5163320-2b42-44ea-9376-8bf747b6a584': 'poisons-high',
        DEFAULT_POISON: 'poisons-all'}
DREIKI_TEMPLATE, DREIKI_BAD, DREIKI_GOOD = 60165075, 'c61a2db1-cc95-4636-8140-88db7674ba9bh', 'c61a2db1-cc95-4636-8140-88db7674ba9b'
MIXED_FILLED = [DEFAULT_POISON]


def main(db, ref, out, report):
    c = sqlite3.connect(f'file:{db}?mode=ro', uri=True)
    r = sqlite3.connect(f'file:{ref}?mode=ro', uri=True)
    rows_by_list = collections.defaultdict(list)
    for lid, tid in c.execute("select lower(ItemListID), ItemTemplateID from MerchantItem"):
        rows_by_list[lid].append(tid)
    items = {}
    byname = collections.defaultdict(list)
    for idnb, name, realm, ot in c.execute("select Id_nb, Name, Realm, Object_Type from ItemTemplate"):
        items[idnb.lower()] = (idnb, name, realm, ot)
        byname[((name or '').lower(), ot)].append((idnb, realm))
    eod_items = {i.lower(): (n, ot) for i, n, ot in r.execute("select Id_nb, Name, Object_Type from src_eodb_ItemTemplate")}
    eod_rows = collections.defaultdict(list)
    for lid, tid, p, s in r.execute("select lower(ItemListID), ItemTemplateID, PageNumber, SlotPosition from src_eodb_MerchantItem order by PageNumber, SlotPosition"):
        eod_rows[lid].append((p, s, tid))
    eod_by_id = {m: (l or '') for m, l in r.execute("select Mob_ID, ItemsListTemplateID from src_eodb_Mob")}
    eod_by_name = collections.defaultdict(set)
    for n, reg, g, l in r.execute("select Name, Region, coalesce(Guild,''), ItemsListTemplateID from src_eodb_Mob"):
        eod_by_name[(n, reg, g.lower())].add(l or '')
    eod_names = lambda lid: frozenset(eod_items.get(t.lower(), (t,))[0].lower() for _, _, t in eod_rows[lid])
    set_names = {eod_names(k): v for k, v in SETS.items()}

    mobs = c.execute("""select m.Mob_ID, m.Name, coalesce(m.Guild,''), m.Realm, m.Region, m.ClassType,
        coalesce(nullif(m.ItemsListTemplateID,''), t.ItemsListTemplateID, '') from Mob m
        left join NpcTemplate t on t.TemplateId = m.NPCTemplateID""").fetchall()
    users = collections.defaultdict(list)
    for mob in mobs:
        if mob[6]:
            users[mob[6].lower()].append(mob)

    def translate(src_rows, R):
        """EoD rows -> [(page, slot, our_id)] for realm R, or (None, missing)"""
        outr, missing = [], []
        for p, s, tid in src_rows:
            name, ot = eod_items.get(tid.lower(), (None, None))
            if name is None and tid.lower() in items:
                _, name, _, ot = items[tid.lower()]
            cands = [x for x in byname.get(((name or '').lower(), ot), []) if x[1] in (R, 0)]
            if not cands:
                missing.append(tid)
                continue
            cands.sort(key=lambda x: (x[1] != R, x[0].lower() not in (tid.lower(), f'{tid.lower()}{R}'), x[0].lower()))
            outr.append((p, s, cands[0][0]))
        return (None, missing) if missing else (outr, [])

    rep = collections.defaultdict(list)
    plans = []  # (mob, R, S, rows)
    seen_dreiki = False
    for mob in mobs:
        mid, name, guild, R, reg, ctype, lid = mob
        if not lid or lid.lower() in rows_by_list:
            continue
        if lid == DREIKI_BAD:
            seen_dreiki = True
            continue
        if 'Merchant' not in (ctype or '') and 'Stable' not in (ctype or ''):
            rep['held_not_a_merchant_class'].append([mid, name, R, reg, ctype, lid])
            continue
        if R not in SUF:
            rep['held_realm0_merchant'].append([mid, name, guild, reg, lid])
            continue
        S, why = None, None
        if eod_rows.get(lid.lower()):
            S, why = lid, 'eod_same_list'
        elif eod_by_id.get(mid) and eod_rows.get(eod_by_id[mid].lower()):
            S, why = eod_by_id[mid], 'eod_same_mob_id'
        else:
            cand = [l for l in eod_by_name.get((name, reg, guild.lower()), ()) if l and eod_rows.get(l.lower())]
            if len(cand) == 1:
                S, why = cand[0], 'eod_same_name_region'
            elif 'poison' in guild.lower() or 'toxin' in guild.lower():
                S, why = DEFAULT_POISON, 'poison_merchant_default_eod_list'
        if S is None:
            rep['held_no_source'].append([mid, name, guild, R, reg, lid])
            continue
        tr, missing = translate(eod_rows[S.lower()], R)
        if tr is None:
            rep['held_items_missing_in_our_world'].append([mid, name, guild, R, reg, lid, S, missing])
            continue
        plans.append((mob, R, S, tr, why))

    edits = []
    made = {}  # list id -> rows inserted
    def ensure_list(new, tr):
        if new in made:
            return
        made[new] = len(tr)
        for n, (p, s, tid) in enumerate(tr):
            edits.append({"table": "MerchantItem", "insert": {"ItemListID": new, "ItemTemplateID": tid, "PageNumber": p,
                          "SlotPosition": s, "MerchantItem_ID": f"dr587-{new}-{n:03d}"}})

    by_list = collections.defaultdict(list)
    for pl in plans:
        by_list[pl[0][6].lower()].append(pl)
    for lid, pls in sorted(by_list.items()):
        all_users = users[lid]
        sigs = {(pl[1], frozenset(x[2].lower() for x in pl[3])) for pl in pls}
        in_place = len(sigs) == 1 and all(u[3] == pls[0][1] for u in all_users)
        for mob, R, S, tr, why in pls:
            mid, name, guild, _, reg, _, cur = mob
            # source list already filled in our world with this realm's rows only -> repoint
            have = rows_by_list.get(S.lower())
            if have and all(items.get(t.lower(), (0, 0, 0))[2] in (0, R) for t in have) and S.lower() != lid:
                edits.append({"table": "Mob", "key": mid, "set": {"ItemsListTemplateID": S}})
                rep['repointed_to_filled_eod_list'].append([mid, name, R, reg, cur, S, len(have), why])
                continue
            if in_place:
                ensure_list(cur, tr)
                rep['filled_in_place'].append([mid, name, R, reg, cur, len(tr), why, S])
                continue
            new = f"dr587-{set_names.get(eod_names(S.lower()), S)}-{SUF[R]}"
            # reuse one per-realm list per item set
            sig = frozenset(x[2].lower() for x in tr)
            for known, n in list(made.items()):
                if known.startswith('dr587-') and known.endswith(f'-{SUF[R]}') and frozenset(
                        e['insert']['ItemTemplateID'].lower() for e in edits if 'insert' in e and e['insert']['ItemListID'] == known) == sig:
                    new = known
                    break
            ensure_list(new, tr)
            edits.append({"table": "Mob", "key": mid, "set": {"ItemsListTemplateID": new}})
            rep['moved_to_per_realm_list'].append([mid, name, R, reg, cur, new, len(tr), why, S])

    # Quartermaster Dreiki: template list id typo
    if seen_dreiki and rows_by_list.get(DREIKI_GOOD.lower()):
        edits.append({"table": "NpcTemplate", "where": {"TemplateId": DREIKI_TEMPLATE, "ItemsListTemplateID": DREIKI_BAD},
                      "set": {"ItemsListTemplateID": DREIKI_GOOD}})
        rep['template_list_typo_fixed'].append([DREIKI_TEMPLATE, 'Quartermaster Dreiki', DREIKI_BAD, DREIKI_GOOD, len(rows_by_list[DREIKI_GOOD.lower()])])

    # DR-586 residue: the filled Albion poison list used by other realms
    for lid in MIXED_FILLED:
        for mob in users[lid.lower()]:
            mid, name, guild, R, reg, ctype, cur = mob
            if R not in SUF:
                continue
            have = rows_by_list[lid.lower()]
            if all(items.get(t.lower(), (0, 0, 0))[2] in (0, R) for t in have):
                continue
            tr, missing = translate(eod_rows[lid.lower()], R)
            if tr is None:
                rep['held_items_missing_in_our_world'].append([mid, name, guild, R, reg, cur, lid, missing])
                continue
            new = f"dr587-{set_names.get(eod_names(lid.lower()), lid)}-{SUF[R]}"
            ensure_list(new, tr)
            edits.append({"table": "Mob", "key": mid, "set": {"ItemsListTemplateID": new}})
            rep['dr586_residue_moved'].append([mid, name, R, reg, cur, new])

    rep['new_or_filled_lists'] = sorted([k, v] for k, v in made.items())
    json.dump(edits, open(out, 'w'), indent=1)
    json.dump(dict(rep), open(report, 'w'), indent=1)
    print({k: len(v) for k, v in rep.items()}, 'edits', len(edits))


if __name__ == '__main__':
    main(*sys.argv[1:5])
