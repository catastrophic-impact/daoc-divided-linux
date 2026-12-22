"""DR-031 follow-up (dmgscale, 2026-12-04): direct-damage spells generated at x0.0992 of daoc.gg instead of x0.1.

daoc.gg gives a nuke's, bolt's, lifedrain's, damage add's and damage shield's damage in tenths (1795 = 179.5; Allakhazam
shows the same /10 figure for 347 shared nukes, median 10.04x). Its damage-over-time and heal figures are 1:1. The
generators that built our live spells (class_lines.py, round3_lines.py, the drift step's DD_SCALE, audit_corrections
"U1 direct damage x0.0992") took the scale from the *median of the stock spells*, and the stock DOL rows are whole
numbers cut down from live/10 (25.5 -> 25), so the median came out 0.0992, not 0.1: every such row is 0.8% under live.
The archery shots (x0.178, 1.78x live) are the same mistake and are planned separately by seafloor
(archery-damage-scale-2026-12-04, PackageID local-archery-live-v1): this script never touches those rows.

    python -I make_dd_tenths_edits.py <world.db> <reference-test.sqlite3> <child-value-checks.csv> <out dir> [--stock]

Writes one edits file per realm (dd-tenths-<realm>-2026-12-04.edits.json): every spell whose Damage is exactly
round(live x 0.0992 (or the drift's 0.09938), 1) and not live / 10 is set to round(live / 10, 1). With --stock it also writes
dd-tenths-stock-2026-12-04.edits.json for the stock rows that are live/10 cut to a whole number (an owner option, not
the same mistake). Rows other agents' 2026-12-04 plans change (others.json beside the outputs, if present) are left out.
Read-only on both databases.
"""
import collections
import csv
import json
import os
import sqlite3
import sys

TENTHS = {'direct', 'bolt', 'lifedrain', 'dmg_add', 'dmg_shield', 'snare', 'nresist_dam', 'powerdrain', 'direct_inc',
          'direct_chain', 'dummy'}
OLD = (0.0992, 0.09937888198757763)  # class_lines / round3 / audit corrections; the drift step's DD_SCALE
ARCHERY_PACKAGE = 'local-archery-live-v1'
NECRO_CLASSIC = 12  # judged against pre-1.122B sources: never moved to live numbers
DATE = '2026-12-04'

CLASS_REALM = {}  # child rows: class name -> realm


def ro(path):
    return sqlite3.connect(f'file:{path}?mode=ro', uri=True)


def main(world, reference, child_csv, out_dir, stock=False):
    w, r = ro(world), ro(reference)
    live = collections.defaultdict(set)   # SpellID -> {live damage}
    realm = collections.defaultdict(set)
    for cls, rlm, fn, sid, dmg in r.execute('select class_name, realm, function, our_spell_id, live_damage from ref_spell_compare '
                                            'where live_damage > 0 and our_spell_id is not null'):
        if fn in TENTHS:
            live[sid].add(dmg)
            realm[sid].add(rlm)
            CLASS_REALM[cls.lower()] = rlm
    for row in csv.DictReader(open(child_csv, encoding='utf-8')):
        if row['Field'] == 'value' and row['Function'] in TENTHS:
            try:
                sid, dmg = int(row['LocalChildID']), float(row['LiveRaw'])
            except ValueError:
                continue
            live[sid].add(dmg)
            realm[sid].add(CLASS_REALM.get(row['Class'].lower()))
    others = {}
    path = os.path.join(out_dir, 'others.json')
    if os.path.exists(path):
        others = json.load(open(path, encoding='utf-8'))
    # The Animist bombers' damage children (round3_lines, "<bomber> (Damage)") have no class-list record of their own:
    # their live figure is round3_lines' own number (now built at DD = 0.1), so live = Damage x 10.
    sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..'))
    import round3_lines
    assert round3_lines.DD == 0.1, 'round3_lines must be the fixed (DD = 0.1) generator'
    for entry in round3_lines.definitions():
        fields = entry[2]
        if fields.get('Name', '').endswith('(Damage)') and fields.get('Damage', 0) > 0 and fields['SpellID'] not in live:
            live[fields['SpellID']].add(round(fields['Damage'] * 10))
            realm[fields['SpellID']].add('Hibernia')

    plans = collections.defaultdict(list)
    skipped = collections.Counter()
    for sid in sorted(live):
        row = w.execute('select Name, Damage, PackageID, Type from Spell where SpellID=?', (sid,)).fetchone()
        if not row or not row[1]:
            continue
        name, damage, package, type_ = row
        if package == ARCHERY_PACKAGE or type_ in ('Archery', 'SiegeArrow'):
            skipped['archery (seafloor plan)'] += 1
            continue
        if len(live[sid]) != 1:
            skipped['classes disagree on live damage'] += 1
            continue
        if any(o for o in others.get(str(sid), []) if 'Damage' in o[2]):
            skipped['Damage planned by another agent'] += 1
            continue
        if w.execute("select 1 from LineXSpell l join SpellLine s on s.KeyName=l.LineName where l.SpellID=? and s.ClassIDHint=?",
                     (sid, NECRO_CLASSIC)).fetchone():
            skipped['classic Necromancer line'] += 1
            continue
        figure = next(iter(live[sid]))
        new = round(figure / 10, 1)
        if abs(damage - new) <= 0.05:
            continue
        if any(abs(damage - round(figure * old, 1)) <= 0.051 for old in OLD):
            kind = 'x0.0992'
        elif stock and damage == int(damage) and int(figure / 10) == damage:
            kind = 'stock'
        else:
            skipped['other difference (not a scale pattern)'] += 1
            continue
        if str(sid) in others and any('Damage' in o[2] for o in others[str(sid)]):
            skipped['Damage planned by another agent'] += 1
            continue
        rlm = sorted(x for x in realm[sid] if x)
        group = 'stock' if kind == 'stock' else (rlm[0].lower() if len(rlm) == 1 else 'shared')
        plans[group].append(({'table': 'Spell', 'where': {'SpellID': sid}, 'set': {'Damage': new}},
                             f'{sid} {name} [{package}] {damage} -> {new} (daoc.gg {figure:g})'))
    for group, items in sorted(plans.items()):
        with open(os.path.join(out_dir, f'dd-tenths-{group}-{DATE}.edits.json'), 'w', encoding='utf-8') as fh:
            json.dump([e for e, _ in items], fh, indent=1)
        with open(os.path.join(out_dir, f'dd-tenths-{group}-{DATE}.list.txt'), 'w', encoding='utf-8') as fh:
            fh.write('\n'.join(t for _, t in items) + '\n')
        print(f'{group}: {len(items)} spells')
    print('skipped:', dict(skipped))


if __name__ == '__main__':
    args = [a for a in sys.argv[1:] if a != '--stock']
    main(*args, stock='--stock' in sys.argv)
