"""Item live pass gap-fill (2026-11-14), weapons: the live weapons/instruments the 2026-11-13 pass left out.

    python -I make_gapfill_weapons_edits.py [world.db] [reference.sqlite3]

Read-only. Defaults: the modern test world and Research\\Reference\\reference.sqlite3. Input: missing-weapons.json beside
this script (live items whose name is on no world ItemTemplate row, after the 15 item patches were applied).
Writes beside this script:

    gapfill-weapons.edits.json         new ItemTemplate rows lv<HeraldId> / lvbd<BuddyId> (+ Spell rows if any can be built)
    gapfill-weapons-report.json        every listed item: created / skipped (and why), notes
    spells-needed-weapons.json         live spell ids the new rows would use, and whether the world has the Spell row

Why these were missed (see README-weapons.md): the weapons audit dropped items whose only live sources are test/GM
stores (TEST_RE), never read DAoC Buddy, and the recheck that produced missing-weapons.json compared exact names
while the audit matches loose names (ToA material prefixes Arcanium/Duskwood/..., plural s).

Logic is copied from ..\\weapons\\make_weapons_edits.py (that folder is not changed or imported, because importing it
would rewrite its outputs): the audit runs in memory against the given world, live type_data/bonuses/abilities become
ItemTemplate columns the same way, donor rows the same way, Object_Type/Item_Type/Hand by the same rules
(Hand 1 = two-handed, 2 = left hand), live speed/DPS, live icon as Model when it resolves in the 1.130 client.
"""
import collections
import contextlib
import io
import json
import os
import re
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
PKG = 'DR live items 2026-11-13 gapfill'
DATE = '2026-11-14'
NS = uuid.UUID('3c1d7a52-8e0b-4f6a-b1d4-6a2e9c0f5b77')

# ---------------- the audit, in memory (current world) ----------------
A = {'__name__': 'weapons_audit_inline'}
with tempfile.TemporaryDirectory() as tmp:
    A['__file__'] = os.path.join(tmp, 'weapons_audit.py')
    sys_argv = sys.argv
    sys.argv = ['weapons_audit.py', WORLD, REF, SRC]
    with contextlib.redirect_stdout(io.StringIO()):
        exec(compile(open(AUDIT, encoding='utf8').read(), AUDIT, 'exec'), A)
    sys.argv = sys_argv

R, W = A['R'], A['W']
ITEMS = A['ITEMS']
RANGED_OT, MELEE_OT, WEAPON_OT = A['RANGED_OT'], A['MELEE_OT'], A['WEAPON_OT']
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
GG_BONUS = collections.defaultdict(list)
GG_BONUS_NAMES = collections.defaultdict(list)
BUDDY_TO_GG = {}          # (type_name, sub_type_name) -> (type, sub_type), learned from DAoC.gg rows
for r in R.execute('SELECT item_id, ordinal, type, sub_type, value, type_name, sub_type_name FROM src_gg_bonuses '
                   'ORDER BY item_id, ordinal'):
    GG_BONUS[r[0]].append({'type': r[2], 'value': int(r[4]) if r[4] == int(r[4]) else r[4], 'id': r[3]})
    GG_BONUS_NAMES[r[0]].append((r[5], r[6], r[4]))
    BUDDY_TO_GG.setdefault((r[5], r[6]), (r[2], r[3]))
LINE_ORDER_CONVERTER = A['bonus_lines']


def unknown_bonuses(bonuses):
    return [BONUS_TYPES.get(str(b['type']), {}).get('name', str(b['type'])) for b in bonuses or []
            if not LINE_ORDER_CONVERTER([b])]


def bonus_columns(lines):
    items = list(lines.items())
    s = {}
    for n in range(1, 11):
        p, v = items[n - 1] if n <= len(items) else (0, 0)
        s[f'Bonus{n}Type'], s[f'Bonus{n}'] = p, v
    s['ExtraBonusType'], s['ExtraBonus'] = 0, 0
    return s, items[10:]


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
            spells.append((sid, 'SpellID' if s['SpellID'] == ours else 'SpellID1'))
        elif mt in (1, 2):
            if pos == 1 and not s['ProcSpellID']:
                s['ProcSpellID'] = ours
            else:
                s['ProcSpellID1'] = ours
            spells.append((sid, 'ProcSpellID' if s['ProcSpellID'] == ours else 'ProcSpellID1'))
        else:
            notes.append(f'live ability {sid} magic type {mt} ("worn"/passive) has no item column; left out')
    return s, notes, spells


def type_cols(l, td):
    ot = l['ot']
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


# ---------------- client art ----------------
sys.path.insert(0, os.path.join(ROOT, 'DevKit'))
ART_OK = {}
from drkit import art as dr_art   # noqa: E402
OBJECTS, CITEMS = dr_art.catalog(CLIENT)


def art_problem(model):
    model = str(model)
    if model in ART_OK:
        return ART_OK[model]
    obj = OBJECTS.get(model)
    if not obj or model == '0':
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


EFFECTS_IN_USE = {r[0] for r in W.execute('SELECT DISTINCT Effect FROM ItemTemplate WHERE Effect > 0 AND Object_Type BETWEEN 1 AND 28')}
TWIN_EFFECT = {}
for t in ('src_eodb_ItemTemplate', 'src_dolpub_itemtemplate'):
    for name, realm, eff, ot in R.execute(f'SELECT Name, Realm, Effect, Object_Type FROM {t} WHERE Effect > 0'):
        TWIN_EFFECT.setdefault((norm(name), int(realm or 0), int(ot or 0)), int(eff))

# ---------------- donors ----------------
SKIP_DONOR_PKG = re.compile(r'champion|atlas|deathknight|bounty|craft130|sovereign|storm|regalia|test', re.I)
ARTIFACT_ITEMS = {(r[0] or '').lower() for r in W.execute('SELECT ItemID FROM ArtifactXItem')}
donors = collections.defaultdict(list)
by_model = collections.defaultdict(list)
for it in ITEMS.values():
    if it['Object_Type'] in WEAPON_OT and it['Model'] and it['Id_nb'].lower() not in ARTIFACT_ITEMS \
            and not CUSTOM_RE.search(it['Name'] or '') and not SKIP_DONOR_PKG.search(it['PackageID'] or ''):
        donors[it['Object_Type']].append(it)
        by_model[it['Model']].append(it)


def donor_for(ot, model, level, realm):
    same = [d for d in by_model.get(model, []) if d['Object_Type'] == ot] or by_model.get(model, [])
    pool = same or donors.get(ot) or []
    if not pool:
        return None
    return min(pool, key=lambda d: (abs((d['Level'] or 0) - level), d['Realm'] not in (0, realm), d['Id_nb']))


# ---------------- live record -> LIVE-shaped dict (the audit's formulas) ----------------
BUDDY_SKILL_OT = {'Sword': 11, 'Composite Bow': 15, 'Hammer': 12, 'Axe': 13, 'Left Axe': 17, 'First Wraps': 27,
                  'Fist Wraps': 27, 'Mauler Staff': 28, 'Celtic Spear': 23, 'Spear': 14, 'Staff': 8, 'Hand to Hand': 25,
                  'Blades': 19, 'Blunt': 20, 'Piercing': 21, 'Large Weaponry': 22, 'Scythe': 26, 'Recurve Bow': 18,
                  'Slash': 3, 'Thrust': 4, 'Crush': 2, 'Two Handed': 6, 'Polearm': 7, 'Flexible': 24, 'Longbow': 9}
DMG_NAME = {'Crush': 1, 'Slash': 2, 'Thrust': 3}
# Buddy-only Starlight weapons: the 1.130 client has the whole family's spirit models (objects.csv 4836-4887); the
# DAoC.gg siblings use 4841-4847 (Mid), 4849-4859 (Hib), 4860-4878 (Alb), 4883/4885 (wraps). Mid sword/bow/hammer/
# axe/great axe/hatchet are the unused 4836-4843 Mid spirit models; Mid wrap is the Lab Midgard mainhand wrap 4887;
# the Mid Mauler Staff uses the Mid staff model like the Alb/Hib Mauler Staffs use their staff; the Arch Hammer (4.2
# speed) uses the hammer model like the Alb Baton / Hib Sap use the mace / club model.
BUDDY_MODEL = {'Woven Starlight Spear': 4852, 'Worked Starlight Sword': 4836, 'Worked Starlight Hunting Bow': 4837,
               'Worked Starlight Hammer': 4838, 'Worked Starlight Axe': 4839, 'Worked Starlight Great Axe': 4840,
               'Worked Starlight Hatchet': 4843, 'Worked Starlight Fist Wrap': 4887,
               'Worked Starlight Mauler Staff': 4847, 'Worked Starlight Arch Hammer': 4838}
REALM_ID = {'Albion': 1, 'Midgard': 2, 'Hibernia': 3, 'All': 0, None: 0}


def herald_l(lid):
    """(l, h, td) for a Herald item, DAoC.gg numbers on top, like the audit's LIVE loop."""
    h = dict(HERALD[lid])
    td = dict(h['type_data'] or {})
    g = GG.get(lid)
    if g:
        if g.get('dps') is not None:
            td['dps'] = g['dps']
        if g.get('speed') is not None:
            td['speed'] = g['speed']
        if g.get('damage_type') and str(g['damage_type']).isdigit():
            td['damage_type'] = int(g['damage_type'])
    h['type_data'] = td
    h['src'] = 'herald'
    ot, two = A['live_type'](td, h['category'], h['realm'])
    return build_l(lid, h['name'], h['realm'], h['category'], td, ot, two, h.get('requirements') or {}, h), h, td


def build_l(lid, name, realm, cat, td, ot, two, req, h):
    lv_req = req.get('level_required')
    dps_lv = int(round((td['dps'] - 1.2) / 0.3)) if td.get('dps') else None
    template = dps_lv is not None and dps_lv < 15 and (lv_req or 0) >= 40
    exp_dps, level = (16.5, 51) if template else (td.get('dps'), dps_lv)
    ub = req.get('usable_by') or []
    realms = {realm} if realm else ({A['CLASS_REALM'].get(c) for c in ub if A['CLASS_REALM'].get(c)} or {1, 2, 3})
    s = h.get('sources') or {}
    return dict(id=lid, name=name, key=norm(name), realm=realm, realms=sorted(realms), cat=cat, ot=ot, two=two,
                dps=exp_dps, speed=td.get('speed'), dmg=td.get('damage_type'), level=level, level_required=lv_req,
                bonus_level=h.get('bonus_level'), artifact=bool(h.get('artifact')), template=template,
                lines=LINE_ORDER_CONVERTER(h['bonuses']) if h.get('bonuses') is not None else None,
                procs=sum(1 for a in h.get('abilities') or [] if a.get('magic_type') in (1, 2)),
                charges=sum(1 for a in h.get('abilities') or [] if a.get('magic_type') in (0, 6, 7)),
                mons=dict(s.get('monsters') or {}), stores=s.get('stores') or [], quests=s.get('quests') or [],
                src=h.get('src'))


def buddy_l(bid):
    """(l, h, td) for a DAoC Buddy-only item; bonuses from the DAoC.gg sibling with the same Buddy bonus list."""
    b = dict(R.execute('SELECT * FROM src_buddy_items WHERE item_id = ?', (bid,)).fetchone())
    p = json.loads(b['payload'])
    ptd = p.get('type_data') or {}
    realm = REALM_ID.get(b['realm'], 0)
    notes = []
    td = {'dps': b['dps'], 'speed': b['speed'], 'damage_type': DMG_NAME.get(b['damage_type']),
          'two_handed': int(ptd.get('two_handed') or 0), 'left_handed': int(ptd.get('left_handed') or 0),
          'base_quality': ptd.get('base_quality') or 100}
    ot = 45 if b['category'] == 'Instrument' else BUDDY_SKILL_OT.get(b['skill_used'])
    if ot == 13 and (b['speed'] or 0) >= 5.5 and not td['two_handed']:
        td['two_handed'] = 1
        notes.append('Buddy says one-handed but 6.0 speed great axe: two-handed')
    two = 1 if (td['two_handed'] or ot in RANGED_OT) else 0
    mine = [(r[0], r[1], r[2]) for r in R.execute('SELECT type_name, sub_type_name, value FROM src_buddy_bonuses '
                                                  'WHERE item_id = ? ORDER BY ordinal', (bid,))]
    # DAoC.gg sibling of the same family whose Buddy record has the same bonus list -> its DAoC.gg bonuses
    fam = ' '.join(b['name'].split()[:2]) + ' %'
    sib = None
    for (sid,) in R.execute("SELECT item_id FROM src_buddy_items WHERE name LIKE ? AND item_id <> ?", (fam, bid)):
        theirs = [(r[0], r[1], r[2]) for r in R.execute('SELECT type_name, sub_type_name, value FROM src_buddy_bonuses '
                                                       'WHERE item_id = ? ORDER BY ordinal', (sid,))]
        gname = R.execute('SELECT name FROM src_buddy_items WHERE item_id = ?', (sid,)).fetchone()[0]
        gid = next((g for g, v in GG.items() if v['name'] == gname), None)
        if gid and sorted(theirs, key=str) == sorted(mine, key=str):
            sib = gid
            break
    if sib:
        bonuses = GG_BONUS[sib]
        notes.append(f'bonuses from DAoC.gg sibling {sib} {GG[sib]["name"]} (same Buddy bonus list)')
    else:
        bonuses, miss = [], []
        for tn, sn, v in mine:
            k = BUDDY_TO_GG.get((tn, sn))
            if k:
                bonuses.append({'type': k[0], 'value': int(v) if v == int(v) else v, 'id': k[1]})
            else:
                miss.append((tn, sn, v))
        notes.append('bonuses from DAoC Buddy (no DAoC.gg sibling with the same list)'
                     + (f'; no property for {miss}' if miss else ''))
    babil = [r[0] for r in R.execute('SELECT spell_text FROM src_buddy_abilities WHERE item_id = ? ORDER BY ordinal', (bid,))]
    if babil:
        notes.append(f'live abilities have no spell id in DAoC Buddy (and the DAoC.gg siblings in the world have none either): '
                     f'{[t[:60] for t in babil]}; left out (0)')
    h = {'id': bid, 'name': b['name'], 'category': 1, 'realm': realm, 'icon': BUDDY_MODEL.get(b['name'], 0),
         'bonuses': bonuses, 'abilities': [], 'type_data': td, 'flags': {},
         'requirements': {'level_required': b['level_required']}, 'bonus_level': b['bonus_level'],
         'sell_value': None, 'use_duration': None, 'src': 'daoc buddy', '_notes': notes,
         'sources': {}}
    return build_l(bid, b['name'], realm, 4 if ot == 45 else 1, td, ot, two, h['requirements'], h), h, td


# ---------------- which listed items are really missing ----------------
LISTED = json.load(open(os.path.join(HERE, 'missing-weapons.json'), encoding='utf8'))
LIVE_IDS = {l['id']: l for l in A['LIVE']}
DUPE_OF = {}
for l in A['LIVE']:
    for d in l.get('dupes', []):
        DUPE_OF[d] = l['id']
MATCHED = collections.defaultdict(list)
for l, it in A['matches']:
    MATCHED[l['id']].append(it)
AUDIT_MISSING = {m['live_id'] for m in A['missing']}
BY_DESC = {}
for it in ITEMS.values():
    m = re.match(r'Live item (\d+) ', it.get('Description') or '')
    if m:
        BY_DESC.setdefault(int(m.group(1)), it['Id_nb'])

new_edits, report, spells_needed = [], [], collections.defaultdict(set)
skipped = collections.Counter()
for x in LISTED:
    lid = x['ref_id']
    rep = {'live_id': lid, 'name': x['name'], 'realm': x['realm'], 'listed_drop_source': x['drop_source']}
    for nid in (f'lv{lid}', f'lvgg{lid}', f'lvbd{lid}'):
        if nid.lower() in ITEMS:
            rep.update(status='skipped', why=f'row {nid} already in the world')
            break
    else:
        if lid in BY_DESC:
            rep.update(status='skipped', why=f'row {BY_DESC[lid]} already made for this live item')
        elif lid in MATCHED or DUPE_OF.get(lid) in MATCHED:
            its = MATCHED.get(lid) or MATCHED[DUPE_OF[lid]]
            rep.update(status='skipped', why='same live item already in the world under a loose-name match '
                       '(ToA material prefix / plural): ' + ', '.join(f'{i["Id_nb"]} "{i["Name"]}"' for i in its[:3])
                       + (f' (live {lid} has the same stats as live {DUPE_OF[lid]})' if lid in DUPE_OF else ''),
                       our_ids=[i['Id_nb'] for i in its])
        elif lid in AUDIT_MISSING:
            rep.update(status='todo', why='audit says missing')
        else:
            rep.update(status='todo', why='left out by the audit (test/GM-store-only source)' if lid in HERALD else
                       'DAoC Buddy only (the audit never read Buddy)')
    if rep['status'] == 'skipped':
        skipped['same live item under a loose-name match (audit match)' if 'loose-name' in rep['why']
                else 'row already in the world'] += 1
        report.append(rep)
        continue

    if lid in HERALD:
        l, h, td = herald_l(lid)
        notes = []
        nid = f'lv{lid}'
    elif lid in GG:
        raise SystemExit(f'{lid}: DAoC.gg-only item not handled here')
    else:
        l, h, td = buddy_l(lid)
        notes = list(h['_notes'])
        nid = f'lvbd{lid}'
    if CUSTOM_RE.search(l['name']):
        rep.update(status='skipped', why='owner custom name (Stormforged/Sovereign/Regalia/blood)')
        skipped['owner custom'] += 1
        report.append(rep)
        continue
    # loose-name + realm check against the current world (the test-store/Buddy items were never matched by the audit)
    cands = [it for it in A['by_key'].get(l['key'], []) if A['realm_ok'](l, it)]
    close = [it for it in cands if A['dist'](l, it) <= 1.0]
    if close:
        rep.update(status='skipped', why='same live item already in the world (loose name, same stats): '
                   + ', '.join(it['Id_nb'] for it in close[:3]), our_ids=[it['Id_nb'] for it in close])
        skipped['same live item under a loose-name match (same stats, checked here)'] += 1
        report.append(rep)
        continue
    if cands:
        notes.append('rows of the same loose name exist with other stats (another live version, kept): '
                     + ', '.join(f'{it["Id_nb"]} ({(it["DPS_AF"] or 0) / 10} DPS, {(it["SPD_ABS"] or 0) / 10}s)' for it in cands[:3]))
    req = h.get('requirements') or {}
    ot, it_type, hand = type_cols(l, td)
    if ot is None:
        rep.update(status='skipped', why=f'live skill {td.get("skill_used")} has no object type')
        skipped['no object type'] += 1
        report.append(rep)
        continue
    level = l['level']
    if not level:
        level = req.get('level_required') or 50
        notes.append(f'level {level} from the level requirement (no DPS)')
    level = max(1, min(51, level))
    model = h.get('icon') or 0
    d = donor_for(ot, model, level, l['realm'] or 1)
    if not d:
        rep.update(status='skipped', why=f'no donor row with Object_Type {ot}')
        skipped['no donor'] += 1
        report.append(rep)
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
            notes.append(f'live DPS 0; standard DPS for level {level} used')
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
        elif ot in RANGED_OT and l['dmg'] in (1, 2, 3):
            s['Type_Damage'] = l['dmg']
    eff = TWIN_EFFECT.get((norm(l['name']), l['realm'] or 0, ot))
    if eff and eff in EFFECTS_IN_USE:
        s['Effect'] = eff
        notes.append(f'weapon glow {eff} from the DOL/EoD twin')
    p = art_problem(model)
    if p:
        alt = d['Model'] if not art_problem(d['Model']) else None
        notes.append(f'live model {model} does not resolve in the 1.130 client ({p}); donor model {alt} used')
        if alt:
            s['Model'] = alt
    for sid, col in sp:
        spells_needed[sid].add((nid, col))
    new_edits.append({'table': 'ItemTemplate', 'copy': d['Id_nb'], 'key': nid, 'set': s})
    rep.update(status='created', Id_nb=nid, level=level, object_type=ot, hand=hand, model=s['Model'], donor=d['Id_nb'],
               live_source=(l['stores'] or l['quests'] or [m for v in l['mons'].values() for m in v])[:3], notes=notes)
    report.append(rep)

# ---------------- item spells ----------------
EXISTING_SPELLS = {r[0] for r in W.execute('SELECT SpellID FROM Spell')}
spell_list, zeroed = {}, []
for sid, uses in sorted(spells_needed.items()):
    ours = 800000 + sid
    have = ours in EXISTING_SPELLS
    rs = R.execute('SELECT name, type FROM ref_spells WHERE spell_id = ?', (sid,)).fetchone()
    spell_list[str(ours)] = {'live_spell_id': sid, 'in_world': have, 'name': rs[0] if rs else None,
                             'items': sorted(u[0] for u in uses)}
    if not have:
        zeroed.append(ours)
ZERO = set(zeroed)
if ZERO:
    charge_pair = {'SpellID': ('Charges', 'MaxCharges'), 'SpellID1': ('Charges1', 'MaxCharges1')}
    for e in new_edits:
        s = e['set']
        for col in ('SpellID', 'SpellID1', 'ProcSpellID', 'ProcSpellID1'):
            if s.get(col) in ZERO:
                for r_ in report:
                    if r_.get('Id_nb') == e['key']:
                        r_['notes'].append(f'{col} {s[col]} has no Spell row in the world (and no live numbers to build one '
                                           f'here); set 0')
                s[col] = 0
                for c in charge_pair.get(col, ()):
                    s[c] = 0
        if not (s.get('SpellID') or s.get('SpellID1')):
            s['CanUseEvery'] = 0


# ---------------- drops (only live monsters we spawn) ----------------
drops = [r for r in report if r['status'] == 'created' and any(m.lower() in A['SPAWNED'] for m in
                                                               (HERALD.get(r['live_id'], {}).get('sources') or {})
                                                               .get('monsters', {}).get('normal_drop', []))]


# ---------------- write ----------------
def dump(name, obj):
    with open(os.path.join(HERE, name), 'w', encoding='utf8') as f:
        json.dump(obj, f, indent=1, ensure_ascii=False, default=lambda o: sorted(o) if isinstance(o, set) else str(o))


dump('gapfill-weapons.edits.json', new_edits)
summary = {
    'world': WORLD, 'listed': len(LISTED),
    'created': sum(1 for r in report if r['status'] == 'created'),
    'created by source': collections.Counter(r['why'] for r in report if r['status'] == 'created'),
    'skipped': skipped,
    'spells referenced': len(spell_list), 'spells zeroed (no Spell row)': len(zeroed),
    'drop rows': 0, 'created items with a spawned live monster': len(drops),
}
dump('gapfill-weapons-report.json', {'summary': summary, 'items': report})
dump('spells-needed-weapons.json', {'about': 'live spell ids the gap-fill weapon rows use as 800000 + id; in_world = the Spell '
                                             'row exists in the current test world. Rows without one are set 0 on the item.',
                                    'spells': spell_list, 'zeroed': zeroed})
print(json.dumps(summary, indent=1, default=str))
