"""DR-587 leftovers (agent run 2026-12-04): merchants with an empty or missing item list, all three realms.

Sweep: every Mob whose effective class (the row's, or its NpcTemplate's when ReplaceMobValues=1 names a class other
than GameNPC) is a merchant class, or whose title says merchant, and whose effective list (row, else template) is
missing or has no MerchantItem rows. Keep GuardMerchants and Buff/OF merchants take hard-coded lists in code (all
stocked) and are skipped. Every pick below names its source (EoD db-public, Allakhazam goods_for_sale in the
reference DB, the same NPC's other-realm copy, or a neighbour in the same camp).

Writes five edits files (one per owner decision):
  A merchants-1204-2026-12-04.edits.json            clear fixes (same list under real ids, cross-realm copies)
  B merchants-1204-poisons-2026-12-04.edits.json    poison merchants (item poisons cannot be applied in our code)
  C merchants-1204-nosource-2026-12-04.edits.json   no stock anywhere: stop opening an empty shop window
  D merchants-1204-catacombs-glass-2026-12-04.edits.json  live-named Catacombs aurulite vendors -> our glass stores
  E merchants-1204-nf-2026-12-04.edits.json         New Frontiers named merchants -> lists matching live goods
Usage: make_merchants_1204_edits.py <world.sqlite3.db> <reference.sqlite3> <out_dir>
"""
import collections, json, os, re, sqlite3, sys

GM, GLASS, NPC = 'DOL.GS.GameMerchant', 'DOL.GS.GameAtlanteanGlassMerchant', 'DOL.GS.GameNPC'
POISON = {1: 'dr587-poisons-all-alb', 2: 'dr587-poisons-all-mid', 3: 'dr587-poisons-all-hib'}


def main(db, ref, outdir):
    c = sqlite3.connect(f'file:{db}?mode=ro', uri=True)
    r = sqlite3.connect(f'file:{ref}?mode=ro', uri=True)
    rows = collections.Counter(l.lower() for (l,) in c.execute("select ItemListID from MerchantItem"))
    mobs = {m[0]: m for m in c.execute(
        "select Mob_ID, Name, Guild, Realm, Region, ClassType, ItemsListTemplateID, NPCTemplateID from Mob")}
    tmpl = {}
    for t in c.execute("select TemplateId, ClassType, ReplaceMobValues, ItemsListTemplateID from NpcTemplate"):
        tmpl.setdefault(t[0], t)
    tusers = collections.Counter(m[7] for m in mobs.values())
    item_realm = {i.lower(): rl for i, rl in c.execute("select Id_nb, Realm from ItemTemplate")}
    item_realm['deploy_siege_trebuchet3'] = 3  # fixed in file A below
    list_realms = collections.defaultdict(set)
    for l, i in c.execute("select ItemListID, ItemTemplateID from MerchantItem"):
        list_realms[l.lower()].add(item_realm.get(i.lower()))
    files = collections.defaultdict(list)
    report = collections.defaultdict(list)

    def eff_class(m):
        t = tmpl.get(m[7])
        if t and t[2] == 1 and t[1] and t[1] != NPC:
            return t[1], t
        return m[5], None

    def mob(mid, name):
        m = mobs.get(mid)
        assert m and m[1] == name, (mid, name, m)
        return m

    def set_list(f, mid, name, lid, why, cls=None):
        m = mob(mid, name)
        assert rows.get(lid.lower()), (lid, 'list is empty')
        R = m[3]
        bad = list_realms[lid.lower()] - {0, R, None}
        assert R == 0 or not bad, (name, lid, bad)
        s = {}
        if (m[6] or '') != lid:
            s['ItemsListTemplateID'] = lid
        set_class(f, m, cls, s, why)
        if s:
            files[f].append({"table": "Mob", "key": mid, "set": s, "why": why})
        report[f].append([mid, name, R, m[4], m[6], lid, rows[lid.lower()], why])

    def set_class(f, m, cls, s, why):
        if not cls:
            return
        ec, t = eff_class(m)
        if ec == cls:
            return
        if t is not None:  # the template's class wins at load: change the template (only if it is this NPC's alone)
            assert tusers[t[0]] == 1, (m[1], t[0], tusers[t[0]])
            files[f].append({"table": "NpcTemplate", "where": {"TemplateId": t[0]}, "set": {"ClassType": cls},
                             "why": f"{m[1]}: template {t[0]} sets the class ({why})"})
        else:
            s['ClassType'] = cls

    def to_npc(f, mid, name, why, clear_title=False):
        m = mob(mid, name)
        s = {}
        ec, t = eff_class(m)
        assert t is None, (name, 'template class')
        if m[5] != NPC:
            s['ClassType'] = NPC
        if m[6]:
            s['ItemsListTemplateID'] = ''
        if clear_title and m[2]:
            s['Guild'] = ''
        if s:
            files[f].append({"table": "Mob", "key": mid, "set": s, "why": why})
        report[f].append([mid, name, m[3], m[4], m[6], s, why])

    # ---------------- A: clear fixes ----------------
    set_list('A', '9aabbc54-e289-4ef6-895d-b3e2147da62a', 'Kendris', 'AlbSlashing2',
             'Allakhazam goods (Clifton slashing weapons) = AlbSlashing2 29/30; Raemilla beside him sells it')
    set_list('A', 'e82ccd2a-4c1c-40cb-9139-194b1eb2be04', 'Kuz', 'lv_store_faction_alb',
             'Allakhazam goods (Grimspound Dragonbane weapons) = lv_store_faction_alb 15/16 (no Arch Mace)')
    set_list('A', '100033303', 'Perry', 'MidArrows',
             'Allakhazam goods (28 arrows) = MidArrows 28/28')
    for mid, name, R in (('100032966', 'Siegemaster Salendar', 1), ('100033202', 'Siegemaster Wyllam', 1),
                         ('100032981', 'Siegemaster Ordrand', 2), ('100032982', 'Siegemaster Sigfreid', 2),
                         ('100033000', 'Siegemaster Camey', 3)):
        set_list('A', mid, name, {1: 'SiegeMerchantAlb', 2: 'SiegeMerchantMid', 3: 'SiegeMerchantHib'}[R],
                 'same NPC in Lion\'s Den/Abermenai (252/253) sells SiegeMerchant<realm>; Allakhazam: siege tokens',
                 cls=GM)
    set_list('A', 'c9a83d56-6ce2-4b0d-b879-3c3c59b42aad', 'Alchemist apprentice', 'fadeb120-b4a0-4b27-8d77-0c483d01064d',
             'already holds the list but is GameNPC; the other 6 Albion and 9 Midgard copies are GameMerchant', cls=GM)
    set_list('A', '0f4f4a1d-c1f6-5c59-b62d-242d2f2d4139', 'Mercal', '54b8e407-8ceb-4246-90f2-6c668cb7dfb8',
             'already holds the instrument list but is GameNPC (Marlin Thuler, same list, is a merchant via template)',
             cls=GM)
    # deploy_siege_trebuchet3 sits on SiegeMerchantHib but is flagged Midgard
    files['A'].append({"table": "ItemTemplate", "key": "deploy_siege_trebuchet3", "set": {"Realm": 3},
                       "why": "Hibernian trebuchet on SiegeMerchantHib flagged Realm 2; its ram/catapult/ballista "
                              "siblings (...3) are Realm 3"})
    # DR-527 cross-realm: the Albion Scholars / Midgard Loremasters titled Merchant sell ML encounter items that
    # exist nowhere (EoD lists ea93cd13 / a8f55388, 61 ids each, no ItemTemplate row in any source)
    for mid, name in (('1332a00c-8b6e-4ab4-ad8b-bb9d80dba6ed', 'Loremaster Jorn'),
                      ('3fce024e-5715-4670-ab27-eae21f3c2daa', 'Loremistress Skarna'),
                      ('bc359593-fb68-482b-8333-2fb7c504e51f', 'Loremaster Gren'),
                      ('fc42f60d-864d-4355-90f3-ea551016f372', 'Loremistress Helga'),
                      ('137a6c1f-fd03-4458-82a3-a4a9f93037f9', 'Scholar MacKail'),
                      ('35d2faa5-666e-4b9d-86d5-0bf92e5e988d', 'Scholar Aldwin'),
                      ('6298da21-d9ee-4881-9ec0-0feb061fd2d4', "Scholar Zha'lrae"),
                      ('e109012a-bb7d-4d94-bca3-e743cc9442d2', 'Scholar Waeleen')):
        to_npc('A', mid, name, 'DR-527 for Midgard/Albion: live stock was 61 ML encounter items that exist in no '
                               'source; Hibernia\'s Sages already lost the title (world 20261123-103003-ea7a09d4)',
               clear_title=True)

    # ---------------- B: poison merchants ----------------
    # realm-0 copies in the Tutorial hub (one per realm, beside per-realm potion/arrow merchants),
    # Hy Brasil (Hibernian zone, camp sells Hib lists) and Cathal Valley (Potion Gremlin beside it sells Midgard's)
    for mid, name, R, why in (
            ('0038b1cd-d8bb-4610-8243-9cf9aa73000a', 'Riber', 3, 'Tutorial hub, Hibernian copy (Riber is Hib elsewhere)'),
            ('7316c6f2-9b8e-4408-b1ab-9b8894bf3cd0', 'Serani', 1, 'Tutorial hub, Albion copy (Serani is Alb elsewhere)'),
            ('a52b0033-a46a-4b43-aded-a01f572d1f8b', 'Oilibhear', 2, 'Tutorial hub, Midgard copy (Oilibhear is Mid elsewhere)'),
            ('1cf20b0e-fe08-459b-9671-cb6752c08681', 'Krazckz', 3, 'Hy Brasil camp; list id HibPoison2, camp sells Hib lists'),
            ('1ecc83be-0f50-4e1e-a399-e449d42e5209', 'Halwyn', 3, 'Hy Brasil camp; list id HibPoison2, camp sells Hib lists'),
            ('cad28cd0-9c52-4e03-b549-88196258a1d2', 'Poisonbot-3000', 2, 'Cathal Valley, beside Potion Gremlin (Mid potions)')):
        set_list('B', mid, name, POISON[R], 'realm-0 poison merchant: ' + why)
    set_list('B', '2990675f-a3f3-5a51-b9c7-b2b7c7b1d9b9', 'Keapi', POISON[2],
             'Midgard poison merchant, template makes it a GameMerchant with no list; Allakhazam goods 31/32 of it')
    # Atlantis poison merchants whose list kept only potion_of_aquatic_respiration (EoD: 33-34 rows)
    eod_items = {i.lower(): (n, ot) for i, n, ot in r.execute("select Id_nb, Name, Object_Type from src_eodb_ItemTemplate")}
    byname = collections.defaultdict(list)
    for idnb, name, rl, ot in c.execute("select Id_nb, Name, Realm, Object_Type from ItemTemplate"):
        byname[((name or '').lower(), ot)].append((idnb, rl))
    our_items = {i.lower(): (n, ot) for i, n, ot in c.execute("select Id_nb, Name, Object_Type from ItemTemplate")}
    have = collections.defaultdict(dict)
    for l, i, p, s in c.execute("select ItemListID, ItemTemplateID, PageNumber, SlotPosition from MerchantItem"):
        have[l.lower()][(p, s)] = i
    for lid in ('7a8042f4-87ee-4c1b-b4e8-83d0cadc66af', 'ef3624f6-0e1c-4686-a510-0c4bd531dcc1',
                '06970370-98d5-4a60-8e1f-e11c780c4313', 'b0f88536-8bdb-481b-b229-71fc282572e9',
                '83c49e3d-9170-4acf-863c-08474b09398a'):
        users = [m for m in mobs.values() if (m[6] or '').lower() == lid]
        realms = {m[3] for m in users}
        assert len(realms) == 1, (lid, realms)
        R = realms.pop()
        n, skipped = 0, []
        for i, (tid, p, s) in enumerate(r.execute("select ItemTemplateID, PageNumber, SlotPosition from src_eodb_MerchantItem "
                                                  "where ItemListID=? order by PageNumber, SlotPosition", (lid,))):
            if have[lid].get((p, s)) is not None:  # slot kept (the aquatic respiration potion): leave it
                continue
            name, ot = eod_items.get(tid.lower(), (None, None))
            if name is None:  # EoD names an id it does not hold: take the name from our row of that id
                name, ot = our_items.get(tid.lower(), (None, None))
            cands = [x for x in byname.get(((name or '').lower(), ot), []) if x[1] in (R, 0)]
            if not cands:
                skipped.append(tid)
                continue
            cands.sort(key=lambda x: (x[1] != R, x[0].lower()))
            files['B'].append({"table": "MerchantItem", "insert": {
                "ItemListID": lid, "ItemTemplateID": cands[0][0], "PageNumber": p, "SlotPosition": s,
                "MerchantItem_ID": f"dr587b-{lid[:8]}-{i:03d}"}})
            n += 1
        report['B'].append([lid, R, [(m[1], m[4]) for m in users], f'{n} rows added from EoD list {lid}', 'not in our world: ' + ','.join(skipped)])

    # ---------------- C: no source anywhere ----------------
    for mid, name, why in (
            ('8c4bd84b-5297-4b07-98a4-6b0e324d3e88', 'Demyphon',
             'Hib copy is a glass merchant with no list; Alb/Mid copies are GameNPC. Its ML tokens '
             '(Master Level Credits) have no use in our code (no spell, nothing reads them)'),
            ('a5fa551e-c1eb-4afe-a8b4-48b2297bae6e', 'Mnosus',
             'artifact scroll seller; Alb copy is GameNPC, no Mid copy; live 1.126 removed scroll merchants and our '
             'artifact design uses no scrolls'),
            ('c3f820cf-66fb-41c1-9ec9-c26264c1f01c', 'Zosyne', 'as Mnosus'),
            ('91284f96-003d-4a1a-a4ab-2b69773551dd', 'Splogorf',
             'stable master whose only ticket Lorkhas1_HOV1 exists in no source; no route'),
            ('1d75f411-7def-423d-8bef-1612d5a46e18', "Quartermaster's Aide", 'throne room 360, no list in any source'),
            ('38607d67-7fbe-444f-9977-3944b3d27b92', "Quartermaster's Aide", 'throne room 395, no list in any source'),
            ('d901ea31-1ccd-445c-834c-da8667f5d24c', "Quartermaster's Aide", 'throne room 394, no list in any source'),
            ('2f24e239-bcd5-4b65-bc94-55de799b1bf8', 'Grand Merchant Rogert', 'throne room 360; live 1.126 removed Grand Merchants'),
            ('a042cd43-5915-4ace-bc76-7cc340b3bc3f', 'Grand Merchant Adanor', 'throne room 395; live 1.126 removed Grand Merchants')):
        m = mob(mid, name)
        ec, t = eff_class(m)
        if t is not None:
            assert tusers[t[0]] == 1, (name, t[0])
            files['C'].append({"table": "NpcTemplate", "where": {"TemplateId": t[0]}, "set": {"ClassType": NPC},
                               "why": f"{name}: template {t[0]} sets the class; {why}"})
            if m[6]:
                files['C'].append({"table": "Mob", "key": mid, "set": {"ItemsListTemplateID": ''}, "why": why})
            report['C'].append([mid, name, m[3], m[4], 'template', t[0], why])
        else:
            to_npc('C', mid, name, why)

    # ---------------- D: Catacombs live-named aurulite vendors ----------------
    # each matches one of the city's levelled glass stores by Allakhazam goods (Spellbound sets by tier)
    for mid, name, lid in (
            ('100003981', 'Belazil', 'lv_store_aurulite_hib_49'), ('100004002', 'Analas', 'lv_store_aurulite_hib_10'),
            ('100004025', 'Celora', 'lv_store_aurulite_hib_20'), ('100004045', 'Nithraz', 'lv_store_aurulite_hib_30'),
            ('100033400', 'Miemda', 'lv_store_aurulite_mid_30'), ('100033427', 'Faxe Druckersson', 'lv_store_aurulite_mid_20'),
            ('100033450', 'Thayr', 'lv_store_aurulite_mid_40'), ('100033461', 'Sunda', 'lv_store_aurulite_mid_49'),
            ('99997331', 'Galerana', 'lv_store_aurulite_alb_20'), ('99997347', 'Phardyn', 'lv_store_aurulite_alb_40'),
            ('99997354', 'Olorlara', 'lv_store_aurulite_alb_49'), ('99997364', 'Lomerial', 'lv_store_aurulite_alb_10'),
            ('99997387', 'Baeryna', 'lv_store_aurulite_alb_30')):
        set_list('D', mid, name, lid, 'live aurulite vendor; Allakhazam goods match this glass store tier best', cls=GLASS)

    # ---------------- E: New Frontiers named merchants ----------------
    for mid, name, lid, why in (
            ('94f2a080-42ea-4f94-9772-020f745f3a42', 'Karloth', 'a2009f2a-082e-454e-a98a-193aa3be76e0', '145/145'),
            ('1bc7f715-0b8d-4540-8e42-bf73ac590b07', 'Meridie', '54b715ff-c095-443e-9604-d47729d5fedc', '65/67'),
            ('95c9e1c5-5d66-410e-a2e8-29f58584d6b2', 'Tola', '6e86f9bb-61ad-4719-9c08-946a15af1804', '45/45'),
            ('7ddb50c8-e22f-412c-a509-3c880551d836', 'Gryg', '6f00f4bc-d98d-4922-a0a2-03b0a3bcc199', '46/51'),
            ('c3b37d34-4c7d-4c60-8e36-f1af50679e5f', 'Loarr', '66d29ecc-7306-4b4b-ac1b-f2e341b7d313', '108/108'),
            ('c82247a6-06e7-4d45-ba14-b01ec299961f', 'Elynor', 'e7255abd-a4d2-4bba-aeca-9c7c8b6a4184', '48/48'),
            ('aa61a0b3-c045-43bd-8581-3401be065100', 'Eyja', 'bbd2c5f0-c6e3-4897-9466-27f11486eaa0', '25/25'),
            ('6543dc67-0b6c-497f-879c-539fcb1abb90', 'Wodin', 'MidShields', '58/63'),
            ('a4c27b6f-6dd0-4141-bb66-97af59aa83e7', 'Arlogh', 'MidLeatherMerchant', '90/108')):
        set_list('E', mid, name, lid, f'Allakhazam goods covered {why} by this list', cls=GM)

    names = {'A': 'merchants-1204-2026-12-04', 'B': 'merchants-1204-poisons-2026-12-04',
             'C': 'merchants-1204-nosource-2026-12-04', 'D': 'merchants-1204-catacombs-glass-2026-12-04',
             'E': 'merchants-1204-nf-2026-12-04'}
    for k, base in names.items():
        json.dump(files[k], open(os.path.join(outdir, base + '.edits.json'), 'w'), indent=1)
        print(k, base, len(files[k]), 'edits')
    json.dump(dict(report), open(os.path.join(outdir, 'merchants-1204-2026-12-04.report.json'), 'w'), indent=1)


if __name__ == '__main__':
    main(*sys.argv[1:4])
