r"""Leftover 3: live "worn" melee resist (+3% / +5% crush, slash and thrust while the item is wielded or worn).

The item table has no column for a worn ability; the champion weapon rows carry it as three plain bonus lines
(properties 13 crush, 17 slash, 19 thrust). This adds the same three lines to every matched row that lacks them.

Live side, two readings that must agree: the official Herald ability (magic type 3 or 4, spell 11083 = 5%) and the
DAoC.gg delve block ("Resist crush/slash/thrust: N ... active when the item is wielded"). Items only DAoC.gg / Buddy
have (the ten 3% ones, spell 6981) use the DAoC.gg delve plus Buddy's spell text.

    python -I make_worn_resist_edits.py      -> worn-resist.edits.json, worn-resist.report.json
"""
import collections
import re

import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from common import (BONUS_COLS, CHAMPION, Live, is_custom, merged, old_version_rows, pairs, world, write)

WORN = (13, 17, 19)
RESIST = {'Crush': 13, 'Slash': 17, 'Thrust': 19}
PATTERN = re.compile(r'Resist crush/slash/thrust: (\d+)')


def main():
    con, live, records = world(), Live(), merged()
    rows = {r['Id_nb'].lower(): r for r in con.execute('select * from ItemTemplate')}
    artifacts = {r[0].lower() for r in con.execute('select ItemID from ArtifactXItem')}
    old = old_version_rows(records)
    buddy_worn = {}
    for i, t in live.ref.execute("select item_id, spell_text from src_buddy_abilities where magic_type = 'Worn'"):
        m = re.search(r'Crush, Slash and Thrust damage by (\d+)%', t or '')
        if m:
            buddy_worn[i] = int(m.group(1))

    def live_worn(i):
        """(value, None) or (None, reason); value 0 = live has no worn melee resist."""
        gg = [int(PATTERN.search('\n'.join(b['lines'])).group(1)) for b in live.blocks(live.gg_delve.get(i, ''))
              if b['trigger'] == 'worn' and PATTERN.search('\n'.join(b['lines']))]
        item = live.items.get(i)
        if item is not None:
            her = [5 for a in item.get('abilities') or [] if a['spell'] == 11083 and a.get('magic_type') in (3, 4)]
            if i in live.gg_delve and her != gg:
                return None, 'Herald and DAoC.gg disagree'
            return (her[0] if her else 0), None
        if gg:
            if buddy_worn.get(i) != gg[0]:
                return None, 'DAoC.gg-only item and Buddy does not confirm'
            return gg[0], None
        return 0, None

    def live_plain(i):
        """Live's ordinary crush/slash/thrust resist bonus lines: {property: value}."""
        item = live.items.get(i)
        if item is not None:
            return {p: v for p, v in live.h.bonus_lines(item)[0] if p in WORN}
        out = {}
        for sub, v in live.ref.execute(
                "select sub_type_name, value from src_gg_bonuses where item_id = ? and type in (5, 68)", (i,)):
            if sub in RESIST:
                out[RESIST[sub]] = out.get(RESIST[sub], 0) + int(v)
        return out

    edits, left, done = [], collections.defaultdict(list), []
    already = 0
    for key, lives in sorted(pairs(con, records).items()):
        row = rows[key]
        values = {live_worn(i)[0] for i in lives}
        if values == {0}:
            continue
        info = {'Id_nb': row['Id_nb'], 'name': row['Name'], 'package': row['PackageID'], 'live': sorted(lives),
                'matched_by': sorted(set(lives.values()))}
        if None in values:
            left['live sources disagree'].append(info)
            continue
        if len(values) != 1:
            left['row stands for live items with and without the worn resist (or 3% and 5%)'].append(info)
            continue
        n = values.pop()
        plain = {tuple(sorted(live_plain(i).items())) for i in lives}
        if len(plain) != 1:
            left['the live items of this row differ in their own resist lines'].append(info)
            continue
        plain = dict(plain.pop())
        ours = {row[t]: row[v] for t, v in BONUS_COLS if row[t] and row[v]}
        extra = {row['ExtraBonusType']: row['ExtraBonus']} if row['ExtraBonusType'] else {}
        target = {p: plain.get(p, 0) + n for p in WORN}
        have = {p: ours.get(p, 0) + extra.get(p, 0) for p in WORN}
        if have == target:
            already += 1
            continue
        info.update({'live_worn': n, 'live_plain': plain, 'ours': have})
        if key in artifacts:
            left['artifact row (kept different on purpose)'].append(info)
        elif row['PackageID'] == CHAMPION:
            left['champion weapon row: another running patch owns it (only spell columns allowed here)'].append(info)
        elif is_custom(row):
            left['custom content or Atlas orb-shop row'].append(info)
        elif key in old:
            left['old version / closest-version row (another patch replaces these)'].append(info)
        elif any(have[p] not in (plain.get(p, 0), target[p]) for p in WORN) or any(p in extra for p in WORN):
            left['our resist lines fit neither live with nor live without the worn part'].append(info)
        else:
            change, free = {}, [(t, v) for t, v in BONUS_COLS if not row[t] and not row[v]]
            if len([p for p in WORN if p not in ours]) > len(free):
                info['free_slots'] = len(free)
                left['no room: fewer free Bonus1..10 slots than lines to add'].append(info)
                continue
            for p in WORN:
                if have[p] == target[p]:
                    continue
                if p in ours:
                    t, v = next((t, v) for t, v in BONUS_COLS if row[t] == p)
                    change[v] = target[p]
                else:
                    t, v = free.pop(0)
                    change[t], change[v] = p, target[p]
            edits.append({'table': 'ItemTemplate', 'key': row['Id_nb'], 'set': change})
            done.append(dict(info, set=change))
    report = {'rows_changed': len(edits), 'rows_already_carrying_it': already,
              'changed_by_package': collections.Counter(d['package'] or '(none)' for d in done).most_common(),
              'changed_by_value': collections.Counter(d['live_worn'] for d in done).most_common(),
              'left': {k: len(v) for k, v in left.items()}, 'left_rows': left, 'changed': done}
    write('worn-resist', edits, report)
    print({k: v for k, v in report.items() if k not in ('left_rows', 'changed')})


if __name__ == '__main__':
    main()
