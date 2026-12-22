"""Weapons live pass (2026-11-13): every live 1.130 weapon / instrument as an ItemTemplate row with live stats.

    python -I make_weapons_edits.py [world.db] [reference.sqlite3]

Read-only. Defaults: the modern test world and Research\\Reference\\reference.sqlite3. Writes beside this script:

    weapons-1-new-items.edits.json   new ItemTemplate rows lv<HeraldId> / lvgg<DaocGgId> (copied from a donor row for
                                     weight/colour/salvage, every live field set)
    weapons-2-stat-fixes.edits.json  existing rows set to live: speed, DPS (same level version only), damage type, hand,
                                     bonuses, procs/charges, realm; plus the sanity fixes (melee Type_Damage not 1/2/3,
                                     two-handed types with Hand 0)
    weapons-3-models.edits.json      existing rows whose Model differs from the live model (optional, owner's call)
    weapons-4-drops.edits.json       LootTemplate / MobXLootTemplate / LootOTD rows for live drops of monsters we spawn
    store-items.json, quest-items.json, spells-needed.json, unsure.json, art.json, summary.json

The live list and the live <-> world matching are the read-only audit's (Research\\Audits\\Item-Gaps-2026-11-13\\weapons\\
weapons_audit.py), rerun in memory against the given world so the result is current. Shared rules: ..\\RULES.md.
"""
import collections
import hashlib
import json
import os
import re
import sqlite3
import sys
import tempfile
import uuid

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, *['..'] * 10))          # ...\DAoC Offline
WORLD = sys.argv[1] if len(sys.argv) > 1 else os.path.join(ROOT, 'Source', 'artifacts', 'modern-client-test', 'runtime', 'data',
                                                          'opendaoc.sqlite3.db')
REF = sys.argv[2] if len(sys.argv) > 2 else os.path.join(ROOT, 'Research', 'Reference', 'reference.sqlite3')
AUDIT = os.path.join(ROOT, 'Research', 'Audits', 'Item-Gaps-2026-11-13', 'weapons', 'weapons_audit.py')
SRC = os.path.join(ROOT, 'Source', '.claude', 'worktrees', 'bot-ai-trips')
CLIENT = os.path.join(ROOT, 'Source', 'artifacts', 'modern-client-test', 'runtime', 'client-modern', 'app')
PKG = 'DR live items 2026-11-13 weapons'
DATE = '2026-11-13'
NS = uuid.UUID('6f1f0b8e-1d4c-4c55-9f0e-2a8b4d1e7c13')

# ---------------- the audit, in memory ----------------
A = {'__name__': 'weapons_audit_inline'}
with tempfile.TemporaryDirectory() as tmp:
    A['__file__'] = os.path.join(tmp, 'weapons_audit.py')
    sys_argv = sys.argv
    sys.argv = ['weapons_audit.py', WORLD, REF, SRC]
    import contextlib
    import io
    with contextlib.redirect_stdout(io.StringIO()):
        exec(compile(open(AUDIT, encoding='utf8').read(), AUDIT, 'exec'), A)
    sys.argv = sys_argv

R, W = A['R'], A['W']
ITEMS = A['ITEMS']                      # our rows by lower Id_nb
RANGED_OT, MELEE_OT = A['RANGED_OT'], A['MELEE_OT']
CUSTOM_RE = A['CUSTOM_RE']
norm = A['norm']
uid = lambda *p: str(uuid.uuid5(NS, '|'.join(str(x) for x in p)))

HERALD = {}
for r in R.execute('SELECT * FROM src_herald_items WHERE category IN (1,4)'):
    i = dict(r)
    for k in ('flags', 'bonuses', 'sources', 'type_data', 'requirements', 'abilities'):
        i[k] = json.loads(i[k]) if i[k] else ({} if k in ('flags', 'sources', 'type_data', 'requirements') else [])
    HERALD[i['id']] = i
GG = {r['id']: dict(r) for r in R.execute('SELECT * FROM src_gg_items WHERE category IN (1,4)')}
BONUS_TYPES = A['META']['bonus_types']

# gg-only items: bonuses in the Herald shape; abilities' spell ids from the same delve text on Herald items
GG_BONUS = collections.defaultdict(list)
for r in R.execute('SELECT item_id, ordinal, type, sub_type, value FROM src_gg_bonuses ORDER BY item_id, ordinal'):
    GG_BONUS[r[0]].append({'type': r[2], 'value': int(r[4]) if r[4] == int(r[4]) else r[4], 'id': r[3]})
GG_ABIL = collections.defaultdict(list)
for r in R.execute('SELECT item_id, ordinal, name, kind, description FROM src_gg_abilities ORDER BY item_id, ordinal'):
    GG_ABIL[r[0]].append({'ordinal': r[1], 'name': r[2], 'kind': r[3], 'description': r[4]})
DESC_SPELL = {}
for iid, abil in GG_ABIL.items():
    h = HERALD.get(iid)
    if not h:
        continue
    ha = h['abilities'] or []
    if len(ha) == len(abil):
        for g, a in zip(abil, ha):
            DESC_SPELL.setdefault((g['kind'], (g['description'] or '').strip()), a)

# ---------------- helpers ----------------
LINE_ORDER_CONVERTER = A['bonus_lines']


def unknown_bonuses(bonuses):
    out = []
    for b in bonuses or []:
        one = LINE_ORDER_CONVERTER([b])
        if not one:
            out.append(BONUS_TYPES.get(str(b['type']), {}).get('name', str(b['type'])))
    return out


def bonus_columns(lines):
    """{eProperty: value} (live order) -> Bonus1-10 columns; returns (columns, dropped)."""
    items = list(lines.items())
    s = {}
    for n in range(1, 11):
        p, v = items[n - 1] if n <= len(items) else (0, 0)
        s[f'Bonus{n}Type'], s[f'Bonus{n}'] = p, v
    s['ExtraBonusType'], s['ExtraBonus'] = 0, 0
    return s, items[10:]


def keep_order_columns(it, lines):
    """Live lines into our Bonus1-10, keeping each property in the slot it already has (smaller diffs)."""
    slots = [(it.get(f'Bonus{n}Type') or 0, it.get(f'Bonus{n}') or 0) for n in range(1, 11)]
    want = dict(lines)
    out = [(t, want.pop(t)) if t in want and t else (0, 0) for t, _ in slots]
    rest = list(want.items())
    for n in range(10):
        if out[n][0] == 0 and rest:
            out[n] = rest.pop(0)
    s = {}
    for n, (t, v) in enumerate(out, 1):
        s[f'Bonus{n}Type'], s[f'Bonus{n}'] = t, v
    if (it.get('ExtraBonusType') or 0) or (it.get('ExtraBonus') or 0):
        s['ExtraBonusType'], s['ExtraBonus'] = 0, 0
    return s, rest


def ability_columns(abilities, use_duration):
    s = {'SpellID': 0, 'Charges': 0, 'MaxCharges': 0, 'SpellID1': 0, 'Charges1': 0, 'MaxCharges1': 0,
         'ProcSpellID': 0, 'ProcSpellID1': 0, 'CanUseEvery': 0}
    notes, spells = [], []
    for a in abilities or []:
        sid, pos, mt = a['spell'], a.get('position', 1), a.get('magic_type')
        ours = 800000 + sid
        if mt in (6, 0):
            c = a.get('max_charges') or 0
            if not c:
                notes.append(f'charge spell {sid} has no live charge count; given 30')
                c = 30
            if pos == 1 and not s['SpellID']:
                s.update({'SpellID': ours, 'Charges': c, 'MaxCharges': c})
            else:
                s.update({'SpellID1': ours, 'Charges1': c, 'MaxCharges1': c})
            s['CanUseEvery'] = int(use_duration or 0)
            spells.append(sid)
        elif mt in (1, 2):
            if pos == 1 and not s['ProcSpellID']:
                s['ProcSpellID'] = ours
            else:
                s['ProcSpellID1'] = ours
            spells.append(sid)
        else:
            notes.append(f'live ability {sid} magic type {mt} ("worn"/passive) has no item column; left out')
    return s, notes, spells


def live_record(lid):
    """Herald record, or a Herald-shaped record built from DAoC.gg for post-1.126 items."""
    if lid in HERALD:
        h = dict(HERALD[lid])
        g = GG.get(lid)
        td = dict(h['type_data'] or {})
        if g:   # DAoC.gg (1.130a) beats Herald for the weapon numbers
            for k in ('dps', 'speed'):
                if g.get(k) is not None:
                    td[k] = g[k]
            if g.get('damage_type') and str(g['damage_type']).isdigit():
                td['damage_type'] = int(g['damage_type'])
        h['type_data'] = td
        h['src'] = 'herald'
        return h
    g = GG[lid]
    td = json.loads(g['typeData']) if g.get('typeData') else {}
    abil, notes = [], []
    for a in GG_ABIL.get(lid, []):
        m = DESC_SPELL.get((a['kind'], (a['description'] or '').strip()))
        if m:
            abil.append(dict(m, position=len(abil) + 1))
        else:
            notes.append(f'DAoC.gg ability "{a["name"]}" ({a["kind"]}) has no live spell id')
    return {'id': lid, 'name': g['name'], 'category': g['category'], 'realm': g['realm'], 'icon': g['icon'],
            'bonuses': GG_BONUS.get(lid, []), 'abilities': abil, 'type_data': td, 'flags': {},
            'requirements': {'level_required': g['level_required']}, 'bonus_level': g['bonus_level'],
            'sell_value': g['sell_value'], 'use_duration': None, 'src': 'daoc.gg', '_notes': notes}


def type_cols(l, h):
    """Object_Type, Item_Type, Hand for a live weapon (audit's object type; herald_items.official_type slot rules)."""
    ot = l['ot']
    td = h.get('type_data') or {}
    if l['cat'] == 4 or ot == 45:
        return 45, 12, 1
    if ot == 16:
        return 16, 13, 0
    if ot in RANGED_OT or td.get('range') is not None:
        return ot, 13, 1
    if l['two']:
        return ot, 12, 1
    if td.get('left_handed'):
        return ot, 11, 2
    return ot, 10, 0


# ---------------- client art (objects.csv -> items.csv -> items\<nif>) ----------------
sys.path.insert(0, os.path.join(ROOT, 'DevKit'))
ART_OK = None
try:
    from drkit import art as dr_art   # noqa: E402
    OBJECTS, CITEMS = dr_art.catalog(CLIENT)
    ART_OK = {}

    def art_problem(model):
        model = str(model)
        if model in ART_OK:
            return ART_OK[model]
        obj = OBJECTS.get(model)
        if not obj:
            p = 'no objects.csv row'
        else:
            it = CITEMS.get(obj[2])
            if not it:
                p = f'items.csv has no row {obj[2]}'
            elif not dr_art.find_file(CLIENT, 'items', it[2]):
                p = f'NIF {it[2]} not in items\\'
            else:
                p = None
        ART_OK[model] = p
        return p
except Exception as e:   # pragma: no cover - the generator still works without the DevKit
    print('art check unavailable:', e)

    def art_problem(model):
        return None

EFFECTS_IN_USE = {r[0] for r in W.execute('SELECT DISTINCT Effect FROM ItemTemplate WHERE Effect > 0 AND Object_Type BETWEEN 1 AND 28')}

# twins in the DOL public / EoD databases (for weapon glows only: live data has no Effect)
TWIN_EFFECT = {}
for t in ('src_eodb_ItemTemplate', 'src_dolpub_itemtemplate'):
    for name, realm, eff, ot in R.execute(f'SELECT Name, Realm, Effect, Object_Type FROM {t} WHERE Effect > 0'):
        TWIN_EFFECT.setdefault((norm(name), int(realm or 0), int(ot or 0)), int(eff))

# ---------------- donors for new rows ----------------
SKIP_DONOR_PKG = re.compile(r'champion|atlas|deathknight|bounty|craft130|sovereign|storm|regalia|test', re.I)
ARTIFACT_ITEMS = {(r[0] or '').lower() for r in W.execute('SELECT ItemID FROM ArtifactXItem')}
donors = collections.defaultdict(list)
for it in ITEMS.values():
    if it['Object_Type'] in A['WEAPON_OT'] and it['Model'] and it['Id_nb'].lower() not in ARTIFACT_ITEMS \
            and not CUSTOM_RE.search(it['Name'] or '') and not SKIP_DONOR_PKG.search(it['PackageID'] or ''):
        donors[it['Object_Type']].append(it)
by_model = collections.defaultdict(list)
for ot, lst in donors.items():
    for it in lst:
        by_model[it['Model']].append(it)


def donor_for(ot, model, level, realm):
    same = [d for d in by_model.get(model, []) if d['Object_Type'] == ot] or by_model.get(model, [])
    pool = same or donors.get(ot) or []
    if not pool:
        return None
    return min(pool, key=lambda d: (abs((d['Level'] or 0) - level), d['Realm'] not in (0, realm), d['Id_nb']))


MOB_LEVEL = {}
for n, lv in W.execute('SELECT Name, MAX(Level) FROM Mob GROUP BY lower(Name)'):
    MOB_LEVEL[(n or '').lower()] = lv or 0

# ---------------- 1. new items ----------------
new_edits, new_report, spells_needed = [], [], collections.defaultdict(set)
store_items, quest_items, unsure = [], [], []
art = collections.defaultdict(list)
made = {}                      # live id -> our Id_nb
skipped = collections.Counter()

LIVE_BY_ID = {x['id']: x for x in A['LIVE']}
MATCH_BY_LIVE = collections.defaultdict(list)
for _l, _it in A['matches']:
    MATCH_BY_LIVE[id(_l)].append(_it)
for m in A['missing']:
    l = LIVE_BY_ID[m['live_id']]
    h = live_record(l['id'])
    lid = l['id']
    nid = f'lv{lid}' if h['src'] == 'herald' else f'lvgg{lid}'
    if nid.lower() in ITEMS:
        skipped['id already in the world'] += 1
        continue
    td = h.get('type_data') or {}
    req = h.get('requirements') or {}
    ot, it_type, hand = type_cols(l, h)
    if ot is None:
        skipped['no object type for the live skill'] += 1
        unsure.append({'live_id': lid, 'name': l['name'], 'why': f'live skill {td.get("skill_used")} has no object type'})
        continue
    notes = list(h.get('_notes') or [])
    level = l['level']
    if not level:
        mobs = [x for v in (l['mons'] or {}).values() for x in v]
        level = req.get('level_required') or max([MOB_LEVEL.get(x.lower(), 0) for x in mobs] or [0]) or 50
        notes.append(f'level {level} from level requirement / monster (no DPS)')
    level = max(1, min(51, level))
    model = h.get('icon') or 0
    d = donor_for(ot, model, level, l['realm'] or 1)
    if not d:
        skipped['no donor row of that object type'] += 1
        unsure.append({'live_id': lid, 'name': l['name'], 'why': f'no donor row with Object_Type {ot}'})
        continue
    lines = LINE_ORDER_CONVERTER(h.get('bonuses'))
    unk = unknown_bonuses(h.get('bonuses'))
    if unk:
        notes.append(f'live bonuses with no property left out: {unk}')
    bcols, extra = bonus_columns(lines)
    if extra:
        notes.append(f'more than 10 bonus lines; left out {extra}')
    acols, an, sp = ability_columns(h.get('abilities'), h.get('use_duration'))
    notes += an
    for s_ in sp:
        spells_needed[s_].add(nid)
    flags = h.get('flags') or {}
    s = {'Name': l['name'], 'Realm': l['realm'] or 0, 'Level': level, 'Object_Type': ot, 'Item_Type': it_type, 'Hand': hand,
         'Model': model, 'Quality': int(td.get('base_quality') or 100),
         'Condition': 50000, 'MaxCondition': 50000, 'Durability': 50000, 'MaxDurability': 50000, 'IsNotLosingDur': 0,
         'LevelRequirement': int(req.get('level_required') or 0), 'BonusLevel': int(h.get('bonus_level') or 0),
         'AllowedClasses': ';'.join(str(c) for c in req['usable_by']) if req.get('usable_by') else '0',
         'IsTradable': 0 if flags.get('no_trade') else 1, 'IsDropable': 0 if flags.get('no_drop') else 1,
         'IsIndestructible': 0, 'CanDropAsLoot': 0 if flags.get('no_drop') else 1, 'IsPickable': 1,
         'PackageID': PKG, 'Description': f'Live item {lid} ({h["src"]})', 'TranslationId': '', 'ClassType': '',
         'Emblem': 0, 'Flags': 0, 'Bonus': 0, 'MaxCount': 1, 'PackSize': 1, 'ProcChance': 0,
         'PoisonSpellID': 0, 'PoisonCharges': 0, 'PoisonMaxCharges': 0, 'Effect': 0,
         'LastTimeRowUpdated': f'{DATE} 00:00:00'}
    if h.get('sell_value'):
        s['Price'] = int(h['sell_value']) * 2
    s.update(bcols)
    s.update(acols)
    if ot != 45:
        s['DPS_AF'] = 165 if l['template'] else int(round((l['dps'] or (1.2 + 0.3 * level)) * 10))
        if not l['template'] and not l['dps']:
            notes.append(f'live DPS 0 (no weapon numbers on live record); standard DPS for level {level} used')
        if l['template']:
            notes.append('ToA material template record (DPS 3.0): made as the level 51 / 16.5 DPS weapon')
        if l['speed']:
            s['SPD_ABS'] = int(round(l['speed'] * 10))
        else:
            notes.append(f'no live speed; donor speed {d["SPD_ABS"]}')
        if ot in MELEE_OT:
            if l['dmg'] in (1, 2, 3):
                s['Type_Damage'] = l['dmg']
            elif d['Type_Damage'] not in (1, 2, 3):
                s['Type_Damage'] = A['LIVE_OT_DMG'][ot].most_common(1)[0][0] if A['LIVE_OT_DMG'].get(ot) else 1
                notes.append('no live damage type; most common for the type')
    eff = TWIN_EFFECT.get((norm(l['name']), l['realm'] or 0, ot))
    if eff and eff in EFFECTS_IN_USE:
        s['Effect'] = eff
        notes.append(f'weapon glow {eff} from the DOL/EoD twin')
    p = art_problem(model)
    if p:
        art[f'{model}: {p}'].append(nid)
        alt = d['Model'] if not art_problem(d['Model']) else None
        notes.append(f'live model {model} does not resolve in the 1.130 client ({p}); donor model {alt} used')
        if alt:
            s['Model'] = alt
    new_edits.append({'table': 'ItemTemplate', 'copy': d['Id_nb'], 'key': nid, 'set': s})
    made[lid] = nid
    for dup in m.get('same_stats_live_ids') or []:
        made.setdefault(dup, nid)
    new_report.append({'Id_nb': nid, 'name': l['name'], 'realm': m['realm'], 'skill': m['skill'], 'level': level,
                       'source_kind': m['source_kind'], 'donor': d['Id_nb'], 'notes': notes})
    entry = {'Id_nb': nid, 'name': l['name'], 'realm': m['realm'], 'level': level, 'live_id': lid,
             'sell_value_copper': h.get('sell_value')}
    if m['source_kind'].startswith('store'):
        st = l['stores']
        cur = ('Aurulite' if re.search('aurulite', ' '.join(st), re.I) else
               'Bounty Points' if re.search(r'bp store|bounty', ' '.join(st), re.I) else
               'Diamond/DF seals' if re.search(r'seal|diamond', ' '.join(st), re.I) else
               'Dragon scales?' if re.search('dragon', ' '.join(st), re.I) else 'gold (or unknown)')
        store_items.append(dict(entry, kind=m['source_kind'][7:], live_stores=st, currency_guess=cur,
                                price='not in the live data (Herald/DAoC.gg have no store price)'))
    elif m['source_kind'] == 'quest reward':
        quest_items.append(dict(entry, live_quests=l['quests']))

# existing rows nobody gives, whose live source is a store or a quest (for the stores agent / quests)
for u in A['unob']:
    k = u['live_source_kind']
    if k.startswith('store'):
        store_items.append({'Id_nb': u['our_ids'][0], 'our_ids': u['our_ids'], 'name': u['name'], 'realm': u['realm'],
                            'kind': k[7:], 'live_stores': u['live_source'].get('stores'), 'existing_row': True,
                            'our_partial_sources': u['our_partial_sources']})
    elif k == 'quest reward':
        quest_items.append({'Id_nb': u['our_ids'][0], 'our_ids': u['our_ids'], 'name': u['name'], 'realm': u['realm'],
                            'live_quests': u['live_source'].get('quests'), 'existing_row': True})

# ---------------- 2. stat fixes on existing rows ----------------
SKIP_FIX_PKG = {'dr_championweapons': 'Champion weapons (owner rule: no CL-unlocked bonuses; set by the champion pass)',
                'atlas_orbs_item': 'Atlas orb gear (own system, Atlas stats)',
                'local-deathknight-test-v1': 'Death Knight test gear (custom class)',
                'offlinebountycraft': 'Bountycraft products', 'offlinecraft130': 'crafted 1.130 recipes'}
fix_edits, fix_report = [], []
fixed_fields = collections.Counter()
held = collections.Counter()
model_edits = []
per_row = collections.defaultdict(dict)    # Id_nb -> set
why_row = collections.defaultdict(list)


IMPORT_PKG = {'', 'public_db', 'dolpubdb', 'classicquest', 'offlinemissingdrops', 'offlinetoanameddrops'}


def near(off, ours):
    return abs(off - ours) <= max(3, 0.1 * ours)


ROW_MATCHES = collections.Counter(it['Id_nb'].lower() for _, it in A['matches'])
multi_noted = set()
for l, it in A['matches']:
    if l['artifact']:
        continue
    if ROW_MATCHES[it['Id_nb'].lower()] > 1:
        if it['Id_nb'] not in multi_noted:
            multi_noted.add(it['Id_nb'])
            held['row matched by more than one live item (realm versions): left'] += 1
            unsure.append({'Id_nb': it['Id_nb'], 'name': it['Name'], 'why': 'one row matched by several live items '
                           '(e.g. an all-realm row and realm versions); not changed'})
        continue
    pkg = (it['PackageID'] or '').lower()
    if CUSTOM_RE.search(it['Name'] or '') or CUSTOM_RE.search(it['Id_nb']):
        continue
    diffs, minor, major = A['compare'](l, it)
    h = live_record(l['id'])
    td = h.get('type_data') or {}
    if pkg in SKIP_FIX_PKG:
        if major:
            held[SKIP_FIX_PKG[pkg]] += 1
            unsure.append({'Id_nb': it['Id_nb'], 'name': it['Name'], 'live_id': l['id'], 'why': 'not changed: ' + SKIP_FIX_PKG[pkg],
                           'diffs': diffs})
        continue
    s, notes = {}, []
    if major:
        if l['cat'] == 1 and l['dps'] is not None and 'DPS' in diffs:
            v = int(round(l['dps'] * 10))
            if l['template']:
                s['DPS_AF'] = 165     # ToA material template record: the dropped weapon is level 51 / 16.5 DPS
            elif (td.get('dps') or 0) <= 3.0:
                notes.append('live DPS is a 3.0 placeholder; ours kept')
            elif near(v, it['DPS_AF'] or 0):
                s['DPS_AF'] = v
            else:
                held['DPS far from ours: other level version, whole row left'] += 1
                unsure.append({'Id_nb': it['Id_nb'], 'name': it['Name'], 'live_id': l['id'],
                               'why': f'live DPS {l["dps"]} vs ours {(it["DPS_AF"] or 0) / 10}: another level version or a '
                                      f'different item of the same name; row left as it is', 'diffs': diffs})
                continue
        if 'speed' in diffs:
            s['SPD_ABS'] = int(round(l['speed'] * 10))
        if 'damage_type' in diffs and it['Object_Type'] in MELEE_OT:
            s['Type_Damage'] = l['dmg']
        if 'hand' in diffs:
            ot, it_type, hand = type_cols(l, h)
            s['Hand'] = hand
            if it['Item_Type'] in (10, 11, 12, 13) and it_type != it['Item_Type']:
                s['Item_Type'] = it_type
        if 'object_type' in diffs:
            unsure.append({'Id_nb': it['Id_nb'], 'name': it['Name'], 'live_id': l['id'],
                           'why': f'object type differs ({diffs["object_type"]}); not changed (skill/class use would change)'})
        if 'bonuses' in diffs:
            unk = unknown_bonuses(h.get('bonuses'))
            lines = LINE_ORDER_CONVERTER(h.get('bonuses'))
            bcols, extra = keep_order_columns(it, lines)
            if extra:
                notes.append(f'live has more than 10 lines; bonuses left ({extra})')
            else:
                s.update(bcols)
                if unk:
                    notes.append(f'live bonuses with no property left out: {unk}')
        if 'procs' in diffs or 'charges' in diffs:
            acols, an, sp = ability_columns(h.get('abilities'), h.get('use_duration'))
            # live has a proc or charge ours lacks (or ours has it in the other kind of column): the live set
            if any(acols[k] for k in ('SpellID', 'SpellID1', 'ProcSpellID', 'ProcSpellID1')):
                s.update(acols)
                notes += an
                for x in sp:
                    spells_needed[x].add(it['Id_nb'])
        if 'realm' in diffs:
            s['Realm'] = l['realm']
        if minor.get('bonus_level') and l['bonus_level']:
            s['BonusLevel'] = l['bonus_level']
    # live model (separate optional patch)
    lm = (HERALD.get(l['id']) or {}).get('icon') or (GG.get(l['id']) or {}).get('icon')
    if lm and it['Model'] != lm and not art_problem(lm) and pkg in IMPORT_PKG:
        model_edits.append({'table': 'ItemTemplate', 'key': it['Id_nb'], 'set': {'Model': lm}})
    diff = {k: v for k, v in s.items() if it.get(k) != v}
    if diff:
        per_row[it['Id_nb']].update(diff)
        why_row[it['Id_nb']].append(f'live {l["id"]}' + (': ' + '; '.join(notes) if notes else ''))

# sanity on every weapon row (live match or not)
match_by_id = {it['Id_nb'].lower(): l for l, it in A['matches']}
CRUSH_WORDS = re.compile(r'hammer|mace|club|staff|driver|crusher|maul|mallet|cudgel|flail|morning|scepter|shillelagh|'
                         r'grinder|smasher|basher|bludgeon|rod|cane|wrap|knuckle|fist', re.I)
for sa in A['sanity']:
    it = ITEMS[sa['id'].lower()]
    pkg = (it['PackageID'] or '').lower()
    if pkg == 'local-deathknight-test-v1':
        continue
    s = dict(per_row.get(it['Id_nb'], {}))
    for p in sa['problems']:
        if p.startswith('Type_Damage') and 'melee needs' in p and 'Type_Damage' not in s:
            l = match_by_id.get(it['Id_nb'].lower())
            if l and l['dmg'] in (1, 2, 3):
                v, how = l['dmg'], f'live {l["id"]}'
            elif CRUSH_WORDS.search(it['Name'] or '') or it['Object_Type'] in (2, 12, 20, 8, 28, 27):
                v, how = 1, 'crush by weapon kind'
            else:
                c = A['LIVE_OT_DMG'].get(it['Object_Type'])
                v, how = (c.most_common(1)[0][0] if c else 1), 'most common live damage type of the object type'
            s['Type_Damage'] = v
            why_row[it['Id_nb']].append(f'sanity: Type_Damage {it["Type_Damage"]} -> {v} ({how})')
        elif p.startswith('Hand') and 'Hand' not in s:
            s['Hand'] = 1
            if it['Item_Type'] in (10, 11):
                s['Item_Type'] = 13 if it['Object_Type'] in RANGED_OT else 12
            why_row[it['Id_nb']].append(f'sanity: two-handed type with Hand {it["Hand"]} -> 1')
        elif p.startswith('Type_Damage') and 'never seen' in p:
            unsure.append({'Id_nb': it['Id_nb'], 'name': it['Name'], 'why': 'damage type ' + p + '; not changed (no live match)'})
    diff = {k: v for k, v in s.items() if it.get(k) != v}
    if diff:
        per_row[it['Id_nb']].update(diff)

for k, v in sorted(per_row.items()):
    fix_edits.append({'table': 'ItemTemplate', 'key': k, 'set': v})
    for f in v:
        g = ('bonuses' if f.startswith(('Bonus', 'ExtraBonus')) else
             'procs/charges' if f in ('SpellID', 'Charges', 'MaxCharges', 'SpellID1', 'Charges1', 'MaxCharges1',
                                      'ProcSpellID', 'ProcSpellID1', 'CanUseEvery') else f)
        fixed_fields[g] += 1 if not f.startswith(('Bonus', 'ExtraBonus', 'SpellID', 'Charges', 'MaxCharges', 'SpellID1',
                                                   'Charges1', 'MaxCharges1', 'ProcSpellID1', 'CanUseEvery')) else 0
    groups = {('bonuses' if f.startswith(('Bonus', 'ExtraBonus')) and f != 'BonusLevel' else
               'procs/charges' if f in ('SpellID', 'Charges', 'MaxCharges', 'SpellID1', 'Charges1', 'MaxCharges1',
                                        'ProcSpellID', 'ProcSpellID1', 'CanUseEvery') else f) for f in v}
    fix_report.append({'Id_nb': k, 'name': ITEMS[k.lower()]['Name'], 'fields': sorted(groups),
                       'before': {f: ITEMS[k.lower()].get(f) for f in v}, 'after': v, 'why': why_row.get(k, [])})
fixed_fields = collections.Counter(g for r in fix_report for g in r['fields'])
speed_rows = [r for r in fix_report if 'SPD_ABS' in r['after']]

# ---------------- 4. drops for monsters we spawn ----------------
SPAWNED = A['SPAWNED']
mob_spawns = collections.Counter((r[0] or '').lower() for r in W.execute('SELECT Name FROM Mob'))
MOB_NAME = {}
for (n,) in W.execute('SELECT Name FROM Mob'):
    MOB_NAME.setdefault((n or '').lower(), n)   # LootOTD is read with Name = MobName (case-sensitive in SQLite)
lt = collections.defaultdict(set)
for t, iid in W.execute('SELECT TemplateName, ItemTemplateID FROM LootTemplate'):
    lt[(t or '').lower()].add((iid or '').lower())
mx = collections.defaultdict(list)
for r in W.execute('SELECT MobName, LootTemplateName FROM MobXLootTemplate'):
    mx[(r[0] or '').lower()].append((r[1] or '').lower())
otd = {((r[0] or '').lower(), (r[1] or '').lower()) for r in W.execute('SELECT MobName, ItemTemplateID FROM LootOTD')}


def reachable(mob):
    names = set(mx.get(mob) or [mob])
    out = set()
    for t in names:
        out |= lt.get(t, set())
    return out


drop_plan = collections.defaultdict(dict)   # mob -> {Id_nb: realm}
otd_rows = []
for l in A['LIVE']:
    mons = l['mons'] or {}
    if not mons or l['artifact']:
        continue
    target = made.get(l['id'])
    if not target:
        # an existing row matched to this live item that nobody gives
        cand = MATCH_BY_LIVE.get(id(l), [])
        if not cand:
            continue
        it = cand[0]
        if A['obtainable'](A['src'](it)) or (it['PackageID'] or '').lower() in SKIP_FIX_PKG:
            continue
        target = it['Id_nb']
    for kind, lst in mons.items():
        for mob in lst:
            ml = mob.lower()
            if ml not in SPAWNED:
                continue
            if kind == 'one_time_drop':
                if (ml, target.lower()) not in otd:
                    otd.add((ml, target.lower()))
                    otd_rows.append({'table': 'LootOTD', 'insert': {'LootOTD_ID': uid('otd', ml, target), 'MobName': MOB_NAME[ml],
                                                                    'ItemTemplateID': target, 'MinLevel': 0,
                                                                    'LastTimeRowUpdated': f'{DATE} 00:00:00'}})
            elif kind == 'normal_drop':
                if target.lower() not in reachable(ml):
                    drop_plan[ml][target] = l['realm']
drop_edits = list(otd_rows)
lt_rows = mx_rows = 0
for mob, items in sorted(drop_plan.items()):
    named = mob_spawns[mob] <= 2
    per_realm = collections.Counter()
    for _, realm in items.items():
        for r in ((1, 2, 3) if not realm else (realm,)):
            per_realm[r] += 1
    n = max(per_realm.values())
    target_p = 0.5 if named else 0.2
    chance = max(1, min(15, round(100 * (1 - (1 - target_p) ** (1 / n)))))
    table = mob
    for iid in sorted(items):
        drop_edits.append({'table': 'LootTemplate', 'insert': {'LootTemplate_ID': uid('lt', table, iid), 'TemplateName': table,
                                                              'ItemTemplateID': iid, 'Chance': chance, 'Count': 1,
                                                              'LastTimeRowUpdated': f'{DATE} 00:00:00'}})
        lt_rows += 1
    rows = mx.get(mob, [])
    if rows and mob not in rows:
        # the loot code reads only the named tables once a monster has MobX rows: link its own table
        drop_edits.append({'table': 'MobXLootTemplate', 'insert': {'MobXLootTemplate_ID': uid('mx', mob, table), 'MobName': mob,
                                                                  'LootTemplateName': table, 'DropCount': 1,
                                                                  'LastTimeRowUpdated': f'{DATE} 00:00:00'}})
        mx_rows += 1

# ---------------- write ----------------


def dump(name, obj):
    with open(os.path.join(HERE, name), 'w', encoding='utf8') as f:
        json.dump(obj, f, indent=1, ensure_ascii=False, default=lambda o: sorted(o) if isinstance(o, set) else str(o))


dump('weapons-1-new-items.edits.json', new_edits)
dump('weapons-2-stat-fixes.edits.json', fix_edits)
dump('weapons-3-models.edits.json', model_edits)
dump('weapons-4-drops.edits.json', drop_edits)
dump('new-items.json', new_report)
dump('stat-fixes.json', fix_report)
dump('store-items.json', {'about': 'weapons whose live source is a store; for the stores agent. New rows are lv<id>; '
                                   '"existing_row" ones exist but no spawned merchant sells them', 'count': len(store_items),
                          'items': store_items})
dump('quest-items.json', {'about': 'weapons whose live source is a quest reward', 'count': len(quest_items), 'items': quest_items})
dump('spells-needed.json', {'about': 'live spell ids the weapon rows reference as 800000 + id (for the spells agent)',
                            'count': len(spells_needed),
                            'spells': {str(800000 + k): sorted(v)[:10] for k, v in sorted(spells_needed.items())}})
dump('unsure.json', {'count': len(unsure), 'items': unsure})
existing_art = collections.defaultdict(list)
for it in ITEMS.values():
    if it['Object_Type'] in A['WEAPON_OT'] | {43, 44} and it['Model']:
        p = art_problem(it['Model'])
        if p:
            existing_art[f"{it['Model']}: {p}"].append(it['Id_nb'])
dump('art.json', {'existing weapon/ammo rows whose Model does not resolve': existing_art,
                  'live models that do not resolve in the 1.130 client': {k: v for k, v in art.items()},
                  'models checked': len(ART_OK or {}),
                  'models with a problem': sorted(k for k, v in (ART_OK or {}).items() if v)})
existing_spells = {r[0] for r in W.execute('SELECT SpellID FROM Spell WHERE SpellID >= 800000')}
summary = {
    'world': WORLD, 'live versions (audit)': A['S']['live_unique_versions'], 'missing (audit rerun)': len(A['missing']),
    'new items': len(new_edits),
    'new items by realm': collections.Counter(r['realm'] for r in new_report),
    'new items by source': collections.Counter(r['source_kind'] for r in new_report),
    'new items skipped': skipped,
    'existing rows fixed': len(fix_edits), 'fixed by field': fixed_fields,
    'rows with a speed fix': len(speed_rows),
    'speed fix deltas (ours - live, s)': collections.Counter(
        round(((r['before']['SPD_ABS'] or 0) - r['after']['SPD_ABS']) / 10, 1) for r in speed_rows).most_common(12),
    'held back': held,
    'model fixes (optional patch)': len(model_edits),
    'drops: LootOTD rows': len(otd_rows), 'drops: LootTemplate rows': lt_rows, 'drops: MobXLootTemplate rows': mx_rows,
    'drops: monsters': len(drop_plan) + len({e['insert']['MobName'].lower() for e in otd_rows}),
    'store items': len(store_items), 'quest items': len(quest_items),
    'spells referenced (800000+id)': len(spells_needed),
    'spells referenced that the world lacks today': sum(1 for k in spells_needed if 800000 + k not in existing_spells),
    'unsure': collections.Counter(re.sub(r'[\d.]+', 'N', u['why'].split(';')[0].split(' (')[0])[:70] for u in unsure),
    'art problems (live models)': len(art),
    'art problems (existing weapon/ammo rows)': sum(len(v) for v in existing_art.values()),
}
dump('summary.json', summary)
print(json.dumps(summary, indent=1, default=str))
