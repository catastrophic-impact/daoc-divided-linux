"""World Workshop edits files, version 2: what `cli.py plan` reads.

An edits file says what to change in words; `plan` turns it into an ordinary editor patch (every row's before and
after), so apply / undo / Restore edits / release replay are unchanged. Version 1 files (a plain JSON list of
set / copy / insert / delete edits) still mean exactly what they meant.

The full guide with examples is EDITS-GUIDE.md beside this file; `cli.py help` prints the short form.

File: a JSON list of edits, or an object

    {"about": "what this fixes and why", "issue": "DR-123",
     "vars": {"realm": "Hibernia"},          # ${realm} anywhere below
     "edits": [ ... ]}

Edits (all may carry "note", "expect", "allow_none"):

    {"table": T, "key": K, "set": {...}}                     change one row
    {"table": T, "where": {...}, "set": {...}}               change every matching row
    {"table": T, "copy": K | "where": {...}, "key": K2, "set": {...}, "as": "name"}   duplicate one or many rows
    {"table": T, "insert": {...}, "as": "name", "unless": {...}}                      add a row (skipped if 'unless' matches)
    {"table": T, "upsert": {...}, "match": [cols]}           insert, or set the other columns on the row 'match' finds
    {"table": T, "delete": K | "where": {...}}               remove one or many rows
    {"recipe": NAME, ...}                                    a shortcut that writes the rows for a common job (recipes.py)
    {"each": [{...}, ...], "do": EDIT | [EDITS]}             the edit(s) once per item; item keys are ${vars}

Values
    Names for numbers: "Realm": "Hibernia", "Object_Type": "Large Weapons", "Bonus1Type": "Strength",
    "Type_Damage": "Slash", "Item_Type": "Two-handed", "CraftingSkillType": "Weaponcrafting", "PathType": "Loop",
    "AllowedClasses": ["Hero", "Champion"], "ClassID": "Warden" ... (case, spaces and _ ignored; unknown names
    stop the plan and list the closest ones).
    "where" values: plain (equal), or {"like": "%guard%"}, {"in": [..]}, {"not": v}, {"not_in": [..]},
    {"between": [a, b]}, {">": n}, {">=": n}, {"<": n}, {"<=": n}, {"null": true}. "where_sql": "<condition>"
    adds a raw read-only SQL condition.
    "set" values: plain, or {"add": n}, {"mul": f}, {"min": n}, {"max": n}, {"replace": [old, new]},
    {"from": "OtherColumn"} - worked out per row.
    "@name" / "@name.Column" is the key / a column of the row an earlier edit made with "as": "name".
    Every edit finds and copies rows as they were before the file, plus the rows earlier edits added; two sets
    of one row become one change.
    In a copy, "{Column}" in "key" or a "set" text is that column of the row being copied.

Checks
    "expect": N or {"min": a, "max": b}: how many rows "where" must match (default: at least one, unless
    "allow_none": true). Two edits that set one column of one row to different values stop the plan.
    New keys are worked out from the file name and the edit's place, so planning the same file again gives the
    same patch (so a planned patch can be matched to the applied one).
"""
from __future__ import annotations

import copy as _copy
import difflib
import json
import re
import sqlite3
import uuid
from pathlib import Path

MAX_PATCH = 20000           # editor.validate_changes accepts at most this many row edits in one patch

OPS = ('set', 'copy', 'insert', 'upsert', 'delete')
EDIT_KEYS = {'table', 'key', 'where', 'where_sql', 'set', 'copy', 'insert', 'upsert', 'match', 'delete', 'as',
             'unless', 'note', 'expect', 'allow_none', 'recipe', 'each', 'do'}
COMMENT_KEYS = {'why', 'comment', 'reason', 'source', 'issue'}
WHERE_OPS = {'like': 'LIKE', 'glob': 'GLOB', '>': '>', '>=': '>=', '<': '<', '<=': '<=', 'gt': '>', 'gte': '>=',
             'lt': '<', 'lte': '<=', 'not': '!=', 'eq': '='}


class EditError(ValueError):
    pass


# ------------------------------------------------------------------ names for numbers

def _norm(name):
    return re.sub(r'[\s_\-\']+', '', str(name)).lower()


PRETTY = {}     # (path, wanted) -> {number: 'Spaced Name'}, filled by _read_enum


def _read_enum(path, wanted=None):
    names = {}
    pretty = PRETTY.setdefault((str(path), wanted), {})
    if not path.is_file():
        return names
    text = path.read_text(encoding='utf-8-sig', errors='replace')
    if wanted:
        m = re.search(r'enum\s+' + wanted + r'\b[^{]*\{(.*?)\}', text, re.S)
        text = m.group(1) if m else ''
    for name, number in re.findall(r'^\s*(\w+)\s*=\s*(-?\d+)\s*,?', text, re.M):
        if name.startswith('_') or name.endswith(('_First', '_Last')):
            continue
        names.setdefault(_norm(name), int(number))
        spaced = re.sub(r'(?<=[a-z])(?=[A-Z])', ' ', name).replace('_', ' ')
        names.setdefault(_norm(spaced), int(number))
        pretty.setdefault(int(number), spaced)
    return names


ITEM_TYPE = {'righthand': 10, 'lefthand': 11, 'twohanded': 12, 'twohand': 12, 'ranged': 13, 'distance': 13,
             'helm': 21, 'head': 21, 'gloves': 22, 'hands': 22, 'boots': 23, 'feet': 23, 'jewel': 24, 'jewelry': 24,
             'torso': 25, 'chest': 25, 'body': 25, 'cloak': 26, 'legs': 27, 'arms': 28, 'neck': 29, 'necklace': 29,
             'belt': 32, 'waist': 32, 'bracer': 33, 'wrist': 33, 'ring': 35, 'mythical': 37, 'notequipped': 0,
             'none': 0}
REALM = {'none': 0, 'neutral': 0, 'albion': 1, 'alb': 1, 'midgard': 2, 'mid': 2, 'hibernia': 3, 'hib': 3}
PATH_TYPE = {'once': 1, 'walkonce': 1, 'pathreverse': 2, 'backandforth': 2, 'reverse': 2, 'loop': 3}


class Names:
    """Number columns that also take names, read from the server's enums (or the packaged snapshot)."""

    def __init__(self, repo=None, bundled=None):
        enums = Path(repo) / 'source/server/GameServer/Enums' if repo else None
        self.maps = {}
        if enums and enums.is_dir():
            craft = enums.parent / 'craft/CraftingMgr.cs'
            self.maps = {'property': _read_enum(enums / 'eProperty.cs'), 'objectType': _read_enum(enums / 'eObjectType.cs'),
                         'damageType': _read_enum(enums / 'eDamageType.cs'),
                         'characterClass': _read_enum(enums / 'eCharacterClass.cs'),
                         'craftingSkill': _read_enum(craft, 'eCraftingSkill')}
        elif bundled and Path(bundled).is_file():
            # build_package.py's snapshot: {kind: {"number": "Spaced Name"}}
            data = json.loads(Path(bundled).read_text(encoding='utf-8'))
            for kind in ('property', 'objectType', 'damageType', 'characterClass', 'craftingSkill'):
                self.maps[kind] = {_norm(v): int(k) for k, v in (data.get(kind) or {}).items()}
        # Spellings people use for crafting skills that differ from the enum.
        craft = self.maps.setdefault('craftingSkill', {})
        for alias, real in (('weaponcraft', 'weaponcrafting'), ('armorcraft', 'armorcrafting'),
                            ('armourcrafting', 'armorcrafting'), ('siegecraft', 'siegecrafting'),
                            ('metalworking', 'metalworking'), ('leatherworking', 'leathercrafting'),
                            ('clothwork', 'clothworking'), ('gemcutting', 'gemcutting'), ('herbcraft', 'herbalcrafting'),
                            ('spellcraft', 'spellcrafting'), ('woodworking', 'woodworking'), ('tailor', 'tailoring')):
            if real in craft:
                craft.setdefault(alias, craft[real])
        self.maps['realm'] = REALM
        self.maps['itemType'] = ITEM_TYPE
        self.maps['pathType'] = PATH_TYPE
        self.pretty = {kind: {} for kind in self.maps}
        if enums and enums.is_dir():
            for kind, (path, wanted) in {'property': (enums / 'eProperty.cs', None),
                                         'objectType': (enums / 'eObjectType.cs', None),
                                         'damageType': (enums / 'eDamageType.cs', None),
                                         'characterClass': (enums / 'eCharacterClass.cs', None),
                                         'craftingSkill': (enums.parent / 'craft/CraftingMgr.cs', 'eCraftingSkill')}.items():
                self.pretty[kind] = dict(PRETTY.get((str(path), wanted), {}))
        else:
            for kind, names in self.maps.items():
                for name, n in names.items():
                    self.pretty[kind].setdefault(n, name)
        self.pretty['realm'] = {0: 'None', 1: 'Albion', 2: 'Midgard', 3: 'Hibernia'}
        self.pretty['pathType'] = {1: 'Once', 2: 'Back and forth', 3: 'Loop'}
        self.pretty['itemType'] = {10: 'Right hand', 11: 'Left hand', 12: 'Two-handed', 13: 'Ranged', 21: 'Helm',
                                   22: 'Gloves', 23: 'Boots', 24: 'Jewel', 25: 'Torso', 26: 'Cloak', 27: 'Legs',
                                   28: 'Arms', 29: 'Neck', 32: 'Belt', 33: 'Bracer', 35: 'Ring', 37: 'Mythical'}

    @staticmethod
    def kind(table, column):
        c = column.lower()
        if c in ('realm', 'realmid') or (table == 'Teleport' and c == 'realm'):
            return 'realm'
        if re.fullmatch(r'bonus\d+type|extrabonustype', c):
            return 'property'
        if c == 'object_type':
            return 'objectType'
        if c in ('type_damage', 'meleedamagetype') or (table == 'Spell' and c == 'damagetype'):
            return 'damageType'
        if c == 'item_type':
            return 'itemType'
        if c == 'craftingskilltype':
            return 'craftingSkill'
        if c == 'pathtype':
            return 'pathType'
        if c in ('classid', 'class', 'classidhint') or (table == 'ClassXRealmAbility_Atlas' and c == 'charclass'):
            return 'characterClass'
        if c == 'allowedclasses':
            return 'classList'
        return None

    def number(self, table, column, value):
        """value as stored, if it is a name for a number in this column; else value unchanged."""
        kind = self.kind(table, column)
        if kind is None:
            return value
        if kind == 'classList':
            if isinstance(value, list):
                ids = [v if isinstance(v, int) else self._lookup('characterClass', v, table, column) for v in value]
                return ';'.join(str(i) for i in ids) if ids else '0'
            return value
        if not isinstance(value, str) or re.fullmatch(r'-?\d+', value.strip()):
            return value
        return self._lookup(kind, value, table, column)

    def _lookup(self, kind, value, table, column):
        names = self.maps.get(kind) or {}
        n = _norm(value)
        if n in names:
            return names[n]
        # "Body Resist" / "Crush Resist" are eProperty Resist_Body / Resist_Crush
        if kind == 'property' and n.endswith('resist') and 'resist' + n[:-6] in names:
            return names['resist' + n[:-6]]
        if kind == 'property' and n.endswith('skill') and 'skill' + n[:-5] in names:
            return names['skill' + n[:-5]]
        close = difflib.get_close_matches(n, list(names), n=5, cutoff=0.6)
        hint = f'; closest: {", ".join(close)}' if close else ''
        raise EditError(f'{table}.{column}: "{value}" is not a known name{hint}')

    def label(self, table, column, number):
        kind = self.kind(table, column)
        if kind in (None, 'classList') or not isinstance(number, int) or isinstance(number, bool):
            return None
        return self.pretty.get(kind, {}).get(number)


# ------------------------------------------------------------------ the file

def load(path):
    """An edits file as {'about', 'issue', 'vars', 'edits', 'name'}; a version 1 list becomes its 'edits'."""
    path = Path(path)
    try:
        data = json.loads(path.read_text(encoding='utf-8-sig'))
    except ValueError as exc:
        raise EditError(f'{path.name} is not valid JSON: {exc}') from None
    if isinstance(data, list):
        data = {'edits': data}
    elif isinstance(data, dict) and 'edits' not in data and ('table' in data or 'recipe' in data):
        data = {'edits': [data]}
    if not isinstance(data, dict) or not isinstance(data.get('edits'), list):
        raise EditError('An edits file is a list of edits or an object with "edits": [...]')
    unknown = set(data) - {'about', 'issue', 'vars', 'edits', 'format', '$schema'}
    if unknown:
        raise EditError(f'Unknown top-level field(s): {", ".join(sorted(unknown))}')
    data['name'] = path.name[:-len('.edits.json')] if path.name.endswith('.edits.json') else path.stem
    return data


VAR = re.compile(r'\$\{(\w+)\}')


def substitute(value, variables):
    """${name} in every string of value; a string that is only ${name} takes the variable's own type."""
    if isinstance(value, str):
        whole = VAR.fullmatch(value)
        if whole:
            if whole.group(1) not in variables:
                raise EditError(f'Unknown variable ${{{whole.group(1)}}}')
            return _copy.deepcopy(variables[whole.group(1)])

        def one(m):
            if m.group(1) not in variables:
                raise EditError(f'Unknown variable ${{{m.group(1)}}}')
            return str(variables[m.group(1)])
        return VAR.sub(one, value)
    if isinstance(value, list):
        return [substitute(v, variables) for v in value]
    if isinstance(value, dict):
        return {substitute(k, variables) if isinstance(k, str) else k: substitute(v, variables) for k, v in value.items()}
    return value


# ------------------------------------------------------------------ planning

class Planner:
    """Turns edits into editor row changes. ed needs .schema, .db, .present_tables(con)."""

    def __init__(self, ed, con, names=None, file_id='edits'):
        self.ed, self.con, self.file_id = ed, con, file_id
        self.schema = ed.schema
        self.names = names or Names()
        self.present = ed.present_tables(con)
        self.refs = {}             # 'as' name -> the new row
        self.new_rows = {}         # (table, str key) -> row inserted earlier in this plan
        self.deleted = set()       # (table, str key) deleted earlier in this plan
        self.taken = {}            # table -> int keys handed out in this plan
        self.changes = []
        self.notes = []
        self.where_label = ''

    # ---------- helpers for recipes too
    def info(self, table):
        if table not in self.schema:
            close = difflib.get_close_matches(table or '', list(self.schema), n=3)
            raise EditError(f'{table} is not an editable table' + (f' (did you mean {", ".join(close)}?)' if close else ''))
        return self.schema[table]

    def note(self, text):
        self.notes.append(f'{self.where_label}: {text}' if self.where_label else text)

    def typed(self, table, column, value):
        info = self.info(table)
        if column not in info['columns']:
            close = difflib.get_close_matches(column, list(info['columns']), n=3, cutoff=0.5)
            raise EditError(f'{table} has no column {column}' + (f' (did you mean {", ".join(close)}?)' if close else ''))
        value = self.names.number(table, column, value)
        kind = info['columns'][column][0]
        if isinstance(value, bool):
            return int(value) if kind == 'int' else value
        if isinstance(value, str) and kind == 'int' and re.fullmatch(r'\s*-?\d+\s*', value):
            return int(value)
        if isinstance(value, str) and kind == 'real':
            try:
                return float(value)
            except ValueError:
                pass
        if isinstance(value, float) and kind == 'int' and value.is_integer():
            return int(value)
        if isinstance(value, (int, float)) and kind == 'text':
            return str(value)
        return value

    def rows(self, table, where=None, where_sql=None, limit=None):
        """Rows as they stand in this plan: the database, plus rows inserted / minus rows deleted earlier in it."""
        info = self.info(table)
        where = where or {}
        clause, args = [], []
        for column, cond in where.items():
            if column not in info['columns']:
                self.typed(table, column, None)        # raises with a suggestion
            sql, a = self._condition(table, column, cond)
            clause.append(sql)
            args += a
        if where_sql:
            clause.append(f'({where_sql})')
        found = []
        if table in self.present:
            sql = f'SELECT * FROM "{table}"' + (' WHERE ' + ' AND '.join(clause) if clause else '') + ' ORDER BY rowid'
            try:
                found = [dict(r) for r in self.con.execute(sql, args)]
            except sqlite3.Error as exc:
                raise EditError(f'{table} where {where or where_sql}: {exc}') from None
        key = info['key']
        found = [r for r in found if (table, str(r[key])) not in self.deleted and (table, str(r[key])) not in self.new_rows]
        # Rows this plan adds can be found by later edits. Changes to existing rows are not seen by later lookups:
        # every edit matches and copies rows as they were before the file (what version 1 files mean).
        pending = [r for (t, _), r in self.new_rows.items() if t == table]
        found += [r for r in pending if self._matches(table, r, where) and not where_sql]
        return found[:limit] if limit else found

    def _condition(self, table, column, cond):
        col = f'"{column}"'
        if isinstance(cond, dict):
            if len(cond) != 1:
                raise EditError(f'where {column}: one operator per column, e.g. {{"like": "%x%"}}')
            (op, value), = cond.items()
            if op == 'in' or op == 'not_in':
                if not isinstance(value, list) or not value:
                    raise EditError(f'where {column}: "{op}" wants a non-empty list')
                vals = [self.typed(table, column, v) for v in value]
                return f'{col} {"NOT " if op == "not_in" else ""}IN ({",".join("?" * len(vals))})', vals
            if op == 'between':
                if not isinstance(value, list) or len(value) != 2:
                    raise EditError(f'where {column}: "between" wants [low, high]')
                return f'{col} BETWEEN ? AND ?', [self.typed(table, column, v) for v in value]
            if op == 'null':
                return f'{col} IS {"" if value else "NOT "}NULL', []
            if op not in WHERE_OPS:
                raise EditError(f'where {column}: unknown operator "{op}" (use {", ".join(sorted(WHERE_OPS))}, in, not_in, between, null)')
            if op == 'not' and value is None:
                return f'{col} IS NOT NULL', []
            return f'{col} {WHERE_OPS[op]} ?', [self.typed(table, column, value) if op not in ('like', 'glob') else value]
        if cond is None:
            return f'{col} IS NULL', []
        return f'{col} = ?', [self.typed(table, column, cond)]

    def _matches(self, table, row, where):
        for column, cond in (where or {}).items():
            have = row.get(column)
            if isinstance(cond, dict):
                (op, value), = cond.items()
                if op in ('like', 'glob'):
                    pattern = re.escape(str(value)).replace('%', '.*').replace('_', '.') if op == 'like' else \
                        re.escape(str(value)).replace(r'\*', '.*').replace(r'\?', '.')
                    if not re.fullmatch(pattern, str(have or ''), re.I if op == 'like' else 0):
                        return False
                    continue
                if op == 'null':
                    if (have is None) != bool(value):
                        return False
                    continue
                if op in ('in', 'not_in'):
                    vals = [self.typed(table, column, v) for v in value]
                    if (self._eq(have, vals)) != (op == 'in'):
                        return False
                    continue
                if op == 'between':
                    lo, hi = (self.typed(table, column, v) for v in value)
                    if have is None or not lo <= have <= hi:
                        return False
                    continue
                v = self.typed(table, column, value)
                sym = WHERE_OPS[op]
                ok = {'=': self._eq(have, [v]), '!=': not self._eq(have, [v]), '>': have is not None and have > v,
                      '>=': have is not None and have >= v, '<': have is not None and have < v,
                      '<=': have is not None and have <= v}[sym]
                if not ok:
                    return False
            elif not self._eq(have, [self.typed(table, column, cond)]):
                return False
        return True

    @staticmethod
    def _eq(have, values):
        for v in values:
            if isinstance(have, str) and isinstance(v, str):
                if have.lower() == v.lower():
                    return True
            elif have == v:
                return True
        return False

    def new_key(self, table, seed):
        """A key for a new row: next free number, or a GUID worked out from this file + seed (same on every plan)."""
        info = self.info(table)
        key = info['key']
        if info['keyKind'] == 'int' or self._numeric_text_key(table):
            if table not in self.taken:
                top = 0
                if table in self.present:
                    top = self.con.execute(f'SELECT max(CAST("{key}" AS INTEGER)) FROM "{table}"').fetchone()[0] or 0
                self.taken[table] = top
            self.taken[table] += 1
            return self.taken[table] if info['keyKind'] == 'int' else str(self.taken[table])
        if info['keyKind'] == 'uuid' or key.endswith('_ID'):
            return str(uuid.uuid5(uuid.NAMESPACE_URL, f'dr-world-edits/{self.file_id}/{table}/{seed}'))
        raise EditError(f'{table} rows are named by {key}: give "key" (or the {key} column)')

    def _numeric_text_key(self, table):
        info = self.info(table)
        if info['keyKind'] != 'text' or table not in self.present:
            return False
        key = info['key']
        if not hasattr(self, '_numeric_cache'):
            self._numeric_cache = {}
        if table not in self._numeric_cache:
            total, numeric = self.con.execute(
                f'SELECT count(*), sum("{key}" GLOB \'[0-9]*\' AND "{key}" NOT GLOB \'*[^0-9]*\') FROM "{table}"').fetchone()
            self._numeric_cache[table] = bool(total) and numeric == total
        return self._numeric_cache[table]

    def guid(self, seed):
        return str(uuid.uuid5(uuid.NAMESPACE_URL, f'dr-world-edits/{self.file_id}/guid/{seed}'))

    # ---------- refs and set expressions
    def resolve(self, value):
        if isinstance(value, str) and value.startswith('@') and not value.startswith('@@'):
            name, _, column = value[1:].partition('.')
            if name not in self.refs:
                if re.fullmatch(r'\w+', name):
                    raise EditError(f'{value}: no earlier edit made a row "as": "{name}"')
                return value
            table, row = self.refs[name]
            column = column or self.info(table)['key']
            if column not in row:
                raise EditError(f'{value}: {table} has no column {column}')
            return row[column]
        if isinstance(value, str) and value.startswith('@@'):
            return value[1:]                # "@@x" is the literal text "@x"
        if isinstance(value, list):
            return [self.resolve(v) for v in value]
        if isinstance(value, dict):
            # keys too, so {"@cloak": 10} works in recipes' item maps
            return {(self.resolve(k) if isinstance(k, str) and k.startswith('@') else k): self.resolve(v)
                    for k, v in value.items()}
        return value

    def compute(self, table, column, expr, row):
        """A set value for one row: plain, or an expression worked out from the row."""
        if not isinstance(expr, dict):
            return self.typed(table, column, expr)
        if len(expr) != 1:
            raise EditError(f'set {column}: one of add, mul, min, max, replace, from')
        (op, arg), = expr.items()
        info = self.info(table)
        if column not in info['columns']:
            self.typed(table, column, None)
        have = row.get(column)
        kind = info['columns'][column][0]
        if op in ('add', 'mul', 'min', 'max'):
            if not isinstance(arg, (int, float)) or isinstance(arg, bool):
                raise EditError(f'set {column}: "{op}" wants a number')
            if have is not None and not isinstance(have, (int, float)):
                raise EditError(f'set {column}: "{op}" on a non-number ({have!r})')
            base = have or 0
            value = {'add': base + arg, 'mul': base * arg, 'min': max(base, arg), 'max': min(base, arg)}[op]
            # "min": n means "at least n", "max": n means "at most n"
            return int(round(value)) if kind == 'int' else value
        if op == 'replace':
            if not (isinstance(arg, list) and len(arg) == 2):
                raise EditError(f'set {column}: "replace" wants [old, new]')
            return (have or '').replace(str(arg[0]), str(arg[1])) if isinstance(have, str) or have is None else have
        if op == 'from':
            if arg not in row:
                raise EditError(f'set {column}: "from" names {arg}, which {table} does not have')
            return self.typed(table, column, row[arg])
        if op == 'value':
            return self.typed(table, column, arg)
        raise EditError(f'set {column}: unknown "{op}" (add, mul, min, max, replace, from, value)')

    @staticmethod
    def row_format(text, row):
        """{Column} -> that column of the copied row; other braces ({0}, {{) stay as they are."""
        if not isinstance(text, str) or '{' not in text:
            return text
        return re.sub(r'\{(\w+)\}', lambda m: ('' if row[m.group(1)] is None else str(row[m.group(1)]))
                      if m.group(1) in row else m.group(0), text)

    def check_count(self, e, rows, what):
        expect = e.get('expect')
        n = len(rows)
        if expect is not None:
            if isinstance(expect, int) and n != expect:
                raise EditError(f'{what} matched {n} row(s), expected {expect}')
            if isinstance(expect, dict) and not (expect.get('min', 0) <= n <= expect.get('max', 10 ** 9)):
                raise EditError(f'{what} matched {n} row(s), expected {expect}')
        elif not rows and not e.get('allow_none'):
            raise EditError(f'{what} matched no row (add "allow_none": true if that is fine)')

    # ---------- one edit
    def add(self, e, seed):
        if not isinstance(e, dict):
            raise EditError('an edit is a JSON object')
        unknown = set(e) - EDIT_KEYS - COMMENT_KEYS
        if unknown:
            # Version 1 ignored fields it did not know; keep reading such files, but say so (a typo shows here).
            self.note(f'{seed}: ignored field(s) {", ".join(sorted(unknown))}')
        e = self.resolve({k: v for k, v in e.items() if k in EDIT_KEYS and k != 'note'})
        table = e.get('table')
        info = self.info(table)
        key = info['key']
        ops = [op for op in OPS if op in e and not (op == 'set' and ('copy' in e or 'upsert' in e))]
        if 'copy' in e and 'upsert' in e:
            raise EditError('copy and upsert do not go together')
        if 'where' in e and 'key' in e and 'copy' not in e:
            raise EditError('give "key" or "where", not both')
        main = [op for op in ops if op != 'set'] or (['set'] if 'set' in e else [])
        if len(main) != 1:
            raise EditError(f'an edit does one of {", ".join(OPS)} (has {", ".join(ops) or "none"})')
        op = main[0]
        sets = e.get('set') or {}
        if not isinstance(sets, dict):
            raise EditError('"set" is an object of column: value')
        if op == 'delete':
            target = e['delete']
            if target is True or target == '*':
                rows = self.rows(table, e.get('where'), e.get('where_sql'))
                self.check_count(e, rows, f'delete {table} where {e.get("where") or e.get("where_sql")}')
            else:
                rows = self.rows(table, {key: target})
                if not rows:
                    raise EditError(f'no {table} {target} to delete')
            for row in rows:
                self._delete(table, row)
        elif op == 'copy':
            src = e['copy']
            if src is True or src == '*':
                rows = self.rows(table, e.get('where'), e.get('where_sql'))
                self.check_count(e, rows, f'copy {table} where {e.get("where") or e.get("where_sql")}')
            else:
                rows = self.rows(table, {key: src})
                if not rows:
                    raise EditError(f'no {table} {src} to copy')
            if len(rows) > 1 and 'key' in e and '{' not in str(e['key']):
                raise EditError(f'copying {len(rows)} rows: "key" must name each one, e.g. "{{{key}}}_copy"')
            if len(rows) > 1 and 'as' in e:
                raise EditError('"as" names one new row; this copy makes several')
            for i, src_row in enumerate(rows):
                row = dict(src_row)
                for c, v in sets.items():
                    row[c] = self.compute(table, c, self.row_format(v, src_row) if isinstance(v, str) else v, src_row)
                new = self.row_format(e['key'], src_row) if 'key' in e else None
                own = f'{table}_ID'
                if new in (None, ''):
                    if key in sets:
                        new = row[key]
                    else:
                        new = self.new_key(table, f'{seed}/{i}')
                row[key] = self.typed(table, key, new)
                if own in row and own != key:
                    row[own] = self.guid(f'{table}/{seed}/{i}')
                self._insert(table, row, e.get('as'))
        elif op == 'insert':
            if not isinstance(e['insert'], dict):
                raise EditError('"insert" is an object of column: value')
            if e.get('unless') is not None and self.rows(table, e['unless']):
                return
            row = self.blank(table)
            row.update({c: self.typed(table, c, v) for c, v in e['insert'].items()})
            for c, v in sets.items():
                row[c] = self.compute(table, c, v, row)
            new = e.get('key', row.get(key))
            if new in (None, ''):
                new = self.new_key(table, seed)
            row[key] = self.typed(table, key, new)
            own = f'{table}_ID'
            if own in row and own != key and not row[own]:
                row[own] = self.guid(f'{table}/{seed}')
            self._insert(table, row, e.get('as'))
        elif op == 'upsert':
            values = e['upsert']
            match = e.get('match') or ([key] if key in values else None)
            if not match or any(c not in values for c in match):
                raise EditError('"upsert" needs "match": [columns] that the row gives values for')
            found = self.rows(table, {c: values[c] for c in match})
            if len(found) > 1:
                raise EditError(f'upsert {table}: {len(found)} rows match {match}; make "match" narrower')
            if found:
                self._update(table, found[0], {c: v for c, v in values.items() if c not in match and c != key})
                if e.get('as'):
                    self.refs[e['as']] = (table, {**found[0], **{c: self.typed(table, c, v) for c, v in values.items()}})
            else:
                self.add({'table': table, 'insert': values, **({'as': e['as']} if e.get('as') else {})}, seed)
        else:
            if not sets:
                raise EditError('nothing to set')
            if 'key' in e:
                rows = self.rows(table, {key: e['key']})
                if not rows:
                    raise EditError(f'no {table} {e["key"]}')
            elif e.get('where') or e.get('where_sql'):
                rows = self.rows(table, e.get('where'), e.get('where_sql'))
                self.check_count(e, rows, f'{table} where {e.get("where") or e.get("where_sql")}')
            else:
                raise EditError('give "key" or "where"')
            for row in rows:
                self._update(table, row, sets)
            if e.get('as') and len(rows) == 1:
                self.refs[e['as']] = (table, rows[0])

    def blank(self, table):
        info = self.info(table)
        row = {c: None for c in info['columns']}
        if table in self.present:
            for r in self.con.execute(f'PRAGMA table_info("{table}")'):
                if r[4] is not None:
                    row[r[1]] = self.con.execute(f'SELECT {r[4]}').fetchone()[0]
        if 'LastTimeRowUpdated' in row and not row['LastTimeRowUpdated']:
            row['LastTimeRowUpdated'] = '2000-01-01 00:00:00'
        return row

    def _insert(self, table, row, name=None):
        key = self.info(table)['key']
        ident = (table, str(row[key]))
        exists = ident in self.new_rows or (ident not in self.deleted and table in self.present and
                                            self.con.execute(f'SELECT 1 FROM "{table}" WHERE "{key}"=?', (row[key],)).fetchone())
        if exists:
            raise EditError(f'{table} {row[key]} already exists')
        if 'LastTimeRowUpdated' in row and not row['LastTimeRowUpdated']:
            row['LastTimeRowUpdated'] = '2000-01-01 00:00:00'
        if ident in self.deleted:
            # delete then insert of one key: one update of every changed column
            self.deleted.discard(ident)
            old = next(c for c in self.changes if c['op'] == 'delete' and (c['table'], str(c['key'])) == ident)
            self.changes.remove(old)
            changed = {c: v for c, v in row.items() if old['before'].get(c) != v and c != key}
            if changed:
                self.changes.append({'table': table, 'key': row[key], 'op': 'update',
                                     'before': {c: old['before'].get(c) for c in changed}, 'after': changed})
        else:
            self.changes.append({'table': table, 'key': row[key], 'op': 'insert', 'before': {}, 'after': row})
        self.new_rows[ident] = row
        if name:
            self.refs[name] = (table, row)

    def _delete(self, table, row):
        key = self.info(table)['key']
        ident = (table, str(row[key]))
        if ident in self.new_rows:
            # inserted earlier in this plan: forget the insert
            self.changes = [c for c in self.changes if (c['table'], str(c['key'])) != ident]
            del self.new_rows[ident]
            return
        update = next((c for c in self.changes if c['op'] == 'update' and (c['table'], str(c['key'])) == ident), None)
        original = dict(row)
        if update:
            self.changes.remove(update)
            original.update(update['before'])
        self.changes.append({'table': table, 'key': row[key], 'op': 'delete', 'before': original, 'after': {}})
        self.deleted.add(ident)

    def _update(self, table, row, sets):
        key = self.info(table)['key']
        if key in sets:
            raise EditError(f'{table}.{key} names the row and cannot be set; copy the row instead')
        ident = (table, str(row[key]))
        values = {c: self.compute(table, c, v, row) for c, v in sets.items()}
        if ident in self.new_rows:
            self.new_rows[ident].update(values)
            return
        existing = next((c for c in self.changes if c['op'] == 'update' and (c['table'], str(c['key'])) == ident), None)
        if existing:
            for c, v in values.items():
                if c in existing['after'] and existing['after'][c] != v and not isinstance(sets[c], dict):
                    raise EditError(f'{table} {row[key]}: {c} is set to {existing["after"][c]!r} and to {v!r}')
                if c not in existing['before']:
                    existing['before'][c] = row.get(c)
                existing['after'][c] = v
            for c in [c for c in existing['after'] if existing['after'][c] == existing['before'][c]]:
                del existing['after'][c], existing['before'][c]
            if not existing['after']:
                self.changes.remove(existing)
            return
        changed = {c: v for c, v in values.items() if row.get(c) != v}
        if changed:
            self.changes.append({'table': table, 'key': row[key], 'op': 'update',
                                 'before': {c: row.get(c) for c in changed}, 'after': changed})

    # ---------- a whole file
    def run(self, edits, variables=None, recipes=None, path='edit'):
        variables = dict(variables or {})
        for n, e in enumerate(edits, 1):
            label = f'{path} {n}'
            try:
                if isinstance(e, dict) and 'each' in e:
                    # the body is filled in per item, below
                    e = {**e, 'each': substitute(e['each'], variables)}
                else:
                    e = substitute(e, variables)
                if isinstance(e, dict) and 'each' in e:
                    items = e['each']
                    body = e.get('do')
                    if not isinstance(items, list) or body is None:
                        raise EditError('"each" wants a list and "do": an edit or a list of edits')
                    for i, item in enumerate(items, 1):
                        if not isinstance(item, dict):
                            raise EditError('each item of "each" is an object of variables')
                        self.run(body if isinstance(body, list) else [body], {**variables, **item}, recipes,
                                 f'{label}.{i}')
                    continue
                if isinstance(e, dict) and 'recipe' in e:
                    if recipes is None:
                        raise EditError('recipes are not available here')
                    self.where_label = f'{label} ({e["recipe"]})'
                    produced = recipes.expand(self, self.resolve(e), label)
                    self.run(produced, variables, recipes, f'{label} ({e["recipe"]})')
                    self.where_label = ''
                    continue
                self.add(e, label)
            except EditError as exc:
                msg = str(exc)
                raise EditError(msg if msg.startswith('edit ') else f'{label}: {msg}') from None
        return self.changes


def plan(ed, con, doc, names=None, recipes=None):
    planner = Planner(ed, con, names, doc.get('name') or 'edits')
    planner.run(doc['edits'], doc.get('vars'), recipes)
    return planner.changes, planner.notes


def describe(changes, names=None, limit_columns=12):
    """One readable line per row edit (names shown next to numbers)."""
    names = names or Names()
    lines = []

    def show(table, column, value):
        label = names.label(table, column, value)
        return f'{value!r} ({label})' if label else repr(value)
    for c in changes:
        if c['op'] == 'update':
            diff = ', '.join(f'{k}: {show(c["table"], k, c["before"].get(k))} -> {show(c["table"], k, v)}'
                             for k, v in list(c['after'].items())[:limit_columns])
            more = len(c['after']) - limit_columns
            lines.append(f'update {c["table"]} {c["key"]}: {diff}' + (f' (+{more} more)' if more > 0 else ''))
        else:
            row = c['after'] or c['before']
            label = row.get('Name') or row.get('Id_nb') or row.get('TemplateName') or row.get('ItemListID') or \
                row.get('MobName') or row.get('LineName') or row.get('Key') or ''
            extra = ''
            if c['table'] in ('LootTemplate', 'MerchantItem', 'LootOTD', 'CraftedXItem'):
                extra = ' <- ' + str(row.get('ItemTemplateID') or row.get('IngredientId_nb') or '')
            elif c['table'] == 'MobXLootTemplate':
                extra = f' -> {row.get("LootTemplateName")} x{row.get("DropCount")}'
            elif c['table'] == 'LineXSpell':
                extra = f' spell {row.get("SpellID")} at {row.get("Level")}'
            elif c['table'] == 'PathPoints':
                extra = f'{row.get("PathID")} step {row.get("Step")} ({row.get("X")}, {row.get("Y")}, {row.get("Z")})'
            elif c['table'] == 'Path':
                extra = f'{row.get("PathID")}'
            elif c['table'] == 'Mob' and c['op'] == 'insert':
                extra = f' region {row.get("Region")} ({row.get("X")}, {row.get("Y")}, {row.get("Z")})'
            lines.append(f'{c["op"]} {c["table"]} {c["key"]} {label}{extra}'.rstrip())
    return lines


def split(changes, size=MAX_PATCH):
    """Patches hold at most `size` row edits: inserts of a table before the rows that may refer to them."""
    return [changes[i:i + size] for i in range(0, len(changes), size)] or [[]]


def summary(changes):
    counts = {}
    for c in changes:
        k = (c['table'], c['op'])
        counts[k] = counts.get(k, 0) + 1
    return ', '.join(f'{t} {op} x{n}' for (t, op), n in sorted(counts.items(), key=lambda i: (-i[1], i[0])))
