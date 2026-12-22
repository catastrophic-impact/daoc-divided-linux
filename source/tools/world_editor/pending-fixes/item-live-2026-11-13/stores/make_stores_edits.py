"""Item live pass 2026-11-13, STORES agent: merchant lists + merchant NPCs for every live 1.130 item whose live
source is a store (Herald 1.126 store data, ref_live_item_sources kind 'store').

Usage (read-only on every database):
    python -I make_stores_edits.py <world.db> <reference.sqlite3> <navmesh dir> <out folder>

Writes into <out folder>:
    stores.edits.json        World Workshop edits (MerchantItem + Mob inserts, ItemTemplate Price sets)
    stores-lists.json        every list: NPC, currency, items (Id_nb, Herald id, existing row or lv<id>, price)
    store-prices.json        Price wanted on lv<HeraldId> rows that do not exist yet (for the item agents)
    stores-report.json       counts, skipped stores, items left out and why

Id_nb rule: the existing world row that matches the live item (loose name + realm + type + level within 5),
else lv<HeraldId> (lowest Herald id of identical live duplicates), the item agents' shared convention.
See README.md for families, prices and placement.
"""
import collections
import json
import math
import os
import re
import sqlite3
import sys
import uuid

WORLD, REF, NAVMESH, OUT = sys.argv[1:5]
HERE = os.path.dirname(os.path.abspath(__file__))
WE = os.path.abspath(os.path.join(HERE, '..', '..', '..'))  # source/tools/world_editor
sys.path.insert(0, WE)
import audit  # noqa: E402  (World Workshop navmesh checks)

PKG = 'DR live items 2026-11-13 stores'
NS = 'dr-item-live-2026-11-13/stores/'
GOLD = 10000
MAX_SLOTS = 150


def ro(p):
    c = sqlite3.connect('file:' + os.path.abspath(p).replace('\\', '/') + '?mode=ro', uri=True)
    c.row_factory = sqlite3.Row
    return c


wc, rc = ro(WORLD), ro(REF)

# ---------------------------------------------------------------- matching (as the 2026-11-13 item-gap audits)
MAT = r'^(arcanium|arcanite|duskwood|silksteel|tempered|\d_)\s+'


def norm(n):
    n = (n or '').lower().replace('’', "'").replace('`', "'")
    for _ in range(2):
        n = re.sub(MAT, '', n)
    n = re.sub(r"[^a-z0-9 ]", '', n.replace("'", ''))
    return ' '.join(w[:-1] if len(w) > 3 and w.endswith('s') and not w.endswith('ss') else w for w in n.split())


SLOT_IT = {1: 21, 2: 22, 3: 23, 5: 25, 7: 27, 8: 28}
ABS_OT = {1: {0: {32}, 10: {33}, 19: {34}, 27: {35}, 34: {36}},
          2: {0: {32}, 10: {33}, 19: {34}, 27: {35}},
          3: {0: {32}, 10: {33}, 19: {37}, 27: {38}},
          0: {0: {32}, 10: {33}, 19: {34, 37}, 27: {35, 38}, 34: {36}}}
ARMOR_OT = set(range(32, 39))
WEAPON_IT = {10, 11, 12, 13}
TEST_RE = re.compile(r'\btest|tester|\btl\b|tl room|kill me|\bgm\b|debug|placeholder|\bdev\b', re.I)
CUSTOM_RE = re.compile(r'stormforged|sovereign|regalia|crown of lugh|pendragon', re.I)

H = {}
for r in rc.execute('SELECT * FROM src_herald_items'):
    d = dict(r)
    for k in ('type_data', 'requirements', 'bonuses', 'abilities'):
        d[k] = json.loads(d[k]) if d[k] else None
    H[d['id']] = d


def item_level(i):
    """Item level from the stats (dps / armour factor), as the audits do; None when the stats don't give it."""
    td = i['type_data'] or {}
    if i['category'] == 1 and td.get('dps'):
        return max(1, int(round((td['dps'] - 1.2) / 0.3)))
    if i['category'] == 2 and td.get('armor_factor'):
        return td['armor_factor'] if td.get('absorption') == 0 else int(round(td['armor_factor'] / 2))
    return None


def live_level(i):
    req = i['requirements'] or {}
    return item_level(i) or req.get('level_required') or i['bonus_level'] or None


def sig(i):
    return (i['realm'], norm(i['name']), i['category'], i['slot'], json.dumps(sorted(json.dumps(b, sort_keys=True) for b in i['bonuses'] or [])),
            json.dumps(i['type_data'], sort_keys=True), json.dumps(i['abilities'], sort_keys=True))


CANON = {}
_groups = collections.defaultdict(list)
for i in H.values():
    _groups[sig(i)].append(i['id'])
for ids in _groups.values():
    for x in ids:
        CANON[x] = min(ids)

W = [dict(r) for r in wc.execute('SELECT Id_nb, Name, Realm, Level, Price, Object_Type, Item_Type, SPD_ABS, Type_Damage, '
                                 'PackageID FROM ItemTemplate')]
WID = {w['Id_nb'].lower(): w for w in W}
w_by_name = collections.defaultdict(list)
for w in W:
    w_by_name[norm(w['Name'])].append(w)


def type_ok(i, w):
    ot, it = w['Object_Type'] or 0, w['Item_Type'] or 0
    if i['category'] == 2:
        a = (i['type_data'] or {}).get('absorption')
        return ot in ABS_OT.get(i['realm'], ABS_OT[0]).get(a, set()) and it == SLOT_IT.get(i['slot'])
    if i['category'] == 3:
        return ot == 42
    if i['category'] == 1:
        return it in WEAPON_IT and ot not in ARMOR_OT and ot != 42
    if i['category'] == 5:
        return it not in WEAPON_IT and ot not in ARMOR_OT and ot != 42
    return True


def cost(i, w):
    lv = item_level(i)
    d = 0.0
    if lv is not None and w['Level']:
        if abs(lv - w['Level']) > 5:
            return None
        d += abs(lv - w['Level']) * 2
    elif w['Level'] and live_level(i):
        d += abs(live_level(i) - w['Level']) * 0.1   # jewelry: utility level, tie-break only
    td = i['type_data'] or {}
    if i['category'] == 1:
        if td.get('speed') and w['SPD_ABS']:
            d += abs(td['speed'] * 10 - w['SPD_ABS']) / 2
        if td.get('damage_type') and w['Type_Damage'] and td['damage_type'] != w['Type_Damage']:
            d += 3
    if w['Realm'] == i['realm']:
        d -= 0.5
    return d


MATCH = {}   # canonical herald id -> world Id_nb
AGENT = {}   # herald id -> Id_nb the item agents use (sibling store-items.json), when that row exists or they create it


def load_agents():
    import glob
    root = os.path.dirname(HERE)
    created = set()
    for p in glob.glob(os.path.join(root, '*', '*.patch.json')):
        if os.path.basename(os.path.dirname(p)) == 'stores':
            continue
        for ch in json.load(open(p, encoding='utf-8'))['changes']:
            if ch['table'] == 'ItemTemplate' and ch['op'] == 'insert':
                created.add(ch['key'].lower())
    for p in glob.glob(os.path.join(root, '*', 'store-items.json')):
        d = json.load(open(p, encoding='utf-8'))
        for x in (d['items'] if isinstance(d, dict) else d):
            h, idnb = x.get('live_id'), x.get('Id_nb') or ''
            if isinstance(h, int) and (idnb.lower() in created or idnb.lower() in WID):
                AGENT[h] = WID[idnb.lower()]['Id_nb'] if idnb.lower() in WID else idnb
                AGENT.setdefault(CANON.get(h, h), AGENT[h])
    return created


AGENT_CREATED = load_agents()


def match_all(ids):
    want = collections.defaultdict(list)
    for h in sorted(ids):
        want[norm(H[h]['name'])].append(h)
    for key, hs in want.items():
        pairs = []
        for h in hs:
            i = H[h]
            for w in w_by_name.get(key, []):
                if not (i['realm'] == 0 or (w['Realm'] or 0) == 0 or i['realm'] == w['Realm']):
                    continue
                if CUSTOM_RE.search(w['Name'] or '') or not type_ok(i, w):
                    continue
                c = cost(i, w)
                if c is not None:
                    pairs.append((c, h, w['Id_nb']))
        used_h, used_w = set(), set()
        for c, h, wid in sorted(pairs):
            if h in used_h or wid.lower() in used_w:
                continue
            used_h.add(h)
            used_w.add(wid.lower())
            MATCH[h] = wid


# ---------------------------------------------------------------- live stores
STORES = collections.defaultdict(list)
for iid, src in rc.execute("SELECT item_id, source FROM ref_live_item_sources WHERE kind='store' ORDER BY item_id"):
    STORES[src.strip()].append(iid)

REALM_OF = {'alb': 1, 'albion': 1, 'mid': 2, 'midgard': 2, 'hib': 3, 'hibernia': 3, 'hibernian': 3}
SHORT = {1: 'alb', 2: 'mid', 3: 'hib'}
RNAME = {1: 'Albion', 2: 'Midgard', 3: 'Hibernia'}
BGS = ["Braemar", "Cathal", "Hills of Claret", "Killaloe", "Leirvik", "Lion's Den", "Molvik", "Thidranki", "Wilton"]


def realm_word(name):
    for w in re.findall(r"[A-Za-z]+", name.replace('_', ' ')):
        if w.lower() in REALM_OF:
            return REALM_OF[w.lower()]
    m = re.match(r'(alb|mid|hib)\d', name.lower())
    return REALM_OF[m.group(1)] if m else None


def hub_number(name):
    n = name.lower()
    if 'tutorial' in n or 'hub1 bg version' in n:
        return 0
    m = re.search(r'hub ?(\d)', n)
    if m:
        return int(m.group(1))
    m = re.search(r'(?:alb|mid|hib)(\d)', n)
    if m:
        k = int(m.group(1))
        return k - 1 if 'quartermaster' in n else k
    return None


def classify(store):
    """(family, list key, realm or 0, display) or (None, reason)."""
    s, n = store, store.lower()
    if TEST_RE.search(s):
        return None, 'internal test store'
    if 'cl15' in n or 'blood weapons' in n:
        return None, 'CL15 blood weapons (owner: custom, keep as they are)'
    r = realm_word(s)
    if 'dragon scale' in n:
        # the merchant pass sells most dragon gear for gold; the rest goes on a gold list beside its Dragonslayers
        return 'dragon', f'dragon_{SHORT[r]}', r, 'Dragonslayer gear'
    if r is None:
        cnt = collections.Counter(H[i]['realm'] for i in STORES[store] if H[i]['realm'])
        r = cnt.most_common(1)[0][0] if cnt and len(cnt) == 1 else None
    m = re.match(r'^(Alb|Mid|Hib) Aurulite (\d+)b?$', s)
    if m:
        band = int(m.group(2))
        return 'aurulite', f'aurulite_{SHORT[r]}_{band:02d}', r, f'Aurulite gear, level {band}'
    if n.startswith('[curse]') or 'curse armor' in n or 'cursed armor' in n or 'curse campaign' in n:
        return 'curse', f'curse_{SHORT[r] if r else "all"}', r or 0, 'The Curse campaign gear'
    for bg in BGS:
        if bg.lower() in n and ('bp store' in n or ' bg ' in n + ' '):
            key = re.sub(r'[^a-z]', '', bg.lower())
            return 'hero', f'hero_{key}_{SHORT[r]}', r, f'Hero of {bg}'
    if n.startswith('bounty point jewelry'):
        return 'bpjewel', f'bp_jewelry_{SHORT[r]}', r, 'Bounty point jewelry'
    if 'epic store' in n:
        dung = {'caer sidi': (1, 'caersidi', 'Caer Sidi'), 'tuscaran': (2, 'tuscaran', 'Tuscaran Glacier'),
                'galladoria': (3, 'galladoria', 'Galladoria')}
        for k, (rr, key, disp) in dung.items():
            if k in n:
                return 'epicdungeon', f'epic_dungeon_{key}', rr, f'{disp} epic dungeon'
    m = re.match(r'^(Alb|Mid|Hib) (Diamond|Emerald|Sapphire) ', s)
    if m:
        return 'seal_' + m.group(2).lower(), f'df_{m.group(2).lower()}_{SHORT[r]}', r, f'{m.group(2)} seal gear'
    if 'df blood' in n or ('merch event' in n and 'df' in n):
        return 'dfblood', f'df_blood_{SHORT[r] if r else "all"}', r or 0, 'Darkness Falls blood seal gear'
    if 'focus' in n or 'staves' in n:
        return 'focus', f'focus_{SHORT[r] if r else "all"}', r or 0, 'Focus staves'
    if re.search(r'\bepic\b|1\.114|illustrious|paragon', n):
        return 'epic', f'epic_{SHORT[r] if r else "all"}', r or 0, "Exemplar's epic gear"
    if 'darkspire' in n:
        return 'darkspire', 'darkspire_legacy', 0, 'Legacy Darkspire jewelry'
    if 'myth' in n:
        return 'myth', 'mythirians', 0, 'Mythirians'
    if hub_number(s) is not None and r and ('hub' in n or 'tutorial' in n or 'quartermaster' in n or 'weapon' in n):
        h = hub_number(s)
        return 'hub', f'hub{h}_{SHORT[r]}', r, f'Hub {h} gear'
    if n in ('tutorial weapons', 'tutorial gear with req', 'alb tut. weapons'):
        return 'hub', 'hub0_byrealm', 0, 'Hub 0 gear'
    if '(me)' in n or 'master level' in n or 'astral' in n or 'miraveth' in n:
        return 'ml', f'ml_{SHORT[r] if r else "all"}', r or 0, 'Master Level and event gear'
    if 'hallow' in n:
        return 'hallow', f'hallow_{SHORT[r] if r else "all"}', r or 0, "Hallow's Eve gear"
    if 'otherworldly' in n:
        return 'otherworldly', f'otherworldly_{SHORT[r] if r else "all"}', r or 0, 'Otherworldly gear'
    if 'faction' in n:
        return 'faction', 'faction', 0, 'Faction town gear'
    if n.startswith('le '):
        return 'le', f'le_{SHORT[r] if r else "all"}', r or 0, 'Infernal gear'
    return None, 'unclassified'


# currency per family: (ClassType, currency name)
FAMILY = {
    'aurulite': ('DOL.GS.GameAuruliteMerchant', 'aurulite'),
    'curse': ('DOL.GS.GameAuruliteMerchant', 'aurulite'),
    'hero': ('DOL.GS.GameBountyMerchant', 'bp'),
    'bpjewel': ('DOL.GS.GameBountyMerchant', 'bp'),
    'epicdungeon': ('DOL.GS.GameBountyMerchant', 'bp'),
    'dfblood': ('DOL.GS.GameBountyMerchant', 'bp'),
    'seal_diamond': ('DOL.GS.GameDiamondSealsMerchant', 'DiamondSeal'),
    'seal_sapphire': ('DOL.GS.GameSapphireSealsMerchant', 'SapphireSeal'),
    'seal_emerald': ('DOL.GS.GameEmeraldSealsMerchant', 'EmeraldSeal'),
}
for f in ('dragon', 'focus', 'epic', 'darkspire', 'myth', 'hub', 'ml', 'hallow', 'otherworldly', 'faction', 'le'):
    FAMILY[f] = ('DOL.GS.GameMerchant', 'gold')
CUR_OF_CLASS = {v[0].lower(): v[1] for v in FAMILY.values()}
CUR_OF_CLASS.update({'dol.gs.gameatlanteanglassmerchant': 'atlanteanglass', 'dol.gs.gamedragonmerchant': 'dragonscales',
                     'dol.gs.gamebloodsealsmerchant': 'BloodSeal'})


def currency_of_class(ct):
    return CUR_OF_CLASS.get((ct or '').lower(), 'gold' if 'merchant' in (ct or '').lower() else None)


# ---------------------------------------------------------------- what is already sold (world + merchant pass)
sold = collections.defaultdict(set)   # Id_nb lower -> currencies
list_cur = collections.defaultdict(set)
for lid, ct in wc.execute("SELECT ItemsListTemplateID, ClassType FROM Mob WHERE ItemsListTemplateID IS NOT NULL AND "
                          "ItemsListTemplateID != ''"):
    cur = currency_of_class(ct)
    if cur:
        list_cur[lid.lower()].add(cur)
for lid, iid in wc.execute('SELECT ItemListID, ItemTemplateID FROM MerchantItem'):
    for cur in list_cur.get((lid or '').lower(), ()):
        sold[(iid or '').lower()].add(cur)
existing_lists = {r[0].lower() for r in wc.execute('SELECT DISTINCT ItemListID FROM MerchantItem')}
# items that already drop: their Price is also their coin value as loot, so they stay off item/BP-currency lists
drops = {(r[0] or '').lower() for r in wc.execute('SELECT ItemTemplateID FROM LootTemplate UNION '
                                                   'SELECT ItemTemplateID FROM LootOTD')}

PASS = os.path.join(WE, 'pending-fixes', 'merchant-pass-2026-11-13.patch.json')
pass_priced, pass_npcs = set(), []
if os.path.exists(PASS):
    pch = json.load(open(PASS, encoding='utf-8'))['changes']
    pass_lists = {}
    for ch in pch:
        a = ch.get('after') or {}
        if ch['table'] == 'Mob' and ch['op'] == 'insert':
            pass_npcs.append((a['Region'], a['X'], a['Y']))
            pass_lists[a['ItemsListTemplateID'].lower()] = currency_of_class(a['ClassType'])
        if ch['table'] == 'ItemTemplate':
            pass_priced.add(ch['key'].lower())
    for ch in pch:
        if ch['table'] == 'MerchantItem' and ch['op'] == 'insert':
            a = ch['after']
            list_cur[a['ItemListID'].lower()].add(pass_lists.get(a['ItemListID'].lower(), 'gold'))
    for lid, iid in wc.execute('SELECT ItemListID, ItemTemplateID FROM MerchantItem'):
        if (lid or '').lower() in pass_lists:
            sold[(iid or '').lower()].add(pass_lists[lid.lower()])
    for ch in pch:
        if ch['table'] == 'MerchantItem' and ch['op'] == 'insert':
            a = ch['after']
            sold[a['ItemTemplateID'].lower()].add(pass_lists.get(a['ItemListID'].lower(), 'gold'))

# ---------------------------------------------------------------- prices


def kind_of(i, w):
    """armor-small / armor-big / weapon1 / weapon2 / shield / jewel / other"""
    if w is not None:
        it, ot = w['Item_Type'] or 0, w['Object_Type'] or 0
        if ot == 42:
            return 'shield'
        if ot in ARMOR_OT:
            return 'armor-big' if it in (25, 27) else 'armor-small'
        if it == 12 or it == 13:
            return 'weapon2'
        if it in (10, 11):
            return 'weapon1'
        return 'jewel' if i is None or i['category'] == 5 else 'other'
    if i['category'] == 2:
        return 'armor-big' if i['slot'] in (5, 7) else 'armor-small'
    if i['category'] == 3:
        return 'shield'
    if i['category'] == 1:
        return 'weapon2' if (i['type_data'] or {}).get('two_handed') else 'weapon1'
    return 'jewel' if i['category'] == 5 else 'other'


def price_for(cur, i, w):
    lv = (w['Level'] if w is not None and w['Level'] else None) or (live_level(i) if i else None) or 1
    k = kind_of(i, w)
    if cur == 'gold':
        sv = (i or {}).get('sell_value') or 0
        return max(1, sv * 2) if sv > 0 else max(100, 2 * lv ** 3)
    if cur == 'aurulite':
        base = max(1, round(lv / 4.5))
        mult = {'armor-big': 1.5, 'weapon1': 1.5, 'shield': 1.5, 'weapon2': 2.0}.get(k, 1.0)
        return max(1, round(base * mult))
    if cur == 'bp':
        p = int(round(lv * lv / 2.0, -1))
        return max(50, p)
    if cur.endswith('Seal'):
        return max(5, round(lv * 0.7))
    raise ValueError(cur)


BLOOD_SEAL_BP = 1000   # bp_exchange_values BloodSeal|1000
BLOOD_SEALS = 5        # per DF blood item (live cost unknown)

# ---------------------------------------------------------------- build lists
report = {'skipped_stores': {}, 'unclassified': [], 'left_out': collections.defaultdict(list), 'aliases': {}}
lists = collections.OrderedDict()   # key -> dict
all_live = set()
for store, ids in STORES.items():
    all_live |= {CANON[i] for i in ids}
match_all(all_live)

seen_content = {}
for store in sorted(STORES):
    c = classify(store)
    if c[0] is None:
        (report['unclassified'] if c[1] == 'unclassified' else report['skipped_stores'].setdefault(c[1], [])).append(store)
        continue
    fam, key, realm, disp = c
    content = tuple(sorted(STORES[store]))
    alias = seen_content.get((key, content))
    if alias:
        report['aliases'][store] = alias
        continue
    seen_content[(key, content)] = store
    L = lists.setdefault(key, {'key': key, 'family': fam, 'realm': realm, 'display': disp, 'stores': [], 'items': []})
    L['stores'].append(store)
    L['items'].extend(STORES[store])

# realm-0 lists (shared items) fold into every realm's list where the family is per realm
for fam_key in ('epic_all', 'ml_all', 'otherworldly_all', 'le_all', 'df_blood_all', 'focus_all', 'hallow_all', 'curse_all'):
    if fam_key in lists:
        shared = lists.pop(fam_key)
        base = fam_key[:-4]
        for r in (1, 2, 3):
            k = f'{base}_{SHORT[r]}'
            L = lists.setdefault(k, {'key': k, 'family': shared['family'], 'realm': r,
                                     'display': shared['display'], 'stores': [], 'items': []})
            L['stores'] += shared['stores']
            L['items'] += shared['items']
if 'hub0_byrealm' in lists:
    shared = lists.pop('hub0_byrealm')
    for h in shared['items']:
        r = H[h]['realm']
        for rr in ((1, 2, 3) if r == 0 else (r,)):
            k = f'hub0_{SHORT[rr]}'
            L = lists.setdefault(k, {'key': k, 'family': 'hub', 'realm': rr, 'display': 'Hub 0 gear', 'stores': [], 'items': []})
            L['items'].append(h)
            for s in shared['stores']:
                if s not in L['stores']:
                    L['stores'].append(s)

prices_wanted = {}          # Id_nb -> (price, currency)
edits = []
CUR_PRI = {'gold': 0, 'bp': 1, 'aurulite': 2, 'DiamondSeal': 3, 'SapphireSeal': 3, 'EmeraldSeal': 3}
chosen = {}                 # Id_nb lower -> (currency, price): one currency and one Price per item over all lists
for L in sorted(lists.values(), key=lambda L: (CUR_PRI[FAMILY[L['family']][1]], L['key'])):
    ct, cur = FAMILY[L['family']]
    out, seen = [], set()
    for h in L['items']:
        h = CANON[h]
        i = H[h]
        if i.get('artifact'):
            report['left_out']['artifact'].append(h)
            continue
        if CUSTOM_RE.search(i['name'] or ''):
            report['left_out']['custom'].append(h)
            continue
        if L['realm'] and i['realm'] not in (0, L['realm']):
            report['left_out']['other realm in list'].append((L['key'], h, i['name']))
            continue
        wid = AGENT.get(h) or MATCH.get(h)
        idnb = wid if wid else f'lv{h}'
        if idnb.lower() in seen:
            continue
        w = WID.get(idnb.lower())
        have = sold.get(idnb.lower(), set())
        if L['family'] == 'dragon' and have:
            report['left_out']['dragon gear already sold (merchant pass or world)'].append((L['key'], idnb, i['name']))
            continue
        if have and cur not in have:
            report['left_out']['already sold for another currency'].append((L['key'], idnb, i['name'], sorted(have)))
            continue
        if cur != 'gold' and w is not None and idnb.lower() in drops and cur not in have:
            report['left_out']['drops already (Price is its loot value), not put on a currency list'].append(
                (L['key'], idnb, i['name']))
            continue
        if idnb.lower() in chosen and chosen[idnb.lower()][0] != cur:
            report['left_out']['in a store of another currency (kept there)'].append(
                (L['key'], idnb, i['name'], chosen[idnb.lower()][0]))
            continue
        seen.add(idnb.lower())
        p = price_for(cur, i, w)
        if L['family'] == 'dfblood':
            p = BLOOD_SEALS * BLOOD_SEAL_BP
        if L['family'] == 'dragon':   # merchant pass prices: armour 50g, weapons 100g, the rest 150g
            p = {'weapon1': 100, 'weapon2': 100}.get(kind_of(i, w), 50 if kind_of(i, w) in (
                'armor-big', 'armor-small', 'shield') else 150) * GOLD
        p = chosen.setdefault(idnb.lower(), (cur, p))[1]
        out.append({'id_nb': idnb, 'herald_id': h, 'name': i['name'], 'realm': i['realm'], 'level': live_level(i),
                    'exists': w is not None, 'price': p, 'currency': cur,
                    'price_kept': bool(w is not None and (cur in have or idnb.lower() in pass_priced or
                                                          (cur == 'gold' and (w['Price'] or 0) > 0 and
                                                           L['family'] != 'dragon')))})
    L['rows'] = out
    L['class'], L['currency'] = ct, cur

# lists over 5 pages x 30 slots continue on a second list (its own NPC)
for key in list(lists):
    L = lists[key]
    if len(L['rows']) > MAX_SLOTS:
        L2 = dict(L, key=key + '_2', rows=L['rows'][MAX_SLOTS:], display=L['display'] + ' (2)')
        L['rows'] = L['rows'][:MAX_SLOTS]
        assert len(L2['rows']) <= MAX_SLOTS
        lists[key + '_2'] = L2

# split nothing; drop empty lists
for k in [k for k, L in lists.items() if not L['rows']]:
    report['left_out']['empty list'].append(k)
    del lists[k]

# ---------------------------------------------------------------- placement
world = audit.World(wc, __import__('pathlib').Path(NAVMESH))
occupied = collections.defaultdict(list)
for reg, x, y in wc.execute('SELECT Region, X, Y FROM Mob'):
    occupied[reg].append((x, y))
for reg, x, y in pass_npcs:
    occupied[reg].append((x, y))


NO_NAVMESH = []


def heading_to(x, y, tx, ty):
    return int(round(math.atan2(-(tx - x), (ty - y)) * 2048 / math.pi)) & 0xFFF


def place(anchor, min_gap=90):
    region, ax, ay, az = anchor
    for radius in (110, 170, 230, 290, 350, 420, 500, 600, 700, 800, 900, 1000, 1150, 1300):
        steps = max(8, int(2 * math.pi * radius / 110))
        for s in range(steps):
            a = 2 * math.pi * s / steps
            x, y = int(ax + radius * math.cos(a)), int(ay + radius * math.sin(a))
            if any((x - ox) ** 2 + (y - oy) ** 2 < min_gap ** 2 for ox, oy in occupied[region]):
                continue
            st, fl = world.classify(region, x, y, az)
            if st == 'no navmesh':
                # zone without a server navmesh (Catacombs cities, Cathal Valley): stay close to the anchor NPC
                if radius > 230:
                    continue
                occupied[region].append((x, y))
                NO_NAVMESH.append((region, x, y, az))
                return region, x, y, az, heading_to(x, y, ax, ay)
            if st != 'ok' or abs(fl - az) > 150:
                continue
            # walkable from the anchor, or at least from a spot 60 units inward (round a stall or pillar)
            ix, iy = int(ax + (radius - 60) * math.cos(a)), int(ay + (radius - 60) * math.sin(a))
            if not world.leg_clear(region, (ax, ay, az), (x, y, int(fl))) and                     not (world.classify(region, ix, iy, int(fl))[0] == 'ok' and
                         world.leg_clear(region, (ix, iy, int(fl)), (x, y, int(fl)))):
                continue
            occupied[region].append((x, y))
            return region, x, y, int(round(fl)), heading_to(x, y, ax, ay)
    raise RuntimeError(f'no free navmesh spot near {anchor}')


def npc_row(region, realm):
    return wc.execute("SELECT X, Y, Z FROM Mob WHERE Region=? AND Name=?", region).fetchone()


def anchor_of(name, region):
    r = wc.execute('SELECT Region, X, Y, Z FROM Mob WHERE Region=? AND Name=? LIMIT 1', (region, name)).fetchone()
    assert r, (name, region)
    return tuple(r)


CAPITAL = {1: 10, 2: 101, 3: 201}
ANCHORS = {
    # bounty point merchants already in the capitals
    'bp': {1: anchor_of('Freya Edelmar', 10), 2: anchor_of('Tora', 101), 3: anchor_of('Grainne', 201)},
    'bp2': {1: anchor_of('Maye Edelmar', 10), 2: anchor_of('Elli', 101), 3: anchor_of('Kiley', 201)},
    # Catacombs cities (live Aurulite merchants sat in Inconnu Crypt / Kobold Undercity / Shar Labyrinth)
    'aurulite': {1: anchor_of('Kelvyll', 65), 2: anchor_of('Thorban', 243), 3: anchor_of('Tymirre', 93)},
    # Darkness Falls seal merchants
    # merchant pass 2026-11-13 Dragonslayer spot (EoD Trishy / Brohd / Overseer Muircholaich)
    'dragon': {1: (10, 35290, 28786, 8256), 2: (101, 34850, 33902, 8002), 3: (201, 31257, 33186, 7968)},
    'seal': {1: anchor_of('Pico', 249), 2: anchor_of('Iono', 249), 3: anchor_of('Horto', 249)},
}


def merchant_anchor(region, guild_like):
    r = wc.execute("SELECT Region, X, Y, Z FROM Mob WHERE Region=? AND ClassType='DOL.GS.GameMerchant' AND Guild LIKE ? "
                   "ORDER BY Mob_ID LIMIT 1", (region, guild_like)).fetchone()
    return tuple(r) if r else None


def capital_anchor(realm, guild_like):
    return merchant_anchor(CAPITAL[realm], guild_like) or merchant_anchor(CAPITAL[realm], '%Merchant%')


NAMES = {  # live NPC names kept in the Herald store names
    'hub1_alb': 'Elvar Ironhand', 'hub2_alb': 'Gram Ironhand', 'hub3_alb': 'Ellard Fall', 'hub4_alb': 'Dafyd Graham',
    'hub5_alb': 'Cilla',
}
FAMILY_NPC = {
    'dragon': ('Dragonslayer Outfitter', 'dragon'),
    'aurulite': ('Aurulite Merchant', 'aurulite'), 'curse': ('Curse Quartermaster', 'aurulite'),
    'hero': ('Hero Quartermaster', 'bp'), 'bpjewel': ('Bounty Jeweler', 'bp2'), 'epicdungeon': ('Epic Quartermaster', 'bp2'),
    'dfblood': ('Blood Seal Quartermaster', 'bp2'),
    'seal_diamond': ('Diamond Seal Trader', 'seal'), 'seal_sapphire': ('Sapphire Seal Trader', 'seal'),
    'seal_emerald': ('Emerald Seal Trader', 'seal'),
    'focus': ('Focus Staff Merchant', '%Staff%'), 'epic': ('Exemplar Outfitter', '%Armor%'),
    'darkspire': ('Darkspire Jeweler', '%Jewel%'), 'myth': ('Mythirian Merchant', '%Jewel%'),
    'hub': ('Quartermaster', '%Armor%'), 'ml': ('Master Level Outfitter', '%Weapon%'),
    'hallow': ("Hallow's Eve Merchant", '%Merchant%'), 'otherworldly': ('Otherworldly Outfitter', '%Armor%'),
    'faction': ('Faction Quartermaster', '%Merchant%'), 'le': ('Infernal Outfitter', '%Armor%'),
}
CATHAL = {1: 'Albion Trainer'}  # Hero of Cathal sits with the realm's Cathal Valley camp (region 165)


def cathal_anchor(realm):
    r = wc.execute("SELECT Region, X, Y, Z FROM Mob WHERE Region=165 AND Realm=? AND ClassType LIKE '%Merchant%' "
                   "ORDER BY Mob_ID LIMIT 1", (realm,)).fetchone()
    return tuple(r) if r else None


def models(region, realm):
    rows = [r[0] for r in wc.execute("SELECT Model FROM Mob WHERE Region=? AND Realm=? AND ClassType LIKE '%Merchant%' "
                                     "AND Model>0 ORDER BY Mob_ID LIMIT 40", (region, realm))]
    if not rows:
        rows = [r[0] for r in wc.execute("SELECT Model FROM Mob WHERE Region=? AND ClassType LIKE '%Merchant%' AND Model>0 "
                                         "ORDER BY Mob_ID LIMIT 40", (CAPITAL[realm],))]
    return rows


npcs = []


def add_npc(L, realm, list_id, name, guild, anchor):
    region, x, y, z, hd = place(anchor)
    m = models(region, realm)
    model = m[len(npcs) % len(m)]
    mob_id = str(uuid.uuid5(uuid.NAMESPACE_URL, NS + f'npc/{list_id}/{realm}'))
    row = {'Mob_ID': mob_id, 'ClassType': L['class'], 'Name': name, 'Guild': guild[:60], 'Realm': realm,
           'Region': region, 'X': x, 'Y': y, 'Z': z, 'Heading': hd, 'Model': model, 'Size': 50, 'Level': 50,
           'Speed': 0, 'RespawnInterval': 0, 'RoamingRange': 0, 'AggroLevel': 0, 'AggroRange': 0, 'Flags': 16,
           'MeleeDamageType': 1, 'Strength': 30, 'Constitution': 30, 'Dexterity': 30, 'Quickness': 30,
           'Intelligence': 30, 'Piety': 30, 'Empathy': 30, 'Charisma': 30, 'ItemsListTemplateID': list_id,
           'PackageID': PKG, 'BodyType': 0, 'Race': 0, 'Gender': 0}
    edits.append({'table': 'Mob', 'insert': row})
    npcs.append(row)
    L.setdefault('npcs', []).append({k: row[k] for k in ('Mob_ID', 'Name', 'Guild', 'Region', 'X', 'Y', 'Z', 'Realm', 'ClassType')})


def guild_text(L):
    lvls = sorted(x['level'] for x in L['rows'] if x['level'])
    rng = f' {lvls[0]}-{lvls[-1]}' if lvls and lvls[0] != lvls[-1] else (f' {lvls[0]}' if lvls else '')
    if L['family'] in ('hub', 'aurulite'):
        return f'Gear levels{rng}'
    return L['display']


for key, L in lists.items():
    list_id = f'lv_store_{key}'
    assert list_id.lower() not in existing_lists, list_id
    L['list_id'] = list_id
    for n, x in enumerate(L['rows']):
        edits.append({'table': 'MerchantItem', 'insert': {
            'MerchantItem_ID': str(uuid.uuid5(uuid.NAMESPACE_URL, NS + f'{list_id}/{x["id_nb"].lower()}')),
            'ItemListID': list_id, 'ItemTemplateID': x['id_nb'], 'PageNumber': n // 30, 'SlotPosition': n % 30}})
    fam = L['family']
    name, where = FAMILY_NPC[fam]
    name = NAMES.get(key, name)
    realms = [L['realm']] if L['realm'] else [1, 2, 3]
    for r in realms:
        if fam == 'hero' and key.startswith('hero_cathal_') and cathal_anchor(r):
            anchor = cathal_anchor(r)
        elif where in ANCHORS:
            anchor = ANCHORS[where][r]
        else:
            anchor = capital_anchor(r, where)
        add_npc(L, r, list_id, name, guild_text(L), anchor)

# ---------------------------------------------------------------- existing world lists nobody sells (no lv_store_ list)
# Kenleth Min, Quartermaster: live NPC spot from the EoD / dolpub databases (region 1, near Adribard's Retreat).
assert 'kenlethmin' in existing_lists and not wc.execute(
    "SELECT 1 FROM Mob WHERE ItemsListTemplateID='KenlethMin'").fetchone()
_st, _fl = world.classify(1, 517500, 372633, 8208)
if _st == 'ok':
    _pos = (1, 517500, 372633, int(round(_fl)), 0)
    occupied[1].append((517500, 372633))
else:
    _pos = place((1, 517500, 372633, 8208))
_row = {'Mob_ID': str(uuid.uuid5(uuid.NAMESPACE_URL, NS + 'npc/KenlethMin/1')), 'ClassType': 'DOL.GS.GameMerchant',
        'Name': 'Kenleth Min', 'Guild': 'Quartermaster', 'Realm': 1, 'Region': _pos[0], 'X': _pos[1], 'Y': _pos[2],
        'Z': _pos[3], 'Heading': _pos[4], 'Model': 40, 'Size': 50, 'Level': 50, 'Speed': 0, 'RespawnInterval': 0,
        'RoamingRange': 0, 'AggroLevel': 0, 'AggroRange': 0, 'Flags': 16, 'MeleeDamageType': 1, 'Strength': 30,
        'Constitution': 30, 'Dexterity': 30, 'Quickness': 30, 'Intelligence': 30, 'Piety': 30, 'Empathy': 30,
        'Charisma': 30, 'ItemsListTemplateID': 'KenlethMin', 'PackageID': PKG, 'BodyType': 0, 'Race': 0, 'Gender': 0}
edits.append({'table': 'Mob', 'insert': _row})
npcs.append(_row)
report['existing_list_attached'] = {'KenlethMin': {k: _row[k] for k in ('Mob_ID', 'Name', 'Region', 'X', 'Y', 'Z')},
                                    'navmesh': _st}

# ---------------------------------------------------------------- prices on existing rows, wanted prices for lv rows
priced = {}
for L in lists.values():
    for x in L['rows']:
        k = x['id_nb'].lower()
        if x['price_kept'] or k in priced:
            continue
        priced[k] = True
        if x['exists']:
            w = WID[k]
            if (w['Price'] or 0) != x['price']:
                edits.append({'table': 'ItemTemplate', 'key': w['Id_nb'], 'set': {'Price': x['price']}})
        else:
            prices_wanted[x['id_nb']] = {'Price': x['price'], 'currency': x['currency'], 'list': L['list_id'],
                                         'name': x['name']}

# ---------------------------------------------------------------- write
os.makedirs(OUT, exist_ok=True)
json.dump(edits, open(os.path.join(OUT, 'stores.edits.json'), 'w', encoding='utf-8'), indent=1)
json.dump([{k: L[k] for k in ('list_id', 'family', 'realm', 'display', 'class', 'currency', 'stores', 'npcs', 'rows')}
           for L in lists.values()], open(os.path.join(OUT, 'stores-lists.json'), 'w', encoding='utf-8'), indent=1)
json.dump(prices_wanted, open(os.path.join(OUT, 'store-prices.json'), 'w', encoding='utf-8'), indent=1, sort_keys=True)
fam_count = collections.Counter()
for L in lists.values():
    fam_count[L['family']] += 1
rows = [x for L in lists.values() for x in L['rows']]
summary = {
    'live_stores': len(STORES), 'live_store_items_distinct': len(all_live),
    'lists': len(lists), 'npcs': len(npcs), 'merchant_rows': len(rows),
    'distinct_items_listed': len({x['id_nb'].lower() for x in rows}),
    'existing_rows_listed': len({x['id_nb'].lower() for x in rows if x['exists']}),
    'lv_rows_listed_waiting': len({x['id_nb'].lower() for x in rows if not x['exists']}),
    'price_sets_existing_rows': sum(1 for e in edits if e['table'] == 'ItemTemplate'),
    'lists_by_family': dict(fam_count),
    'skipped_stores': {k: len(v) for k, v in report['skipped_stores'].items()},
    'unclassified_stores': report['unclassified'],
    'npcs_in_zones_without_navmesh': len(NO_NAVMESH),
    'left_out_counts': {k: len(v) for k, v in report['left_out'].items()},
}
report['summary'] = summary
json.dump(report, open(os.path.join(OUT, 'stores-report.json'), 'w', encoding='utf-8'), indent=1, default=list)
print(json.dumps(summary, indent=1))
