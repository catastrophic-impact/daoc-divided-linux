r"""Second round of the 2026-11-27 item match audit: bring existing rows to live where the owner said "match live".

Writes four edits files, one undo each:
  1-champion-weapons.edits.json   DR_ChampionWeapons: LevelRequirement and BonusLevel from live (class locks kept)
  2-tradeable.edits.json          old rows marked no-trade where the official record has no no-trade flag
  3-atlas-orb-sets.edits.json     atlas_orbs_item rows: live stat set (bonuses, procs, charges, level requirement...)
  4-old-versions.edits.json       pre-revamp rows of an item live has in ONE version: live stat set

"Stat set" = what the 2026-11-13 imports wrote for a new live item (herald_items.item_set + level, DPS/AF,
speed/absorb, quality, level requirement). Name, model, realm, weapon skill / armor class, slot, hand, price, class
list and damage type stay as they are.

Kept out so the result makes sense (all listed in report.json):
  - rows standing for more than one live item, or matched to "the closest of several live versions"
  - names live has in more than one version (ours may be the other one)
  - rows whose weapon skill / armor class differs from the live record (not the same kind of item)
  - items whose live version would be 10+ levels above every monster that drops the row here
  - rows where live's base numbers are more than 3 levels below ours (ToA template records, other versions)
  - artifacts, Bountycraft, Mithril store, fishing, mythirians, crafted rows, the lv* imports
  - a live proc / use spell with no Spell row yet: the row keeps its current spell in that slot

    python -I make_match_live_edits.py
"""
import collections
import json
import os
import sqlite3
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.dirname(os.path.dirname(HERE)))
from herald_items import Herald, official_type  # noqa: E402

ROOT = HERE
while not (os.path.isdir(os.path.join(ROOT, 'Research')) and os.path.isdir(os.path.join(ROOT, 'DevKit'))):
    ROOT = os.path.dirname(ROOT)
AUDIT = os.path.join(ROOT, 'Research', 'Audits', 'Item-Live-Match-2026-11-27')
WORLD = os.path.join(ROOT, 'Source', 'artifacts', 'modern-client-test', 'runtime', 'data', 'opendaoc.sqlite3.db')
REF = os.path.join(ROOT, 'Research', 'Reference', 'reference-test.sqlite3')
ZIP = os.path.join(ROOT, 'Research', 'Sources', 'Herald-Item-Database-1.126', 'daoc_item_database_combined.zip')

CUSTOM_PACKAGES = {'OfflineBountycraft', 'DR Mithril store 2026-11-14', 'OfflineFishing', 'Mythirians',
                   'OfflineCraft130', 'CraftPass20261117', 'OfflineTailoring1130', 'BuffTokens', 'PlayerHousing'}
BONUS_COLS = [(f'Bonus{n}Type', f'Bonus{n}') for n in range(1, 11)] + [('ExtraBonusType', 'ExtraBonus')]
WORN = (13, 17, 19)


def ro(path):
    return sqlite3.connect('file:' + path.replace('\\', '/') + '?mode=ro', uri=True)


def norm(name):
    return ''.join(ch for ch in (name or '').lower() if ch.isalnum())


def main():
    merged = json.load(open(os.path.join(AUDIT, 'merged.json'), encoding='utf-8'))
    world = ro(WORLD)
    world.row_factory = sqlite3.Row
    rows = {r['Id_nb']: r for r in world.execute('select * from ItemTemplate')}
    by_lower = {k.lower(): k for k in rows}
    spell_ids = {r[0] for r in world.execute('select SpellID from Spell')}
    artifact_items = {r[0].lower() for r in world.execute('select ItemID from ArtifactXItem')}

    # monsters that drop each item here (MobXLootTemplate -> LootTemplate, names compared without case, plus the
    # monster's own-name table the server falls back to)
    mob_level = collections.defaultdict(int)
    for n, lv in world.execute('select Name, max(Level) from Mob group by lower(Name)'):
        mob_level[(n or '').lower()] = lv or 0
    table_mobs = collections.defaultdict(set)
    for mob, table in world.execute('select MobName, LootTemplateName from MobXLootTemplate'):
        table_mobs[(table or '').lower()].add((mob or '').lower())
    for n in mob_level:
        table_mobs[n].add(n)
    dropper_level = collections.defaultdict(list)
    for table, item in world.execute('select TemplateName, ItemTemplateID from LootTemplate'):
        for mob in table_mobs.get((table or '').lower(), ()):
            if mob in mob_level:
                dropper_level[(item or '').lower()].append(mob_level[mob])

    ref = ro(REF)
    gg = {r[0]: (r[1], r[2]) for r in ref.execute('select id, dps, speed from src_gg_items')}
    versions = collections.Counter()
    for name, realm, art in ref.execute('select name, realm, artifact from ref_items'):
        if not art:
            versions[(norm(name), realm)] += 1
    live_realm = {r[0]: r[1] for r in ref.execute('select id, realm from ref_items')}

    h = Herald(ZIP)
    official = {i['id']: i for i in h.items}

    # one entry per world row: live ids, slices, groups, labels
    info = collections.defaultdict(lambda: {'live': set(), 'groups': set(), 'closest': False, 'old': False,
                                            'dps_major': False, 'bonus_major': False, 'tradable_fix': False})
    for r in merged:
        p = info[str(r['our_id']).lower()]
        p['live'].add(r['live_id'])
        p['closest'] |= 'closest' in str(r['matched_by'])
        rc = str(r['root_cause'])
        p['old'] |= rc == 'R01' or rc.startswith('E.')
        if r['severity'] == 'major':
            p['dps_major'] |= r['group'] == 'DPS / AF'
            p['bonus_major'] |= r['group'] == 'bonus lines'
        p['tradable_fix'] |= r['group'] == 'IsTradable' and r['fix'].get('IsTradable') == 1

    out = {k: [] for k in ('1-champion-weapons', '2-tradeable', '3-atlas-orb-sets', '4-old-versions')}
    skipped = {k: collections.Counter() for k in out}
    samples = {k: [] for k in out}
    left_out = {k: [] for k in out}

    by_name = collections.defaultdict(list)
    for i in h.items:
        by_name[(norm(i['name']), live_realm.get(i['id']))].append(i)

    def resolve(key, part):
        """(Id_nb, row, [every official version of the live item(s) this row stands for]) or None."""
        id_nb = by_lower.get(key)
        p = info[key]
        if id_nb is None:
            reason = 'row not in the test world now'
        elif key in artifact_items:
            reason = 'artifact row'
        elif not any(l in official for l in p['live']):
            reason = 'no official Herald record'
        else:
            items = {}
            for l in p['live']:
                if l in official:
                    for i in by_name[(norm(official[l]['name']), live_realm.get(l))]:
                        items[i['id']] = i
            return id_nb, rows[id_nb], [items[k] for k in sorted(items)]
        skipped[part][reason] += 1
        return None

    def agreed(part, values):
        """The one value every live version gives, or None (counted)."""
        values = [v for v in values]
        if any(v is None for v in values):
            return None
        first = json.dumps(values[0], sort_keys=True)
        if all(json.dumps(v, sort_keys=True) == first for v in values[1:]):
            return values[0]
        skipped[part]['live versions of this item differ (ours may be any of them)'] += 1
        return None

    def emit(part, id_nb, row, change, live_id):
        change = {c: v for c, v in change.items() if row[c] != v}
        if not change:
            skipped[part]['already matches'] += 1
            return
        out[part].append({'table': 'ItemTemplate', 'key': id_nb, 'set': change})
        if len(samples[part]) < 12:
            samples[part].append({'Id_nb': id_nb, 'name': row['Name'], 'live_id': live_id,
                                  'before': {c: row[c] for c in change}, 'after': change})

    def stat_set(part, id_nb, row, item):
        """Live stat set for an existing row, or None (reason counted)."""
        td = item.get('type_data') or {}
        cat = item['category']
        req = item.get('requirements') or {}
        live_id = item['id']
        ot, _, _ = official_type(item)
        if cat in (1, 2) and ot is not None and ot != row['Object_Type']:
            skipped[part]['weapon skill / armor class differs from the live record'] += 1
            return None
        lines, unknown = h.bonus_lines(item)
        ours = {row[t]: row[v] for t, v in BONUS_COLS if row[t] and row[v]}
        if (all(w in ours for w in WORN) and len({ours[w] for w in WORN}) == 1
                and not {pr for pr, _ in lines} & set(WORN)):
            lines = lines + [(w, ours[w]) for w in WORN]
        if len(lines) > 11:
            skipped[part]['more than 11 bonus lines'] += 1
            return None
        s = {}
        for n, (t, v) in enumerate(BONUS_COLS):
            pr, val = lines[n] if n < len(lines) else (0, 0)
            s[t], s[v] = pr, val
        ability, _ = h.ability_set(item)
        # A use ability whose official record prints no charge count is unlimited on live (reuse timer only);
        # our server needs -1 / -1 for that (GamePlayer.cs 7053). ability_set writes 30 there.
        for a_ in item.get('abilities') or []:
            if a_.get('magic_type') == 6 and not a_.get('max_charges'):
                n_ = '' if a_.get('position', 1) == 1 else '1'
                ability['Charges' + n_] = ability['MaxCharges' + n_] = -1
        for col, cols in (('SpellID', ('Charges', 'MaxCharges')), ('SpellID1', ('Charges1', 'MaxCharges1')),
                          ('ProcSpellID', ()), ('ProcSpellID1', ())):
            want = ability[col]
            if want and want not in spell_ids:
                skipped[part]['(slot kept) live spell row not built yet'] += 1
                continue
            s[col] = want
            for c in cols:
                s[c] = ability[c]
        if ability['SpellID'] in spell_ids or ability['SpellID1'] in spell_ids:
            s['CanUseEvery'] = ability['CanUseEvery']
        s['IsTradable'] = 0 if item['flags'].get('no_trade') else 1
        s['IsDropable'] = 0 if item['flags'].get('no_drop') else 1
        if item.get('bonus_level') is not None:
            s['BonusLevel'] = item['bonus_level']
        s['LevelRequirement'] = int(req.get('level_required') or 0)
        if td.get('base_quality'):
            s['Quality'] = int(td['base_quality'])

        # level, DPS / AF, speed / absorb (rules of the 2026-11-13 imports)
        level = None
        if cat in (1, 3):
            dps = (gg.get(live_id) or (None, None))[0] or td.get('dps')
            speed = (gg.get(live_id) or (None, None))[1] or td.get('speed')
            if dps:
                level = max(1, int(round((dps - 1.2) / 0.3)))
                template = level < 15 and s['LevelRequirement'] >= 40
                level = 51 if template else min(51, level)
                s['DPS_AF'] = 165 if template else int(round(dps * 10))
            if speed:
                s['SPD_ABS'] = int(round(speed * 10))
        elif cat == 2 and td.get('armor_factor'):
            cloth = td.get('absorption') == 0
            level = td['armor_factor'] if cloth else int(round(td['armor_factor'] / 2))
            template = level < 15 and s['LevelRequirement'] >= 40
            level = 51 if template else max(1, min(51, level))
            s['DPS_AF'] = (51 if cloth else 102) if template else td['armor_factor']
            s['SPD_ABS'] = td.get('absorption') or 0
        if level is not None:
            s['Level'] = level
            if level < (row['Level'] or 0) - 3:
                # live's base numbers are lower than ours: a ToA material template record or another version,
                # not a re-levelled item. Never lower a row on that evidence.
                skipped[part]['live numbers are lower than ours (template record or other version)'] += 1
                left_out[part].append({'Id_nb': id_nb, 'name': row['Name'], 'our_level': row['Level'],
                                       'live_level': level, 'why': 'live lower'})
                return None
            drops = [d for d in dropper_level.get(id_nb.lower(), []) if d > 0]
            if drops and level > max(drops) + 10 and level > (row['Level'] or 0):
                skipped[part]['live version is 10+ levels above every monster that drops it here'] += 1
                left_out[part].append({'Id_nb': id_nb, 'name': row['Name'], 'our_level': row['Level'],
                                       'live_level': level, 'highest_dropper_level': max(drops)})
                return None
        if unknown:
            skipped[part]['(applied) a live bonus with no server property left out'] += 1
        return s

    for key, p in sorted(info.items()):
        id_nb = by_lower.get(key)
        pkg = (rows[id_nb]['PackageID'] or '') if id_nb else ''
        if pkg in CUSTOM_PACKAGES:
            continue

        if pkg == 'DR_ChampionWeapons':
            got = resolve(key, '1-champion-weapons')
            if got:
                id_nb, row, items = got
                change = agreed('1-champion-weapons', [
                    {'LevelRequirement': int((i.get('requirements') or {}).get('level_required') or 0),
                     'BonusLevel': i.get('bonus_level') or 0} for i in items])
                if change:
                    emit('1-champion-weapons', id_nb, row, change, items[0]['id'])
            continue

        if pkg == 'atlas_orbs_item':
            got = resolve(key, '3-atlas-orb-sets')
            if got:
                id_nb, row, items = got
                s = agreed('3-atlas-orb-sets', [stat_set('3-atlas-orb-sets', id_nb, row, i) for i in items])
                if s:
                    emit('3-atlas-orb-sets', id_nb, row, s, items[0]['id'])
            continue

        if id_nb and id_nb.lower().startswith('lv'):
            continue

        is_old = p['old'] or p['dps_major']
        if not is_old and p['bonus_major'] and id_nb and key not in artifact_items and len(p['live']) == 1:
            item = official.get(next(iter(p['live'])))
            if item:
                live_lines, _ = h.bonus_lines(item)
                ours = [(rows[id_nb][t], rows[id_nb][v]) for t, v in BONUS_COLS if rows[id_nb][t] and rows[id_nb][v]]
                if live_lines and ours and len(set(live_lines) & set(ours)) / max(len(live_lines), len(ours)) < 0.6:
                    is_old = True
        if is_old:
            got = resolve(key, '4-old-versions')
            if got:
                id_nb, row, items = got
                s = agreed('4-old-versions', [stat_set('4-old-versions', id_nb, row, i) for i in items])
                if s:
                    emit('4-old-versions', id_nb, row, s, items[0]['id'])
            continue           # tradeable is part of the stat set for these rows

        if p['tradable_fix']:
            got = resolve(key, '2-tradeable')
            if got:
                id_nb, row, items = got
                if any(i['flags'].get('no_trade') for i in items):
                    skipped['2-tradeable']['an official version is no-trade'] += 1
                else:
                    emit('2-tradeable', id_nb, row, {'IsTradable': 1}, items[0]['id'])

    report = {}
    for part, edits in out.items():
        json.dump(edits, open(os.path.join(HERE, part + '.edits.json'), 'w', encoding='utf-8'), indent=1)
        cols = collections.Counter(c for e in edits for c in e['set'])
        report[part] = {'rows': len(edits), 'columns_changed': dict(cols.most_common()),
                        'packages': collections.Counter(rows[e['key']]['PackageID'] or '(none)' for e in edits).most_common(8),
                        'skipped': dict(skipped[part].most_common()), 'left_out_level_gap': left_out[part],
                        'samples': samples[part]}
    json.dump(report, open(os.path.join(HERE, 'report.json'), 'w', encoding='utf-8'), indent=1)
    for part, r in report.items():
        print(part, r['rows'], 'rows')
        print('   columns', r['columns_changed'])
        print('   skipped', r['skipped'])


if __name__ == '__main__':
    main()
