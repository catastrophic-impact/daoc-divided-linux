"""DR-642 (owner pick 2026-12-05): clear the poison stores, as live 1.126 did.

Live 1.126: "Poisons, aside from lifebane which is still used as a crafting component are no longer sold on various
merchants." Our item poisons cannot be applied anyway (GamePlayer.ApplyPoison refuses since the 11-01 live-poisons
decision, d859d69728), yet DR-587 (11-29) filled the poison stores.

  python make_poisons_clear_edits.py <world.sqlite3.db> <out.edits.json>

1. Every MerchantItem row, in any list of any realm, that sells an item poison (ItemTemplate.Object_Type 46) is
   deleted, except lifebane / lifebane2 / lifebane3 (the alchemy ingredient of the 9 eroding arcanium tinctures,
   one item per realm, matched by name when crafting).
2. Every poison merchant (title "Poison Merchant" or "Tinctures and Toxins" on the row or its NpcTemplate, or a
   merchant whose list sold poisons) whose list is now empty, missing or unstocked becomes a plain NPC: class
   GameNPC, no list, no title. When its NpcTemplate sets the class, list or title at load (ReplaceMobValues=1), the
   template is changed too (only templates whose every user is such a merchant).
3. Poison merchants that still sell something keep their shop and title: the ones with lifebane (one per realm in
   every capital/poison list) and the 14 Atlantis ones that sell the aquatic respiration potion.
Supersedes plan B merchants-1204-poisons-2026-12-04 (filling the stores), which is dropped.
"""
import collections, json, sqlite3, sys

NPC = 'DOL.GS.GameNPC'
KEEP_ITEMS = {'lifebane', 'lifebane2', 'lifebane3'}
TITLES = ('poison merchant', 'tinctures and toxins')


def main(db, out):
    c = sqlite3.connect(f'file:{db}?mode=ro', uri=True)
    c.row_factory = sqlite3.Row
    poisons = {r[0].lower() for r in c.execute('select Id_nb from ItemTemplate where Object_Type = 46')}
    edits, report = [], collections.defaultdict(list)
    left = collections.Counter()
    poison_lists = set()
    for r in c.execute('select MerchantItem_ID, ItemListID, ItemTemplateID from MerchantItem order by ItemListID, PageNumber, SlotPosition'):
        item = (r['ItemTemplateID'] or '').lower()
        lid = (r['ItemListID'] or '').lower()
        if item in poisons and item not in KEEP_ITEMS:
            poison_lists.add(lid)
            edits.append({'table': 'MerchantItem', 'delete': r['MerchantItem_ID'],
                          'why': f'{r["ItemTemplateID"]} on list {r["ItemListID"]}: item poison, no longer sold (live 1.126, DR-642)'})
        else:
            left[lid] += 1
    deleted = collections.Counter(e['why'].split(' on list ')[1].split(':')[0].lower() for e in edits)

    tmpl = {}
    for t in c.execute('select * from NpcTemplate'):
        tmpl.setdefault(t['TemplateId'], t)
    mobs = c.execute('select Mob_ID, Name, Guild, Realm, Region, ClassType, ItemsListTemplateID, NPCTemplateID from Mob').fetchall()
    tusers = collections.defaultdict(list)
    for m in mobs:
        tusers[m['NPCTemplateID']].append(m)

    def eff(m):
        t = tmpl.get(m['NPCTemplateID'])
        rep = t is not None and t['ReplaceMobValues'] == 1
        cls = t['ClassType'] if rep and t['ClassType'] and t['ClassType'] != NPC else m['ClassType']
        title = (t['GuildName'] if rep and t['GuildName'] else None) or m['Guild'] or ''
        lst = m['ItemsListTemplateID'] or (t['ItemsListTemplateID'] if t is not None else '') or ''
        return t if rep else None, cls, title, lst

    def is_poison_merchant(m):
        _, cls, title, lst = eff(m)
        return title.lower() in TITLES or (lst.lower() in poison_lists and cls != NPC)

    retire, keep = [], []
    for m in mobs:
        if not is_poison_merchant(m):
            continue
        t, cls, title, lst = eff(m)
        (keep if lst and left.get(lst.lower(), 0) > 0 else retire).append(m)
    retired_ids = {m['Mob_ID'] for m in retire}

    tdone = set()
    for m in retire:
        t, cls, title, lst = eff(m)
        s = {}
        if m['ClassType'] != NPC:
            s['ClassType'] = NPC
        if m['ItemsListTemplateID']:
            s['ItemsListTemplateID'] = ''
        if m['Guild']:
            s['Guild'] = ''
        why = (f'{m["Name"]} r{m["Realm"]} region {m["Region"]} ({title or "no title"}, list {lst or "none"}, '
               f'{deleted.get(lst.lower(), 0)} poisons removed, nothing left): plain NPC, no title (live 1.126, DR-642)')
        if s:
            edits.append({'table': 'Mob', 'key': m['Mob_ID'], 'set': s, 'why': why})
        tid = m['NPCTemplateID']
        if t is not None and tid not in tdone:
            ts = {}
            if t['ClassType'] and t['ClassType'] != NPC:
                ts['ClassType'] = NPC
            if t['ItemsListTemplateID']:
                ts['ItemsListTemplateID'] = ''
            if (t['GuildName'] or '').lower() in TITLES:
                ts['GuildName'] = ''
            if ts:
                others = [u['Name'] for u in tusers[tid] if u['Mob_ID'] not in retired_ids]
                assert not others, (m['Name'], tid, others)
                edits.append({'table': 'NpcTemplate', 'where': {'TemplateId': tid}, 'set': ts,
                              'why': f'{m["Name"]}: template {tid} sets the class/list/title at load ({why})'})
                tdone.add(tid)
        report['retired'].append([m['Mob_ID'], m['Name'], m['Realm'], m['Region'], title, lst])
    for m in keep:
        t, cls, title, lst = eff(m)
        report['kept'].append([m['Mob_ID'], m['Name'], m['Realm'], m['Region'], title, lst, left[lst.lower()]])

    with open(out, 'w', encoding='utf-8') as fh:
        json.dump(edits, fh, indent=1)
    with open(out.replace('.edits.json', '.report.json'), 'w', encoding='utf-8') as fh:
        json.dump(report, fh, indent=1)
    kinds = collections.Counter((e['table'], 'delete' if 'delete' in e else 'set') for e in edits)
    print(len(edits), 'edits', dict(kinds), '->', out)
    print(len(retire), 'poison merchants retired;', len(keep), 'kept (still sell lifebane or the aquatic potion)')
    for k in report['kept']:
        print('  kept', k)


if __name__ == '__main__':
    main(*sys.argv[1:])
