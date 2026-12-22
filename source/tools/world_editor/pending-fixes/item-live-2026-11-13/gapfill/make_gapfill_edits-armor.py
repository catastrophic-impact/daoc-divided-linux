"""Item live pass 2026-11-13, GAP-FILL (armour side): the live armour / shield / jewelry / crafting-hat items whose name
is in no world ItemTemplate row after the six item patches were applied (2026-11-14 06:05).

    python -I make_gapfill_edits-armor.py [world.db]

Reads only (every database is opened mode=ro). Input: missing-armor.json beside this script (ref_id = Herald /
reference ref_items id). Rules: ..\\RULES.md. Writes beside this script, every file ending -armor:
  gapfill-armor.edits.json     World Workshop edits (ItemTemplate inserts, drop rows, Spell rows if any are missing)
  report-armor.json            every item: created (with notes) or skipped (with the reason and the world row)
  summary-armor.json           counts

Row building is the armour generator's (..\\armor\\make_armor_edits.py new_row: live bonuses through the armour audit's
converter, AF/absorb by material, model = live icon checked against the 1.130 client's objects.csv -> items.csv ->
NIF chain, per-race helm columns 79-90 only) and the accessories generator's for jewelry (Object_Type 41, Item_Type
by slot, slot-default model when the live icon has no NIF). Crafting hats (Herald category 8, helm slot) are cloth
helms with AF 0; their crafting bonuses have no server property and are left out.

Before creating, each item is re-checked against the CURRENT world: an artifact already in ArtifactXItem under our
name, a row whose Description is 'Live item <id>', a row with the same name (case/punctuation aside) or a row of the
same slot/realm whose live bonus lines and AF are identical and whose name is close, is the same live item: skipped.
"""
import collections
import hashlib
import json
import os
import re
import sqlite3
import sys
import uuid

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, *(['..'] * 10)))            # DAoC Offline
RUNTIME = os.path.join(ROOT, 'Source', 'artifacts', 'modern-client-test', 'runtime')
WORLD = sys.argv[1] if len(sys.argv) > 1 else os.path.join(RUNTIME, 'data', 'opendaoc.sqlite3.db')
CLIENT = os.path.join(RUNTIME, 'client-modern', 'app')
REF = os.path.join(ROOT, 'Research', 'Reference', 'reference.sqlite3')
HZIP = os.path.join(ROOT, 'Research', 'Sources', 'Herald-Item-Database-1.126', 'daoc_item_database_combined.zip')
HONLINE = os.path.join(ROOT, 'Research', 'Sources', 'Herald-Item-Database-1.126', 'online-herald-bountycraft-2026-11-08.json')
AUDIT = os.path.join(ROOT, 'Research', 'Audits', 'Item-Gaps-2026-11-13', 'armor', 'armor_gap_audit.py')
SERVER_SRC = os.path.join(ROOT, 'Source', '.claude', 'worktrees', 'bot-ai-trips', 'source', 'server')
DEVKIT = os.path.join(ROOT, 'DevKit')
PKG = 'DR live items 2026-11-13 gapfill'
DATE = '2026-11-14'
NS = uuid.UUID('3c0a7e52-91d4-4b0f-8e6a-2026111400a1')


def uid(*parts):
    return str(uuid.uuid5(NS, '|'.join(str(p) for p in parts)))


# ---------------- the armour audit's converter (constants + functions only, nothing written) ----------------
src = open(AUDIT, encoding='utf8').read()
src = src[:src.index('# ---------------- live scope')]
A = {'__name__': 'armor_gap_audit_prefix', '__file__': AUDIT}
_argv = sys.argv
sys.argv = ['armor_gap_audit.py', WORLD, REF, HZIP, SERVER_SRC]
exec(compile(src, AUDIT, 'exec'), A)
sys.argv = _argv
bonus_lines, off_level, is_template, norm = A['bonus_lines'], A['off_level'], A['is_template'], A['norm']
SLOT_IT, META, REALM, CUSTOM_RE, live_ots = A['SLOT_IT'], A['META'], A['REALM'], A['CUSTOM_RE'], A['live_ots']
ALL = {i['id']: i for i in A['ALL']}
wc, rc = A['wc'], A['rc']

# ---------------- client art chain (dr art check's code) ----------------
sys.path.insert(0, DEVKIT)
from drkit import art  # noqa: E402

objects, citems = art.catalog(CLIENT)
SLOT_COLS = {'Body': 4, 'Body_2': 5, 'Arms': 6, 'Gloves': 7, 'Lbody': 8, 'Legs': 9, 'Boots': 10, 'Cloak': 11, 'Helm': 12,
             'Shield': 18}
_client = {}


def client(model):
    """As ..\\armor\\client_models.py: objects.csv row, NIF of the main item and of per-race helm columns 79-90."""
    k = str(model)
    if k in _client:
        return _client[k]
    row = objects.get(k)
    if row is None:
        _client[k] = None
        return None
    problems = []
    ids = [('main', row[2])] + [(f'race col {i}', row[i]) for i in range(79, 91) if i < len(row) and row[i].strip().isdigit()]
    for what, iid in ids:
        it = citems.get(iid)
        if not it:
            problems.append(f'items.csv has no row {iid} ({what})')
            continue
        if not art.find_file(CLIENT, 'items', it[2]):
            problems.append(f'NIF {it[2]} missing ({what})')
    _client[k] = {'name': row[1], 'race_ids': sum(1 for w, _ in ids if w != 'main'),
                  'slots': {s: row[c] for s, c in SLOT_COLS.items() if c < len(row) and row[c] not in ('', '0')},
                  'problems': problems}
    return _client[k]


SLOT_COL = {21: ('Helm',), 22: ('Gloves',), 23: ('Boots',), 25: ('Body', 'Body_2', 'Lbody'), 27: ('Legs',), 28: ('Arms',),
            11: ('Shield',)}


def model_check(model, item_type):
    """..\\armor\\make_armor_edits.py model_check."""
    m = client(model)
    if not m:
        return False, False, f'model {model}: no objects.csv row in the 1.130 client'
    slot_ok = any(c in m['slots'] for c in SLOT_COL.get(item_type, ())) or (item_type == 21 and m['race_ids'] > 0)
    no_ground = m['problems'] and all(p.startswith(('items.csv has no row 0 (main)', 'items.csv has no row  (main)'))
                                      for p in m['problems'])
    if m['problems'] and not (slot_ok and no_ground):
        return False, False, f'model {model} "{m["name"]}": ' + '; '.join(m['problems'])
    return True, slot_ok, '' if slot_ok else f'model {model} "{m["name"]}" has no {"/".join(SLOT_COL.get(item_type, ()))} column'


def jewel_model_ok(model):
    """..\\accessories\\client_catalog.py: objects.csv row -> items.csv row -> NIF found."""
    row = objects.get(str(model))
    if not row:
        return False
    it = citems.get(row[2] if len(row) > 2 else '')
    return bool(it and art.find_file(CLIENT, 'items', it[2]))


# ---------------- live overlays (..\\armor\\make_armor_edits.py live) ----------------
online = {i['id']: i for i in json.load(open(HONLINE, encoding='utf8'))['items']}
gg_items = {r['id']: dict(r) for r in rc.execute('SELECT * FROM src_gg_items')}
gg_bon = collections.defaultdict(list)
for r in rc.execute('SELECT item_id, ordinal, type, sub_type, value FROM src_gg_bonuses ORDER BY item_id, ordinal'):
    if r['item_id'] in gg_items:
        gg_bon[r['item_id']].append({'type': int(r['type']), 'value': int(round(float(r['value']))),
                                     **({'id': int(r['sub_type'])} if r['sub_type'] not in (None, 'None', '') else {})})
TD_KEYS = ('armor_factor', 'absorption', 'dps', 'speed', 'shield_size')


def live(i):
    notes = []
    if i['id'] in online:
        i = dict(online[i['id']])
        notes.append('online Herald record')
    g = gg_items.get(i['id'])
    if g:
        i = dict(i)
        gb = gg_bon.get(i['id'], [])
        hb = collections.Counter({(b['type'], b.get('id')): b['value'] for b in i.get('bonuses') or []})
        if gb and collections.Counter({(b['type'], b.get('id')): b['value'] for b in gb}) != hb:
            i['bonuses'] = gb
            notes.append('bonuses from DAoC.gg 1.130a')
        gt = json.loads(g['typeData']) if g['typeData'] else None
        td = dict(i.get('type_data') or {})
        if gt and any(gt.get(k) is not None and gt.get(k) != td.get(k) for k in TD_KEYS):
            for k in TD_KEYS:
                if gt.get(k) is not None:
                    td[k] = gt[k]
            i['type_data'] = td
            notes.append('type data from DAoC.gg 1.130a')
    return i, notes


# ---------------- world ----------------
W = [dict(r) for r in wc.execute('SELECT * FROM ItemTemplate')]
WID = {w['Id_nb'].lower(): w for w in W}
COLS = [r[1] for r in wc.execute('pragma table_info(ItemTemplate)')]
by_desc = {}
for w in W:
    m = re.match(r'Live item (\d+)\b', w['Description'] or '')
    if m:
        by_desc.setdefault(int(m.group(1)), w['Id_nb'])
w_by_model = collections.defaultdict(list)
for w in W:
    w_by_model[w['Model']].append(w)
eod = collections.defaultdict(list)
eod_by_model = collections.defaultdict(list)
for r in rc.execute('SELECT Id_nb, Name, Realm, Model, Extension, Color, Effect, Emblem, Weight, Object_Type, Item_Type '
                    'FROM src_eodb_ItemTemplate'):
    r = dict(r)
    for k in ('Realm', 'Model', 'Extension', 'Color', 'Effect', 'Emblem', 'Weight', 'Object_Type', 'Item_Type'):
        try:
            r[k] = int(r[k] or 0)
        except (TypeError, ValueError):
            r[k] = 0
    eod[(norm(r['Name']), r['Realm'])].append(r)
    eod_by_model[r['Model']].append(r)
artifact_rows = [dict(r) for r in wc.execute(
    'SELECT a.ArtifactID, a.ItemID, a.Version, i.Name, i.Item_Type, i.Object_Type FROM ArtifactXItem a '
    'LEFT JOIN ItemTemplate i ON lower(i.Id_nb) = lower(a.ItemID)')]
mob_level, mob_spawns = collections.defaultdict(int), collections.Counter()
for r in wc.execute('SELECT Name, Level FROM Mob WHERE Realm = 0'):
    n = (r['Name'] or '').lower()
    mob_level[n] = max(mob_level[n], r['Level'] or 0)
    mob_spawns[n] += 1
existing_spells = {r[0] for r in wc.execute('SELECT SpellID FROM Spell')}


def common_ext(model, item_type):
    c = collections.Counter(r['Extension'] for r in w_by_model.get(model, []) + eod_by_model.get(model, [])
                            if r['Item_Type'] == item_type and r['Extension'] is not None)
    return c.most_common(1)[0][0] if c else None


# ---------------- live -> columns (armour generator) ----------------
ARMOR_OT = {1: {0: 32, 10: 33, 19: 34, 27: 35, 34: 36}, 2: {0: 32, 10: 33, 19: 34, 27: 35},
            3: {0: 32, 10: 33, 19: 37, 27: 38}, 0: {0: 32, 10: 33, 19: 34, 27: 35, 34: 36}}
IT_OF = {'Jewel': 24, 'Cloak': 26, 'Necklace': 29, 'Belt': 32, 'Bracer': 33, 'Ring': 35, 'Mythirian': 37}


def kind_of(i):
    if i['category'] == 3:
        return 'shield'
    if i['category'] == 2:
        return 'armor'
    if i['category'] == 5 or (i['category'] == 8 and i.get('slot') == 17):
        return 'jewelry'
    if i['category'] == 8 and i.get('slot') in SLOT_IT:
        return 'worn other'
    return None


def types_of(i):
    k = kind_of(i)
    if k == 'shield':
        return 42, 11, 2
    if k == 'armor':
        return ARMOR_OT[i['realm']].get((i.get('type_data') or {}).get('absorption')), SLOT_IT.get(i.get('slot')), 0
    if k == 'worn other':
        return 32, SLOT_IT.get(i.get('slot')), 0
    if k == 'jewelry':
        return 41, IT_OF.get(META['slot'].get(str(i.get('slot')))), 0
    return None, None, 0


def ability_set(i):
    s = {'SpellID': 0, 'Charges': 0, 'MaxCharges': 0, 'SpellID1': 0, 'Charges1': 0, 'MaxCharges1': 0,
         'ProcSpellID': 0, 'ProcSpellID1': 0, 'CanUseEvery': 0}
    notes, spells = [], []
    for a in i.get('abilities') or []:
        sid, pos, mt = a['spell'], a.get('position', 1), a.get('magic_type')
        ours = 800000 + sid
        if mt == 6:
            c = a.get('max_charges') or 0
            if not c and kind_of(i) == 'jewelry':
                notes.append(f'use ability {sid} has no charges on live: -1/-1 + reuse timer (accessories convention)')
                c = -1
            elif not c:
                notes.append(f'use ability {sid} has no charges on live; given 30 (armour convention)')
                c = 30
            if pos == 1:
                s.update({'SpellID': ours, 'Charges': c, 'MaxCharges': c})
            else:
                s.update({'SpellID1': ours, 'Charges1': c, 'MaxCharges1': c})
            s['CanUseEvery'] = int(i.get('use_duration') or 0)
            spells.append(ours)
        elif mt in (1, 2):
            s['ProcSpellID' if pos == 1 else 'ProcSpellID1'] = ours
            spells.append(ours)
        else:
            notes.append(f'ability {sid} magic type {mt} ({META["abilities"]["magic_type"].get(str(mt))}) has no item column')
    return s, notes, spells


def bonus_cols(i):
    lines, unknown = bonus_lines(i)
    items = [(p, v) for p, v in lines.items() if v]
    notes = []
    if len(items) > 11:
        notes.append(f'{len(items)} bonus lines; only 11 fit, dropped {items[11:]}')
        items = items[:11]
    s = {}
    for n in range(1, 11):
        p, v = items[n - 1] if n <= len(items) else (0, 0)
        s[f'Bonus{n}Type'], s[f'Bonus{n}'] = p, v
    s['ExtraBonusType'], s['ExtraBonus'] = items[10] if len(items) > 10 else (0, 0)
    if unknown:
        notes.append(f'no server property for live bonus {unknown} (left out)')
    return s, notes


def bonus_cap(level):
    return 0 if level < 15 else 5 if level < 20 else 10 if level < 25 else 15 if level < 30 else 20 if level < 35 else \
        25 if level < 40 else 30 if level < 45 else 35


def stat_cols(i):
    td = i.get('type_data') or {}
    k = kind_of(i)
    if k in ('jewelry', 'worn other'):
        req = i.get('requirements') or {}
        lv = req.get('level_required') or i.get('bonus_level') or 1
        return {'Level': max(1, min(51, int(lv))), 'DPS_AF': 0, 'SPD_ABS': 0}
    tmpl = is_template(i)
    lv = max(1, min(51, off_level(i) or 1))
    s = {'Level': lv}
    if k == 'shield':
        s['DPS_AF'] = 165 if tmpl else int(round((td.get('dps') or 0) * 10))
        s['SPD_ABS'] = int(round((td.get('speed') or 0) * 10))
        if td.get('shield_size') in (1, 2, 3):
            s['Type_Damage'] = td['shield_size']
    else:
        cloth = td.get('absorption') == 0
        s['DPS_AF'] = (51 if cloth else 102) if tmpl else (td.get('armor_factor') or 0)
        s['SPD_ABS'] = td.get('absorption') or 0
    return s


def donor_for(ot, it, realm, level, size, model):
    best, score = None, None
    for w in W:
        if w['Object_Type'] != ot or w['Item_Type'] != it or not w['Model']:
            continue
        if ot == 42 and size and w['Type_Damage'] != size:
            continue
        if not (realm == 0 or w['Realm'] in (0, realm)):
            continue
        s = (w['Model'] == model, -abs((w['Level'] or 0) - level), w['Realm'] == realm,
             (w['PackageID'] or '').lower() in ('public_db', 'dolpubdb', ''))
        if score is None or s > score or (s == score and w['Id_nb'] < best['Id_nb']):
            best, score = w, s
    return best


JEWEL_DONOR = {}
for it in IT_OF.values():
    q = ("select Id_nb from ItemTemplate where Item_Type = ? and Object_Type = 41 and Quality = 100 and MaxCondition = 50000 "
         "and SpellID = 0 and AllowedClasses in ('0','') and (PackageID in ('Public_DB','dolpubdb','Mythirians','') or PackageID is null) "
         "order by (PackageID = 'Mythirians') desc, Id_nb limit 1")
    r = wc.execute(q, (it,)).fetchone()
    if r:
        JEWEL_DONOR[it] = WID[r[0].lower()]


def mons_of(i):
    out = collections.defaultdict(set)
    for kind, lst in ((i.get('sources') or {}).get('monsters') or {}).items():
        for m in lst:
            out[kind].add(m)
    return out


def new_row(i, nid):
    ot, it, hand = types_of(i)
    if ot is None or it is None:
        return None, [f'no Object_Type/Item_Type (category {i["category"]}, slot {i.get("slot")}, '
                      f'absorption {(i.get("type_data") or {}).get("absorption")})']
    kind = kind_of(i)
    st = stat_cols(i)
    td = i.get('type_data') or {}
    bc, notes = bonus_cols(i)
    ab, anotes, _ = ability_set(i)
    notes += anotes
    req = i.get('requirements') or {}
    flags = i.get('flags') or {}
    mons = mons_of(i)
    dropped = any(m.lower() in mob_level for v in mons.values() for m in v)
    model = i.get('icon') or 0
    lv = st['Level']
    if kind == 'jewelry':
        donor = JEWEL_DONOR[it]
        if not jewel_model_ok(model):
            notes.append(f'model {model} has no NIF in the 1.130 client; slot default {donor["Model"]} used')
            art_problems.append({'Id_nb': nid, 'name': i['name'], 'live_model': model, 'used_instead': donor['Model']})
            model = donor['Model']
        look = {'Color': 0, 'Effect': 0, 'Emblem': 0, 'Extension': donor['Extension'] or 0}
        weight = donor['Weight'] or 0
    else:
        ok, slot_ok, mwhy = model_check(model, it)
        donor = donor_for(ot, it, i['realm'], lv, st.get('Type_Damage'), model if ok else -1)
        if not ok:
            art_problems.append({'Id_nb': nid, 'name': i['name'], 'live_model': model, 'problem': mwhy,
                                 'used_instead': donor['Model'] if donor else None})
            notes.append(mwhy + (f'; model {donor["Model"]} from {donor["Id_nb"]} used' if donor else ''))
            model = donor['Model'] if donor else 0
        elif not slot_ok:
            art_problems.append({'Id_nb': nid, 'name': i['name'], 'live_model': model, 'problem': mwhy,
                                 'used_instead': None, 'note': 'live model kept'})
            notes.append(mwhy + ' (live model kept)')
        twin = next((t for t in eod.get((norm(i['name']), i['realm']), []) if t['Model'] == model), None)
        look = twin or next((w for w in w_by_model.get(model, []) if w['Item_Type'] == it), None) or donor or {}
        ext = look.get('Extension') if look else None
        if ext is None:
            ext = common_ext(model, it) or 0
        look = {'Color': look.get('Color') or 0, 'Effect': look.get('Effect') or 0, 'Emblem': look.get('Emblem') or 0,
                'Extension': ext}
        weight = (twin or {}).get('Weight') or (donor or {}).get('Weight') or (10 if kind == 'worn other' else 0)
    price = int(i.get('sell_value') or 0) * 2
    if not price and kind == 'jewelry':
        price = 100 * lv * lv          # accessories generator default
    row = {'Id_nb': nid, 'ItemTemplate_ID': uid('item', nid), 'TranslationId': '', 'Name': i['name'],
           'ExamineArticle': None, 'MessageArticle': None,
           'Level': lv, 'Durability': 50000, 'MaxDurability': 50000, 'IsNotLosingDur': 0,
           'Condition': 50000, 'MaxCondition': 50000, 'Quality': td.get('base_quality') or 100,
           'DPS_AF': st['DPS_AF'], 'SPD_ABS': st['SPD_ABS'], 'Hand': hand, 'Type_Damage': st.get('Type_Damage', 0),
           'Object_Type': ot, 'Item_Type': it, 'Color': look['Color'], 'Emblem': look['Emblem'],
           'Effect': look['Effect'], 'Weight': weight, 'SalvageExtension': None, 'Model': model, 'Extension': look['Extension'],
           'Bonus': bonus_cap(lv) if any(bc[f'Bonus{n}'] for n in range(1, 11)) else 0,
           **bc, **ab, 'ProcChance': 0, 'PoisonSpellID': 0, 'PoisonCharges': 0, 'PoisonMaxCharges': 0,
           'IsPickable': 1, 'IsDropable': 0 if flags.get('no_drop') else 1, 'CanDropAsLoot': 1 if dropped else 0,
           'IsTradable': 0 if flags.get('no_trade') else 1, 'Price': price, 'MaxCount': 1,
           'IsIndestructible': 1 if flags.get('no_destroy') else 0, 'PackSize': 1, 'Realm': i['realm'],
           'AllowedClasses': ';'.join(str(c) for c in req['usable_by']) if req.get('usable_by') else '0',
           'Flags': 0, 'BonusLevel': i.get('bonus_level') or 0, 'LevelRequirement': req.get('level_required') or 0,
           'PackageID': PKG, 'Description': f'Live item {i["id"]}', 'ClassType': '', 'SalvageYieldID': 0,
           'LastTimeRowUpdated': f'{DATE} 00:00:00'}
    assert set(row) == set(COLS), set(row) ^ set(COLS)
    if i['realm'] == 0 and ot in (34, 35) and kind == 'armor':
        notes.append(f'all-realm item: {"studded" if ot == 34 else "chain"} (Hibernia would read it as {"reinforced" if ot == 34 else "scale"})')
    if kind != 'jewelry' and is_template(i):
        notes.append('ToA material template: level 51, AF 102 (cloth 51) as the ToA named drops')
    if kind == 'worn other':
        notes.append('crafting/cosmetic hat: cloth helm, AF 0 (Herald has no armour data)')
    return row, notes


# ---------------- same live item already in the world? ----------------
def squash(n):
    return re.sub(r'[^a-z0-9]', '', (n or '').lower().replace('’', "'"))


STOP = {'the', 'of', 'a', 'an', 'and', 'old'}


def toks(n):
    return {t for t in norm(n).split() if t not in STOP}


def w_lines(w):
    c = collections.Counter()
    for n in range(1, 11):
        if w[f'Bonus{n}Type'] and w[f'Bonus{n}']:
            c[w[f'Bonus{n}Type']] += w[f'Bonus{n}']
    if w['ExtraBonusType'] and w['ExtraBonus']:
        c[w['ExtraBonusType']] += w['ExtraBonus']
    return c


def realm_ok(live_realm, w_realm):
    return live_realm == 0 or w_realm in (0, live_realm)


same_name_other = []      # rows with this exact name (punctuation aside) but other stats: noted on created items


def same_in_world(i):
    """(Id_nb, why) of a world row that is this live item, else None."""
    if i['id'] in by_desc:
        return by_desc[i['id']], f'row made from the same live id (Description "Live item {i["id"]}")'
    ot, it, _ = types_of(i)
    want = collections.Counter({p: v for p, v in bonus_lines(i)[0].items() if v})
    st = stat_cols(i)
    sq, tk = squash(i['name']), toks(i['name'])
    old = bool(re.match(r'old ', i['name'], re.I))
    found = {}               # priority -> (Id_nb, why); lower wins
    same_name_other.clear()
    for w in W:
        if w['Item_Type'] != it or not realm_ok(i['realm'], w['Realm']):
            continue
        if kind_of(i) in ('armor', 'shield') and w['Object_Type'] not in (live_ots(i) or {ot}):
            continue
        same_name = squash(w['Name']) == sq
        lines_same = bool(want) and w_lines(w) == want
        stats_same = lines_same and (kind_of(i) == 'jewelry' or w['DPS_AF'] == st['DPS_AF'])
        tw = toks(w['Name'])
        close = tk and tw and len(tk & tw) / len(tk | tw) >= 0.5
        material = norm(w['Name']) == norm(i['name']) and not same_name
        if same_name and (stats_same or not want):
            found.setdefault(0, (w['Id_nb'], f'same name "{w["Name"]}" and same live stats'))
        elif same_name:
            same_name_other.append(w['Id_nb'])
        if old:
            # "Old X" is its own live item: the current-name row "X" (often Atlas orb gear carrying the old stats on
            # purpose) is not its twin.
            continue
        if stats_same and close:
            found.setdefault(1, (w['Id_nb'], f'same live stats (bonus lines + AF/DPS), close name "{w["Name"]}"'))
        # ToA templates: Herald has only the unfinished drop ("Fiery Protector", AF 16 / DPS 3.0); our world has the
        # finished material version ("Arcanium Fiery Protector", DPS 15.9) with the same bonus lines.
        if material and lines_same:
            found.setdefault(2, (w['Id_nb'], f'same live bonus lines, material version "{w["Name"]}" (AF/DPS {w["DPS_AF"]})'))
        # A ToA template whose finished material row (same slot, armour class and realm) carries other bonus lines is
        # still the same live item (an older stat set on our row): skipped, the difference reported.
        if material and kind_of(i) in ('armor', 'shield') and is_template(i):
            found.setdefault(3, (w['Id_nb'], f'ToA template; our finished material version "{w["Name"]}" is this item, '
                                             f'but its bonus lines differ (ours {dict(w_lines(w))}, live {dict(want)}): '
                                             f'left for the armour fix pass'))
    return found[min(found)] if found else None


ART_STOP = {'the', 'of', 'a', 'an', 'shield', 'helm', 'robe', 'vest', 'chestpiece', 'belt', 'ring', 'cloak', 'necklace',
            'bracelet', 'bracer', 'tail'}


def artifact_twin(i):
    """Our ArtifactXItem rows of the same artifact (live artifact names differ from ours: 'Belt of Oglidarsh' is
    our 'Oglidarsh's Belt'). Distinctive words of 5+ letters, 5-letter prefix."""
    key = {t[:5] for t in norm(i['name']).split() if len(t) >= 5 and t not in ART_STOP}
    hits = collections.defaultdict(list)
    for a in artifact_rows:
        ak = {t[:5] for t in norm(a['Name'] or a['ItemID']).split() if len(t) >= 5 and t not in ART_STOP}
        if key & ak:
            hits[a['ArtifactID']].append(a)
    return hits


# ---------------- main ----------------
missing = json.load(open(os.path.join(HERE, 'missing-armor.json'), encoding='utf8'))
edits, report, art_problems = [], [], []
skipped = collections.Counter()
created = {}               # live id -> (Id_nb, live record)
taken = set(WID)
for e in missing:
    rid = e['ref_id']
    i0 = ALL.get(rid)
    rec = {'ref_id': rid, 'name': e['name'], 'realm': e['realm'], 'category': e['category'], 'slot': e['slot']}
    if i0 is None:
        rec.update(status='skipped', why='no Herald record')
        skipped['no Herald record'] += 1
        report.append(rec)
        continue
    if CUSTOM_RE.search(i0['name']):
        rec.update(status='skipped', why='custom name (Stormforged/Sovereign/Regalia rule)')
        skipped['custom name'] += 1
        report.append(rec)
        continue
    if i0.get('artifact'):
        hits = artifact_twin(i0)
        if hits:
            aid, rows = sorted(hits.items(), key=lambda kv: -len(kv[1]))[0]
            rec.update(status='skipped', why=f'live artifact; our artifact {aid} is the same artifact under our names',
                       world=[f'{r["ItemID"]} "{r["Name"]}" v{r["Version"]}' for r in rows])
            skipped['artifact already in ArtifactXItem'] += 1
            report.append(rec)
            continue
        rec['note'] = 'live artifact with no ArtifactXItem twin: created as a plain item'
    i, onotes = live(i0)
    nid = f'lv{rid}'
    if nid.lower() in taken:
        rec.update(status='skipped', why=f'{nid} already exists')
        skipped['id already taken'] += 1
        report.append(rec)
        continue
    same = same_in_world(i)
    if same:
        rec.update(status='skipped', why=same[1], world=same[0])
        skipped['same live item already in world'] += 1
        report.append(rec)
        continue
    row, notes = new_row(i, nid)
    if row is None:
        rec.update(status='skipped', why='; '.join(notes))
        skipped['no item type'] += 1
        report.append(rec)
        continue
    taken.add(nid.lower())
    edits.append({'table': 'ItemTemplate', 'insert': row})
    created[rid] = (nid, i0)
    s0 = i0.get('sources') or {}
    rec.update(status='created', Id_nb=nid, Level=row['Level'], Object_Type=row['Object_Type'], Item_Type=row['Item_Type'],
               DPS_AF=row['DPS_AF'], SPD_ABS=row['SPD_ABS'], Model=row['Model'],
               spells=[row[k] for k in ('SpellID', 'SpellID1', 'ProcSpellID', 'ProcSpellID1') if row[k]],
               live_sources=s0, notes=onotes + notes + ([rec.pop('note')] if 'note' in rec else []))
    if same_name_other:
        rec['notes'].append(f'rows with the same name but other stats (another version, left alone): {same_name_other}')
    if re.match(r'old ', i0['name'], re.I):
        rec['notes'].append('"Old" pre-revamp version: separate live item; the current version keeps its own row')
        want = collections.Counter({p: v for p, v in bonus_lines(i)[0].items() if v})
        tw = [f'{w["Id_nb"]} ({w["PackageID"]})' for w in W if squash(w['Name']) == squash(i0['name'][4:])
              and w['Item_Type'] == row['Item_Type'] and w_lines(w) == want]
        if tw:
            rec['old_stats_also_on'] = tw
    report.append(rec)

# ---------------- drops on spawned monsters (armour generator) ----------------
lt = collections.defaultdict(dict)
for r in wc.execute('SELECT TemplateName, ItemTemplateID FROM LootTemplate'):
    lt[(r[0] or '').lower()][(r[1] or '').lower()] = 1
mx = collections.defaultdict(list)
for r in wc.execute('SELECT MobName, LootTemplateName FROM MobXLootTemplate'):
    mx[(r[0] or '').lower()].append((r[1] or '').lower())
otd_have = {((r[0] or '').lower(), (r[1] or '').lower()) for r in wc.execute('SELECT MobName, ItemTemplateID FROM LootOTD')}


def reachable(mob):
    names = set(mx[mob]) if mx.get(mob) else {mob}
    out = set()
    for t in names:
        out |= set(lt.get(t, {}))
    return out


plan = collections.defaultdict(dict)
otd_rows = 0
drops_pending, unobtainable = [], []
for rid, (nid, i0) in sorted(created.items()):
    kinds = mons_of(i0)
    have_any = False
    for kind in ('normal_drop', 'one_time_drop'):
        for m in sorted(kinds.get(kind, ())):
            mob = m.lower()
            if mob not in mob_level:
                continue
            have_any = True
            if kind == 'one_time_drop':
                if (mob, nid.lower()) not in otd_have:
                    otd_have.add((mob, nid.lower()))
                    edits.append({'table': 'LootOTD', 'insert': {'LootOTD_ID': uid('otd', mob, nid), 'MobName': mob,
                                                                'ItemTemplateID': nid, 'MinLevel': 0,
                                                                'LastTimeRowUpdated': f'{DATE} 00:00:00'}})
                    otd_rows += 1
            elif nid.lower() not in reachable(mob):
                plan[mob][nid.lower()] = (nid, i0['realm'])
    allm = sorted({m for v in kinds.values() for m in v})
    s0 = i0.get('sources') or {}
    if allm and not have_any:
        drops_pending.append({'Id_nb': nid, 'name': i0['name'], 'monsters_not_spawned': allm})
    if not have_any:
        unobtainable.append({'Id_nb': nid, 'name': i0['name'], 'realm': REALM[i0['realm']],
                             'live_stores': s0.get('stores') or [], 'live_quests': sorted(set(s0.get('quests') or [])),
                             'live_monsters_not_spawned': allm})

groups = collections.defaultdict(list)
for mob, items in plan.items():
    groups[(tuple(sorted(items)), mob_spawns[mob] <= 2)].append(mob)
lt_rows = mx_rows = 0
keep_rows = []
for (key, named), mobs in sorted(groups.items(), key=lambda kv: kv[1]):
    items = plan[mobs[0]]
    per_realm = collections.Counter()
    for wid in key:
        for r in ((1, 2, 3) if items[wid][1] == 0 else (items[wid][1],)):
            per_realm[r] += 1
    n = max(per_realm.values())
    target = 0.5 if named else 0.2
    chance = max(1, min(15, round(100 * (1 - (1 - target) ** (1 / n)))))
    table = 'official drops gapfill armor ' + hashlib.sha1('|'.join(key).encode()).hexdigest()[:10] + (' named' if named else '')
    for wid in key:
        edits.append({'table': 'LootTemplate', 'insert': {'LootTemplate_ID': uid('lt', table, wid), 'TemplateName': table,
                                                         'ItemTemplateID': items[wid][0], 'Chance': chance, 'Count': 1,
                                                         'LastTimeRowUpdated': f'{DATE} 00:00:00'}})
        lt_rows += 1
    for mob in mobs:
        if not mx.get(mob) and mob in lt:
            # its own table was read without a MobX row; once it has a MobX row only named tables are read: keep it
            edits.append({'table': 'MobXLootTemplate', 'insert': {'MobXLootTemplate_ID': uid('mx-keep', mob), 'MobName': mob,
                                                                 'LootTemplateName': mob, 'DropCount': 1,
                                                                 'LastTimeRowUpdated': f'{DATE} 00:00:00'}})
            mx[mob].append(mob)
            keep_rows.append(mob)
            mx_rows += 1
        edits.append({'table': 'MobXLootTemplate', 'insert': {'MobXLootTemplate_ID': uid('mx', mob, table), 'MobName': mob,
                                                             'LootTemplateName': table, 'DropCount': 1,
                                                             'LastTimeRowUpdated': f'{DATE} 00:00:00'}})
        mx[mob].append(table)
        mx_rows += 1

# ---------------- spells ----------------
SPELL_EDITS = os.path.join(HERE, 'spells-armor.edits.json')     # rows made by make_gapfill_spells-armor.py (if any)
spell_inserts = json.load(open(SPELL_EDITS, encoding='utf8')) if os.path.isfile(SPELL_EDITS) else []
made_spells = {e['insert']['SpellID'] for e in spell_inserts if e['table'] == 'Spell'}
needed = collections.defaultdict(list)
for ed in edits:
    if ed['table'] == 'ItemTemplate':
        for k in ('SpellID', 'SpellID1', 'ProcSpellID', 'ProcSpellID1', 'PoisonSpellID'):
            if ed['insert'][k]:
                needed[ed['insert'][k]].append(ed['insert']['Id_nb'])
missing_spells = sorted(s for s in needed if s not in existing_spells and s not in made_spells)
zeroed = []
if '--zero-missing-spells' in sys.argv:
    for ed in edits:
        if ed['table'] != 'ItemTemplate':
            continue
        r = ed['insert']
        for k, ck in (('SpellID', ('Charges', 'MaxCharges')), ('SpellID1', ('Charges1', 'MaxCharges1')),
                      ('ProcSpellID', ()), ('ProcSpellID1', ())):
            if r[k] in missing_spells:
                zeroed.append({'Id_nb': r['Id_nb'], 'column': k, 'spell': r[k]})
                r[k] = 0
                for c in ck:
                    r[c] = 0
        if not (r['SpellID'] or r['SpellID1']):
            r['CanUseEvery'] = 0
    missing_spells = []
spell_part = [e for e in spell_inserts if e['table'] != 'ItemTemplate']
edits = spell_part + edits

# ---------------- outputs ----------------
order = {'Spell': 0, 'LineXSpell': 1, 'ItemTemplate': 2, 'LootOTD': 3, 'LootTemplate': 4, 'MobXLootTemplate': 5}
edits.sort(key=lambda e: order.get(e['table'], 1))


def dump(name, obj):
    with open(os.path.join(HERE, name), 'w', encoding='utf8') as f:
        json.dump(obj, f, indent=1, ensure_ascii=False, default=str)


dump('gapfill-armor.edits.json', edits)
dump('report-armor.json', {'items': report, 'art_problems': art_problems, 'not_obtainable_here': unobtainable,
                           'drops_pending': drops_pending, 'spells_zeroed': zeroed,
                           'spells_needed': {str(k): v for k, v in sorted(needed.items())}})
summary = {
    'world': WORLD, 'listed': len(missing),
    'created': len(created),
    'created_by_kind': collections.Counter(kind_of(i0) for _, i0 in created.values()),
    'created_by_realm': collections.Counter(REALM[i0['realm']] for _, i0 in created.values()),
    'skipped': skipped,
    'drops': {'LootTemplate rows': lt_rows, 'MobXLootTemplate rows': mx_rows, 'own-table keep rows': len(keep_rows),
              'LootOTD rows': otd_rows, 'monsters getting drops': len(plan),
              'items newly dropped': len({w for v in plan.values() for w in v})},
    'not_obtainable_here': len(unobtainable), 'art_problems': len(art_problems),
    'spells_referenced': len(needed), 'spells_already_in_world': sum(1 for s in needed if s in existing_spells),
    'spells_made_here': sorted(made_spells), 'spells_still_missing': missing_spells, 'spells_zeroed': len(zeroed),
    'edits': len(edits), 'edits_by_table': collections.Counter(e['table'] for e in edits),
}
dump('summary-armor.json', summary)
print(json.dumps(summary, indent=1, default=str))
