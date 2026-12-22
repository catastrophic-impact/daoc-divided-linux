r"""Leftover 4: use abilities live lets players use forever (on a reuse timer) that our rows hold as 30 / 10 charges.

Live prints a use ability with a charge count as "Charged Magic Ability: - N Charges - N Max" and one without as
"Magical Ability:" with no charge lines. The earlier imports gave the second kind 30 charges
(herald_items.ability_set). The server treats MaxCharges -1 as "needs no charges" (GamePlayer.cs 7053, 7375), which
the champion weapons and the 2026-11-13 accessories already use as Charges -1 / MaxCharges -1.

A use column of a row is switched to -1 / -1 only when
  * the row is matched to live items (see common.pairs) and every one of them agrees,
  * the row's spell in that column is our copy of live's use spell at that position (800000 + live id),
  * the official Herald record has no max_charges for it AND the DAoC.gg delve of the same item shows the block
    without "Charges / Max" lines (for DAoC.gg-only items: DAoC.gg and Buddy delves both),
  * live prints a reuse timer ("Can use item every"), which CanUseEvery is set to; no timer = left out,
  * it is not a potion / consumable, an artifact, custom content, an Atlas orb-shop row or an old-version row.

    python -I make_unlimited_use_edits.py      -> unlimited-use.edits.json, unlimited-use.report.json
"""
import collections
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from common import CHAMPION, Live, is_custom, merged, old_version_rows, pairs, world, write  # noqa: E402

COLS = {1: ('SpellID', 'Charges', 'MaxCharges'), 2: ('SpellID1', 'Charges1', 'MaxCharges1')}


def main():
    con, live, records = world(), Live(), merged()
    rows = {r['Id_nb'].lower(): r for r in con.execute('select * from ItemTemplate')}
    artifacts = {r[0].lower() for r in con.execute('select ItemID from ArtifactXItem')}
    old = old_version_rows(records)

    def live_use(i, pos):
        """What live says about the use ability at this position:
        ('unlimited' | 'charged' | 'none' | 'unclear', live spell id or None, reuse seconds or None)."""
        gg = [b for b in live.blocks(live.gg_delve.get(i, '')) if b['position'] == pos and b['trigger'] == 'use']
        item = live.items.get(i)
        if item is not None:
            ab = [a for a in item.get('abilities') or [] if a.get('magic_type') == 6 and a.get('position', 1) == pos]
            if not ab:
                return 'none', None, None
            if len(ab) != 1 or i not in live.gg_delve or len(gg) != 1:
                return 'unclear', None, None
            a, b = ab[0], gg[0]
            reuse = int(item.get('use_duration') or 0) or None
            if reuse != live.use_seconds(live.gg_delve[i]):
                return 'unclear', a['spell'], None
            if not a.get('max_charges') and b['max'] is None and b['charges'] is None and b['header'] == 'Magical Ability':
                return 'unlimited', a['spell'], reuse
            if a.get('max_charges') and b['max'] == a['max_charges']:
                return 'charged', a['spell'], reuse
            return 'unclear', a['spell'], reuse
        # DAoC.gg / Buddy only: no spell id, so the row's spell cannot be tied to live's. Not used for edits.
        return ('unclear' if gg else 'none'), None, None

    edits, left, done = [], collections.defaultdict(list), []
    seen = collections.Counter()
    for key, lives in sorted(pairs(con, records).items()):
        row = rows[key]
        change = {}
        for pos, (c_spell, c_ch, c_max) in COLS.items():
            if not row[c_spell] or row[c_max] <= 0:
                continue
            info = {'Id_nb': row['Id_nb'], 'name': row['Name'], 'package': row['PackageID'], 'column': c_spell,
                    'spell': row[c_spell], 'charges': [row[c_ch], row[c_max]], 'CanUseEvery': row['CanUseEvery'],
                    'live': sorted(lives), 'matched_by': sorted(set(lives.values()))}
            says = {i: live_use(i, pos) for i in lives}
            kinds = {s[0] for s in says.values()}
            if 'unlimited' not in kinds:
                seen['live charged, none or unclear: nothing to do'] += 1
                continue
            if kinds != {'unlimited'}:
                left['row stands for live items that are not all unlimited (or a source is unclear)'].append(info)
                continue
            spells = {s[1] for s in says.values()}
            reuse = {s[2] for s in says.values()}
            if spells != {row[c_spell] - 800000}:
                info['live_spell'] = sorted(spells)
                left['our use spell is not our copy of the live spell (800000 + id)'].append(info)
                continue
            if len(reuse) != 1 or not next(iter(reuse)):
                info['live_reuse'] = sorted(reuse, key=str)
                left['live prints no reuse timer, or the live items differ: unlimited use would have no brake'].append(info)
                continue
            if key in artifacts:
                left['artifact row'].append(info)
            elif is_custom(row):
                left['custom content or Atlas orb-shop row'].append(info)
            elif row['Object_Type'] == 41 and row['Item_Type'] in (40, 41) or row['PackSize'] > 1 or row['MaxCount'] > 1:
                left['potion / consumable'].append(info)
            elif key in old:
                left['old version / closest-version row (another patch replaces these)'].append(info)
            else:
                change.update({c_ch: -1, c_max: -1, 'CanUseEvery': next(iter(reuse))})
        if change:
            change = {c: v for c, v in change.items() if row[c] != v}
            edits.append({'table': 'ItemTemplate', 'key': row['Id_nb'], 'set': change})
            done.append({'Id_nb': row['Id_nb'], 'name': row['Name'], 'package': row['PackageID'], 'live': sorted(lives),
                         'before': {c: row[c] for c in change}, 'set': change,
                         'spells': [row['SpellID'], row['SpellID1']], 'champion': row['PackageID'] == CHAMPION})
    report = {'rows_changed': len(edits),
              'columns_changed': collections.Counter(c for d in done for c in d['set']).most_common(),
              'changed_by_package': collections.Counter(d['package'] or '(none)' for d in done).most_common(),
              'charges_before': collections.Counter(str(v) for d in done for c, v in d['before'].items() if c.startswith('Max')).most_common(),
              'reuse_timer_set': collections.Counter(f"{d['before']['CanUseEvery']} -> {d['set']['CanUseEvery']}" for d in done if 'CanUseEvery' in d['set']).most_common(),
              'not_candidates': dict(seen), 'left': {k: len(v) for k, v in left.items()}, 'left_rows': left, 'changed': done}
    write('unlimited-use', edits, report)
    print({k: v for k, v in report.items() if k not in ('left_rows', 'changed')})


if __name__ == '__main__':
    main()
