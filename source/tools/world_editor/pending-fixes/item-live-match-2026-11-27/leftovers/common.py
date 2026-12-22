r"""Shared readers for the five leftover generators of the 2026-11-27 item match audit. Reads only.

    world()      the test world (or the copy named in LEFTOVERS_WORLD), read-only
    Live()       Herald 1.126 export + the DAoC.gg / Buddy tables of the reference database
    pairs()      world row -> the live items it stands for, from the best matching we hold
"""
import collections
import json
import os
import re
import sqlite3
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
PENDING = os.path.dirname(os.path.dirname(HERE))
sys.path.insert(0, PENDING)
from herald_items import Herald, official_type  # noqa: E402,F401

ROOT = HERE
while not (os.path.isdir(os.path.join(ROOT, 'Research')) and os.path.isdir(os.path.join(ROOT, 'DevKit'))):
    ROOT = os.path.dirname(ROOT)
AUDIT = os.path.join(ROOT, 'Research', 'Audits', 'Item-Live-Match-2026-11-27')
WORLD = os.environ.get('LEFTOVERS_WORLD') or os.path.join(
    ROOT, 'Source', 'artifacts', 'modern-client-test', 'runtime', 'data', 'opendaoc.sqlite3.db')
REF = os.path.join(ROOT, 'Research', 'Reference', 'reference-test.sqlite3')
ZIP = os.path.join(ROOT, 'Research', 'Sources', 'Herald-Item-Database-1.126', 'daoc_item_database_combined.zip')

# Rows other work owns or the owner keeps as they are.
CUSTOM_PACKAGES = {'atlas_orbs_item', 'OfflineBountycraft', 'DR Mithril store 2026-11-14', 'OfflineFishing', 'Mythirians',
                   'DR_ChampMerchant'}
CUSTOM_WORDS = ('stormforged', 'sovereign', 'regalia', 'mithril', 'fishing', 'bountycraft', 'bounty_', 'horse',
                'deathknight', 'pendragon', 'tuatha')
CHAMPION = 'DR_ChampionWeapons'
BONUS_COLS = [(f'Bonus{n}Type', f'Bonus{n}') for n in range(1, 11)]
SPELL_COLS = ('SpellID', 'SpellID1', 'ProcSpellID', 'ProcSpellID1')


def ro(path):
    return sqlite3.connect('file:' + path.replace('\\', '/') + '?mode=ro', uri=True)


def world():
    con = ro(WORLD)
    con.row_factory = sqlite3.Row
    return con


def is_custom(row):
    """Custom content the owner keeps as it is, or rows another running patch owns outright (Atlas orb shop)."""
    pkg = row['PackageID'] or ''
    low = (pkg + ' ' + row['Id_nb']).lower()
    return pkg in CUSTOM_PACKAGES or any(w in low for w in CUSTOM_WORDS)


def merged():
    return json.load(open(os.path.join(AUDIT, 'merged.json'), encoding='utf-8'))


def old_version_rows(records):
    """Rows the audit calls an older version of the live item, an Atlas orb row or an artifact, or matched only to the
    closest of several live versions: the guard the first patch used. Other work replaces these rows whole."""
    bad = set()
    for r in records:
        rc = str(r['root_cause'])
        if (rc in ('R01', 'R03') or rc[:2] in ('A.', 'C.', 'E.') or 'artifact' in rc.lower()
                or 'closest' in str(r.get('matched_by'))):
            bad.add(str(r['our_id']).lower())
    return bad


class Live:
    def __init__(self):
        self.h = Herald(ZIP)
        self.items = {i['id']: i for i in self.h.items}
        self.ref = ro(REF)
        self.gg_delve, self.gg_realm = {}, {}
        for i, d, realm in self.ref.execute('select id, delve_text, realm from src_gg_items'):
            self.gg_delve[i] = d or ''
            self.gg_realm[i] = realm
        self.buddy_delve = {i: d or '' for i, d in self.ref.execute('select item_id, delve_text from src_buddy_items')}
        self.gg_abilities = collections.defaultdict(list)
        for i, o, name, kind, d in self.ref.execute(
                'select item_id, ordinal, name, kind, description from src_gg_abilities order by item_id, ordinal'):
            self.gg_abilities[i].append({'name': name, 'kind': kind, 'description': d or ''})

    HEADER = re.compile(r'^(Secondary )?(Charged Magic Ability|Charged Magic Item|Magical Ability|Offensive Proc Ability|'
                        r'Defensive Proc Ability):\s*$')
    END = re.compile(r'^(Damage Modifiers|Armor Modifiers|Can use item every|Cannot be|Bonus Level)')

    @classmethod
    def blocks(cls, delve):
        """The ability blocks of an item delve:
        [{'position', 'header', 'lines', 'charges', 'max', 'trigger': use | proc | reactive | worn | None}]."""
        out, cur = [], None
        for line in (delve or '').replace('\r', '').split('\n'):
            s = line.strip()
            m = cls.HEADER.match(s)
            if m:
                cur = {'position': 2 if m.group(1) else 1, 'header': m.group(2), 'lines': [], 'charges': None, 'max': None,
                       'trigger': None}
                out.append(cur)
            elif cur is not None:
                if cls.END.match(s):
                    cur = None
                    continue
                c = re.match(r'^- (\d+) Charges$', s)
                x = re.match(r'^- (\d+) Max$', s)
                if c:
                    cur['charges'] = int(c.group(1))
                elif x:
                    cur['max'] = int(x.group(1))
                elif 'cast when the item is used' in s:
                    cur['trigger'] = 'use'
                elif 'chance of casting when this weapon strikes' in s:
                    cur['trigger'] = 'proc'
                elif 'chance of casting when this armor is hit' in s:
                    cur['trigger'] = 'reactive'
                elif 'active when the item is' in s:
                    cur['trigger'] = 'worn'
                elif s.startswith('- Requirement'):
                    pass
                elif s:
                    cur['lines'].append(re.sub(r'\s+', ' ', s))
        return out

    @staticmethod
    def use_seconds(delve):
        m = re.search(r'Can use item every:\s*(\d+):(\d+) min', delve or '')
        return int(m.group(1)) * 60 + int(m.group(2)) if m else None


def pairs(con, records=None):
    """World Id_nb (lower) -> {live id: how it was matched}, from the best matching we hold for the row:
    the `lv<id>` import id; else the realm agents' matching (Midgard and Hibernia matches.json, every merged.json
    record); else the reference database's exact-name match. A row can stand for several live items (versions,
    realm copies); the generators act only when all of them say the same thing."""
    rows = {r[0].lower() for r in con.execute('select Id_nb from ItemTemplate')}
    out = collections.defaultdict(dict)
    for key in rows:
        m = re.match(r'^lv(\d+)$', key)
        if m:
            out[key][int(m.group(1))] = 'lv id'
    audit = collections.defaultdict(dict)
    for realm in ('midgard', 'hibernia'):
        for m in json.load(open(os.path.join(AUDIT, realm, 'matches.json'), encoding='utf-8')):
            audit[str(m['our_id']).lower()].setdefault(m['live_id'], f"{realm}: {m['matched_by']}")
    for r in records if records is not None else merged():
        audit[str(r['our_id']).lower()].setdefault(r['live_id'], f"{r['slice']}: {r.get('matched_by')}")
    for key, v in audit.items():
        if key in rows and key not in out:
            out[key] = dict(v)
    for i, ours, how in ro(REF).execute("select id, our_ids, our_match from ref_items where our_ids is not null"):
        if how == 'exact':
            for key in str(ours).lower().split(','):
                if key in rows and key not in audit and not re.match(r'^lv\d+$', key):
                    out[key].setdefault(i, 'reference: exact name')
    return out


def write(name, edits, report):
    json.dump(edits, open(os.path.join(HERE, f'{name}.edits.json'), 'w', encoding='utf-8'), indent=1)
    json.dump(report, open(os.path.join(HERE, f'{name}.report.json'), 'w', encoding='utf-8'), indent=1, default=str)
