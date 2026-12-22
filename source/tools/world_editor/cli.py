"""World Workshop from the command line: look up world data and make guarded, reversible fixes without the browser.

Every command reads the database read-only, except `apply` and `undo`, which go through the editor's own save path:
the same table/column checks, a refusal while the game or server runs, a full database snapshot and a reversible patch.

    python source/tools/world_editor/cli.py --profile classic tables
    python source/tools/world_editor/cli.py --profile classic find Mob --where Name=Mularn Guard --columns Mob_ID,X,Y,Z
    python source/tools/world_editor/cli.py --profile classic sql "SELECT count(*) FROM Mob WHERE Region=1"
    python source/tools/world_editor/cli.py --profile classic item cloak_25th_anniversary_hibernia
    python source/tools/world_editor/cli.py --profile classic items --issue nowhere --limit 20
    python source/tools/world_editor/cli.py --profile classic plan edits.json --out fix.patch.json
    python source/tools/world_editor/cli.py --profile classic apply fix.patch.json
    python source/tools/world_editor/cli.py --profile modern audit --region 100 --out audit.json
    python source/tools/world_editor/cli.py --profile classic history
    python source/tools/world_editor/cli.py --profile classic undo 20261027-101500-ab12cd34

A world is --profile classic|stormforged|modern (this workspace) or --game <Offline DAoC folder>, or --db with --client.

An edits file (for `plan` / `check`) is a JSON list of edits, or {"about", "issue", "vars", "edits": [...]}:
    {"table": "Mob", "key": "<Mob_ID>", "set": {"X": 1234}}             change one row
    {"table": "Mob", "where": {"Name": "Foo"}, "set": {"Level": 50}}    change every matching row
    {"table": "ItemTemplate", "copy": "<Id_nb>", "key": "<new Id_nb>", "set": {...}}   duplicate a row
    {"table": "MerchantItem", "insert": {...}}                          add a row (missing columns get their defaults)
    {"table": "Mob", "delete": "<Mob_ID>"}                              remove a row
    {"recipe": "drop", "mob": "...", "items": {...}}                    a shortcut for a common job (see `help`)
plus where operators, set expressions, names for numbers, upsert, "as" references and "each": `help` has it all
(EDITS-GUIDE.md beside this file has examples). `plan` turns them into a patch with each row's current values,
validates it and prints what would change; `check` does the same without writing the patch.
"""
from __future__ import annotations

import argparse
import hashlib
import json
import re
import sqlite3
import sys
import uuid
from contextlib import closing
from pathlib import Path

if __package__:
    from .editor import Editor, connect, WORKSPACE, REPO, DATA_REPO
    from .app import runtime_of
    from . import audit
    from . import edits as edits_v2, recipes
else:
    sys.path.insert(0, str(Path(__file__).resolve().parent.parent))
    from world_editor.editor import Editor, connect, WORKSPACE, REPO, DATA_REPO
    from world_editor.app import runtime_of
    from world_editor import audit
    from world_editor import edits as edits_v2, recipes

PROFILES = {
    'classic': WORKSPACE / 'Classic',
    'stormforged': WORKSPACE / 'Stormforged',
    'modern': DATA_REPO / 'artifacts/modern-client-test',
}


def open_editor(args):
    if args.db or args.client:
        if not (args.db and args.client):
            raise SystemExit('--db and --client go together')
        db, client = args.db, args.client
        state = args.state or db.resolve().parent.parent / 'world-workshop-data'
    else:
        default = next((key for key in ('modern', 'classic', 'stormforged') if runtime_of(PROFILES[key])), 'modern')
        game = args.game or PROFILES[args.profile or default]
        found = runtime_of(game)
        if not found:
            raise SystemExit(f'{game} is not an Offline DAoC game folder')
        runtime, db, client = found
        state = args.state or runtime / 'world-workshop-data'
    return Editor(Path(db), Path(client), Path(state))


def out(data):
    print(json.dumps(data, indent=1, ensure_ascii=False, default=str))


def parse_where(pairs):
    where = {}
    for pair in pairs or []:
        if '=' not in pair:
            raise SystemExit(f'--where wants COLUMN=VALUE, not {pair!r}')
        column, value = pair.split('=', 1)
        where[column] = value
    return where


def typed(info, column, value):
    """A command-line or JSON value in the column's stored type."""
    if column not in info['columns']:
        raise ValueError(f'Unknown column {column}')
    kind = info['columns'][column][0]
    if isinstance(value, str) and kind == 'int' and value.lstrip('-').isdigit():
        return int(value)
    if isinstance(value, str) and kind == 'real':
        try:
            return float(value)
        except ValueError:
            pass
    return value


def select(ed, con, table, where, limit=None, columns='*'):
    if table not in ed.schema:
        raise ValueError(f'{table} is not an editable table (see `tables`)')
    info = ed.schema[table]
    clause = ' AND '.join(f'"{c}"=?' for c in where)
    sql = f'SELECT {columns} FROM "{table}"' + (f' WHERE {clause}' if clause else '') + ' ORDER BY rowid'
    args = [typed(info, c, v) for c, v in where.items()]
    if limit:
        sql += f' LIMIT {int(limit)}'
    return [dict(r) for r in con.execute(sql, args)]


def cmd_tables(ed, args):
    out({t: {'group': i['group'], 'key': i['key'], 'columns': len(i['columns'])} for t, i in ed.schema.items()})


def cmd_find(ed, args):
    where = parse_where(args.where)
    columns = ', '.join(f'"{c.strip()}"' for c in args.columns.split(',')) if args.columns else '*'
    with closing(connect(ed.db)) as con:
        if args.text:
            out(ed.rows(args.table, args.text, offset=0, limit=args.limit)['rows'])
        else:
            out(select(ed, con, args.table, where, args.limit, columns))


def cmd_sql(ed, args):
    # A read-only connection: the database refuses any write here.
    with closing(connect(ed.db)) as con:
        rows = con.execute(args.query).fetchmany(args.limit)
        out([dict(r) for r in rows])


def cmd_item(ed, args):
    with closing(connect(ed.db)) as con:
        row = con.execute('SELECT * FROM ItemTemplate WHERE Id_nb = ?', (args.id,)).fetchone()
    if row is None:
        raise SystemExit(f'No ItemTemplate {args.id}')
    out({'item': dict(row), 'sources': ed.item_sources(args.id)})


def cmd_items(ed, args):
    out(ed.items(args.text or '', args.kind or '', args.realm or '', None, 0, args.limit, args.sort,
                 args.min_level or '', args.max_level or '', args.slot or '', args.issue or ''))


def names():
    return edits_v2.Names(REPO, Path(__file__).resolve().parent / 'enums.json')


def build_changes(ed, edits, file_id='edits'):
    """Edits file entries (version 1 list or version 2 document) -> editor row changes with 'before' values."""
    doc = edits if isinstance(edits, dict) and 'edits' in edits else {'edits': edits if isinstance(edits, list) else [edits]}
    doc.setdefault('name', file_id)
    with closing(connect(ed.db)) as con:
        changes, notes = edits_v2.plan(ed, con, doc, names(), recipes)
    return changes, notes


def describe(changes):
    return edits_v2.describe(changes, names())


def plan_file(ed, path):
    """(doc, changes, notes) for an edits file."""
    doc = edits_v2.load(path)
    changes, notes = build_changes(ed, doc)
    return doc, changes, notes


def cmd_check(ed, args):
    doc, changes, notes = plan_file(ed, args.edits)
    lines = describe(changes)
    for line in lines[:args.show]:
        print(line)
    if len(lines) > args.show:
        print(f'... {len(lines) - args.show} more')
    for n in notes:
        print(f'note: {n}')
    if not changes:
        print('Nothing would change: every row already has those values (already applied?).')
    else:
        print(f'\n{len(changes)} row edits ({edits_v2.summary(changes)}); nothing written')


def cmd_plan(ed, args):
    edits_path = Path(args.edits)
    edits_hash = hashlib.sha256(edits_path.read_bytes()).hexdigest().upper()
    doc, changes, notes = plan_file(ed, args.edits)
    if edits_hash != hashlib.sha256(edits_path.read_bytes()).hexdigest().upper():
        raise ValueError('The edits file changed while planning. Review and plan again.')
    if not changes:
        raise SystemExit('Nothing would change: every row already has those values.')
    fingerprint = ed.world_fingerprint(fresh=True)
    parts = edits_v2.split(changes)
    base = Path(args.out) if args.out else (
        edits_path.with_name(edits_path.name[:-len('.edits.json')] + '.patch.json')
        if edits_path.name.endswith('.edits.json') else edits_path.with_suffix('.patch.json'))
    stem = base.name.removesuffix('.patch.json') if base.name.endswith('.patch.json') else base.stem
    targets = [base] if len(parts) == 1 else [
        base.with_name(f'{stem}.part{i}.patch.json') for i in range(1, len(parts) + 1)]
    manifest = base.with_name(stem + '.plan.json')
    if edits_path.resolve() in {p.resolve() for p in [*targets, manifest]}:
        raise ValueError('A plan cannot overwrite its edits file.')
    plan = {'version': 1, 'edits': edits_path.name, 'editsSha256': edits_hash, 'clientWorld': fingerprint,
            'changesSha256': hashlib.sha256(json.dumps(changes, sort_keys=True).encode()).hexdigest().upper(),
            'patches': []}
    for i, (part, target) in enumerate(zip(parts, targets), 1):
        patch = ed.patch(part, fingerprint)
        patch['source'] = {'edits': edits_path.name, 'about': doc.get('about', ''), 'issue': doc.get('issue', ''),
                           **({'part': f'{i}/{len(parts)}'} if len(parts) > 1 else {})}
        raw = json.dumps(patch, indent=1, ensure_ascii=False).encode('utf-8')
        target.write_bytes(raw)
        plan['patches'].append({'file': target.name, 'sha256': hashlib.sha256(raw).hexdigest().upper()})
    staged = manifest.with_suffix(f'.{uuid.uuid4().hex}.tmp')
    staged.write_text(json.dumps(plan, indent=2, ensure_ascii=False), encoding='utf-8')
    staged.replace(manifest)
    lines = describe(changes)
    for line in lines if args.full or len(lines) <= 400 else lines[:200] + [f'... {len(lines) - 200} more (--full)']:
        print(line)
    for n in notes:
        print(f'note: {n}')
    print(f'\n{len(changes)} row edits ({edits_v2.summary(changes)}) for {ed.db}')
    for target in targets:
        print(f'Patch: {target}')
    print(f'Plan: {manifest}')
    print('(nothing applied yet' + (f'; apply the {len(targets)} parts in order' if len(targets) > 1 else '') + ')')


def cmd_help(ed, args):
    topic = args.topic
    if not topic:
        print(edits_v2.__doc__)
        print('Recipes (cli.py help <recipe>):')
        print(recipes.help_text())
    elif topic == 'recipes':
        print(recipes.help_text())
    elif topic in recipes.RECIPES:
        print(recipes.help_text(topic))
    else:
        raise SystemExit(f'help: {topic} is not a recipe (try `help recipes`, or `schema {topic}` for a table)')


def cmd_schema(ed, args):
    table = args.table
    if table not in ed.schema:
        import difflib
        close = difflib.get_close_matches(table, list(ed.schema), n=4)
        raise SystemExit(f'{table} is not an editable table' + (f'; did you mean {", ".join(close)}?' if close else ''))
    info, nm = ed.schema[table], names()
    with closing(connect(ed.db)) as con:
        present = table in ed.present_tables(con)
        defaults = {r[1]: r[4] for r in con.execute(f'PRAGMA table_info("{table}")')} if present else {}
        count = con.execute(f'SELECT count(*) FROM "{table}"').fetchone()[0] if present else 0
        print(f'{table}: {count} rows, key {info["key"]} ({info["keyKind"]}), group {info["group"]}')
        for column, rule in info['columns'].items():
            kind = rule[0] + (f'({rule[1]}..{rule[2]})' if rule[0] == 'int' else f'({rule[1]})' if rule[0] == 'text' and rule[1] < 1_000_000 else '')
            extra = []
            if nm.kind(table, column):
                extra.append('takes names')
            if defaults.get(column) not in (None, "''"):
                extra.append(f'default {defaults[column]}')
            if present and args.samples:
                vals = [r[0] for r in con.execute(f'SELECT "{column}", count(*) n FROM "{table}" GROUP BY 1 ORDER BY n DESC LIMIT 4')]
                extra.append('common: ' + ', '.join(repr(v)[:30] for v in vals))
            print(f'  {column:<24} {kind:<22} {"; ".join(extra)}')


def cmd_apply(ed, args):
    path = Path(args.patch)
    raw = path.read_bytes()
    digest = hashlib.sha256(raw).hexdigest().upper()
    if args.sha256 and digest != args.sha256.upper():
        raise ValueError('The patch changed after review. Nothing applied.')
    # The plain CLI can be used without DevKit. Honor the sibling plan there too,
    # including stale numbered files left behind when a plan shrank to one patch.
    stem = path.name.removesuffix('.patch.json') if path.name.endswith('.patch.json') else path.stem
    manifest = path.with_name(stem + '.plan.json')
    if not manifest.exists():
        manifest = path.with_name(re.sub(r'\.part\d+$', '', stem) + '.plan.json')
    if manifest.exists():
        plan = json.loads(manifest.read_text(encoding='utf-8'))
        if not any(p['file'] == path.name and p['sha256'] == digest for p in plan.get('patches', [])):
            raise ValueError('Patch is missing from the latest plan or changed since review. Nothing applied.')
    patch = json.loads(raw.decode('utf-8'))
    ed.check_patch(patch)
    print('\n'.join(describe(patch['changes'])))
    result = ed.apply(patch)
    print(f'\n{result["message"]}\nUndo with: undo {result["id"]}')


def cmd_history(ed, args):
    folder = ed.state / 'backups'
    rows = []
    for b in sorted(folder.iterdir() if folder.is_dir() else [], reverse=True)[:args.limit]:
        if (b / 'applied.txt').is_file():
            changes = json.loads((b / 'patch.json').read_text(encoding='utf-8'))['changes']
            rows.append({'id': b.name, 'edits': len(changes), 'first': describe(changes[:1])[0] if changes else ''})
    out(rows)


def cmd_audit(ed, args):
    report = audit.run(ed.db, args.navmesh or ed.runtime / 'server' / 'navmesh',
                       regions={int(r) for r in args.region} if args.region else None,
                       zones={int(z) for z in args.zone} if args.zone else None,
                       routes=not args.no_routes, progress=lambda m: print(m, file=sys.stderr, flush=True))
    if args.out:
        Path(args.out).write_text(json.dumps(report, indent=1, ensure_ascii=False), encoding='utf-8')
    by_zone = {}
    for f in report['findings']:
        if not f['status'].startswith('ignored'):
            key = (f['zone'], f['kind'], f['status'])
            by_zone[key] = by_zone.get(key, 0) + 1
    out({'summary': report['summary'], 'zones without navmesh': report['zones without navmesh'],
         'problems by zone': [f'zone {z}: {n} {k} {s}' for (z, k, s), n in sorted(by_zone.items(), key=lambda i: -i[1])][:60],
         'details': args.out or 'pass --out FILE for every finding'})


def cmd_undo(ed, args):
    result = ed.rollback(args.backup)
    print(f'{result["message"]}\nThat undo is itself undoable: undo {result["id"]}')


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument('--profile', choices=sorted(PROFILES))
    parser.add_argument('--game', type=Path, help='an Offline DAoC game folder')
    parser.add_argument('--db', type=Path)
    parser.add_argument('--client', type=Path)
    parser.add_argument('--state', type=Path, help='backups folder (default <runtime>/world-workshop-data)')
    sub = parser.add_subparsers(dest='command', required=True)
    sub.add_parser('tables', help='editable tables')
    p = sub.add_parser('find', help='rows of one table')
    p.add_argument('table')
    p.add_argument('--where', action='append', metavar='COLUMN=VALUE')
    p.add_argument('--text', help='free-text search over text columns')
    p.add_argument('--columns')
    p.add_argument('--limit', type=int, default=50)
    p = sub.add_parser('sql', help='a read-only SQL query')
    p.add_argument('query')
    p.add_argument('--limit', type=int, default=200)
    p = sub.add_parser('item', help='one item and where players get it')
    p.add_argument('id')
    p = sub.add_parser('items', help='search items or run an item check')
    p.add_argument('--text')
    p.add_argument('--kind')
    p.add_argument('--realm')
    p.add_argument('--slot')
    p.add_argument('--min-level')
    p.add_argument('--max-level')
    p.add_argument('--sort', default='name')
    p.add_argument('--issue', choices=['missing_model', 'nowhere', 'unequippable', 'no_price'])
    p.add_argument('--limit', type=int, default=50)
    p = sub.add_parser('plan', help='turn an edits file into a checked patch (applies nothing)')
    p.add_argument('edits')
    p.add_argument('--out')
    p.add_argument('--full', action='store_true', help='print every row edit, however many')
    p = sub.add_parser('check', help='plan an edits file and show what it would do, writing nothing')
    p.add_argument('edits')
    p.add_argument('--show', type=int, default=60, help='row edits to print (default 60)')
    p = sub.add_parser('help', help='the edits file format and recipes (help <recipe>)')
    p.add_argument('topic', nargs='?')
    p = sub.add_parser('schema', help="a table's columns, types, defaults and which take names")
    p.add_argument('table')
    p.add_argument('--samples', action='store_true', help='also the commonest values of each column')
    p = sub.add_parser('apply', help='apply a patch with a backup (game and server must be closed)')
    p.add_argument('patch')
    p.add_argument('--sha256', help='require the digest recorded in the reviewed plan')
    p = sub.add_parser('audit', help='check NPCs, routes and arrival points against the navmeshes (read-only)')
    p.add_argument('--region', action='append')
    p.add_argument('--zone', action='append')
    p.add_argument('--navmesh', type=Path, help='navmesh folder (default <runtime>/server/navmesh)')
    p.add_argument('--no-routes', action='store_true')
    p.add_argument('--out', help='write every finding to this JSON file')
    p = sub.add_parser('history', help='applied patches, newest first')
    p.add_argument('--limit', type=int, default=20)
    p = sub.add_parser('undo', help='reverse an applied patch row by row')
    p.add_argument('backup')
    args = parser.parse_args(argv)
    try:
        ed = open_editor(args)
        globals()['cmd_' + args.command](ed, args)
    except (ValueError, OSError, sqlite3.Error) as exc:   # edits.EditError is a ValueError
        raise SystemExit(f'error: {exc}')


if __name__ == '__main__':
    sys.stdout.reconfigure(encoding='utf-8')
    main()
