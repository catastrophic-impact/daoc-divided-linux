"""DR-591 (safe part): live drops of monsters we already spawn, linked to the item rows we already have.

    DevKit\\.venv\\Scripts\\python.exe -I make_live_drop_links_edits.py [world.db] [reference.sqlite3] [audit items folder]

Defaults: the real world (Source\\artifacts\\modern-client-test\\runtime\\data\\opendaoc.sqlite3.db, opened read-only),
Research\\Reference\\reference.sqlite3 and Research\\Audits\\Realm-Checks-2026-11-29\\items.

The 2026-11-29 realm item checks found ~375 live items per realm whose live dropping monster IS spawned here but nothing
links the item to it (Absorbacrom's MobXLootTemplate names an empty "Absorbacrom" table, Lilith, Legion, Cerberus ...).
This builds only that part:
- Evidence: ref_live_item_sources (Herald 1.126 / DAoC.gg / DAoC Buddy drop pairs), kind 'drop' or 'one-time drop'.
- Our row for the live item: the 11-29 audit's matches.json (all three realm slices), else ref_items.our_ids; one row
  per live item (matched by live id first, then fewest field mismatches), realm-compatible with the live item.
- The monster: a live dropper name with at least one hostile spawn here (Mob Realm 0, no PEACE flag, not a
  merchant/trainer/guard class). Monsters we do not spawn are never given drops.
- Skipped: the monster can already roll one of our rows of that item; artifacts; items with a live quest source or
  ClassicQuest rows (Herald lists quest steps' NPCs as droppers); Atlas-orb / Bountycraft rows our merchants or
  recipes already give (the 11-08 missing-drops rule keeps our own systems' items where those systems give them).
- Realm: a monster whose every spawn stands in one realm's zone drops only that realm's (or all-realm) versions.
  Zone realm = Allakhazam zone list by name, else the realm of most realm NPCs spawned in that zone.
- Tables, read the way LootGeneratorTemplate.cs reads them (names case-insensitive; a MobX row naming an empty or
  missing table falls back to the mob's own-name table when no row names that one):
  * the monster's own-name table when a MobX row names it, or names a table that does not exist, or there is no MobX
    row (then one MobX row <name> -> <name>, DropCount 1 is added so the link is explicit);
  * a monster whose MobX rows only name other (shared) tables gets an own-name MobX row and its own table, so no
    other monster starts dropping the item.
  * spawns whose NPCTemplate id has MobX rows read those first: the rows go to the own-name table that row names, or
    the spawn is reported and held.
- Chance, as the 11-08/11-09 missing-drops tables (make_missing_drops_edits.py) and the named-boss tables (Prince Abdin
  3-15%): at most one random table item drops a kill (DropCount), so per table and killer realm the new items together
  give one of them on about 50% of kills for a named monster (1-2 spawns) and 20% for a common one: chance =
  1 - (1 - target)^(1/n), whole percent, 1..15. One-time drops go to LootOTD (MinLevel 0), as the 11-08 patch did.
Inserts only. Applies nothing. Writes live-drop-links-2026-11-29.edits.json, .summary.json, .monsters.csv, .held.csv.
"""
import collections
import csv
import json
import os
import re
import sqlite3
import sys
import uuid

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, *(['..'] * 8)))      # ...\DAoC Offline
# DR591_OWN_SYSTEMS=1 (owner 2026-11-29 "add the drops too"): also give Atlas-orb / Bountycraft rows as live drops,
# written as a separate patch. Run it on a world that already has the first patch: already-linked pairs are skipped.
INCLUDE_OWN = os.environ.get('DR591_OWN_SYSTEMS') == '1'
TOPIC = 'live-drop-links-own-systems-2026-11-29' if INCLUDE_OWN else 'live-drop-links-2026-11-29'
WORLD = sys.argv[1] if len(sys.argv) > 1 else os.path.join(
    ROOT, 'Source', 'artifacts', 'modern-client-test', 'runtime', 'data', 'opendaoc.sqlite3.db')
REF = sys.argv[2] if len(sys.argv) > 2 else os.path.join(ROOT, 'Research', 'Reference', 'reference.sqlite3')
AUDIT = sys.argv[3] if len(sys.argv) > 3 else os.path.join(ROOT, 'Research', 'Audits', 'Realm-Checks-2026-11-29', 'items')
NS = uuid.UUID('6f1d1a52-8b3e-4d0e-9a51-591591591591')
REALM = {'Albion': 1, 'Midgard': 2, 'Hibernia': 3, 'All': 0}
RNAME = {0: 'All', 1: 'Albion', 2: 'Midgard', 3: 'Hibernia'}
PEACE = 0x10
NOT_HOSTILE = re.compile(r'merchant|trainer|guard|teleporter|healer|banker|vault|master|herald|lord|keeper|crafter',
                         re.I)


def uid(*parts):
    return str(uuid.uuid5(NS, '|'.join(str(p) for p in parts)))


def ro(p):
    c = sqlite3.connect('file:' + os.path.abspath(p).replace('\\', '/') + '?mode=ro', uri=True)
    c.row_factory = sqlite3.Row
    return c


W, R = ro(WORLD), ro(REF)
ITEMS = {r['Id_nb'].lower(): dict(r) for r in W.execute(
    'SELECT Id_nb, Name, Realm, PackageID, Object_Type, Item_Type, Level FROM ItemTemplate')}
ARTIFACT = {r[0].lower() for r in W.execute('SELECT ItemID FROM ArtifactXItem') if r[0]}
OWN_SYSTEMS = set() if os.environ.get('DR591_OWN_SYSTEMS') == '1' else {'atlas_orbs_item', 'offlinebountycraft'}    # orb / bounty point gear: stays where those systems give it
SOLD_OR_CRAFTED = {r[0].lower() for r in W.execute('SELECT ItemTemplateID FROM MerchantItem') if r[0]} | {
    r[0].lower() for r in W.execute('SELECT Id_nb FROM CraftedItem') if r[0]}
REFI = {r['id']: dict(r) for r in R.execute('SELECT id, name, realm, category, artifact, our_ids FROM ref_items')}

# ---------------- live item -> our candidate rows ----------------
cands = collections.defaultdict(dict)        # live id -> {our id lower: score (lower is better)}


def add(lid, idnb, by_id, mism):
    if not idnb or idnb.lower() not in ITEMS:
        return
    s = (0 if by_id else 1, mism)
    old = cands[lid].get(idnb.lower())
    if old is None or s < old:
        cands[lid][idnb.lower()] = s


for realm in ('albion', 'midgard', 'hibernia'):
    p = os.path.join(AUDIT, realm, 'matches.json')
    with open(p, encoding='utf-8') as f:
        m = json.load(f)
    if isinstance(m, dict):            # Albion: {live id: [[our id, matched by, mismatches, undecided], ...]}
        for lid, rows in m.items():
            for idnb, how, nmm, *_ in rows:
                add(int(lid), idnb, how == 'id', nmm or 0)
    else:                              # Midgard / Hibernia: [{live_id, our_id, matched_by, mismatch_records|result}]
        for r in m:
            mism = r.get('mismatch_records')
            if mism is None:
                mism = 0 if r.get('result') == 'exact' else 1
            add(int(r['live_id']), r['our_id'], r.get('matched_by') == 'id', mism)
for lid, r in REFI.items():
    if lid not in cands and r['our_ids']:
        for idnb in r['our_ids'].split(','):
            add(lid, idnb.strip(), False, 5)

# ---------------- live sources ----------------
live_drop = collections.defaultdict(set)     # live id -> {monster lower}
live_otd = collections.defaultdict(set)
live_kinds = collections.defaultdict(set)
for r in R.execute('SELECT item_id, kind, source FROM ref_live_item_sources'):
    live_kinds[r['item_id']].add(r['kind'])
    if r['kind'] == 'drop':
        live_drop[r['item_id']].add((r['source'] or '').strip().lower())
    elif r['kind'] == 'one-time drop':
        live_otd[r['item_id']].add((r['source'] or '').strip().lower())

# ---------------- zones and their realm ----------------
zones = collections.defaultdict(list)       # region -> [(zone id, name, x0, y0, x1, y1)]
for z in W.execute('SELECT ZoneID, RegionID, Name, OffsetX, OffsetY, Width, Height FROM Zones'):
    zones[z['RegionID']].append((z['ZoneID'], z['Name'], z['OffsetX'] * 8192, z['OffsetY'] * 8192,
                                 (z['OffsetX'] + z['Width']) * 8192, (z['OffsetY'] + z['Height']) * 8192))
zam_realm = {}
for r in R.execute('SELECT name, realm FROM src_zam_zones'):
    if r['name']:
        zam_realm.setdefault(r['name'].strip().lower(), set()).add(REALM.get(r['realm'], 0))


def zone_of(region, x, y):
    for zid, name, x0, y0, x1, y1 in zones.get(region, ()):
        if x0 <= (x or 0) < x1 and y0 <= (y or 0) < y1:
            return zid, name
    return None, None


mobs = [dict(r) for r in W.execute('SELECT Name, Realm, Region, X, Y, Level, Flags, ClassType, NPCTemplateID FROM Mob')]
zone_npc_realms = collections.defaultdict(collections.Counter)
for m in mobs:
    m['zone'], m['zone_name'] = zone_of(m['Region'], m['X'], m['Y'])
    if m['Realm'] in (1, 2, 3):
        zone_npc_realms[m['zone']][m['Realm']] += 1
zone_realm = {}
for reg, zl in zones.items():
    for zid, name, *_ in zl:
        z = zam_realm.get((name or '').strip().lower())
        if z and len(z) == 1:
            zone_realm[zid] = next(iter(z))
            continue
        c = zone_npc_realms.get(zid)
        if c and sum(c.values()) >= 5 and c.most_common(1)[0][1] >= 0.9 * sum(c.values()):
            zone_realm[zid] = c.most_common(1)[0][0]
        else:
            zone_realm[zid] = 0

# ---------------- spawned hostile monsters ----------------
spawn = collections.defaultdict(list)
for m in mobs:
    n = (m['Name'] or '').strip().lower()
    if not n:
        continue
    spawn[n].append(m)


def hostile(n):
    return [m for m in spawn.get(n, ()) if m['Realm'] == 0 and not ((m['Flags'] or 0) & PEACE)
            and not NOT_HOSTILE.search((m['ClassType'] or '').split('.')[-1])]


# ---------------- loot tables as the loot code reads them ----------------
lt = collections.defaultdict(dict)          # table lower -> {item lower: row}
lt_case = {}
for r in W.execute('SELECT TemplateName, ItemTemplateID, Chance FROM LootTemplate'):
    if r['TemplateName'] and r['ItemTemplateID']:
        lt[r['TemplateName'].lower()][r['ItemTemplateID'].lower()] = dict(r)
        lt_case.setdefault(r['TemplateName'].lower(), r['TemplateName'])
mx = collections.defaultdict(list)
for r in W.execute('SELECT MobName, LootTemplateName, DropCount FROM MobXLootTemplate'):
    if r['MobName']:
        mx[r['MobName'].lower()].append(dict(r))
otd = {(r[0].lower(), r[1].lower()) for r in W.execute('SELECT MobName, ItemTemplateID FROM LootOTD') if r[0] and r[1]}


def tables_read(key):
    """The tables a kill reads for a MobX key (mob name or NPCTemplate id), per LootGeneratorTemplate.GenerateLoot."""
    rows = mx.get(key)
    if not rows:
        return {key} if key in lt else set()
    has_own = any((r['LootTemplateName'] or '').lower() == key for r in rows)
    out = set()
    for r in rows:
        t = (r['LootTemplateName'] or key).lower()
        if t not in lt:
            if has_own:
                continue
            t = key
        out.add(t)
    return {t for t in out if t in lt}


def reachable(name):
    keys = {name}
    for m in spawn.get(name, ()):
        if m['NPCTemplateID'] and m['NPCTemplateID'] > 0 and str(m['NPCTemplateID']) in mx:
            keys.add(str(m['NPCTemplateID']))
    out = set()
    for k in keys:
        for t in tables_read(k):
            out |= set(lt[t])
    return out


# ---------------- plan ----------------
held = []
plan = collections.defaultdict(dict)       # monster lower -> {our id lower: (Id_nb, realm)}
plan_otd = []
stat = collections.Counter()
mob_realm_cache = {}


def mob_realms(n):
    if n not in mob_realm_cache:
        mob_realm_cache[n] = {zone_realm.get(m['zone'], 0) for m in hostile(n)}
    return mob_realm_cache[n]


def pick_row(lid, live_realm):
    rows = sorted(cands.get(lid, {}).items(), key=lambda kv: (kv[1], kv[0]))
    for idnb, _ in rows:
        r = ITEMS[idnb]['Realm'] or 0
        if live_realm == 0 or r in (0, live_realm):
            return idnb
    return None


for lid in sorted(set(live_drop) | set(live_otd)):
    ref = REFI.get(lid)
    if not ref:
        continue
    live_realm = REALM.get(ref['realm'], 0)
    spawned = sorted(n for n in live_drop.get(lid, set()) | live_otd.get(lid, set()) if hostile(n))
    if not spawned:
        stat['live monster not spawned here (out of scope)'] += 1
        continue
    all_rows = set(cands.get(lid, {}))
    base = {'live_id': lid, 'name': ref['name'], 'realm': ref['realm'], 'monsters': '; '.join(spawned)}
    if not all_rows:
        stat['held: no item row of ours'] += 1
        held.append(dict(base, why='no item row of ours (missing item, out of scope)'))
        continue
    if ref['artifact'] or all_rows & ARTIFACT:
        stat['held: artifact'] += 1
        held.append(dict(base, why='artifact'))
        continue
    if 'quest' in live_kinds[lid]:
        stat['held: live quest reward too'] += 1
        held.append(dict(base, why='live lists a quest source (dropper may be a quest step)'))
        continue
    row = pick_row(lid, live_realm)
    if row is None:
        stat['held: our rows are another realm'] += 1
        held.append(dict(base, why='our matched rows are another realm: ' + ', '.join(sorted(all_rows))[:200]))
        continue
    if (ITEMS[row]['PackageID'] or '').lower() == 'classicquest':
        stat['held: ClassicQuest row'] += 1
        held.append(dict(base, why=f'our row {ITEMS[row]["Id_nb"]} is a ClassicQuest item'))
        continue
    if (ITEMS[row]['PackageID'] or '').lower() in OWN_SYSTEMS and row in SOLD_OR_CRAFTED:
        stat['held: own-system row sold or crafted'] += 1
        held.append(dict(base, why=f'our row {ITEMS[row]["Id_nb"]} ({ITEMS[row]["PackageID"]}) is sold or crafted by our '
                                   'orb/bounty system (11-08 missing-drops rule: leave it there)'))
        continue
    for n in spawned:
        is_otd = n in live_otd.get(lid, set()) and n not in live_drop.get(lid, set())
        if any((n, r) in otd for r in all_rows) or (reachable(n) & all_rows):
            stat['already dropped by that monster'] += 1
            continue
        realms = mob_realms(n)
        if live_realm and len(realms) == 1 and next(iter(realms)) not in (0, live_realm):
            stat['skipped: monster stands in another realm\'s zone'] += 1
            held.append(dict(base, monsters=n, why=f'monster spawns only in {RNAME[next(iter(realms))]} zones'))
            continue
        if is_otd:
            plan_otd.append((n, ITEMS[row]['Id_nb'], lid))
        else:
            plan[n][row] = (ITEMS[row]['Id_nb'], ITEMS[row]['Realm'] or 0, lid)

edits, mrows = [], []
mx_added = collections.Counter()
per_realm_lt = collections.Counter()
per_realm_items = collections.defaultdict(set)


def mob_case(n):
    for m in hostile(n):
        if m['Name']:
            return m['Name'].strip()
    return n


import hashlib


def links_needed(n, table):
    """MobX rows (key, MobName, LootTemplateName, DropCount) so that every hostile spawn of n reads `table`, and keeps
    reading what it reads today. Returns (rows, why-held or None)."""
    name = mob_case(n)
    hs = hostile(n)
    tkeys = sorted({str(m['NPCTemplateID']) for m in hs if m['NPCTemplateID'] and m['NPCTemplateID'] > 0
                    and str(m['NPCTemplateID']) in mx})
    keys = ([n] if any(not (m['NPCTemplateID'] and str(m['NPCTemplateID']) in mx) for m in hs) else []) + tkeys
    out = []
    for k in keys:
        rows = mx.get(k, [])
        mname = name if k == n else k
        names = {(r['LootTemplateName'] or k).lower() for r in rows}
        dc = max([r['DropCount'] or 1 for r in rows] + [1])
        if table == n and k == n:
            # The own-name table: read with no MobX row, or when a row names it, or as the fallback for a row naming a
            # missing/empty table. Only a mob whose rows all name other existing tables needs an own row.
            if not rows:
                out.append((k, mname, table, 1))
            elif n not in names and all(t in lt for t in names):
                if lt.get(n):
                    return None, f'own table "{n}" holds {len(lt[n])} unread rows; linking it would wake them'
                out.append((k, mname, table, dc))
            continue
        if table in names:
            continue
        if not rows and k == n and n in lt:
            out.append((k, mname, lt_case.get(n, name), 1))   # its own table was read without a MobX row: keep it
        elif rows and k == n and n not in names and any(t not in lt for t in names) and n in lt and lt[n]:
            out.append((k, mname, lt_case.get(n, name), dc))  # it was the fallback table; a new row would end that
        out.append((k, mname, table, dc if rows else 1))
    return out, None


# Monsters with the same new list (the Labyrinth pool, Darkness Falls demons ...) share one table, as the 11-08 / 11-09
# missing-drops patch did; a monster alone with its list gets its own-name table.
groups = collections.defaultdict(list)
for n, items in plan.items():
    groups[(tuple(sorted(items)), len(hostile(n)) <= 2)].append(n)
for (key, named), ns in sorted(groups.items(), key=lambda kv: sorted(kv[1])):
    items = plan[ns[0]]
    cnt = collections.Counter()
    for idnb in key:
        realm = items[idnb][1]
        for r in ((1, 2, 3) if realm == 0 else (realm,)):
            cnt[r] += 1
    k = max(cnt.values())
    target = 0.5 if named else 0.2
    chance = max(1, min(15, round(100 * (1 - (1 - target) ** (1 / k)))))
    if len(ns) == 1:
        table = ns[0]
        tname = lt_case.get(table, mob_case(table))
    else:
        table = 'live drops ' + hashlib.sha1('|'.join(key).encode()).hexdigest()[:10] + (' named' if named else '')
        tname = table
    links, ok_ns = [], []
    for n in ns:
        rows, why = links_needed(n, table)
        if why:
            for idnb in key:
                Id, realm, lid = items[idnb]
                held.append({'live_id': lid, 'name': ITEMS[idnb]['Name'], 'realm': RNAME[realm], 'monsters': n,
                             'why': why})
            stat['held: own table has unread rows'] += len(key)
            continue
        links.append((n, rows))
        ok_ns.append(n)
    if not ok_ns:
        continue
    for idnb in key:
        Id, realm, lid = items[idnb]
        edits.append({'table': 'LootTemplate', 'insert': {
            'LootTemplate_ID': uid('ldl', table, idnb), 'TemplateName': tname, 'ItemTemplateID': Id,
            'Chance': chance, 'Count': 1}})
    for n, rows in links:
        hs = hostile(n)
        for kk, mname, tn, dc in rows:
            edits.append({'table': 'MobXLootTemplate', 'insert': {
                'MobXLootTemplate_ID': uid('ldlmx', kk, tn.lower()), 'MobName': mname,
                'LootTemplateName': tn, 'DropCount': dc}})
            mx_added['to the new table' if tn.lower() == table else 'keeps the own table it read before'] += 1
        c2 = collections.Counter()
        for idnb in key:
            realm = items[idnb][1]
            for r in ((1, 2, 3) if realm == 0 else (realm,)):
                c2[r] += 1
                per_realm_items[RNAME[r]].add(items[idnb][2])
        mrows.append({'monster': mob_case(n), 'spawns': len(hs), 'level': max(m['Level'] or 0 for m in hs),
                      'regions': ' '.join(map(str, sorted({m['Region'] for m in hs}))),
                      'zone realm': '/'.join(RNAME[r] for r in sorted(mob_realms(n))),
                      'table': tname, 'shared by': len(ok_ns), 'new items': len(key), 'chance %': chance,
                      'named': named, 'own table rows before': len(lt.get(n, {})),
                      'MobX before': '; '.join(f'{r["LootTemplateName"]}({r["DropCount"]})' for r in mx.get(n, [])),
                      'MobX added': '; '.join(f'{a}->{c}({d})' for a, _, c, d in rows),
                      'Albion': c2[1], 'Midgard': c2[2], 'Hibernia': c2[3],
                      'items': ', '.join(sorted(items[i][0] for i in key))[:600]})
    for r, v in cnt.items():
        per_realm_lt[RNAME[r]] += v
for n, Id, lid in sorted(set(plan_otd)):
    edits.append({'table': 'LootOTD', 'insert': {'LootOTD_ID': uid('ldlotd', n, Id.lower()), 'MobName': mob_case(n),
                                                 'ItemTemplateID': Id, 'MinLevel': 0}})
    realm = ITEMS[Id.lower()]['Realm'] or 0
    for r in ((1, 2, 3) if realm == 0 else (realm,)):
        per_realm_items[RNAME[r]].add(lid)

with open(os.path.join(HERE, TOPIC + '.edits.json'), 'w', encoding='utf-8') as f:
    json.dump(edits, f, indent=1, ensure_ascii=False)
with open(os.path.join(HERE, TOPIC + '.monsters.csv'), 'w', newline='', encoding='utf-8') as f:
    if mrows:
        w = csv.DictWriter(f, fieldnames=list(mrows[0]))
        w.writeheader()
        w.writerows(mrows)
with open(os.path.join(HERE, TOPIC + '.held.csv'), 'w', newline='', encoding='utf-8') as f:
    w = csv.DictWriter(f, fieldnames=['live_id', 'name', 'realm', 'monsters', 'why'])
    w.writeheader()
    w.writerows(held)
summary = {
    'world': WORLD, 'reference': REF,
    'edits': len(edits), 'by table': dict(collections.Counter(e['table'] for e in edits)),
    'monsters touched': len(mrows), 'tables': len({m['table'] for m in mrows}), 'LootOTD monsters': len({x[0] for x in plan_otd}),
    'live items newly dropped, by killer realm (realm-0 rows count for all three)':
        {k: len(v) for k, v in sorted(per_realm_items.items())},
    'LootTemplate rows by item realm reach': dict(per_realm_lt),
    'MobX rows added': dict(mx_added),
    'chance used (monsters)': dict(collections.Counter(m['chance %'] for m in mrows)),
    'live item / monster pairs': dict(stat),
    'held': dict(collections.Counter(re.sub(r'"[^"]*"|\d+|our row \S+', '#', h['why']).split(':')[0] for h in held)),
}
with open(os.path.join(HERE, TOPIC + '.summary.json'), 'w', encoding='utf-8') as f:
    json.dump(summary, f, indent=1, ensure_ascii=False, default=str)
print(json.dumps(summary, indent=1, default=str))
