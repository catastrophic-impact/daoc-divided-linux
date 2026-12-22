"""Item live match 2026-11-27: the live 1.130 items the test world still lacks (the audit's 1,267 "missing" records).

    python -I make_missing_items_edits.py [world.db]

Reads only (world and reference are opened mode=ro). Input: the three realm lists
Research\\Audits\\Item-Live-Match-2026-11-27\\<realm>\\missing.json. Writes beside this script:

    missing-items.edits.json    Spell / LineXSpell / SpellXCustomValues inserts, ItemTemplate inserts, LootOTD /
                                LootTemplate / MobXLootTemplate inserts. Nothing changes an existing row.
    report.json                 every audit record: class (create / present / fix-existing / tester / artifact / ...),
                                the world row it was matched to, notes; drops; spells; no-obtain list
    summary.json                counts

Nothing here is new logic for building rows: the 2026-11-13 gap-fill generators are loaded up to their main loop and
their functions are called (..\\..\\item-live-2026-11-13\\gapfill\\make_gapfill_weapons_edits.py for weapons and
instruments, make_gapfill_edits-armor.py for armour, shields and jewelry; both run the 11-13 audits' converters in
memory against the given world). Item spells come from ..\\..\\item-live-2026-11-13\\spells\\make_spells_edits.py,
run into a temp folder; only the inserts the new items need are taken. Drops follow the armour gap-fill's block.

What is new is the classification of each audit record against TODAY's world (see classify_* below and README.md).
"""
import collections
import contextlib
import hashlib
import io
import json
import os
import re
import sqlite3
import sys
import tempfile
import uuid

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, *['..'] * 10))          # ...\DAoC Offline
WORLD = sys.argv[1] if len(sys.argv) > 1 else os.path.join(ROOT, 'Source', 'artifacts', 'modern-client-test', 'runtime',
                                                          'data', 'opendaoc.sqlite3.db')
REF = os.path.join(ROOT, 'Research', 'Reference', 'reference-test.sqlite3')
AUDIT = os.path.join(ROOT, 'Research', 'Audits', 'Item-Live-Match-2026-11-27')
G13 = os.path.abspath(os.path.join(HERE, '..', '..', 'item-live-2026-11-13'))
HDIR = os.path.join(ROOT, 'Research', 'Sources', 'Herald-Item-Database-1.126')
PKG = 'DR live items 2026-11-27 missing'
DATE = '2026-11-27'
NS = uuid.UUID('5e2b9c14-7a3d-4f0e-9b61-2026112700c3')
uid = lambda *p: str(uuid.uuid5(NS, '|'.join(str(x) for x in p)))


def load_prefix(path, marker, fake_name, swaps=()):
    """Run a 11-13 gap-fill generator up to its main loop (functions, converters and the in-memory audit only)."""
    src = open(path, encoding='utf8').read()
    src = src[:src.index(marker)]
    for a, b in swaps:
        assert a in src, a
        src = src.replace(a, b)
    ns = {'__name__': fake_name, '__file__': os.path.join(HERE, fake_name + '.py')}
    argv = sys.argv
    sys.argv = [fake_name, WORLD, REF]
    try:
        with contextlib.redirect_stdout(io.StringIO()):
            exec(compile(src, path, 'exec'), ns)
    finally:
        sys.argv = argv
    return ns


WG = load_prefix(os.path.join(G13, 'gapfill', 'make_gapfill_weapons_edits.py'),
                 '# ---------------- which listed items are really missing', 'gapfill_weapons_prefix')
AG = load_prefix(os.path.join(G13, 'gapfill', 'make_gapfill_edits-armor.py'), '# ---------------- main ----------------',
                 'gapfill_armor_prefix', swaps=[("'Reference', 'reference.sqlite3'", "'Reference', 'reference-test.sqlite3'")])
for ns in (WG, AG):
    ns['PKG'], ns['DATE'] = PKG, DATE
AG['art_problems'] = art_problems = []
A = WG['A']                       # the weapons audit namespace
R = WG['R']
HERALD_W = WG['HERALD']           # weapons + instruments
ALL = AG['ALL']                   # every Herald record (zip)
W = AG['W']
WID = AG['WID']
norm_w, norm_a, squash = A['norm'], AG['norm'], AG['squash']
REALM_ID = {'Albion': 1, 'Midgard': 2, 'Hibernia': 3, 'All': 0, None: 0}
REALM_NAME = {0: 'All', 1: 'Albion', 2: 'Midgard', 3: 'Hibernia'}
TEST_RE = re.compile(r'\btest|tester|\btl\b|tl room|kill me|\bgm\b|debug|placeholder|\bdev\b', re.I)   # armour audit's
CUSTOM_RE = re.compile(r'storm\s*forged|stormforged|sovereign|regalia|tempest orb|blood\s*(weapon|seal)|mithril|'
                       r'bountycraft|fishing', re.I)
CUSTOM_PKG_RE = re.compile(r'deathknight|stormforged|sovereign|regalia|mithril|bountycraft|fishing|horse', re.I)
ARTIFACT_ITEMS = {(r[0] or '').lower() for r in AG['wc'].execute('SELECT ItemID FROM ArtifactXItem')}
REF_ROW = {r['id']: dict(r) for r in R.execute('SELECT id, name, realm, category, drop_source, artifact FROM ref_items')}

BY_DESC = {}
for w in W:
    m = re.match(r'Live item (\d+)\b', w['Description'] or '')
    if m:
        BY_DESC.setdefault(int(m.group(1)), w['Id_nb'])


def source_names(lid):
    """(monsters, stores, quests) of a live item: Herald sources, else the reference drop_source."""
    h = ALL.get(lid)
    if h:
        s = h.get('sources') or {}
        return sorted({m for v in (s.get('monsters') or {}).values() for m in v}), list(s.get('stores') or []), \
            sorted(set(s.get('quests') or []))
    d = (REF_ROW.get(lid) or {}).get('drop_source')
    return ([d] if d else []), [], []


def tester_only(lid):
    mons, stores, quests = source_names(lid)
    names = mons + stores + quests
    return bool(names) and all(TEST_RE.search(n) for n in names)


# ------------------------------------------------------------------ weapons / instruments
def w_same_name_live(l):
    """Other Herald weapon records with the same loose name and a compatible realm."""
    out = []
    for j, h in HERALD_W.items():
        if j != l['id'] and norm_w(h['name']) == l['key'] and (not h['realm'] or not l['realm'] or h['realm'] == l['realm']):
            out.append(j)
    return out


def weapon_row(l, h, td, nid, notes):
    """The 11-13 gap-fill weapon row (its main loop body, unchanged apart from being a function)."""
    req = h.get('requirements') or {}
    ot, it_type, hand = WG['type_cols'](l, td)
    if ot is None:
        return None, f'live skill {td.get("skill_used")} has no object type'
    level = l['level']
    if not level:
        level = req.get('level_required') or 50
        notes.append(f'level {level} from the level requirement (no DPS)')
    level = max(1, min(51, level))
    model = h.get('icon') or 0
    d = WG['donor_for'](ot, model, level, l['realm'] or 1)
    if not d:
        return None, f'no donor row with Object_Type {ot}'
    lines = WG['LINE_ORDER_CONVERTER'](h.get('bonuses'))
    unk = WG['unknown_bonuses'](h.get('bonuses'))
    if unk:
        notes.append(f'live bonuses with no property left out: {unk}')
    bcols, extra = WG['bonus_columns'](lines)
    if extra:
        notes.append(f'more than 10 bonus lines; left out {extra}')
    acols, an, _ = WG['ability_columns'](h.get('abilities'), h.get('use_duration'))
    notes += an
    flags = h.get('flags') or {}
    mons = source_names(l['id'])[0]
    dropped = any(m.lower() in MOB_LEVEL for m in mons)
    s = {'Name': l['name'], 'Realm': l['realm'] or 0, 'Level': level, 'Object_Type': ot, 'Item_Type': it_type, 'Hand': hand,
         'Model': model, 'Quality': int(td.get('base_quality') or 100),
         'Condition': 50000, 'MaxCondition': 50000, 'Durability': 50000, 'MaxDurability': 50000, 'IsNotLosingDur': 0,
         'LevelRequirement': int(req.get('level_required') or 0), 'BonusLevel': int(h.get('bonus_level') or 0),
         'AllowedClasses': ';'.join(str(c) for c in req['usable_by']) if req.get('usable_by') else '0',
         'IsTradable': 0 if flags.get('no_trade') else 1, 'IsDropable': 0 if flags.get('no_drop') else 1,
         'IsIndestructible': 0, 'CanDropAsLoot': 0 if flags.get('no_drop') else 1, 'IsPickable': 1,
         'PackageID': PKG, 'Description': f'Live item {l["id"]} ({h["src"]})', 'TranslationId': '', 'ClassType': '',
         'Emblem': 0, 'Flags': 0, 'Bonus': 0, 'MaxCount': 1, 'PackSize': 1, 'ProcChance': 0,
         'PoisonSpellID': 0, 'PoisonCharges': 0, 'PoisonMaxCharges': 0, 'Effect': 0, 'SalvageYieldID': 0,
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
        if ot in WG['MELEE_OT']:
            if l['dmg'] in (1, 2, 3):
                s['Type_Damage'] = l['dmg']
            elif d['Type_Damage'] not in (1, 2, 3):
                s['Type_Damage'] = A['LIVE_OT_DMG'][ot].most_common(1)[0][0] if A['LIVE_OT_DMG'].get(ot) else 1
                notes.append('no live damage type; most common for the type')
        elif ot in WG['RANGED_OT'] and l['dmg'] in (1, 2, 3):
            s['Type_Damage'] = l['dmg']
    eff = WG['TWIN_EFFECT'].get((norm_w(l['name']), l['realm'] or 0, ot))
    if eff and eff in WG['EFFECTS_IN_USE']:
        s['Effect'] = eff
        notes.append(f'weapon glow {eff} from the DOL/EoD twin')
    p = WG['art_problem'](model)
    if p:
        alt = d['Model'] if not WG['art_problem'](d['Model']) else None
        notes.append(f'live model {model} does not resolve in the 1.130 client ({p}); donor model {alt} used')
        if not alt:
            return None, f'no model resolves in the 1.130 client (live {model}, donor {d["Model"]})'
        s['Model'] = alt
    return {'table': 'ItemTemplate', 'copy': d['Id_nb'], 'key': nid, 'set': s}, None


def classify_weapon(x, lid):
    """-> (class, why, world ids, edit or None, notes, l)"""
    notes = []
    if lid in HERALD_W:
        l, h, td = WG['herald_l'](lid)
        nid = f'lv{lid}'
    else:
        l, h, td = WG['buddy_l'](lid)
        notes += h['_notes']
        nid = f'lvbd{lid}'
        if not h.get('bonuses') and not td.get('dps'):
            return 'no data', 'DAoC Buddy-only record with no DPS and no bonus lines: nothing to build from', [], None, notes, l
        if not h.get('icon'):
            # Buddy has no model: the look of the same-named row of another realm (the DAoC.gg sibling made on 11-13)
            sib = sorted((it for it in A['by_key'].get(l['key'], []) if it['Model'] and not WG['art_problem'](it['Model'])),
                         key=lambda it: (it['Object_Type'] != l['ot'], it['Id_nb']))
            if sib:
                h['icon'] = sib[0]['Model']
                notes.append(f'DAoC Buddy has no model: model {sib[0]["Model"]} of the same-named row {sib[0]["Id_nb"]} used')
    cands = [it for it in A['by_key'].get(l['key'], []) if A['realm_ok'](l, it)]
    same_name_any = A['by_key'].get(l['key'], [])
    if same_name_any and all(CUSTOM_PKG_RE.search(it['PackageID'] or '') for it in same_name_any):
        return 'custom', ('our rows of this name are owner custom content (' + ', '.join(sorted({it['PackageID'] for it in same_name_any}))
                          + '): left alone'), [it['Id_nb'] for it in same_name_any[:4]], None, notes, l
    if (td.get('dps') or 0) > 17 or 0 < (td.get('speed') or 0) < 1:
        why = f'live record has garbled numbers on every source ({td.get("dps")} DPS, {td.get("speed")} s)'
        if cands:
            return 'present', why + f'; the world row {cands[0]["Id_nb"]} "{cands[0]["Name"]}" is this item',                 [it['Id_nb'] for it in cands], None, notes, l
        return 'not built', why, [], None, notes, l
    ds = sorted(((A['dist'](l, it), it) for it in cands), key=lambda p: (p[0], p[1]['Id_nb']))
    close = [(d, it) for d, it in ds if d <= 1.0]
    if close:
        d, it = close[0]
        why = f'same live item already in the world: {it["Id_nb"]} "{it["Name"]}" (same name, distance {d:.1f} of the 11-13 audit measure)'
        return ('present' if d == 0 else 'present, differs a little'), why, [i['Id_nb'] for _, i in close], None, notes, l
    others = None
    for d, it in ds:
        same_level = (l['dps'] is not None and abs((it['DPS_AF'] or 0) - l['dps'] * 10) <= 3) or             (l['ot'] == 45 and it['Object_Type'] == 45)
        if not same_level:
            continue
        if others is None:
            others = [WG['herald_l'](j)[0] for j in w_same_name_live(l)]
        if any(A['dist'](o, it) < d and A['dist'](o, it) <= 1.0 for o in others):
            continue                      # that row stands for another live record of the name
        return 'fix existing', (f'{it["Id_nb"]} "{it["Name"]}" ({it["PackageID"] or "no package"}) is this item at the same level '
                                f'({(it["DPS_AF"] or 0) / 10} DPS) with other stats and stands for no other live record: '
                                f'fix that row, do not add a second one'), [it['Id_nb']], None, notes, l
    if cands:
        notes.append('rows of the same name exist with other stats (other live versions, kept): '
                     + ', '.join(f'{it["Id_nb"]} ({(it["DPS_AF"] or 0) / 10} DPS, lv {it["Level"]})' for _, it in ds[:4]))
    edit, err = weapon_row(l, h, td, nid, notes)
    if not edit:
        return 'not built', err, [], None, notes, l
    return ('create, other version' if cands else 'create'), '', [i['Id_nb'] for _, i in ds[:4]], edit, notes, l


# ------------------------------------------------------------------ armour / shields / jewelry
A_BY_NAME = collections.defaultdict(list)
for i in ALL.values():
    A_BY_NAME[squash(i['name'])].append(i['id'])
_live_cache = {}


def a_live(lid):
    if lid not in _live_cache:
        _live_cache[lid] = AG['live'](ALL[lid])
    return _live_cache[lid]


def a_lines(i):
    return collections.Counter({p: v for p, v in AG['bonus_lines'](i)[0].items() if v})


def classify_armor(x, lid):
    i0 = ALL[lid]
    i, notes = a_live(lid)
    notes = list(notes)
    nid = f'lv{lid}'
    same = AG['same_in_world'](i)
    if same:
        cls = 'fix existing' if 'bonus lines differ' in same[1] else 'present'
        return cls, same[1] + f' ({same[0]})', [same[0]], None, notes, i
    ot, it, _ = AG['types_of'](i)
    if ot is None or it is None:
        return 'not built', f'no Object_Type/Item_Type (category {i["category"]}, slot {i.get("slot")})', [], None, notes, i
    kind = AG['kind_of'](i)
    st = AG['stat_cols'](i)
    want = a_lines(i)
    sq = squash(i['name'])
    rows = [w for w in W if squash(w['Name']) == sq and AG['realm_ok'](i['realm'], w['Realm'])
            and (w['Item_Type'] == it if kind != 'jewelry' else w['Object_Type'] == 41)
            and (kind not in ('armor', 'shield') or w['Object_Type'] in (AG['live_ots'](i) or {ot}))]
    if rows and all(CUSTOM_PKG_RE.search(w['PackageID'] or '') for w in rows):
        return 'custom', 'our rows of this name are owner custom content: left alone', [w['Id_nb'] for w in rows[:4]], None, notes, i
    others = [j for j in A_BY_NAME[sq] if j != lid and ALL[j]['realm'] in (0, i['realm']) or (j != lid and i['realm'] == 0)]
    for w in rows:
        if kind != 'jewelry' and abs((w['DPS_AF'] or 0) - st['DPS_AF']) > 2:
            continue
        wl = AG['w_lines'](w)
        if kind == 'jewelry' and w['Item_Type'] != it:
            if wl == want and want and {w['Item_Type'], it} in ({35, 36}, {33, 34}):
                return 'present', (f'same name and same live bonus lines: {w["Id_nb"]} "{w["Name"]}" (the other ring / bracer '
                                   f'slot id, the same slot in play)'), [w['Id_nb']], None, notes, i
            if wl == want and want:
                return 'fix existing', (f'{w["Id_nb"]} "{w["Name"]}" ({w["PackageID"] or "no package"}) is this item (same bonus lines) '
                                        f'in another slot: Item_Type {w["Item_Type"]}, live slot is {it}. Fix the slot, do not add '
                                        f'a second row'), [w['Id_nb']], None, notes, i
            if abs((w['Level'] or 0) - st['Level']) > 5:
                continue
        elif kind == 'jewelry' and abs((w['Level'] or 0) - st['Level']) > 5 and wl != want:
            continue
        if any(a_lines(a_live(j)[0]) == wl for j in others):
            continue                      # stands for another live record of the name
        return 'fix existing', (f'{w["Id_nb"]} "{w["Name"]}" ({w["PackageID"] or "no package"}) is this item at the same level '
                                f'(AF/DPS {w["DPS_AF"]}) with other bonus lines and stands for no other live record: '
                                f'fix that row, do not add a second one'), [w['Id_nb']], None, notes, i
    row, rnotes = AG['new_row'](i, nid)
    notes += rnotes
    if row is None:
        return 'not built', '; '.join(rnotes), [], None, notes, i
    if kind in ('armor', 'worn other') and not AG['model_check'](row['Model'], it)[1]:
        alt = next((w['Model'] for w in W if squash(w['Name']) == sq and w['Item_Type'] == it and w['Model'] != row['Model']
                    and AG['model_check'](w['Model'], it)[0]), None)
        if alt:
            notes.append(f'model {alt} "{AG["client"](alt)["name"]}" of our same-named row used instead of the live icon')
            row['Model'] = alt
    if AG['same_name_other']:
        notes.append(f'rows with the same name but other stats (other live versions, kept): {AG["same_name_other"][:5]}')
    if kind != 'jewelry' and not AG['client'](row['Model']):
        return 'not built', f'no model resolves in the 1.130 client (live {i.get("icon")})', [], None, notes, i
    return ('create, other version' if rows or AG['same_name_other'] else 'create'), '', [w['Id_nb'] for w in rows[:4]], \
        {'table': 'ItemTemplate', 'insert': row}, notes, i


# ------------------------------------------------------------------ world loot
MOB_LEVEL, MOB_SPAWNS, MOB_NAME, MOB_MIN = collections.defaultdict(int), collections.Counter(), {}, {}
for r in AG['wc'].execute('SELECT Name, Level FROM Mob WHERE Realm = 0'):
    n = (r['Name'] or '').lower()
    MOB_LEVEL[n] = max(MOB_LEVEL[n], r['Level'] or 0)
    MOB_SPAWNS[n] += 1
    if r['Level']:
        MOB_MIN[n] = min(MOB_MIN.get(n, 999), r['Level'])
    MOB_NAME.setdefault(n, r['Name'])

# ------------------------------------------------------------------ main
listed = []
for realm in ('albion', 'midgard', 'hibernia'):
    for x in json.load(open(os.path.join(AUDIT, realm, 'missing.json'), encoding='utf8')):
        x['slice'] = realm
        listed.append(x)

report, item_edits, created = [], [], {}
sig_seen = {}


def row_of(edit):
    return edit.get('insert') or edit['set']


def sig_of(edit):
    r = row_of(edit)
    keys = ['Name', 'Realm', 'Object_Type', 'Item_Type', 'DPS_AF', 'SPD_ABS', 'SpellID', 'SpellID1', 'ProcSpellID',
            'ProcSpellID1', 'AllowedClasses'] + [f'Bonus{n}{t}' for n in range(1, 11) for t in ('Type', '')]
    return tuple(r.get(k) for k in keys)


for x in sorted(listed, key=lambda x: x['live_id']):
    lid = x['live_id']
    mons, stores, quests = source_names(lid)
    rec = {'live_id': lid, 'name': x['name'], 'realm': x['realm'], 'category': x['category'], 'slice': x['slice'],
           'audit_note': x.get('note') or x.get('kind'), 'live_monsters': mons, 'live_stores': stores, 'live_quests': quests}
    ref = REF_ROW.get(lid) or {}
    h = ALL.get(lid)
    have = next((n for n in (f'lv{lid}', f'lvgg{lid}', f'lvbd{lid}') if n in WID), None) or BY_DESC.get(lid)
    edit, notes, world, why, live = None, [], [], '', None
    if x.get('artifact') or ref.get('artifact') or (h or {}).get('artifact'):
        cls, why = 'artifact', 'live artifact: ours are the owner\'s own design, out of scope'
    elif CUSTOM_RE.search(x['name']):
        cls, why = 'custom', 'owner custom content name'
    elif have:
        cls, why, world = 'present', f'row {have} already made for this live id', [have]
    elif tester_only(lid) or x.get('test_or_gm_source'):
        cls, why = 'tester / GM store', 'only live sources are tester / "Kill Me" GM stores: ' + ', '.join((mons + stores + quests)[:3])
    elif h is None and x['category'] not in ('Weapon', 'Instrument'):
        cls, why = 'no data', f'no Herald record (sources {x["sources"]}): DAoC.gg / Buddy alone give no type data to build from'
    else:
        try:
            if x['category'] in ('Weapon', 'Instrument') and (lid in HERALD_W or h is None):
                cls, why, world, edit, notes, live = classify_weapon(x, lid)
            else:
                cls, why, world, edit, notes, live = classify_armor(x, lid)
        except Exception as e:      # one odd record must not stop the run; it is reported
            cls, why = 'not built', f'generator error: {type(e).__name__}: {e}'
    if edit:
        s = sig_of(edit)
        if s in sig_seen:
            cls, why, world, edit = 'duplicate live record', (f'identical in every column to live id {sig_seen[s]} created here '
                                                              f'(live lists the item twice)'), [f'lv{sig_seen[s]}'], None
        else:
            sig_seen[s] = lid
    rec.update({'class': cls, 'why': why, 'world_rows': world, 'notes': notes})
    if edit:
        r = row_of(edit)
        nid = edit.get('key') or r['Id_nb']
        rec.update(Id_nb=nid, Level=r['Level'], Object_Type=r['Object_Type'], Item_Type=r['Item_Type'], DPS_AF=r.get('DPS_AF'),
                   SPD_ABS=r.get('SPD_ABS'), Model=r['Model'], donor=edit.get('copy'))
        item_edits.append(edit)
        created[lid] = (nid, edit, rec)
    report.append(rec)

# ------------------------------------------------------------------ item spells (the 11-13 spells generator)
existing_spells = {r[0] for r in AG['wc'].execute('SELECT SpellID FROM Spell')}
SPELL_COLS = ('SpellID', 'SpellID1', 'ProcSpellID', 'ProcSpellID1')
needed = collections.defaultdict(list)
for lid, (nid, edit, rec) in created.items():
    for c in SPELL_COLS:
        v = row_of(edit).get(c)
        if v:
            needed[v].append(nid)
missing_spells = sorted(s for s in needed if s not in existing_spells)
spell_edits, spells_built, spells_not_built = [], {}, {}
if missing_spells:
    sys.path.insert(0, os.path.join(G13, 'spells'))
    import make_spells_edits as SP   # noqa: E402
    with tempfile.TemporaryDirectory(prefix='dr-missing-items-spells-') as tmp:
        with contextlib.redirect_stdout(io.StringIO()):
            SP.main(WORLD, REF, os.path.join(HDIR, 'daoc_item_database_combined.zip'), tmp,
                    os.path.join(HDIR, 'online-herald-bountycraft-2026-11-08.json'))
        sp_edits = json.load(open(os.path.join(tmp, 'spells.edits.json'), encoding='utf8'))
        sp_needed = json.load(open(os.path.join(tmp, 'needed-by-items.json'), encoding='utf8'))
    inserts = {e['insert']['SpellID']: e for e in sp_edits if e['table'] == 'Spell' and 'insert' in e}
    subs = collections.defaultdict(list)
    for e in sp_edits:
        if e['table'] == 'SpellXCustomValues' and 'insert' in e and e['insert'].get('KeyName') == 'MultipleSubSpells':
            subs[e['insert']['SpellID']].append(int(e['insert']['Value']))
    take, todo = set(), [s for s in missing_spells if s in inserts]
    while todo:
        s = todo.pop()
        if s in take:
            continue
        take.add(s)
        nxt = subs.get(s, []) + ([inserts[s]['insert'].get('SubSpellID')] if inserts[s]['insert'].get('SubSpellID') else [])
        for n in nxt:
            if n in inserts:
                todo.append(n)
            elif n not in existing_spells:
                take.discard(s)          # a sub spell that cannot be built: do not ship half a spell
    next_param = (AG['wc'].execute('SELECT max(CustomParamID) FROM SpellXCustomValues').fetchone()[0] or 0) + 1
    for e in sp_edits:
        if 'insert' not in e or e['insert'].get('SpellID') not in take:
            continue
        if e['table'] in ('Spell', 'LineXSpell', 'SpellXCustomValues'):
            e = json.loads(json.dumps(e))
            if e['table'] == 'Spell':
                e['insert']['PackageID'] = PKG
                e['insert']['LastTimeRowUpdated'] = f'{DATE} 00:00:00'
            if e['table'] == 'SpellXCustomValues':
                e['insert']['CustomParamID'] = next_param
                next_param += 1
            spell_edits.append(e)
    for s in missing_spells:
        info = sp_needed.get(str(s), {})
        if s in take:
            ins = inserts[s]['insert']
            spells_built[s] = {'name': ins['Name'], 'type': ins['Type'], 'value': ins['Value'], 'damage': ins['Damage'],
                               'duration': ins['Duration'], 'items': needed[s]}
        else:
            spells_not_built[s] = {'name': info.get('name'), 'why': info.get('why') or info.get('status') or 'the 11-13 spells generator has no rule for it',
                                   'items': needed[s]}
zeroed = []
for lid, (nid, edit, rec) in created.items():
    r = row_of(edit)
    for c, pair in (('SpellID', ('Charges', 'MaxCharges')), ('SpellID1', ('Charges1', 'MaxCharges1')), ('ProcSpellID', ()),
                    ('ProcSpellID1', ())):
        if r.get(c) in spells_not_built:
            zeroed.append({'Id_nb': nid, 'name': r['Name'], 'column': c, 'spell': r[c], 'live_name': spells_not_built[r[c]]['name']})
            rec['notes'].append(f'{c} {r[c]} has no Spell row and could not be built; set 0')
            r[c] = 0
            for p in pair:
                r[p] = 0
    if not (r.get('SpellID') or r.get('SpellID1')):
        r['CanUseEvery'] = 0

# ------------------------------------------------------------------ drops on monsters we spawn (armour gap-fill block)
wc = AG['wc']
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


drop_edits, plan, held_drops, no_obtain = [], collections.defaultdict(dict), [], []
otd_rows = 0
for lid, (nid, edit, rec) in sorted(created.items()):
    r = row_of(edit)
    h = ALL.get(lid) or {}
    kinds = (h.get('sources') or {}).get('monsters') or {}
    have_any = False
    for kind in ('normal_drop', 'one_time_drop'):
        for m in sorted(set(kinds.get(kind, ()))):
            mob = m.lower()
            if mob not in MOB_LEVEL or TEST_RE.search(m):
                continue
            # loot tables go by monster name: a name that also has spawns far below the item (generic "goblin",
            # "cave bear") would hand a level 35 piece to level 5 players. Level 0 spawns take their level from the
            # NPC template (unknown here) and are let through.
            if 0 < MOB_MIN.get(mob, 0) < r['Level'] - 15:
                held_drops.append({'Id_nb': nid, 'name': r['Name'], 'item_level': r['Level'], 'monster': m,
                                   'our_monster_levels': f'{MOB_MIN[mob]}-{MOB_LEVEL[mob]}', 'spawns': MOB_SPAWNS[mob],
                                   'why': 'our spawns of that name start 15+ levels below the item: drop not added'})
                continue
            have_any = True
            if kind == 'one_time_drop':
                if (mob, nid.lower()) not in otd_have:
                    otd_have.add((mob, nid.lower()))
                    drop_edits.append({'table': 'LootOTD', 'insert': {'LootOTD_ID': uid('otd', mob, nid), 'MobName': MOB_NAME[mob],
                                                                     'ItemTemplateID': nid, 'MinLevel': 0,
                                                                     'LastTimeRowUpdated': f'{DATE} 00:00:00'}})
                    otd_rows += 1
            elif nid.lower() not in reachable(mob):
                plan[mob][nid.lower()] = (nid, r['Realm'])
    rec['obtain'] = 'drop added' if have_any else 'none'
    if have_any:
        r['CanDropAsLoot'] = 1 if r.get('IsDropable', 1) else r.get('CanDropAsLoot', 0)
    if not have_any:
        mons, stores, quests = source_names(lid)
        no_obtain.append({'Id_nb': nid, 'name': r['Name'], 'realm': REALM_NAME[r['Realm']],
                          'live_monsters_not_spawned': mons, 'live_stores': stores, 'live_quests': quests})

groups = collections.defaultdict(list)
for mob, items in plan.items():
    groups[(tuple(sorted(items)), MOB_SPAWNS[mob] <= 2)].append(mob)
lt_rows = mx_rows = 0
keep_rows = []
for (key, named), mobs in sorted(groups.items(), key=lambda kv: sorted(kv[1])):
    mobs = sorted(mobs)
    items = plan[mobs[0]]
    per_realm = collections.Counter()
    for wid in key:
        for rr in ((1, 2, 3) if items[wid][1] == 0 else (items[wid][1],)):
            per_realm[rr] += 1
    n = max(per_realm.values())
    target = 0.5 if named else 0.2
    chance = max(1, min(15, round(100 * (1 - (1 - target) ** (1 / n)))))
    table = 'official drops 2026-11-27 missing ' + hashlib.sha1('|'.join(key).encode()).hexdigest()[:10] + (' named' if named else '')
    for wid in key:
        drop_edits.append({'table': 'LootTemplate', 'insert': {'LootTemplate_ID': uid('lt', table, wid), 'TemplateName': table,
                                                              'ItemTemplateID': items[wid][0], 'Chance': chance, 'Count': 1,
                                                              'LastTimeRowUpdated': f'{DATE} 00:00:00'}})
        lt_rows += 1
    for mob in mobs:
        if not mx.get(mob) and mob in lt:
            # its own table was read without a MobX row; once it has one only named tables are read: keep it
            drop_edits.append({'table': 'MobXLootTemplate', 'insert': {'MobXLootTemplate_ID': uid('mx-keep', mob),
                                                                      'MobName': MOB_NAME[mob], 'LootTemplateName': MOB_NAME[mob],
                                                                      'DropCount': 1, 'LastTimeRowUpdated': f'{DATE} 00:00:00'}})
            mx[mob].append(mob)
            keep_rows.append(mob)
            mx_rows += 1
        drop_edits.append({'table': 'MobXLootTemplate', 'insert': {'MobXLootTemplate_ID': uid('mx', mob, table),
                                                                  'MobName': MOB_NAME[mob], 'LootTemplateName': table,
                                                                  'DropCount': 1, 'LastTimeRowUpdated': f'{DATE} 00:00:00'}})
        mx[mob].append(table)
        mx_rows += 1

# ------------------------------------------------------------------ outputs
order = {'Spell': 0, 'LineXSpell': 1, 'SpellXCustomValues': 2, 'ItemTemplate': 3, 'LootOTD': 4, 'LootTemplate': 5,
         'MobXLootTemplate': 6}
edits = sorted(spell_edits + item_edits + drop_edits, key=lambda e: order[e['table']])


def dump(name, obj):
    with open(os.path.join(HERE, name), 'w', encoding='utf8') as f:
        json.dump(obj, f, indent=1, ensure_ascii=False, default=lambda o: sorted(o) if isinstance(o, set) else str(o))


def kind_name(rec):
    return rec['category']


is_created = lambda r: r['class'].startswith('create')
summary = {
    'world': WORLD, 'reference': REF, 'listed': len(listed),
    'by class': dict(collections.Counter(r['class'] for r in report).most_common()),
    'by class and slice': {s: dict(collections.Counter(r['class'] for r in report if r['slice'] == s).most_common())
                           for s in ('albion', 'midgard', 'hibernia')},
    'created': sum(1 for r in report if is_created(r)),
    'created by item realm': dict(collections.Counter(r['realm'] for r in report if is_created(r))),
    'created by category': dict(collections.Counter(r['category'] for r in report if is_created(r))),
    'created by id kind': dict(collections.Counter(re.match(r'[a-z]+', r['Id_nb']).group(0) for r in report if is_created(r))),
    'created with a drop added': sum(1 for r in report if r.get('obtain') == 'drop added'),
    'created with no obtain path': len(no_obtain),
    'drops': {'LootTemplate rows': lt_rows, 'MobXLootTemplate rows': mx_rows, 'own-table keep rows': len(keep_rows),
              'LootOTD rows': otd_rows, 'monsters getting drops': len(plan), 'drops held (monster name also spawns far below the item level)': len(held_drops)},
    'spells referenced by new items': len(needed), 'spells already in the world': sum(1 for s in needed if s in existing_spells),
    'spells built here': len(spells_built), 'spell rows incl. sub spells': sum(1 for e in spell_edits if e['table'] == 'Spell'),
    'spells not built': len(spells_not_built), 'item spell columns set 0': len(zeroed),
    'art problems (live model replaced or kept with a note)': len(art_problems),
    'edits': len(edits), 'edits by table': dict(collections.Counter(e['table'] for e in edits)),
}
dump('missing-items.edits.json', edits)
dump('report.json', {'summary': summary, 'items': report, 'no_obtain_path': no_obtain, 'drops_held': held_drops,
                     'spells_built': spells_built, 'spells_not_built': spells_not_built, 'spell_columns_zeroed': zeroed,
                     'art_problems': art_problems,
                     'for_the_coordinator': [r for r in report if r['class'] in ('fix existing', 'present, differs a little')]})
dump('summary.json', summary)
print(json.dumps(summary, indent=1, default=str))
