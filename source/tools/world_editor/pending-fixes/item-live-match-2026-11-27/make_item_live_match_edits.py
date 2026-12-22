r"""Clear-cut item fixes from the 2026-11-27 item match audit (Research\Audits\Item-Live-Match-2026-11-27).

A fix goes in only when two independent readings agree:
  1. a realm agent's compare script flagged the row (merged.json), and
  2. this script derives the same value from the official Herald record with herald_items.py, the converter the
     2026-11-13 live imports were built with (and, for bonus lines, DAoC.gg lists the same bonuses as Herald).

Left out on purpose (owner decisions or not clear-cut): old pre-revamp versions, Atlas orb-shop rows, champion
weapons, Bountycraft, artifacts, IsTradable, Quality, BonusLevel, LevelRequirement, Realm, names, class lists,
speed, DPS/AF, charge counts, Spell rows, rows matched to "the closest of several live versions", rows standing for
more than one live item.

    python -I make_item_live_match_edits.py            # writes item-live-match.edits.json + report.json
Reads the test world and the reference files read-only.
"""
import collections
import json
import os
import sqlite3
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.dirname(HERE))
from herald_items import Herald, official_type  # noqa: E402

ROOT = HERE
while not (os.path.isdir(os.path.join(ROOT, 'Research')) and os.path.isdir(os.path.join(ROOT, 'DevKit'))):
    ROOT = os.path.dirname(ROOT)
AUDIT = os.path.join(ROOT, 'Research', 'Audits', 'Item-Live-Match-2026-11-27')
WORLD = os.path.join(ROOT, 'Source', 'artifacts', 'modern-client-test', 'runtime', 'data', 'opendaoc.sqlite3.db')
REF = os.path.join(ROOT, 'Research', 'Reference', 'reference-test.sqlite3')
ZIP = os.path.join(ROOT, 'Research', 'Sources', 'Herald-Item-Database-1.126', 'daoc_item_database_combined.zip')

SKIP_PACKAGES = {'atlas_orbs_item', 'DR_ChampionWeapons', 'OfflineBountycraft', 'DR Mithril store 2026-11-14',
                 'OfflineFishing', 'Mythirians'}
BONUS_COLS = [(f'Bonus{n}Type', f'Bonus{n}') for n in range(1, 11)] + [('ExtraBonusType', 'ExtraBonus')]
SPELL_COLS = ('SpellID', 'SpellID1', 'ProcSpellID', 'ProcSpellID1')
WORN = (13, 17, 19)   # crush / slash / thrust resist: how our rows carry live's "worn" melee resist


def ro(path):
    return sqlite3.connect('file:' + path.replace('\\', '/') + '?mode=ro', uri=True)


def is_bad(r):
    rc = str(r['root_cause'])
    return (rc in ('R01', 'R03', 'R04') or rc[:2] in ('A.', 'C.', 'D.', 'E.') or 'artifact' in rc.lower()
            or (r['severity'] == 'major' and r['group'] == 'DPS / AF') or r['package'] in SKIP_PACKAGES)


def main():
    merged = json.load(open(os.path.join(AUDIT, 'merged.json'), encoding='utf-8'))
    conflicts = {k.split('|')[0] for k in json.load(open(os.path.join(AUDIT, 'merged-conflicts.json')))}
    world = ro(WORLD)
    world.row_factory = sqlite3.Row
    rows = {r['Id_nb']: r for r in world.execute('select * from ItemTemplate')}
    by_lower = {k.lower(): k for k in rows}
    spell_ids = {r[0] for r in world.execute('select SpellID from Spell')}
    artifact_items = {r[0].lower() for r in world.execute('select ItemID from ArtifactXItem')}

    ref = ro(REF)
    gg_bonus = collections.defaultdict(list)
    for i, t, s, v in ref.execute('select item_id, type, sub_type, value from src_gg_bonuses'):
        gg_bonus[i].append((t, s, float(v)))
    live_abilities = collections.Counter(r[0] for r in ref.execute('select item_id from ref_item_abilities'))
    gg_ids = {r[0] for r in ref.execute('select id from src_gg_items')}

    h = Herald(ZIP)
    official = {i['id']: i for i in h.items}

    bad = set(conflicts)
    for r in merged:
        if is_bad(r):
            bad.add(str(r['our_id']).lower())

    pairs = collections.defaultdict(lambda: {'live': set(), 'groups': set(), 'fix': {}, 'slices': set(),
                                             'closest': False, 'fix_clash': False})
    for r in merged:
        key = str(r['our_id']).lower()
        if r['severity'] != 'major' or key in bad:
            continue
        p = pairs[key]
        p['live'].add(r['live_id'])
        p['groups'].add(r['group'])
        p['slices'].add(r['slice'])
        p['closest'] |= 'closest' in str(r['matched_by'])
        for col, val in r['fix'].items():
            if col in p['fix'] and p['fix'][col] != val:
                p['fix_clash'] = True
            p['fix'][col] = val

    edits, skipped, kinds, samples = [], collections.Counter(), collections.Counter(), collections.defaultdict(list)
    per_slice = collections.Counter()
    review = []

    for key, p in sorted(pairs.items()):
        id_nb = by_lower.get(key)
        if id_nb is None:
            skipped['row not in the test world now'] += 1
            continue
        row = rows[id_nb]
        if key in artifact_items:
            skipped['artifact row'] += 1
            continue
        if len(p['live']) != 1:
            skipped['row stands for more than one live item'] += 1
            continue
        if p['closest']:
            skipped['matched to the closest of several live versions'] += 1
            continue
        if p['fix_clash']:
            skipped['agent records ask for two values'] += 1
            continue
        live_id = next(iter(p['live']))
        item = official.get(live_id)
        if item is None:
            skipped['no official Herald record (DAoC.gg / Buddy only, or artifact)'] += 1
            continue
        change, why = {}, []

        # Guard: a row whose bonuses mostly differ from live is another (older) version of the item, which is an
        # owner decision (replace the whole row), not a clear-cut fix. Leave the whole row alone.
        live_lines, _ = h.bonus_lines(item)
        our_lines = [(row[t], row[v]) for t, v in BONUS_COLS if row[t] and row[v]]
        if live_lines and our_lines:
            same = len(set(live_lines) & set(our_lines))
            if same / max(len(live_lines), len(our_lines)) < 0.6:
                skipped['bonuses mostly differ: looks like another version of the item'] += 1
                continue

        # ---- bonus lines ----
        if 'bonus lines' in p['groups']:
            lines, unknown = h.bonus_lines(item)
            herald_set = sorted(((b['type'], b.get('id'), float(b['value'])) for b in item.get('bonuses') or []), key=str)
            ours = [(row[t], row[v]) for t, v in BONUS_COLS if row[t] and row[v]]
            ours_map = dict(ours)
            if unknown:
                skipped['bonus: official bonus with no server property'] += 1
            elif live_id not in gg_ids or herald_set != sorted(gg_bonus.get(live_id, []), key=str):
                skipped['bonus: Herald and DAoC.gg list different bonuses'] += 1
            else:
                live_props = {pr for pr, _ in lines}
                if (all(w in ours_map for w in WORN) and len({ours_map[w] for w in WORN}) == 1
                        and not live_props & set(WORN)):
                    lines = lines + [(w, ours_map[w]) for w in WORN]      # keep the worn resist we carry as lines
                if len(lines) > 10:
                    skipped['bonus: more than 10 lines'] += 1
                elif sorted(lines) != sorted(ours):
                    agent_ok = True
                    if any(c.startswith('Bonus') and c != 'BonusLevel' or c.startswith('ExtraBonus') for c in p['fix']):
                        after = {c: row[c] for pair in BONUS_COLS for c in pair}
                        after.update({c: v for c, v in p['fix'].items() if c in after})
                        agent_set = sorted((after[t], after[v]) for t, v in BONUS_COLS if after[t] and after[v])
                        agent_ok = agent_set == sorted(lines)
                    if not agent_ok:
                        skipped['bonus: agent fix and Herald converter disagree'] += 1
                    else:
                        new = {}
                        for n, (t, v) in enumerate(BONUS_COLS):
                            pr, val = lines[n] if n < len(lines) else (0, 0)
                            new[t], new[v] = pr, val
                        change.update(new)
                        why.append('bonus lines')

        # ---- weapon / armor type columns ----
        ot, it, hand = official_type(item)
        if 'Object_Type' in p['fix']:
            if ot is not None and p['fix']['Object_Type'] == ot:
                # Not applied: a weapon skill / armor class change also needs the model and the realm checked
                # (several of these rows are matched across realms). Listed in the report for review.
                review.append({'Id_nb': id_nb, 'name': row['Name'], 'live_id': live_id, 'realm': row['Realm'],
                               'Object_Type': row['Object_Type'], 'live_Object_Type': ot, 'Model': row['Model']})
                skipped['Object_Type: both agree, left for review (model and realm)'] += 1
            else:
                skipped['Object_Type: agent fix and Herald converter disagree'] += 1
        if 'Hand' in p['fix'] or 'Item_Type' in p['fix']:
            # Hand and Item_Type go together (world convention: 0/10 one hand, 2/11 left-hand usable, 1/12 two hands,
            # 1/13 ranged), so set the pair even when the agent flagged only one of them.
            agree = all(p['fix'][c] == v for c, v in (('Hand', hand), ('Item_Type', it)) if c in p['fix'])
            if it is None or hand is None or not agree:
                skipped['Hand / Item_Type: agent fix and Herald converter disagree'] += 1
            elif item['category'] == 1 and (row['Item_Type'] in (12, 13) or it in (12, 13)) and row['Item_Type'] != it:
                skipped['Hand / Item_Type: would switch between one-handed and two-handed or ranged'] += 1
            else:
                if item['category'] == 1:
                    change['Hand'] = hand
                change['Item_Type'] = it
                why.append('hand / slot')
        if 'Type_Damage' in p['fix']:
            td = item.get('type_data') or {}
            live_val = td.get('damage_type') if item['category'] == 1 else td.get('shield_size') if item['category'] == 3 else None
            if live_val is not None and live_val == p['fix']['Type_Damage'] and live_val in (1, 2, 3):
                change['Type_Damage'] = live_val
                why.append('damage type' if item['category'] == 1 else 'shield size')
            else:
                skipped['Type_Damage: agent fix and Herald record disagree'] += 1

        # ---- proc / use spells ----
        ability, _ = h.ability_set(item)
        for col in SPELL_COLS:
            if col not in p['fix']:
                continue
            want = p['fix'][col]
            if want != ability[col]:
                skipped['spell: agent fix and Herald converter disagree'] += 1
            elif want and want not in spell_ids:
                skipped['spell: Spell row not built yet'] += 1
            elif not want and (item.get('abilities') or live_abilities.get(live_id)):
                skipped['spell: removal, but live lists some ability'] += 1
            else:
                change[col] = want
                why.append('proc spell' if col.startswith('Proc') else 'use spell')
                if col in ('SpellID', 'SpellID1'):
                    n = '' if col == 'SpellID' else '1'
                    change['Charges' + n] = ability['Charges' + n]
                    change['MaxCharges' + n] = ability['MaxCharges' + n]
                    if want and ability['CanUseEvery']:
                        change['CanUseEvery'] = ability['CanUseEvery']

        change = {c: v for c, v in change.items() if row[c] != v}
        if not change:
            continue
        edits.append({'table': 'ItemTemplate', 'key': id_nb, 'set': change})
        for w in sorted(set(why)):
            kinds[w] += 1
            if len(samples[w]) < 8:
                samples[w].append({'Id_nb': id_nb, 'name': row['Name'], 'live_id': live_id,
                                   'before': {c: row[c] for c in change}, 'after': change})
        for s in p['slices']:
            per_slice[s] += 1

    report = {'candidate_rows': len(pairs), 'rows_changed': len(edits), 'rows_by_kind': dict(kinds.most_common()),
              'rows_by_slice': dict(per_slice), 'skipped': dict(skipped.most_common()),
              'packages': collections.Counter(rows[e['key']]['PackageID'] or '(none)' for e in edits).most_common(),
              'object_type_review': review, 'samples': samples}
    json.dump(edits, open(os.path.join(HERE, 'item-live-match.edits.json'), 'w', encoding='utf-8'), indent=1)
    json.dump(report, open(os.path.join(HERE, 'report.json'), 'w', encoding='utf-8'), indent=1)
    print(json.dumps({k: v for k, v in report.items() if k != 'samples'}, indent=1))


if __name__ == '__main__':
    main()
