"""Realm dragon loot to live 1.130 (DR-442), 2026-11-16.

    python -I make_dragon_loot_edits.py [world.db] [reference.sqlite3]

Read-only. Writes beside this script:
    dragon-loot-2026-11-16.edits.json    new live-stat ItemTemplate rows + the three rebuilt dragon LootTemplate lists
    dragon-loot-report.json              every live drop: which world row it uses, created or matched, notes

Why: Golestandt, Gjalpinulva and Cuuldurach the Glimmer King had two tiers. The 22% tier pointed at Atlas orb store
rows (PackageID atlas_orbs_item, Atlas-era stats kept on purpose by the 2026-11-13 item pass) and at items that are
not live dragon drops; the live versions sat at 2-3%. On live the dragon itself drops the "dragon / ToA" version of
each item (same Herald id as Xanxicar, Amrateth and the Dragon Scale stores), so that is the target.

What it does:
  * live list = ref_live_item_sources rows whose source is the dragon itself (kind drop).
  * each live item is matched to a world row by name + realm on bonuses and proc count; an exact or near match
    (score <= 1.3) is used as it is.
  * otherwise a new row lv<HeraldId> is made by copying the Atlas orb row (keeps model, object/item type, colour,
    weight, classes) and setting the live bonuses, procs/charges (Spell 800000 + live id, item-live convention),
    DPS/speed or AF/absorb, bonus level and level requirement. The Atlas orb row is not changed.
  * each dragon's LootTemplate list is replaced: every live item at CHANCE %, the trophy row kept as it is.
    DropCount (8) is not changed. The Life Stone first-kill drop (LootOTD) is already there and is not touched.
"""
import contextlib, io, json, os, sys, tempfile, uuid, collections

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, *['..'] * 9))          # ...\DAoC Offline
WORLD = sys.argv[1] if len(sys.argv) > 1 else os.path.join(ROOT, 'Source', 'artifacts', 'modern-client-test', 'runtime',
                                                          'data', 'opendaoc.sqlite3.db')
REF = sys.argv[2] if len(sys.argv) > 2 else os.path.join(ROOT, 'Research', 'Reference', 'reference.sqlite3')
SRC = os.path.join(ROOT, 'Source', '.claude', 'worktrees', 'bot-ai-trips')
AUDIT = os.path.join(ROOT, 'Research', 'Audits', 'Item-Gaps-2026-11-13', 'weapons', 'weapons_audit.py')
CHANCE = 20
PKG = 'DR dragon loot 2026-11-16'
STAMP = '2026-11-16 00:00:00'
NS = uuid.UUID('7d0e5a3c-2f41-4b8e-9c1a-5e6f7a8b9c0d')
uid = lambda *p: str(uuid.uuid5(NS, '|'.join(str(x) for x in p)))
DRAGONS = [('Golestandt', 1), ('Gjalpinulva', 2), ('Cuuldurach the Glimmer King', 3)]
TROPHY = {'gole_trophy', 'gjal_trophy', 'cuul_trophy'}

A = {'__name__': 'weapons_audit_inline'}
with tempfile.TemporaryDirectory() as tmp:
    A['__file__'] = os.path.join(tmp, 'weapons_audit.py')
    argv, sys.argv = sys.argv, ['weapons_audit.py', WORLD, REF, SRC]
    with contextlib.redirect_stdout(io.StringIO()):
        exec(compile(open(AUDIT, encoding='utf8').read(), AUDIT, 'exec'), A)
    sys.argv = argv
R, W, norm, bonus_lines, our_lines = A['R'], A['W'], A['norm'], A['bonus_lines'], A['our_lines']
BONUS_TYPES = A['META']['bonus_types']

ITEMS = [dict(r) for r in W.execute('SELECT * FROM ItemTemplate')]
BYKEY = collections.defaultdict(list)
for it in ITEMS:
    BYKEY[norm(it['Name'])].append(it)
IDS = {it['Id_nb'].lower() for it in ITEMS}
SPELLS = {r[0] for r in W.execute('SELECT SpellID FROM Spell')}


def herald(i):
    r = R.execute('SELECT * FROM src_herald_items WHERE id=?', (i,)).fetchone()
    if not r:
        return None
    h = dict(r)
    for k in ('bonuses', 'abilities', 'type_data', 'requirements'):
        h[k] = json.loads(h[k]) if h[k] else None
    return h


def procs_of(h):
    return sum(1 for a in h['abilities'] or [] if a.get('magic_type') in (1, 2))


def score(h, it):
    lines = bonus_lines(h['bonuses'])
    ol = our_lines(it)
    nd = sum(1 for p in set(ol) | set(lines) if ol.get(p) != lines.get(p))
    op = sum(1 for c in ('ProcSpellID', 'ProcSpellID1') if it[c])
    return nd + 2 * abs(op - procs_of(h)) + (0 if (it['BonusLevel'] or 0) == h.get('bonus_level') else 0.3)


def bonus_columns(lines):
    items = list(lines.items())
    s = {}
    for n in range(1, 11):
        p, v = items[n - 1] if n <= len(items) else (0, 0)
        s[f'Bonus{n}Type'], s[f'Bonus{n}'] = p, v
    extra = items[10:]
    s['ExtraBonusType'], s['ExtraBonus'] = (extra[0] if extra else (0, 0))
    return s, extra[1:]


def ability_columns(abilities, keep):
    s = {'SpellID': 0, 'Charges': 0, 'MaxCharges': 0, 'SpellID1': 0, 'Charges1': 0, 'MaxCharges1': 0,
         'ProcSpellID': 0, 'ProcSpellID1': 0}
    notes = []
    for a in abilities or []:
        sid, pos, mt = a['spell'], a.get('position', 1), a.get('magic_type')
        ours = 800000 + sid
        if ours not in SPELLS:
            notes.append(f'spell {ours} (live {sid}) has no Spell row; left out')
            continue
        if mt in (6, 0):
            c = a.get('max_charges') or 0
            if not c:   # keep the copied row's charge count for the same slot, else the item-live default
                c = (keep.get('MaxCharges') if not s['SpellID'] else keep.get('MaxCharges1')) or 30
            if pos == 1 and not s['SpellID']:
                s.update({'SpellID': ours, 'Charges': c, 'MaxCharges': c})
            else:
                s.update({'SpellID1': ours, 'Charges1': c, 'MaxCharges1': c})
        elif mt in (1, 2):
            if pos == 1 and not s['ProcSpellID']:
                s['ProcSpellID'] = ours
            else:
                s['ProcSpellID1'] = ours
        else:
            notes.append(f'live ability {sid} magic type {mt} has no item column; left out')
    return s, notes


edits, report = [], {}
for mob, realm in DRAGONS:
    rows = R.execute("SELECT DISTINCT item_id, item FROM ref_live_item_sources WHERE source=? AND kind='drop' "
                     'ORDER BY item', (mob,)).fetchall()
    chosen, rep = [], []
    for lid, name in rows:
        h = herald(lid)
        cands = [it for it in BYKEY.get(norm(name), []) if it['Realm'] in (0, realm)]
        if not h:
            rep.append({'live_id': lid, 'name': name, 'result': 'skipped: no Herald row'})
            continue
        unknown = [BONUS_TYPES.get(str(b['type']), {}).get('name', str(b['type'])) for b in h['bonuses'] or []
                   if not bonus_lines([b])]
        best = min(((score(h, it), it) for it in cands), key=lambda x: x[0], default=None)
        new_id = f'lv{lid}'
        if best and best[0] <= 1.3:
            chosen.append(best[1]['Id_nb'])
            rep.append({'live_id': lid, 'name': name, 'result': 'matched', 'Id_nb': best[1]['Id_nb'],
                        'score': best[0], 'package': best[1]['PackageID']})
            continue
        if not best:
            rep.append({'live_id': lid, 'name': name, 'result': 'skipped: no world row to copy'})
            continue
        donor = best[1]
        if new_id.lower() in IDS:
            chosen.append(new_id)
            rep.append({'live_id': lid, 'name': name, 'result': 'exists', 'Id_nb': new_id})
            continue
        bcols, dropped = bonus_columns(bonus_lines(h['bonuses']))
        acols, notes = ability_columns(h['abilities'], donor)
        td, req = h['type_data'] or {}, h['requirements'] or {}
        s = {'Name': donor['Name'], 'Realm': realm, 'BonusLevel': int(h.get('bonus_level') or 0),
             'LevelRequirement': int(req.get('level_required') or 0), 'PackageID': PKG,
             'Description': f'Live item {lid} (herald), dragon drop version', 'LastTimeRowUpdated': STAMP,
             'CanDropAsLoot': 1, 'IsDropable': 1, 'IsTradable': 1, 'IsPickable': 1}
        s.update(bcols); s.update(acols)
        if td.get('dps') is not None and td.get('speed') is not None:
            s['DPS_AF'], s['SPD_ABS'] = int(round(td['dps'] * 10)), int(round(td['speed'] * 10))
            if h['category'] == 1:
                if td.get('damage_type') in (1, 2, 3):
                    s['Type_Damage'] = td['damage_type']
                s['Hand'] = 1 if td.get('two_handed') else (2 if td.get('left_handed') else 0)
        elif td.get('armor_factor') is not None:
            s['DPS_AF'], s['SPD_ABS'] = int(td['armor_factor']), int(td.get('absorption') or 0)
        if td.get('base_quality'):
            s['Quality'] = int(td['base_quality'])
        if dropped:
            notes.append(f'{len(dropped)} bonus line(s) past ExtraBonus left out: {dropped}')
        if unknown:
            notes.append(f'live bonus types with no world property: {unknown}')
        edits.append({'table': 'ItemTemplate', 'copy': donor['Id_nb'], 'key': new_id, 'set': s})
        IDS.add(new_id.lower())
        chosen.append(new_id)
        rep.append({'live_id': lid, 'name': name, 'result': 'created', 'Id_nb': new_id, 'copied_from': donor['Id_nb'],
                    'donor_package': donor['PackageID'], 'donor_score': best[0], 'notes': notes})
    # rebuild the dragon's LootTemplate list
    old = [dict(r) for r in W.execute('SELECT * FROM LootTemplate WHERE TemplateName=?', (mob,))]
    kept = [r for r in old if r['ItemTemplateID'].lower() in TROPHY]
    for r in old:
        if r not in kept:
            edits.append({'table': 'LootTemplate', 'delete': r['LootTemplate_ID']})
    for n, iid in enumerate(dict.fromkeys(chosen)):
        edits.append({'table': 'LootTemplate', 'insert': {
            'LootTemplate_ID': uid(mob, iid), 'TemplateName': mob, 'ItemTemplateID': iid, 'Chance': CHANCE, 'Count': 1,
            'LastTimeRowUpdated': STAMP}})
    report[mob] = {'live_drops': len(rows), 'loot_rows_removed': len(old) - len(kept),
                   'loot_rows_added': len(dict.fromkeys(chosen)), 'kept': [r['ItemTemplateID'] for r in kept],
                   'removed': sorted({r['ItemTemplateID'] for r in old if r not in kept}),
                   'created': sum(1 for x in rep if x['result'] == 'created'),
                   'matched': sum(1 for x in rep if x['result'] == 'matched'),
                   'skipped': [x for x in rep if x['result'].startswith('skipped')], 'items': rep}

json.dump(edits, open(os.path.join(HERE, 'dragon-loot-2026-11-16.edits.json'), 'w', encoding='utf8'), indent=1)
json.dump(report, open(os.path.join(HERE, 'dragon-loot-report.json'), 'w', encoding='utf8'), indent=1, default=str)
for mob, r in report.items():
    print(f"{mob}: live {r['live_drops']}, matched {r['matched']}, created {r['created']}, skipped {len(r['skipped'])}; "
          f"loot rows -{r['loot_rows_removed']} +{r['loot_rows_added']}, kept {r['kept']}")
    for x in r['items']:
        if x.get('notes'):
            print('   ', x['name'], x['notes'])
print(len(edits), 'edits')
