"""DR-630 + DR-631 (housing agent, 2026-12-04): one plan that puts every class direct-damage spell on daoc.gg.

daoc.gg's direct-damage figures (nukes, bolts, snare nukes, lifedrains, damage adds, damage shields, power drains)
are in tenths (1795 = 179.5); see test-findings/AgentRun-2026-12-04/dmgscale.md. Two kinds of rows sit under that:
  DR-630  built by our generators at x0.0992 (or the drift step's x0.09938) instead of x0.1     (+0.6 to +0.8%)
  DR-631  stock DOL rows that are daoc.gg/10 cut to a whole number (25.3 -> 25)                (+0.1 to +4%)
Both are set to round(daoc.gg / 10, 1). Nothing is ever lowered: a row above daoc.gg/10 is only listed.

Left out (listed in the .list.txt with the reason):
  - archery shots (Archery/SiegeArrow, package local-archery-live-v1): seafloor's archery-damage-scale plan
  - classic Necromancer (class 12) lines: judged against pre-1.122B sources (owner rule)
  - rows whose classes on daoc.gg disagree on the figure
  - rows another agent's 2026-12-04 edits file already sets Damage on
  - rows below daoc.gg/10 by some other amount (not a scale pattern: needs a person)
Stormforged (64) and the Pendragon (65) / Tuatha (67) Sovereigns are not on daoc.gg. A planned row that one of their
lines also uses is only ever raised (never a nerf); such rows are marked [protected class line] in the list.

    python -I make_dd_daocgg_edits.py <world.db> <reference-test.sqlite3> <child-value-checks.csv> <out dir>
        [--others <worktrees dir>]

Writes dd-daocgg-2026-12-04.edits.json (all realms, both issues), dd-daocgg-2026-12-04.list.txt and
dd-daocgg-2026-12-04.counts.json. Read-only on every database.
"""
import collections
import csv
import glob
import json
import os
import sqlite3
import sys

TENTHS = {'direct', 'bolt', 'lifedrain', 'dmg_add', 'dmg_shield', 'snare', 'nresist_dam', 'powerdrain', 'direct_inc',
          'direct_chain', 'dummy'}
OLD = (0.0992, 0.09937888198757763)
ARCHERY_PACKAGE = 'local-archery-live-v1'
NECRO_CLASSIC = 12
PROTECTED = {64: 'Stormforged', 65: 'Pendragon Sovereign', 67: 'Tuatha Sovereign'}
DATE = '2026-12-04'
NAME = f'dd-daocgg-{DATE}'


def ro(path):
    return sqlite3.connect(f'file:{path}?mode=ro', uri=True)


def other_damage_plans(worktrees):
    """SpellID -> [edits file] for other agents' 2026-12-04 edits that set Spell.Damage."""
    found = collections.defaultdict(list)
    if not worktrees:
        return found
    for path in glob.glob(os.path.join(worktrees, '*', 'source', 'tools', 'world_editor', 'pending-fixes', '**',
                                       f'*{DATE}*.edits.json'), recursive=True):
        norm = path.replace('\\', '/')
        # this plan and the dmgscale plans it replaces (also copied into other worktrees, e.g. mergeprep-1204)
        if '/housing-1204/' in norm or '/dmgscale-1204/' in norm or 'dd-tenths-' in norm:
            continue
        try:
            edits = json.load(open(path, encoding='utf-8'))
        except (ValueError, OSError):
            continue
        for e in edits if isinstance(edits, list) else []:
            if not isinstance(e, dict) or e.get('table', '').lower() != 'spell':
                continue
            sid = (e.get('where') or {}).get('SpellID')
            if sid is not None and 'Damage' in (e.get('set') or {}):
                found[int(sid)].append(os.path.relpath(path, worktrees))
    return found


def main(world, reference, child_csv, out_dir, worktrees=None):
    w, r = ro(world), ro(reference)
    live = collections.defaultdict(set)
    classes = collections.defaultdict(set)
    realms = collections.defaultdict(set)
    class_realm = {}
    for cls, rlm, fn, sid, dmg in r.execute('select class_name, realm, function, our_spell_id, live_damage '
                                            'from ref_spell_compare where live_damage > 0 and our_spell_id is not null'):
        class_realm[cls.lower()] = (cls, rlm)
        if fn in TENTHS:
            live[sid].add(dmg)
            classes[sid].add(cls)
            realms[sid].add(rlm)
    for row in csv.DictReader(open(child_csv, encoding='utf-8')):
        if row['Field'] == 'value' and row['Function'] in TENTHS:
            try:
                sid, dmg = int(row['LocalChildID']), float(row['LiveRaw'])
            except ValueError:
                continue
            live[sid].add(dmg)
            cls, rlm = class_realm.get(row['Class'].lower(), (row['Class'], None))
            classes[sid].add(cls)
            if rlm:
                realms[sid].add(rlm)
    # Animist bomber damage children: their live figure is round3_lines' own (DD = 0.1 on fix/dmgscale-1204).
    for sid, name, damage in w.execute("select SpellID, Name, Damage from Spell where Name like '%(Damage)' and "
                                       "PackageID = 'local-round3-live-v1'"):
        if sid not in live and damage:
            live[sid].add(None)  # resolved below from the x0.0992 pattern only
            classes[sid].add('Animist')
            realms[sid].add('Hibernia')
    others = other_damage_plans(worktrees)

    def line_classes(sid):
        return {c for (c,) in w.execute('select s.ClassIDHint from LineXSpell l join SpellLine s on s.KeyName = l.LineName '
                                        'where l.SpellID = ?', (sid,))}

    edits, lines, skipped = [], collections.defaultdict(list), collections.Counter()
    counts = collections.defaultdict(collections.Counter)
    for sid in sorted(live):
        row = w.execute('select Name, Damage, PackageID, Type from Spell where SpellID = ?', (sid,)).fetchone()
        if not row or not row[1]:
            continue
        name, damage, package, type_ = row
        figures = live[sid]
        who = ','.join(sorted(classes[sid]))
        rlm = sorted(x for x in realms[sid] if x)
        realm = rlm[0] if len(rlm) == 1 else 'shared'
        if figures == {None}:
            # bomber child: live = damage built at 0.0992 -> damage / 0.0992 rounded to the figure round3 holds
            guess = round(damage / 0.0992)
            if abs(damage - round(guess * 0.0992, 1)) > 0.051 or abs(damage - guess / 10) <= 0.05:
                continue
            figures = {guess}
        figures.discard(None)
        tag = f'{sid} {name} [{package}] ({who}; {realm})'
        if package == ARCHERY_PACKAGE or type_ in ('Archery', 'SiegeArrow'):
            skipped['archery (seafloor plan)'] += 1
            lines['left out: archery'].append(tag)
            continue
        hints = line_classes(sid)
        if NECRO_CLASSIC in hints:
            skipped['classic Necromancer line'] += 1
            lines['left out: classic Necromancer'].append(tag)
            continue
        if len(figures) != 1:
            skipped['classes disagree on the daoc.gg figure'] += 1
            lines['left out: classes disagree'].append(f'{tag} {damage} vs daoc.gg {sorted(figures)}')
            continue
        figure = next(iter(figures))
        new = round(figure / 10, 1)
        if abs(damage - new) <= 0.05:
            counts[realm]['already on daoc.gg'] += 1
            continue
        if damage > new:
            skipped['above daoc.gg/10 (never lowered here)'] += 1
            lines['listed only: above daoc.gg/10'].append(f'{tag} {damage} vs {new} (daoc.gg {figure:g})')
            continue
        if any(abs(damage - round(figure * old, 1)) <= 0.051 for old in OLD):
            issue = 'DR-630'
        elif damage == int(damage) and int(figure / 10) == damage:
            issue = 'DR-631'
        else:
            skipped['below by another amount (not a scale pattern)'] += 1
            lines['listed only: below, not a scale pattern'].append(f'{tag} {damage} vs {new} (daoc.gg {figure:g})')
            continue
        if sid in others:
            skipped['Damage planned by another agent'] += 1
            lines['left out: another agent plans Damage'].append(f'{tag} ({"; ".join(others[sid])})')
            continue
        mark = ' [protected class line, raised only]' if hints & set(PROTECTED) else ''
        edits.append({'table': 'Spell', 'where': {'SpellID': sid}, 'set': {'Damage': new}})
        lines[f'{issue} {realm}'].append(f'{tag} {damage} -> {new} (daoc.gg {figure:g}){mark}')
        counts[realm][issue] += 1
        for c in classes[sid]:
            counts['by class ' + issue][c] += 1
        if mark:
            counts['protected class lines'][issue] += 1

    with open(os.path.join(out_dir, f'{NAME}.edits.json'), 'w', encoding='utf-8') as fh:
        json.dump(edits, fh, indent=1)
    with open(os.path.join(out_dir, f'{NAME}.list.txt'), 'w', encoding='utf-8') as fh:
        for group in sorted(lines):
            fh.write(f'## {group} ({len(lines[group])})\n' + '\n'.join(lines[group]) + '\n\n')
    summary = {k: dict(v) for k, v in counts.items()}
    summary['skipped'] = dict(skipped)
    summary['planned'] = len(edits)
    with open(os.path.join(out_dir, f'{NAME}.counts.json'), 'w', encoding='utf-8') as fh:
        json.dump(summary, fh, indent=1, sort_keys=True)
    print(json.dumps(summary, indent=1, sort_keys=True))


if __name__ == '__main__':
    args = sys.argv[1:]
    worktrees = None
    if '--others' in args:
        i = args.index('--others')
        worktrees = args[i + 1]
        del args[i:i + 2]
    main(*args, worktrees=worktrees)
