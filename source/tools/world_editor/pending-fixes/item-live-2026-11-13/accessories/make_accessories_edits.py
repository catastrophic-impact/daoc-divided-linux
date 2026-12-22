"""Item live pass 2026-11-13, accessories: jewel, cloak, necklace, belt, bracer, ring and mythirian slots, all realms.

    python -I make_accessories_edits.py [world.db]

Reads (never writes) the test world, Research\\Reference\\reference.sqlite3 and the 2026-11-13 accessory audit
(Research\\Audits\\Item-Gaps-2026-11-13\\accessories\\audit_accessories.py is run in memory, its file dumps cut off, so the
matching is exactly the audit's), plus client-catalog.json (client_catalog.py: 1.130 objects.csv -> items.csv -> NIF).
Writes only beside this script:

  accessories-1-create.edits.json      new ItemTemplate rows (missing live items) + fixes of 7 non-wearable twins
  accessories-2-stats.edits.json       live stats on existing rows (bonuses, charges/uses, level req., realm lock)
  accessories-3-charge-counts.edits.json  live MaxCharges/Charges where ours keeps the same spell (mostly 10 -> 30)
  accessories-4-drops.edits.json       LootTemplate / MobXLootTemplate / LootOTD rows for spawned live monsters
  accessories-5-myth-dupes.edits.json  removal of unreferenced duplicate mythirian rows
  store-items.json, quest-items.json, unspawned-drops.json, held-stat-fixes.json, art-report.json, summary.json

Rules (RULES.md): new Id_nb lv<HeraldId> / lvgg<id> / lvbd<id>; item spells 800000 + live spell id (the spells agent
creates the Spell rows); PackageID 'DR live items 2026-11-13 accessories'; never change Price on existing rows; no
Champion Level requirement; Stormforged / Sovereign / Regalia / artifacts / Atlas orb gear / Bountycraft left alone.
"""
import collections
import json
import os
import re
import sqlite3
import sys
import uuid

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, *(['..'] * 10)))          # ...\DAoC Offline
WORLD = sys.argv[1] if len(sys.argv) > 1 else os.path.join(
    ROOT, 'Source', 'artifacts', 'modern-client-test', 'runtime', 'data', 'opendaoc.sqlite3.db')
REF = os.path.join(ROOT, 'Research', 'Reference', 'reference.sqlite3')
AUDIT = os.path.join(ROOT, 'Research', 'Audits', 'Item-Gaps-2026-11-13', 'accessories', 'audit_accessories.py')
SRC = os.path.join(ROOT, 'Source', '.claude', 'worktrees', 'bot-ai-trips', 'source', 'server')
PENDING = os.path.abspath(os.path.join(HERE, '..', '..'))
PKG = 'DR live items 2026-11-13 accessories'
NS = uuid.UUID('6f1d7c2a-5b0e-4f7e-9a51-2026111300ac')
assert os.path.isfile(WORLD) and os.path.isfile(REF) and os.path.isfile(AUDIT), (WORLD, REF, AUDIT)


def uid(*parts):
    return str(uuid.uuid5(NS, '|'.join(str(p) for p in parts)))


# ---------------- the audit, in memory ----------------
src = open(AUDIT, encoding='utf8').read()
src = src[:src.index('\ndef dump(')]           # stop before it writes its JSON files
A = {'__file__': AUDIT, '__name__': 'audit_accessories'}
_argv = sys.argv
sys.argv = [AUDIT, WORLD, REF, SRC]
exec(compile(src, AUDIT, 'exec'), A)
sys.argv = _argv
LIVE = {i['id']: i for i in A['live']}
WROWS = A['WROWS']


def ro(p):
    c = sqlite3.connect('file:' + p.replace('\\', '/') + '?mode=ro', uri=True)
    c.row_factory = sqlite3.Row
    return c


ref, w = ro(REF), ro(WORLD)
HER = {r['id']: dict(r) for r in ref.execute('select * from src_herald_items where category = 5 or (category = 8 and slot = 17)')}
GG = {r['id']: dict(r) for r in ref.execute("select * from src_gg_items where category = 5 or slot_name = 'Mythirian'")}
GGB = collections.defaultdict(list)
for r in ref.execute('select * from src_gg_bonuses order by item_id, ordinal'):
    GGB[r['item_id']].append(dict(r))
REFI = {r['id']: dict(r) for r in ref.execute("select * from ref_items where category = 'Jewelry' or slot = 'Mythirian'")}
CAT = json.load(open(os.path.join(HERE, 'client-catalog.json')))
DOLPUB = collections.defaultdict(list)
for r in ref.execute('select * from src_dolpub_itemtemplate'):
    r = dict(r)
    DOLPUB[(A['norm'](r.get('Name') or r.get('name')), int(r.get('Realm') or r.get('realm') or 0))].append(r)

COLS = [x[1] for x in w.execute('pragma table_info(ItemTemplate)')]
ALL_IDS = {r[0].lower() for r in w.execute('select Id_nb from ItemTemplate')}
IT_OF = {'Jewel': 24, 'Cloak': 26, 'Necklace': 29, 'Belt': 32, 'Bracer': 33, 'Ring': 35, 'Mythirian': 37}
REALM_TAG = {0: 'All', 1: 'Albion', 2: 'Midgard', 3: 'Hibernia'}
CUSTOM_RE = re.compile(r'stormforged|sovereign|regalia|delve mark|fishing|horse', re.I)
HOLD_PACKAGES = {'atlas_orbs_item': 'Atlas orb gear (own system, Atlas stats on purpose)',
                 'offlinebountycraft': 'Bountycraft product (own system)'}
ARTIFACT_ITEMS = {(r[0] or '').lower() for r in w.execute('select ItemID from ArtifactXItem')}

# merchant-pass patch: items whose Price it sets (never touched here) and the Mythirians it adds
MP = json.load(open(os.path.join(PENDING, 'merchant-pass-2026-11-13.edits.json'), encoding='utf8'))
MP_PRICE = {e['key'].lower() for e in MP if e['table'] == 'ItemTemplate'}
MP_LIST_ITEMS = {e['insert']['ItemTemplateID'].lower() for e in MP if e['table'] == 'MerchantItem'}

# ---------------- bonus conversion ----------------
BT = A['BT']


def herald_props(bonuses):
    props, unknown = A['bonus_lines'](bonuses)
    return list(props.items()), unknown


def gg_props(item_id):
    """DAoC.gg bonuses use the Herald codes; sub types are matched by name where the ids differ."""
    out = []
    for b in GGB.get(item_id, []):
        sid, name = b['sub_type'], b['sub_type_name']
        known = BT.get(str(b['type']), {}).get('sub_types', {})
        if name and known.get(str(sid)) != name:
            sid = next((int(k) for k, v in known.items() if v == name), sid)
        out.append({'type': b['type'], 'value': int(b['value']), 'id': sid})
    return herald_props(out)


BT_BY_NAME = {v['name']: int(k) for k, v in BT.items()}
BT_BY_NAME['Toa Resistance Pierce'] = 32          # DAoC Buddy spelling of Herald's "Toa Resistance Piece"
BUDDY = {r['item_id']: json.loads(r['payload'] or '{}') for r in ref.execute('select item_id, payload from src_buddy_items')}


def buddy_props(item_id):
    """DAoC Buddy payload bonuses (type names, sub type names) -> Herald codes -> eProperty. Rough: Buddy's own data."""
    out, unknown = [], []
    for b in (BUDDY.get(item_id) or {}).get('bonuses') or []:
        t = BT_BY_NAME.get(b.get('type'))
        if t is None:
            unknown.append({'type': b.get('type'), 'sub': b.get('id'), 'value': b.get('value'), 'why': 'unknown Buddy bonus name'})
            continue
        sid = None
        if b.get('id') is not None:
            known = BT.get(str(t), {}).get('sub_types', {})
            sid = next((int(k) for k, v in known.items() if v == b['id']), None)
        out.append({'type': t, 'value': int(b.get('value') or 0), 'id': sid})
    lines, unk2 = herald_props(out)
    return lines, unknown + unk2


def bonus_columns(lines):
    s = {}
    for n in range(1, 11):
        p, v = lines[n - 1] if n <= len(lines) else (0, 0)
        s[f'Bonus{n}Type'], s[f'Bonus{n}'] = p, v
    p, v = lines[10] if len(lines) > 10 else (0, 0)
    s['ExtraBonusType'], s['ExtraBonus'] = p, v
    return s


def our_lines(r):
    out = collections.Counter()
    for n in [str(x) for x in range(1, 11)] + ['Extra']:
        t = r.get(f'Bonus{n}Type' if n != 'Extra' else 'ExtraBonusType')
        v = r.get(f'Bonus{n}' if n != 'Extra' else 'ExtraBonus')
        if t and v:
            out[t] += v
    return out


# ---------------- abilities ----------------
def herald_abilities(h):
    """[(position, our spell id, charges, live spell id)], charges -1 = a use ability (no charges, reuse timer)."""
    out = []
    for a in json.loads(h.get('abilities') or '[]'):
        if a.get('magic_type') not in (0, 6, 7):
            continue
        c = a.get('max_charges') or 0
        out.append((a.get('position', 1), 800000 + a['spell'], c if c else -1, a['spell']))
    out.sort()
    return out


def ability_columns(abil, use_every):
    s = {'SpellID': 0, 'Charges': 0, 'MaxCharges': 0, 'SpellID1': 0, 'Charges1': 0, 'MaxCharges1': 0,
         'ProcSpellID': 0, 'ProcSpellID1': 0, 'CanUseEvery': 0}
    for k, (pos, sid, c, _) in enumerate(abil[:2]):
        sfx = '' if k == 0 else '1'
        s.update({f'SpellID{sfx}': sid, f'Charges{sfx}': c, f'MaxCharges{sfx}': c})
    if abil:
        s['CanUseEvery'] = int(use_every or 0)
    return s


# ---------------- world sources ----------------
MOB = collections.defaultdict(lambda: [0, 0, None])     # lower name -> [max level, spawns, exact name]
for r in w.execute('SELECT Name, Level, Realm FROM Mob'):
    n = (r['Name'] or '').lower()
    m = MOB[n]
    m[0], m[1], m[2] = max(m[0], r['Level'] or 0), m[1] + 1, m[2] or r['Name']
LT = collections.defaultdict(dict)
for r in w.execute('SELECT TemplateName, ItemTemplateID FROM LootTemplate'):
    LT[r['TemplateName'].lower()][r['ItemTemplateID'].lower()] = 1
MX = collections.defaultdict(list)
for r in w.execute('SELECT MobName, LootTemplateName FROM MobXLootTemplate'):
    MX[r['MobName'].lower()].append((r['LootTemplateName'] or r['MobName']).lower())
OTD = {(r[0].lower(), r[1].lower()) for r in w.execute('SELECT MobName, ItemTemplateID FROM LootOTD')}
QUEST_NAMES = {(r[0] or '').lower() for r in w.execute('select Name from DataQuest')}


def reachable(mob):
    names = set(MX.get(mob) or [mob])
    out = set()
    for t in names:
        out |= set(LT.get(t, {}))
    return out


# ---------------- helpers ----------------
def live_level(i):
    return i['level_required'] or i['bonus_level'] or None


def model_for(i, h):
    cands = []
    if h and h.get('icon') is not None:
        cands.append(('herald icon', h['icon']))
    g = GG.get(i['id'])
    if g and g.get('icon') is not None:
        cands.append(('daoc.gg icon', g['icon']))
    b = BUDDY.get(i['id'])
    if b and b.get('icon'):
        cands.append(('DAoC Buddy icon', b['icon']))
    for d in DOLPUB.get((A['norm'](i['name']), i['realm']), []):
        if d.get('Model'):
            cands.append(('dolpub twin', d['Model']))
    for how, m in cands:
        v = CAT.get(str(int(m)))
        if v and v['nif_found']:
            return int(m), how
    return None, 'no catalog model' + (f' (live {cands[0][1]})' if cands else '')


DONOR = {}
for it in IT_OF.values():
    q = ("select Id_nb from ItemTemplate where Item_Type = ? and Object_Type = 41 and Quality = 100 and MaxCondition = 50000 "
         "and SpellID = 0 and AllowedClasses in ('0','') and (PackageID in ('Public_DB','dolpubdb','Mythirians','') or PackageID is null) "
         "order by (PackageID = 'Mythirians') desc, Id_nb limit 1")
    DONOR[it] = w.execute(q, (it,)).fetchone()[0]
SLOT_MODEL = {it: w.execute('select Model from ItemTemplate where Id_nb = ?', (d,)).fetchone()[0] for it, d in DONOR.items()}


def lv_id(i):
    if i['source_db'].startswith('herald'):
        return f"lv{i['id']}"
    r = REFI.get(i['id']) or {}
    return f"lvgg{i['id']}" if r.get('in_gg') else f"lvbd{i['id']}"


def store_currency(s):
    l = s.lower()
    for k, cur in (('bp store', 'bounty points'), ('bounty', 'bounty points'), ('aurulite', 'Aurulite'),
                   ('myth', 'Mythirian store currency (live: bounty points / Mythirian tokens)'), ('dragon scale', 'Dragon scales'),
                   ('df ', 'Seals (Darkness Falls)'), ('blood', 'Seals (Darkness Falls)'), ('darkspire', 'coin (legacy store)'),
                   ('epic', 'coin / epic store'), ('hub', 'coin'), ('glass', 'ML credit (glass)'), ('paragon', 'Paragon tokens'),
                   ('event', 'event tokens'), ('hallow', 'event tokens'), ('astral', 'event tokens'), ('jewelry', 'coin')):
        if k in l:
            return cur
    return 'unknown'


# =====================================================================================================
# 1. create missing items
# =====================================================================================================
create, created, rough, fixed_twin = [], {}, [], []
art_report = {'created_without_catalog_model': [], 'existing_rows_bad_model': []}
store_items, quest_items, unspawned = [], [], []
notes_by_id = {}
for e in A['missing']:
    i = LIVE[e['live_id']]
    if CUSTOM_RE.search(i['name']):
        continue
    h = HER.get(i['id'])
    it = IT_OF.get(i['slot'])
    if it is None:
        continue
    notes = []
    if h:
        lines, unknown = herald_props(json.loads(h['bonuses'] or '[]'))
        abil = herald_abilities(h)
        use_every = h.get('use_duration')
        flags = json.loads(h.get('flags') or '{}')
        req = json.loads(h.get('requirements') or '{}')
        td = json.loads(h.get('type_data') or 'null') or {}
    elif i['id'] in GG:
        lines, unknown = gg_props(i['id'])
        abil, use_every, flags, req, td = [], 0, {}, {}, {}
        if i['charges'] or i['procs']:
            notes.append('daoc.gg lists abilities without a spell id: none set')
    else:
        lines, unknown = buddy_props(i['id'])
        abil, use_every, flags, req, td = [], 0, {}, {}, {}
        notes.append('DAoC Buddy only: rough stats (Buddy bonus list; no spell ids, no flags, no class list)')
        if (BUDDY.get(i['id']) or {}).get('abilities'):
            notes.append('Buddy lists abilities without a spell id: none set: ' +
                         ' | '.join(str(a.get('spell'))[:80] for a in BUDDY[i['id']]['abilities']))
    if unknown:
        notes.append('live bonuses with no server property left out: ' +
                     ', '.join(f"{u['type']}{'/' + u['sub'] if u['sub'] else ''} {u['value']}" for u in unknown))
    if len(lines) > 11:
        notes.append(f'{len(lines)} bonus lines: only the first 11 fit')
    level = live_level(i)
    mobs_here = [m.lower() for m in i['drops'] + i['otd'] if m.lower() in MOB]
    if not level:
        level = max([MOB[m][0] for m in mobs_here] or [0]) or (50 if it == 37 else 1)
        notes.append(f'level {level} (no live level; ' + ('monster level)' if mobs_here else 'default)'))
    level = max(1, min(int(level), 51))
    model, how = model_for(i, h)
    if model is None:
        model = SLOT_MODEL[it]
        art_report['created_without_catalog_model'].append({'live_id': i['id'], 'name': i['name'], 'why': how})
        notes.append(f'model {model} (slot default; {how})')

    # a non-wearable row of ours with the same name (ClassicQuest rewards, Item_Type 40/47): fix it instead
    twin = None
    if e['gap'] == 'exists only as a non-wearable row':
        for x, xit, _ in e['same_name_rows_in_ours']:
            if x.lower() in {k.lower() for k in WROWS} or xit in (40, 47):
                twin = x
                break
    s = {'Name': i['name'], 'Level': level, 'Item_Type': it, 'Object_Type': 41, 'Model': model,
         'Quality': td.get('base_quality') or 100, 'LevelRequirement': i['level_required'] or 0,
         'BonusLevel': i['bonus_level'] or 0, 'Realm': i['realm'],
         'AllowedClasses': ';'.join(str(c) for c in req['usable_by']) if req.get('usable_by') else '0',
         'IsDropable': 0 if flags.get('no_drop') else 1, 'IsTradable': 0 if flags.get('no_trade') else 1,
         'IsPickable': 1, 'CanDropAsLoot': 1 if (i['drops'] or i['otd']) else 0, 'Color': 0, 'Effect': 0, 'Emblem': 0,
         'ProcChance': 0, 'PoisonSpellID': 0, 'PoisonCharges': 0, 'PoisonMaxCharges': 0,
         'Description': f"Live item {i['id']} ({i['source_db']}); source: {i['_src']}", 'PackageID': PKG,
         'ClassType': '', 'TranslationId': '', 'Flags': 0, 'SalvageYieldID': 0, 'MaxCount': 1, 'PackSize': 1}
    s.update(bonus_columns(lines))
    s.update(ability_columns(abil, use_every))
    for d in DOLPUB.get((A['norm'](i['name']), i['realm']), [])[:1]:
        for k in ('Color', 'Weight', 'Effect', 'Extension'):
            if d.get(k) not in (None, ''):
                s[k] = int(d[k])
    if twin:
        twin_row = w.execute('select * from ItemTemplate where Id_nb = ?', (twin,)).fetchone()
        sets = {k: v for k, v in s.items() if k not in ('PackageID', 'Description', 'ClassType', 'TranslationId')
                and twin_row[k] != v}
        sets.pop('Realm', None) if twin_row['Realm'] == 0 else None    # quest scripts hand out the all-realm row
        if twin.lower() in MP_PRICE:
            sets.pop('Price', None)
        create.append({'table': 'ItemTemplate', 'key': twin, 'set': sets})
        fixed_twin.append({'Id_nb': twin, 'name': i['name'], 'live_id': i['id'], 'changed': sorted(sets)})
        idnb = twin
    else:
        idnb = lv_id(i)
        assert idnb.lower() not in ALL_IDS, idnb
        if i['level_required'] is None and h and h.get('sell_value'):
            pass
        s['Price'] = int(h['sell_value']) * 2 if h and h.get('sell_value') else 100 * level * level
        create.append({'table': 'ItemTemplate', 'copy': DONOR[it], 'key': idnb, 'set': s})
        created[idnb.lower()] = idnb
        if not h:
            rough.append({'Id_nb': idnb, 'name': i['name'], 'realm': REALM_TAG[i['realm']], 'slot': i['slot'],
                          'source': i['source_db'], 'notes': notes})
    notes_by_id[idnb] = notes
    i['_ours'] = idnb

# =====================================================================================================
# 2. stat fixes on existing rows
# =====================================================================================================
stats, counts, held = [], [], []
fixed_rows = collections.Counter()
groups_versions = collections.Counter((A['norm'](i['name']), i['slot'], i['realm']) for i in A['live'])
same_name_realms = collections.defaultdict(set)
for x, r in WROWS.items():
    same_name_realms[(A['norm'](r['Name']), A['IT_SLOT'].get(r['Item_Type']))].add(r['Realm'])
seen_rows = set()
for e in A['wrong']:
    x = e['our_id_nb']
    r = WROWS[x]
    i = LIVE[e['live_id']]
    h = HER.get(i['id'])
    pkg = (r['PackageID'] or '').lower()
    why_hold = None
    if e['artifact'] or x.lower() in ARTIFACT_ITEMS or any(800000 < (r[k] or 0) and 826000 <= (r[k] or 0) < 827000
                                                          for k in ('SpellID', 'SpellID1', 'ProcSpellID', 'ProcSpellID1')):
        continue                                  # artifact pass (2026-10-31) is intentional
    if CUSTOM_RE.search(r['Name'] or '') or set(str(r['AllowedClasses'] or '').split(';')) & {'64', '65', '66', '67'}:
        continue
    if pkg in HOLD_PACKAGES:
        why_hold = HOLD_PACKAGES[pkg]
    elif not h:
        why_hold = 'live record is DAoC.gg/Buddy only (approximate)'
    elif (x, i['id']) in seen_rows:
        continue
    seen_rows.add((x, i['id']))
    loyal = (r['Name'] or '').startswith('Cloak of the Loyal')
    ours_lvl = r['LevelRequirement'] or r['Level'] or 0
    lv = i['level_required']           # a real requirement; Herald's bonus level is not the item level
    multi = groups_versions[(A['norm'](i['name']), i['slot'], i['realm'])] > 1
    live_sum = sum(abs(v) for v in i['props'].values())
    our_sum = sum(abs(v) for v in our_lines(r).values())
    ratio = (our_sum / live_sum) if live_sum and our_sum else 1
    if not why_hold and i['slot'] != 'Mythirian' and e['bonus_diffs']:
        if lv and ours_lvl and abs(ours_lvl - lv) > 8:
            why_hold = f'level {ours_lvl} vs live requirement {lv}: maybe another level version'
        elif multi and not 0.6 <= ratio <= 1.67:
            why_hold = f'bonus total {our_sum} vs live {live_sum} and several live versions: maybe another level version'
    realm_issue = [d for d in e['other_issues'] if d['kind'] == 'realm']
    if not why_hold and realm_issue:
        why_hold = f"realm: live {realm_issue[0]['live']}, ours {realm_issue[0]['ours']}"
    if why_hold:
        held.append({'Id_nb': x, 'name': r['Name'], 'live_id': i['id'], 'package': r['PackageID'], 'why': why_hold,
                     'issues': [d['kind'] for d in e['bonus_diffs'] + e['ability_issues'] + e['other_issues']]})
        continue
    s, sc = {}, {}
    # bonuses
    if e['bonus_diffs'] and not i.get('no_bonus_data'):
        lines, unknown = herald_props(json.loads(h['bonuses'] or '[]'))
        if len(lines) <= 11 and collections.Counter(dict(lines)) != our_lines(r):
            s.update(bonus_columns(lines))
    # charges / uses
    if not loyal:
        live_ab = herald_abilities(h)
        ours = [(r['SpellID'], r['MaxCharges']), (r['SpellID1'], r['MaxCharges1'])]
        replace = False
        for k, (pos, sid, c, lsid) in enumerate(live_ab[:2]):
            osid, oc = ours[k]
            if not osid:
                replace = True
            elif osid != sid and A['same_function'](next((c_['function'] for c_ in i['charges'] if c_['spell'] == lsid), None),
                                                  osid) is False:
                replace = True
        if replace:
            s.update(ability_columns(live_ab, h.get('use_duration')))
        else:
            for k, (pos, sid, c, lsid) in enumerate(live_ab[:2]):
                sfx = '' if k == 0 else '1'
                if c > 0 and ours[k][1] != c:
                    sc.update({f'Charges{sfx}': c, f'MaxCharges{sfx}': c})
    # level requirement (never a Champion Level)
    if i['level_required'] and (r['LevelRequirement'] or 0) != i['level_required']:
        s['LevelRequirement'] = i['level_required']
    # realm lock: live all-realm, ours one realm, no other realm copy, no class list
    if (i['realm'] == 0 and r['Realm'] != 0 and str(r['AllowedClasses'] or '0') in ('0', '')
            and same_name_realms[(A['norm'](r['Name']), i['slot'])] == {r['Realm']}):
        s['Realm'] = 0
    s = {k: v for k, v in s.items() if r.get(k) != v}
    sc = {k: v for k, v in sc.items() if r.get(k) != v}
    if s:
        stats.append({'table': 'ItemTemplate', 'key': x, 'set': s})
        for k in s:
            fixed_rows['bonuses' if k.startswith(('Bonus', 'ExtraBonus')) else
                       'charges/uses' if k in ('SpellID', 'SpellID1', 'Charges', 'MaxCharges', 'Charges1', 'MaxCharges1',
                                               'CanUseEvery', 'ProcSpellID', 'ProcSpellID1') else k] += 0
        for g in {('bonuses' if k.startswith(('Bonus', 'ExtraBonus')) else
                   'charges/uses' if k in ('SpellID', 'SpellID1', 'Charges', 'MaxCharges', 'Charges1', 'MaxCharges1',
                                           'CanUseEvery', 'ProcSpellID', 'ProcSpellID1') else k) for k in s}:
            fixed_rows[g] += 1
    if sc:
        counts.append({'table': 'ItemTemplate', 'key': x, 'set': sc})

# a row claimed by two live versions with different numbers (level versions): never pick one, leave the row
def dedupe(edits):
    by = collections.defaultdict(list)
    for ed in edits:
        by[ed['key'].lower()].append(ed)
    out = []
    for k, eds in by.items():
        if all(x['set'] == eds[0]['set'] for x in eds):
            out.append(eds[0])
        elif not any(h_['Id_nb'].lower() == k and 'two live versions' in h_['why'] for h_ in held):
            held.append({'Id_nb': eds[0]['key'], 'why': 'matched by two live versions with different stats (level versions): left',
                         'versions': [x['set'] for x in eds]})
    return out


stats, counts = dedupe(stats), dedupe(counts)

# =====================================================================================================
# 3. mythirian duplicates
# =====================================================================================================
refs = collections.defaultdict(set)


def ref_add(item, what):
    if item:
        refs[item.lower()].add(what)


for r in w.execute('select ItemListID, ItemTemplateID from MerchantItem'):
    ref_add(r[1], f'merchant list {r[0]}')
for r in w.execute('select TemplateName, ItemTemplateID from LootTemplate'):
    ref_add(r[1], f'loot table {r[0]}')
for r in w.execute('select MobName, ItemTemplateID from LootOTD'):
    ref_add(r[1], f'one-time drop {r[0]}')
for r in w.execute('select ITemplate_Id, UTemplate_Id, OwnerID from Inventory'):
    ref_add(r[0], f'inventory {r[2]}')
    ref_add(r[1], f'inventory {r[2]}')
for r in w.execute('select Name, FinalRewardItemTemplates, OptionalRewardItemTemplates, StepItemTemplates, CollectItemTemplate from DataQuest'):
    for s_ in r[1:]:
        for t in re.split(r'[|;,]', s_ or ''):
            ref_add(t.strip(), f'quest {r[0]}')
for t, c in (('CraftedItem', 'Id_nb'), ('CraftedXItem', 'IngredientId_nb'), ('CraftedXItem', 'CraftedItemId_nb'),
             ('ArtifactXItem', 'ItemID'), ('StarterEquipment', 'TemplateID'), ('offline_level50_loadouts', 'TemplateId'),
             ('ItemUnique', 'Id_nb')):
    for r in w.execute(f'select {c} from {t}'):
        ref_add(r[0], t)
for x in MP_LIST_ITEMS:
    refs[x].add('merchant-pass-2026-11-13 patch (Mythirians list)')
for x in A['code_lits']:
    if x in ALL_IDS:
        refs[x].add('server source string')

myth = [dict(r) for r in w.execute("select * from ItemTemplate where Item_Type = 37 or Name like '%Mythirian%'")]
by_nm = collections.defaultdict(list)
for r in myth:
    by_nm[A['norm'](r['Name'])].append(r)
dupes, dupe_edits, dupe_left = [], [], []
myth_live = {A['norm'](i['name']): i for i in A['live'] if i['slot'] == 'Mythirian'}
for nm, rows in sorted(by_nm.items()):
    if len(rows) < 2:
        continue
    info = [{'Id_nb': r['Id_nb'], 'Item_Type': r['Item_Type'], 'Level': r['Level'], 'PackageID': r['PackageID'],
             'refs': sorted(refs.get(r['Id_nb'].lower(), ()))} for r in rows]
    used = [x for x in info if x['refs']]
    if len(used) >= 2:
        decision = 'both referenced: left, report'
        dupe_left.append(info)
        remove = []
    elif len(used) == 1:
        keep = used[0]['Id_nb']
        remove = [x['Id_nb'] for x in info if x['Id_nb'] != keep]
        decision = f'keep {keep} (referenced), remove the unreferenced twin(s)'
    else:
        # nobody references either: keep the underscore / Mythirians-package row (the merchant-pass naming)
        keep = sorted(info, key=lambda x: (' ' in x['Id_nb'], x['PackageID'] != 'Mythirians', x['Item_Type'] != 37))[0]['Id_nb']
        remove = [x['Id_nb'] for x in info if x['Id_nb'] != keep]
        decision = f'neither referenced: keep {keep}, remove the rest'
    # never remove a row another pending patch of this pass or the merchant pass edits
    remove = [x for x in remove if x.lower() not in MP_PRICE and x.lower() not in MP_LIST_ITEMS]
    for x in remove:
        dupe_edits.append({'table': 'ItemTemplate', 'delete': x})
    dupes.append({'name': rows[0]['Name'], 'rows': info, 'decision': decision, 'removed': remove})
removed = {e['delete'].lower() for e in dupe_edits}
stats = [ed for ed in stats if ed['key'].lower() not in removed]
counts = [ed for ed in counts if ed['key'].lower() not in removed]
held = [h_ for h_ in held if h_['Id_nb'].lower() not in removed]

# =====================================================================================================
# 4. drops, stores, quests
# =====================================================================================================
plan = collections.defaultdict(dict)      # mob -> {Id_nb: realm}
otd_rows = []


def our_obtainable(idnb):
    return A['obtainable'](A['our_sources'](idnb))


targets = []                              # (live item, our Id_nb, new?)
for e in A['missing']:
    i = LIVE[e['live_id']]
    if i.get('_ours'):
        targets.append((i, i['_ours'], True))
for e in A['unobt']:
    if e['our_id_nb'].lower() in removed or e['artifact']:
        continue
    targets.append((LIVE[e['live_id']], e['our_id_nb'], False))
for i, idnb, new in targets:
    src_ = i['_src']
    spawned = False
    for kind, lst in (('otd', i['otd']), ('drop', i['drops'])):
        for m in lst:
            lm = m.lower()
            if lm not in MOB:
                continue
            spawned = True
            if kind == 'otd':
                if (lm, idnb.lower()) not in OTD:
                    OTD.add((lm, idnb.lower()))
                    otd_rows.append({'table': 'LootOTD', 'insert': {'LootOTD_ID': uid('otd', lm, idnb), 'MobName': MOB[lm][2],
                                                                    'ItemTemplateID': idnb, 'MinLevel': 0}})
            elif idnb.lower() not in reachable(lm):
                plan[lm][idnb] = i['realm']
    mons = i['drops'] + i['otd']
    if mons and not spawned:
        unspawned.append({'Id_nb': idnb, 'name': i['name'], 'realm': REALM_TAG[i['realm']], 'live_monsters': mons[:10],
                          'area': src_, 'new_row': new})
    if i['stores']:
        store_items.append({'Id_nb': idnb, 'name': i['name'], 'realm': REALM_TAG[i['realm']], 'slot': i['slot'],
                            'live_id': i['id'], 'kind': src_, 'live_stores': i['stores'],
                            'currency': sorted({store_currency(s_) for s_ in i['stores']}),
                            'price': None, 'price_note': 'not in Herald/DAoC.gg data: live price unknown',
                            'new_row': new, 'also_quests': i['quests'][:5]})
    elif i['quests'] and not spawned:
        quest_items.append({'Id_nb': idnb, 'name': i['name'], 'realm': REALM_TAG[i['realm']], 'slot': i['slot'],
                            'live_id': i['id'], 'live_quests': i['quests'],
                            'quest_in_our_world': [q for q in i['quests'] if q.lower() in QUEST_NAMES], 'new_row': new})

drop_edits = []
for mob, items in sorted(plan.items()):
    spawns = MOB[mob][1]
    named = spawns <= 2
    per_realm = collections.Counter()
    for idnb, realm in items.items():
        for rr in ((1, 2, 3) if realm == 0 else (realm,)):
            per_realm[rr] += 1
    n = max(per_realm.values())
    chance = max(1, min(15, round(100 * (1 - (1 - (0.5 if named else 0.2)) ** (1 / n)))))
    if MX.get(mob):
        table = f'lv accessories {mob}'
        drop_edits.append({'table': 'MobXLootTemplate', 'insert': {'MobXLootTemplate_ID': uid('mx', mob, table), 'MobName': mob,
                                                                  'LootTemplateName': table, 'DropCount': 1}})
    else:
        table = mob          # no MobX rows: the mob's own table is read (LootGeneratorTemplate)
    for idnb in sorted(items):
        drop_edits.append({'table': 'LootTemplate', 'insert': {'LootTemplate_ID': uid('lt', table, idnb), 'TemplateName': table,
                                                              'ItemTemplateID': idnb, 'Chance': chance, 'Count': 1}})
drop_edits = otd_rows + drop_edits

# =====================================================================================================
# 5. art check on every row this pass makes or keeps
# =====================================================================================================
for x, r in WROWS.items():
    if x.lower() in removed or CUSTOM_RE.search(r['Name'] or ''):
        continue
    v = CAT.get(str(r['Model']))
    if not v or not v['nif_found']:
        art_report['existing_rows_bad_model'].append({'Id_nb': x, 'name': r['Name'], 'model': r['Model'],
                                                      'why': 'no objects.csv row' if not v else
                                                      ('no items.csv row' if not v['items_row'] else f"NIF {v['nif']} missing")})
for ed in create:
    m = ed['set'].get('Model')
    if m is not None:
        v = CAT.get(str(m))
        assert v and v['nif_found'], (ed['key'], m)
shared = collections.Counter(ed['set']['Model'] for ed in create if 'Model' in ed['set'])
art_report['models_used_by_new_rows'] = {str(m): {'count': c, 'catalog': CAT[str(m)]['name'], 'nif': CAT[str(m)]['nif']}
                                         for m, c in shared.most_common()}

# =====================================================================================================
# write
# =====================================================================================================
def dump(name, obj):
    with open(os.path.join(HERE, name), 'w', encoding='utf8') as f:
        json.dump(obj, f, indent=1, ensure_ascii=False, default=str)


dump('accessories-1-create.edits.json', create)
dump('accessories-2-stats.edits.json', stats)
dump('accessories-3-charge-counts.edits.json', counts)
dump('accessories-4-drops.edits.json', drop_edits)
dump('accessories-5-myth-dupes.edits.json', dupe_edits)
dump('store-items.json', store_items)
dump('quest-items.json', quest_items)
dump('unspawned-drops.json', unspawned)
dump('held-stat-fixes.json', held)
dump('art-report.json', art_report)
dump('mythirian-duplicates.json', {'groups': dupes, 'both_referenced': dupe_left})
dump('rough-items.json', rough)
dump('created-notes.json', {k: v for k, v in notes_by_id.items() if v})
summary = {
    'created': len(created), 'created_by_realm': collections.Counter(REALM_TAG[ed['set']['Realm']] for ed in create if 'copy' in ed),
    'created_by_slot': collections.Counter(LIVE_SLOT for LIVE_SLOT in (
        {v: k for k, v in IT_OF.items()}[ed['set']['Item_Type']] for ed in create if 'copy' in ed)),
    'created_rough (DAoC.gg/Buddy only)': collections.Counter(r['source'] for r in rough),
    'non-wearable twins fixed instead': len(fixed_twin), 'twins': fixed_twin,
    'stat fixes (rows)': len(stats), 'stat fixes by kind (rows)': fixed_rows,
    'charge count fixes (rows)': len(counts), 'held (unsure, not changed)': len(held),
    'held by reason': collections.Counter(h_['why'].split(':')[0] for h_ in held),
    'drops: LootOTD rows': len(otd_rows), 'drops: LootTemplate rows': sum(1 for d in drop_edits if d['table'] == 'LootTemplate'),
    'drops: MobXLootTemplate rows': sum(1 for d in drop_edits if d['table'] == 'MobXLootTemplate'),
    'drops: monsters': len(plan),
    'drops: items newly dropping': len({x for it_ in plan.values() for x in it_} | {d['insert']['ItemTemplateID'] for d in otd_rows}),
    'store items (for the stores agent)': len(store_items), 'quest items': len(quest_items),
    'drops from unspawned monsters': len(unspawned),
    'mythirian duplicate groups': len(dupes), 'mythirian rows removed': len(dupe_edits), 'groups left (both referenced)': len(dupe_left),
    'art: new rows without a catalog model': len(art_report['created_without_catalog_model']),
    'art: existing accessory rows with a broken model': len(art_report['existing_rows_bad_model']),
    'item spells referenced by new/fixed rows': len({ed['set'][k] for ed in create + stats for k in ('SpellID', 'SpellID1')
                                                     if ed['set'].get(k, 0) > 800000}),
}
dump('summary.json', summary)
spells_needed = sorted({ed['set'][k] for ed in create + stats for k in ('SpellID', 'SpellID1') if ed['set'].get(k, 0) > 800000})
existing_spells = {r[0] for r in w.execute('select SpellID from Spell where SpellID >= 800000')}
dump('spells-needed.json', {'all': spells_needed, 'not_in_world_yet': [s_ for s_ in spells_needed if s_ not in existing_spells]})
print(json.dumps({k: v for k, v in summary.items() if k != 'twins'}, indent=1, default=str))
