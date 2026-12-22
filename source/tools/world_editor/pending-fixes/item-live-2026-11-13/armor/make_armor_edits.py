"""Item live pass 2026-11-13, ARMOR agent: live 1.130 armour (helm/torso/arms/legs/hands/feet) and shields.

    python -I make_armor_edits.py [world.db]

Reads only (every database is opened mode=ro). Rules: ..\\RULES.md. Writes beside this script:
  armor.edits.json            World Workshop edits (plan it with cli.py; see README.md)
  report-created.csv          every new row (lv<HeraldId>) with its source, level, model and notes
  report-fixed.csv            every existing row changed, field by field
  left-unsure.json            matched rows left alone (other level version, unconvertible bonuses, protected)
  store-items.json            store-only items for the stores agent (live store names, currency guess, sell value)
  quest-items.json            quest-reward items (live quest names)
  drops-pending.json          live drops whose monster is not spawned here (template only / missing)
  art-problems.json           live models missing or broken in the 1.130 client, and slot mismatches
  summary.json                counts
  audit-rerun\\               the read-only armour audit re-run against the current world (its own outputs)

Live data: Herald 1.126 export (+ the online Herald records for the Bountycraft items), with DAoC.gg (1.130a) stats
laid over it where DAoC.gg differs; DAoC.gg-only items become lvgg<id>. Matching, levels and the bonus converter are
the armour audit's (Research\\Audits\\Item-Gaps-2026-11-13\\armor\\armor_gap_audit.py), re-run here unchanged against
the current test world so every pairing is the audit's.
Model: Herald's (and DAoC.gg's) item "icon" is the objects.csv model id (checked: Chain Arms 43, Norse Chain Arms
237, Aerus Plate Body(Alb) 1685 ...). A model is used only when client-models.json (client_models.py, the dr art
check chain) says it exists and resolves to its NIFs; a model whose objects.csv row has no column for the item's slot
is reported, and on existing rows it is not set.
"""
import collections
import csv
import glob
import hashlib
import json
import os
import re
import sqlite3
import sys
import uuid
import zipfile

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, *(['..'] * 10)))            # DAoC Offline
RUNTIME = os.path.join(ROOT, 'Source', 'artifacts', 'modern-client-test', 'runtime')
WORLD = sys.argv[1] if len(sys.argv) > 1 else os.path.join(RUNTIME, 'data', 'opendaoc.sqlite3.db')
REF = os.path.join(ROOT, 'Research', 'Reference', 'reference.sqlite3')
HZIP = os.path.join(ROOT, 'Research', 'Sources', 'Herald-Item-Database-1.126', 'daoc_item_database_combined.zip')
HONLINE = os.path.join(ROOT, 'Research', 'Sources', 'Herald-Item-Database-1.126', 'online-herald-bountycraft-2026-11-08.json')
AUDIT = os.path.join(ROOT, 'Research', 'Audits', 'Item-Gaps-2026-11-13', 'armor', 'armor_gap_audit.py')
SERVER_SRC = os.path.join(ROOT, 'Source', '.claude', 'worktrees', 'bot-ai-trips', 'source', 'server')
PENDING = os.path.abspath(os.path.join(HERE, '..', '..'))
MERCHANT_PASS = os.path.join(PENDING, 'merchant-pass-2026-11-13.patch.json')
BACKUPS = os.path.join(RUNTIME, 'world-workshop-data', 'backups')
PKG = 'DR live items 2026-11-13 armor'
DATE = '2026-11-13'
NS = uuid.UUID('6f1c6c1e-2b0f-4f0e-9a4e-1d3c1a9f2a13')


def uid(*parts):
    return str(uuid.uuid5(NS, '|'.join(str(p) for p in parts)))


def ro(p):
    c = sqlite3.connect('file:' + os.path.abspath(p).replace('\\', '/') + '?mode=ro', uri=True)
    c.row_factory = sqlite3.Row
    return c


# ---------------- 1. the audit, re-run unchanged against the current world ----------------
RERUN = os.path.join(HERE, 'audit-rerun')
os.makedirs(RERUN, exist_ok=True)
src = open(AUDIT, encoding='utf8').read()
for old, new in (("HERE = os.path.dirname(os.path.abspath(__file__))", f"HERE = {RERUN!r}"),
                 ("ROOT = os.path.abspath(os.path.join(HERE, '..', '..', '..', '..'))   # DAoC Offline", f"ROOT = {ROOT!r}")):
    assert old in src, old
    src = src.replace(old, new)
A = {'__name__': 'armor_gap_audit_rerun', '__file__': os.path.join(RERUN, 'armor_gap_audit.py')}
_argv = sys.argv
sys.argv = ['armor_gap_audit.py', WORLD, REF, HZIP, SERVER_SRC]
_stdout = sys.stdout
sys.stdout = open(os.path.join(RERUN, 'audit-stdout.txt'), 'w', encoding='utf8')
try:
    exec(compile(src, AUDIT, 'exec'), A)
finally:
    sys.stdout.close()
    sys.stdout = _stdout
    sys.argv = _argv
matched, missing_raw, DISTINCT = A['matched'], A['missing_raw'], A['DISTINCT']
bonus_lines, off_level, is_template, norm = A['bonus_lines'], A['off_level'], A['is_template'], A['norm']
classify, set_of, live_ots, SLOT_IT, META = A['classify'], A['set_of'], A['live_ots'], A['SLOT_IT'], A['META']
CUSTOM_RE, REALM = A['CUSTOM_RE'], A['REALM']
W, WID = A['W'], A['WID']

# ---------------- 2. live overlays: online Herald (Bountycraft) and DAoC.gg 1.130a ----------------
online = {i['id']: i for i in json.load(open(HONLINE, encoding='utf8'))['items']}
rc = ro(REF)
gg_items = {r['id']: dict(r) for r in rc.execute("SELECT * FROM src_gg_items WHERE category IN (2, 3)")}
gg_bon = collections.defaultdict(list)
for r in rc.execute('SELECT item_id, ordinal, type, sub_type, value FROM src_gg_bonuses ORDER BY item_id, ordinal'):
    if r['item_id'] in gg_items:
        gg_bon[r['item_id']].append({'type': int(r['type']), 'value': int(round(float(r['value']))),
                                     **({'id': int(r['sub_type'])} if r['sub_type'] not in (None, 'None', '') else {})})
TD_KEYS = ('armor_factor', 'absorption', 'dps', 'speed', 'shield_size')


def live(i):
    """The live record to build from: Herald, replaced by the online Herald record of the same id, with DAoC.gg's
    bonuses and type data where DAoC.gg (1.130a) differs. Returns (record, [overlay notes])."""
    notes = []
    if i['id'] in online:
        o = dict(online[i['id']])
        o['_ids'], o['_src'] = i.get('_ids', [i['id']]), i.get('_src')
        i = o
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


# ---------------- 3. world, client, protections ----------------
wc = ro(WORLD)
client = json.load(open(os.path.join(HERE, 'client-models.json'), encoding='utf8'))['models']
SLOT_COL = {21: ('Helm',), 22: ('Gloves',), 23: ('Boots',), 25: ('Body', 'Body_2', 'Lbody'), 27: ('Legs',), 28: ('Arms',),
            11: ('Shield',)}


def model_check(model, item_type):
    """(ok, slot_ok, why). ok = objects.csv row exists and its NIF chain resolves (main, or per-race helm items)."""
    m = client.get(str(model))
    if not m:
        return False, False, f'model {model}: no objects.csv row in the 1.130 client'
    slot_ok = any(c in m['slots'] for c in SLOT_COL.get(item_type, ())) or (item_type == 21 and m['race_ids'] > 0)
    # A worn piece drawn through its slot column (e.g. the Dragonsworn full helms 3861-3866: Helm column, NIF item 0)
    # only lacks a ground mesh; that is how the stock client ships it.
    no_ground = m['problems'] and all(p.startswith(('items.csv has no row 0 (main)', 'items.csv has no row  (main)'))
                                      for p in m['problems'])
    if m['problems'] and not (slot_ok and no_ground):
        return False, False, f'model {model} "{m["name"]}": ' + '; '.join(m['problems'])
    return True, slot_ok, '' if slot_ok else f'model {model} "{m["name"]}" has no {"/".join(SLOT_COL.get(item_type, ()))} column'


merchant_priced = set()
for ch in json.load(open(MERCHANT_PASS, encoding='utf8'))['changes']:
    if ch.get('table') == 'ItemTemplate':
        merchant_priced.add(str(ch['key']).lower())

# Rows another (non-official) World Workshop patch changed by hand stay as their author left them.
PROTECT_PATCHES = {'20261031-164445-4cf286ab': 'spell id fixes', '20261031-171123-d53eeee1': 'ToA stones',
                   '20261110-173403-a0df7df3': 'atlas orb gear class lists', '20261111-083845-136a8e30': 'mauler wraps',
                   '20261111-083850-00bc1198': 'mauler wraps'}
protected = {}
for p in glob.glob(os.path.join(BACKUPS, '*', 'patch.json')):
    pid = os.path.basename(os.path.dirname(p))
    try:
        d = json.load(open(p, encoding='utf8'))
    except (OSError, ValueError):
        continue
    for ch in d.get('changes', []):
        if ch.get('table') != 'ItemTemplate':
            continue
        k = str(ch.get('key')).lower()
        if pid in PROTECT_PATCHES or re.search(r'regalia', k):
            protected[k] = PROTECT_PATCHES.get(pid, 'Regalia remake')
PROTECT_PKG = {'atlas_orbs_item': 'Atlas orb gear (own system)', 'drmed': 'own package drmed',
               'mythirians': 'Mythirians'}
artifact_items = {(r[0] or '').lower() for r in wc.execute('SELECT ItemID FROM ArtifactXItem')}

# EoD db-public twins (for Weight / Extension / Color / Effect / Emblem of the same model)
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
w_by_model = collections.defaultdict(list)
for w in W:
    w_by_model[w['Model']].append(w)


def common_ext(model, item_type):
    c = collections.Counter(r['Extension'] for r in w_by_model.get(model, []) + eod_by_model.get(model, [])
                            if r['Item_Type'] == item_type and r['Extension'] is not None)
    return c.most_common(1)[0][0] if c else None


# ---------------- 4. live -> ItemTemplate columns ----------------
ARMOR_OT = {1: {0: 32, 10: 33, 19: 34, 27: 35, 34: 36}, 2: {0: 32, 10: 33, 19: 34, 27: 35},
            3: {0: 32, 10: 33, 19: 37, 27: 38}, 0: {0: 32, 10: 33, 19: 34, 27: 35, 34: 36}}


def types_of(i):
    td = i.get('type_data') or {}
    if i['category'] == 3:
        return 42, 11, 2
    return ARMOR_OT[i['realm']].get(td.get('absorption')), SLOT_IT.get(i.get('slot')), 0


def ability_set(i):
    s = {'SpellID': 0, 'Charges': 0, 'MaxCharges': 0, 'SpellID1': 0, 'Charges1': 0, 'MaxCharges1': 0,
         'ProcSpellID': 0, 'ProcSpellID1': 0, 'CanUseEvery': 0}
    notes, spells = [], []
    for a in i.get('abilities') or []:
        sid, pos, mt = a['spell'], a.get('position', 1), a.get('magic_type')
        ours = 800000 + sid
        if mt == 6:
            c = a.get('max_charges') or 0
            if not c:
                notes.append(f'use ability {sid} has no charges on live; given 30')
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
    """Bonus1..10 + ExtraBonus from the live lines (audit converter); (cols, notes, complete)."""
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
        notes.append(f'no property for {unknown}')
    return s, notes, not unknown and len(lines) <= 11


def bonus_cap(level):
    # AttackComponent.GetBonusCapForLevel: the "% bonus" byte a magical item of this level carries
    return 0 if level < 15 else 5 if level < 20 else 10 if level < 25 else 15 if level < 30 else 20 if level < 35 else \
        25 if level < 40 else 30 if level < 45 else 35


def stat_cols(i):
    """Level / DPS_AF / SPD_ABS / Type_Damage from live type data."""
    td = i.get('type_data') or {}
    tmpl = is_template(i)
    lv = max(1, min(51, off_level(i) or 1))
    s = {'Level': lv}
    if i['category'] == 3:
        dps = td.get('dps') or 0
        s['DPS_AF'] = 165 if tmpl else int(round(dps * 10))
        s['SPD_ABS'] = int(round((td.get('speed') or 0) * 10))
        if td.get('shield_size') in (1, 2, 3):
            s['Type_Damage'] = td['shield_size']
    else:
        cloth = td.get('absorption') == 0
        s['DPS_AF'] = (51 if cloth else 102) if tmpl else (td.get('armor_factor') or 0)
        s['SPD_ABS'] = td.get('absorption') or 0
    return s


def near(a, b):
    return abs(a - b) <= max(3, 0.1 * max(a, b))


# ---------------- 5. new rows for missing live items ----------------
mob_level, mob_spawns = collections.defaultdict(int), collections.Counter()
for r in wc.execute('SELECT Name, Level FROM Mob WHERE Realm = 0'):
    n = (r['Name'] or '').lower()
    mob_level[n] = max(mob_level[n], r['Level'] or 0)
    mob_spawns[n] += 1

edits, created_rows, fixed_rows, unsure = [], [], [], []
art_problems = []
store_items, quest_items, drops_pending = [], [], []
skipped = collections.Counter()
created_ids = {}          # herald id -> our Id_nb
taken = {w['Id_nb'].lower() for w in W}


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


def sources(i):
    mons, otd, stores, quests = i['_src'] if i.get('_src') else ([], [], [], [])
    return mons, otd, stores, quests


def currency(store):
    s = store.lower()
    return ('bounty points' if re.search(r'bounty|\bbp\b|hero', s) else 'aurulite' if re.search(r'aurulite|atlantean', s)
            else 'seals' if re.search(r'seal|blood', s) else 'orbs' if 'orb' in s else
            'event currency' if re.search(r'event|lilith|cursed|yule', s) else 'unknown (gold or quest token)')


def new_row(i, nid, why):
    """Full ItemTemplate insert for live record i (already overlaid)."""
    ot, it, hand = types_of(i)
    if ot is None or it is None:
        return None, [f'no Object_Type/Item_Type for absorption {(i.get("type_data") or {}).get("absorption")} slot {i.get("slot")}']
    st = stat_cols(i)
    td = i.get('type_data') or {}
    bc, bnotes, _ = bonus_cols(i)
    ab, anotes, spells = ability_set(i)
    req = i.get('requirements') or {}
    flags = i.get('flags') or {}
    mons, otd, stores, quests = sources(i)
    dropped = any(m.lower() in mob_level for m in mons) or bool(mons)
    notes = bnotes + anotes
    model = i.get('icon') or 0
    ok, slot_ok, mwhy = model_check(model, it)
    donor = donor_for(ot, it, i['realm'], st['Level'], st.get('Type_Damage'), model if ok else -1)
    if not ok:
        art_problems.append({'Id_nb': nid, 'name': i['name'], 'realm': REALM[i['realm']], 'live_model': model, 'problem': mwhy,
                             'used_instead': donor['Model'] if donor else None, 'new_row': True})
        notes.append(mwhy + (f'; model {donor["Model"]} from {donor["Id_nb"]} used' if donor else ''))
        model = donor['Model'] if donor else 0
    elif not slot_ok:
        art_problems.append({'Id_nb': nid, 'name': i['name'], 'realm': REALM[i['realm']], 'live_model': model, 'problem': mwhy,
                             'used_instead': None, 'new_row': True, 'note': 'live model kept'})
        notes.append(mwhy + ' (live model kept)')
    twin = next((t for t in eod.get((norm(i['name']), i['realm']), []) if t['Model'] == model), None)
    look = twin or next((w for w in w_by_model.get(model, []) if w['Item_Type'] == it), None) or donor or {}
    ext = look.get('Extension') if look else None
    if ext is None:
        ext = common_ext(model, it) or 0
    weight = (twin or {}).get('Weight') or (donor or {}).get('Weight') or 0
    lv = st['Level']
    row = {'Id_nb': nid, 'ItemTemplate_ID': uid('item', nid), 'TranslationId': '', 'Name': i['name'],
           'ExamineArticle': None, 'MessageArticle': None,
           'Level': lv, 'Durability': 50000, 'MaxDurability': 50000, 'IsNotLosingDur': 0,
           'Condition': 50000, 'MaxCondition': 50000, 'Quality': td.get('base_quality') or 100,
           'DPS_AF': st['DPS_AF'], 'SPD_ABS': st['SPD_ABS'], 'Hand': hand, 'Type_Damage': st.get('Type_Damage', 0),
           'Object_Type': ot, 'Item_Type': it, 'Color': look.get('Color') or 0, 'Emblem': look.get('Emblem') or 0,
           'Effect': look.get('Effect') or 0, 'Weight': weight, 'SalvageExtension': None, 'Model': model, 'Extension': ext,
           'Bonus': bonus_cap(lv) if any(bc[f'Bonus{n}'] for n in range(1, 11)) else 0,
           **bc, **ab, 'ProcChance': 0, 'PoisonSpellID': 0, 'PoisonCharges': 0, 'PoisonMaxCharges': 0,
           'IsPickable': 1, 'IsDropable': 0 if flags.get('no_drop') else 1, 'CanDropAsLoot': 1 if dropped else 0,
           'IsTradable': 0 if flags.get('no_trade') else 1, 'Price': int(i.get('sell_value') or 0) * 2, 'MaxCount': 1,
           'IsIndestructible': 1 if flags.get('no_destroy') else 0, 'PackSize': 1, 'Realm': i['realm'],
           'AllowedClasses': ';'.join(str(c) for c in req['usable_by']) if req.get('usable_by') else '0',
           'Flags': 0, 'BonusLevel': i.get('bonus_level') or 0, 'LevelRequirement': req.get('level_required') or 0,
           'PackageID': PKG, 'Description': f'Live item {i["id"]}', 'ClassType': '', 'SalvageYieldID': 0,
           'LastTimeRowUpdated': f'{DATE} 00:00:00'}
    if i['realm'] == 0 and ot in (34, 35) and i['category'] == 2:
        notes.append(f'all-realm item: {"studded" if ot == 34 else "chain"} (Hibernia would read it as {"reinforced" if ot == 34 else "scale"})')
    if is_template(i):
        notes.append('ToA material template: level 51, AF 102 (cloth 51) as the ToA named drops')
    return row, notes


for i0, why, near_ids in missing_raw:
    if CUSTOM_RE.search(i0['name']):
        skipped['custom name (Stormforged/Sovereign/Regalia)'] += 1
        continue
    i, onotes = live(i0)
    nid = f'lv{i0["id"]}'
    if nid.lower() in taken:
        skipped['id already taken'] += 1
        continue
    row, notes = new_row(i, nid, why)
    if row is None:
        skipped['no type'] += 1
        unsure.append({'herald_id': i0['id'], 'name': i0['name'], 'why': notes})
        continue
    taken.add(nid.lower())
    created_ids[i0['id']] = nid
    edits.append({'table': 'ItemTemplate', 'insert': row})
    src_c = classify(i0['_src'])
    created_rows.append({'Id_nb': nid, 'Name': row['Name'], 'Realm': row['Realm'], 'Level': row['Level'],
                         'Object_Type': row['Object_Type'], 'Item_Type': row['Item_Type'], 'AF/DPS': row['DPS_AF'],
                         'ABS/SPD': row['SPD_ABS'], 'Model': row['Model'], 'Herald ids': ' '.join(map(str, i0['_ids'])),
                         'Why missing': why, 'Live source': src_c['primary'], 'Set': set_of(i0, i0['_src']) or '',
                         'Spells': ' '.join(str(row[k]) for k in ('SpellID', 'SpellID1', 'ProcSpellID', 'ProcSpellID1') if row[k]),
                         'Notes': '; '.join(onotes + notes)})

# DAoC.gg-only (post-1.126) armour and shields: lvgg<id>
for r in rc.execute("SELECT * FROM ref_items WHERE category IN ('Armor','Shield') AND in_herald_1126=0"):
    g = gg_items.get(r['id'])
    if not g or CUSTOM_RE.search(r['name']):
        continue
    key = norm(r['name'])
    if any(norm(w['Name']) == key and ((w['Object_Type'] == 42) == (r['category'] == 'Shield')) and 32 <= (w['Object_Type'] or 0) <= 42
           for w in W):
        continue
    nid = f'lvgg{r["id"]}'
    if nid.lower() in taken:
        continue
    i = {'id': r['id'], 'name': g['name'], 'category': int(g['category']), 'realm': int(g['realm']),
         'slot': int(g['slot']) if g['slot'] not in (None, 'None') else None, 'icon': int(g['icon'] or 0),
         'type_data': json.loads(g['typeData']) if g['typeData'] else {}, 'bonuses': gg_bon.get(r['id'], []),
         'bonus_level': g['bonus_level'], 'requirements': {'level_required': g['level_required']} if g['level_required'] else {},
         'flags': {}, 'sell_value': g['sell_value'],
         '_src': ([], [], [g['dropSource']] if g['dropSourceType'] == 'store' and g['dropSource'] else [],
                  [g['dropSource']] if g['dropSourceType'] == 'quest' and g['dropSource'] else [])}
    row, notes = new_row(i, nid, 'post-1.126')
    if row is None:
        continue
    abil = [a['name'] for a in rc.execute('SELECT name FROM src_gg_abilities WHERE item_id = ?', (r['id'],))]
    if abil:
        notes.append(f'DAoC.gg lists abilities {abil} without spell ids: not set')
    taken.add(nid.lower())
    created_ids[('gg', r['id'])] = nid
    edits.append({'table': 'ItemTemplate', 'insert': row})
    created_rows.append({'Id_nb': nid, 'Name': row['Name'], 'Realm': row['Realm'], 'Level': row['Level'],
                         'Object_Type': row['Object_Type'], 'Item_Type': row['Item_Type'], 'AF/DPS': row['DPS_AF'],
                         'ABS/SPD': row['SPD_ABS'], 'Model': row['Model'], 'Herald ids': f'gg {r["id"]}',
                         'Why missing': 'post-1.126 live item (DAoC.gg only)', 'Live source': g['dropSourceType'] or 'none',
                         'Set': 'post-1.126', 'Spells': '', 'Notes': '; '.join(notes)})
    if g['dropSourceType'] == 'store':
        store_items.append({'Id_nb': nid, 'name': row['Name'], 'realm': REALM[row['Realm']], 'live_id': f'gg {r["id"]}',
                            'stores': [g['dropSource']], 'currency': currency(g['dropSource']),
                            'live_sell_value_copper': g['sell_value'], 'our_price_copper': row['Price'], 'new_row': True})

# ---------------- 6. fixes to matched rows ----------------
versions = collections.Counter((norm(i['name']), i['realm'], i['category'], i.get('slot')) for i in DISTINCT)
multi_far = set()
for iid, (i0, w) in sorted(matched.items(), key=lambda kv: kv[1][1]['Id_nb'].lower()):
    wid = w['Id_nb'].lower()
    if CUSTOM_RE.search(w['Name'] or ''):
        continue
    why_not = (protected.get(wid) or PROTECT_PKG.get((w['PackageID'] or '').lower()) or
               ('artifact' if wid in artifact_items else None))
    i, onotes = live(i0)
    td = i.get('type_data') or {}
    tmpl = is_template(i)
    st = stat_cols(i)
    ot, it, hand = types_of(i)
    # same level version? (never write another level's numbers over a row)
    if tmpl:
        same = True
    elif i['category'] == 3:
        same = (w['DPS_AF'] == st['DPS_AF'] or near(w['DPS_AF'] or 0, st['DPS_AF']) or abs((w['Level'] or 0) - st['Level']) <= 2)
    else:
        same = (w['DPS_AF'] == st['DPS_AF'] or near(w['DPS_AF'] or 0, st['DPS_AF']) or abs((w['Level'] or 0) - st['Level']) <= 2)
    # several live versions of this name (realm, slot) and our bonuses far from the paired one: which is ours is unsure
    if same and versions[(norm(i0['name']), i0['realm'], i0['category'], i0.get('slot'))] > 1:
        o_l, _ = bonus_lines(i0)
        have_l = collections.Counter()
        for n in range(1, 11):
            if w[f'Bonus{n}Type'] and w[f'Bonus{n}']:
                have_l[w[f'Bonus{n}Type']] += w[f'Bonus{n}']
        dist = sum(abs(o_l[k] - have_l[k]) for k in set(o_l) | set(have_l))
        if dist > 5:
            same = False
            multi_far.add(wid)
    s, notes = {}, list(onotes)
    if not tmpl:
        for k in ('DPS_AF', 'SPD_ABS', 'Level'):
            s[k] = st[k]
    else:
        s['SPD_ABS'] = st['SPD_ABS']
    if 'Type_Damage' in st:
        s['Type_Damage'] = st['Type_Damage']
    bc, bnotes, complete = bonus_cols(i)
    if complete:
        have = collections.Counter()
        for n in range(1, 11):
            if w[f'Bonus{n}Type'] and w[f'Bonus{n}']:
                have[w[f'Bonus{n}Type']] += w[f'Bonus{n}']
        if w['ExtraBonusType'] and w['ExtraBonus']:
            have[w['ExtraBonusType']] += w['ExtraBonus']
        want = collections.Counter({p: v for p, v in bonus_lines(i)[0].items() if v})
        if have != want:
            s.update(bc)
    else:
        notes += [f'bonuses left: {n}' for n in bnotes]
    ab, anotes, spells = ability_set(i)
    ours = [w[k] for k in ('SpellID', 'SpellID1', 'ProcSpellID', 'ProcSpellID1') if w[k]]
    if len(spells) > len(ours):
        s.update(ab)
        notes += anotes
    elif spells and not set(spells) & set(ours):
        notes.append(f'spells {ours} kept (live {spells} may be the same spells under other ids)')
    if i.get('bonus_level') and w['BonusLevel'] != i['bonus_level']:
        s['BonusLevel'] = i['bonus_level']
    model = i.get('icon') or 0
    if model and model != w['Model']:
        ok, slot_ok, mwhy = model_check(model, w['Item_Type'])
        if ok and slot_ok:
            s['Model'] = model
            ext = common_ext(model, w['Item_Type'])
            if ext is not None and ext != w['Extension']:
                s['Extension'] = ext
        else:
            art_problems.append({'Id_nb': w['Id_nb'], 'name': w['Name'], 'realm': REALM.get(w['Realm'], w['Realm']),
                                 'live_model': model, 'our_model': w['Model'], 'problem': mwhy, 'new_row': False,
                                 'note': 'our model kept'})
    diff = {k: v for k, v in s.items() if w.get(k) != v}
    if not diff:
        if [n for n in notes if n not in onotes] and not why_not:
            unsure.append({'Id_nb': w['Id_nb'], 'name': w['Name'], 'herald_id': i0['id'], 'why': notes})
        continue
    if why_not:
        skipped[f'protected row: {why_not}'] += 1
        unsure.append({'Id_nb': w['Id_nb'], 'name': w['Name'], 'herald_id': i0['id'], 'why': [f'protected ({why_not})'],
                       'would_change': diff})
        continue
    if not same:
        skipped['several live versions, ours unclear (left)' if wid in multi_far else 'other level version (left)'] += 1
        unsure.append({'Id_nb': w['Id_nb'], 'name': w['Name'], 'herald_id': i0['id'],
                       'why': [(f'{versions[(norm(i0["name"]), i0["realm"], i0["category"], i0.get("slot"))]} live versions of '
                                f'this name and our bonuses are far from the paired one' if wid in multi_far else
                                f'other level version: ours level {w["Level"]} AF/DPS {w["DPS_AF"]}, live level {st["Level"]} '
                                f'AF/DPS {st["DPS_AF"]}')] + notes, 'would_change': diff})
        continue
    edits.append({'table': 'ItemTemplate', 'key': w['Id_nb'], 'set': diff})
    fixed_rows.append({'Id_nb': w['Id_nb'], 'Name': w['Name'], 'Realm': w['Realm'], 'Herald id': i0['id'],
                       'Changed': ' '.join(sorted(diff)), 'Before': ' '.join(f'{k}:{w.get(k)}' for k in sorted(diff)),
                       'After': ' '.join(f'{k}:{v}' for k, v in sorted(diff.items())), 'Notes': '; '.join(notes)})

# ---------------- 7. drops on spawned monsters ----------------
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


plan = collections.defaultdict(dict)   # mob -> {item lower: (Id_nb, realm)}
otd_rows = 0
drop_items = {}                        # Id_nb -> live record (new or existing)
for hid, nid in created_ids.items():
    if isinstance(hid, tuple):
        continue
    drop_items[nid] = next(x for x, _, _ in missing_raw if x['id'] == hid)
for u in A['unob']:
    if u['fix'] == 'add loot row: live monster is spawned':
        i0 = next(i for i, w in matched.values() if w['Id_nb'] == u['our_id_nb'])
        drop_items[u['our_id_nb']] = i0
for nid, i0 in sorted(drop_items.items()):
    s0 = i0.get('sources') or {}
    mons = s0.get('monsters') or {}
    # every Herald record of this version (identical duplicates were collapsed) contributes its monsters
    kinds = collections.defaultdict(set)
    for hid in i0.get('_ids', [i0['id']]):
        rec = next((x for x in A['ALL'] if x['id'] == hid), None) if hid != i0['id'] else i0
        for kind, lst in ((rec or {}).get('sources') or {}).get('monsters', {}).items():
            for m in lst:
                kinds[kind].add(m)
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
    if allm and not have_any:
        src_c = classify(i0['_src'])
        drops_pending.append({'Id_nb': nid, 'name': i0['name'], 'realm': REALM[i0['realm']],
                              'monsters_template_only': src_c['monsters_template_only'], 'monsters_we_lack': src_c['monsters_we_lack'],
                              'friendly_or_other_realm_spawns': [m for m in allm if m.lower() in A['mob_names'] and m.lower() not in mob_level],
                              'era': src_c['era']})

groups = collections.defaultdict(list)
for mob, items in plan.items():
    groups[(tuple(sorted(items)), mob_spawns[mob] <= 2)].append(mob)
lt_rows = mx_rows = 0
keep_rows = []
per_kill = collections.Counter()
for (key, named), mobs in sorted(groups.items(), key=lambda kv: kv[1]):
    items = plan[mobs[0]]
    per_realm = collections.Counter()
    for wid in key:
        for r in ((1, 2, 3) if items[wid][1] == 0 else (items[wid][1],)):
            per_realm[r] += 1
    n = max(per_realm.values())
    target = 0.5 if named else 0.2
    chance = max(1, min(15, round(100 * (1 - (1 - target) ** (1 / n)))))
    p_any = 1 - (1 - chance / 100) ** n
    per_kill[f'{"named" if named else "common"} {int(p_any * 10) * 10}-{int(p_any * 10) * 10 + 9}%'] += len(mobs)
    table = 'official drops armor ' + hashlib.sha1('|'.join(key).encode()).hexdigest()[:10] + (' named' if named else '')
    for wid in key:
        edits.append({'table': 'LootTemplate', 'insert': {'LootTemplate_ID': uid('lt', table, wid), 'TemplateName': table,
                                                         'ItemTemplateID': items[wid][0], 'Chance': chance, 'Count': 1,
                                                         'LastTimeRowUpdated': f'{DATE} 00:00:00'}})
        lt_rows += 1
    for mob in mobs:
        if not mx.get(mob) and mob in lt:
            # its own table was read without a MobX row; once it has a MobX row only named tables are read: keep it
            edits.append({'table': 'MobXLootTemplate', 'insert': {'MobXLootTemplate_ID': f'lv-keep-own-table|{mob}', 'MobName': mob,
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

# ---------------- 8. store / quest lists for the other agents ----------------
for nid, row in ((r['Id_nb'], r) for r in created_rows if not r['Herald ids'].startswith('gg')):
    i0 = next(x for x, _, _ in missing_raw if f'lv{x["id"]}' == nid)
    mons, otd, stores, quests = i0['_src']
    on_mob = any(m.lower() in mob_level for m in mons)
    if stores and not on_mob:
        store_items.append({'Id_nb': nid, 'name': i0['name'], 'realm': REALM[i0['realm']], 'live_id': i0['id'],
                            'stores': stores, 'currency': sorted({currency(s) for s in stores}),
                            'live_sell_value_copper': i0.get('sell_value'), 'our_price_copper': int(i0.get('sell_value') or 0) * 2,
                            'new_row': True})
    if quests and not on_mob:
        quest_items.append({'Id_nb': nid, 'name': i0['name'], 'realm': REALM[i0['realm']], 'live_id': i0['id'],
                            'quests': quests, 'also_in_stores': stores, 'new_row': True})
for u in A['unob']:
    src_c = u['live_source']
    if u['fix'] == 'add to a merchant list':
        w = WID[u['our_id_nb'].lower()]
        store_items.append({'Id_nb': u['our_id_nb'], 'name': u['name'], 'realm': u['realm'], 'live_id': None,
                            'stores': src_c['stores'], 'currency': sorted({currency(s) for s in src_c['stores']}),
                            'live_sell_value_copper': None, 'our_price_copper': w['Price'], 'new_row': False,
                            'note': 'existing row, no merchant list sells it' + (' (Price set by merchant pass)' if u['our_id_nb'].lower() in merchant_priced else '')})
    elif u['fix'] == 'quest reward: quest needed':
        quest_items.append({'Id_nb': u['our_id_nb'], 'name': u['name'], 'realm': u['realm'], 'live_id': None,
                            'quests': src_c['quests'], 'also_in_stores': src_c['stores'], 'new_row': False})

# ---------------- 9. outputs ----------------
order = {'ItemTemplate': 0, 'LootOTD': 1, 'LootTemplate': 2, 'MobXLootTemplate': 3}
edits.sort(key=lambda e: order[e['table']])
assert not any(e['table'] == 'ItemTemplate' and 'set' in e and 'Price' in e['set'] for e in edits)
assert len(edits) <= 20000, len(edits)


def dump(name, obj):
    with open(os.path.join(HERE, name), 'w', encoding='utf8') as f:
        json.dump(obj, f, indent=1, ensure_ascii=False, default=str)


def dump_csv(name, rows):
    with open(os.path.join(HERE, name), 'w', newline='', encoding='utf8') as fh:
        wr = csv.DictWriter(fh, fieldnames=list(rows[0].keys()))
        wr.writeheader()
        wr.writerows(rows)


dump('armor.edits.json', edits)
dump_csv('report-created.csv', created_rows)
dump_csv('report-fixed.csv', fixed_rows)
dump('left-unsure.json', unsure)
dump('store-items.json', store_items)
dump('quest-items.json', quest_items)
dump('drops-pending.json', drops_pending)
dump('art-problems.json', art_problems)
fields = collections.Counter()
for r in fixed_rows:
    for k in r['Changed'].split():
        fields['Bonus lines' if k.startswith(('Bonus', 'ExtraBonus')) and k != 'BonusLevel' else
               'Spells/charges' if k in ('SpellID', 'Charges', 'MaxCharges', 'SpellID1', 'Charges1', 'MaxCharges1',
                                         'ProcSpellID', 'ProcSpellID1', 'CanUseEvery') else k] += 1
fields = collections.Counter({k: v for k, v in fields.items()})
summary = {
    'world': WORLD,
    'audit_rerun': {k: A['summary'][k] for k in ('live_distinct_versions', 'matched', 'missing_total', 'wrong_by_severity',
                                                 'unobtainable_total')},
    'created': len(created_rows),
    'created_by_realm': collections.Counter(REALM[r['Realm']] for r in created_rows),
    'created_by_slot': collections.Counter(f'{r["Object_Type"]}/{r["Item_Type"]}' for r in created_rows),
    'created_by_live_source': collections.Counter(r['Live source'] for r in created_rows),
    'fixed_rows': len(fixed_rows),
    'fixed_rows_by_field': dict(fields.most_common()),
    'left_unsure_or_protected': len(unsure),
    'skipped': skipped,
    'drops': {'LootTemplate rows': lt_rows, 'MobXLootTemplate rows': mx_rows, 'own-table keep rows': len(keep_rows),
              'LootOTD rows': otd_rows, 'monsters getting armor drops': len(plan),
              'items newly dropped': len({w for v in plan.values() for w in v}),
              'monsters by chance a kill gives one of these drops': dict(sorted(per_kill.items()))},
    'keep_rows_mobs': keep_rows,
    'store_items': len(store_items), 'quest_items': len(quest_items), 'drops_pending': len(drops_pending),
    'art_problems': collections.Counter(('new row ' if p['new_row'] else 'existing row ') +
                                        ('no client row' if 'no objects.csv' in p['problem'] else
                                         'slot column missing' if 'has no' in p['problem'] and 'column' in p['problem']
                                         else 'broken chain') for p in art_problems),
    'spell ids referenced (800000+live)': sorted({e['insert'][k] if 'insert' in e else e['set'][k]
                                                  for e in edits if e['table'] == 'ItemTemplate'
                                                  for k in ('SpellID', 'SpellID1', 'ProcSpellID', 'ProcSpellID1')
                                                  if (e.get('insert') or e.get('set') or {}).get(k)}),
    'edits': len(edits), 'edits_by_table': collections.Counter(e['table'] for e in edits),
}
existing_spells = {r[0] for r in wc.execute('SELECT SpellID FROM Spell')}
summary['spell ids not yet in the Spell table (spells agent)'] = sorted(s for s in summary['spell ids referenced (800000+live)']
                                                                         if s not in existing_spells)
dump('summary.json', summary)
print(json.dumps({k: v for k, v in summary.items() if 'spell ids' not in k and k != 'keep_rows_mobs'}, indent=1, default=str))
print('spell ids referenced:', len(summary['spell ids referenced (800000+live)']), 'not in Spell yet:',
      len(summary['spell ids not yet in the Spell table (spells agent)']))
