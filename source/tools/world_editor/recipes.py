"""Recipes: one edit that writes all the rows of a common world job, the way the server reads them.

    {"recipe": "drop", "mob": "Lord of the Pit", "items": {"pit_sword": 10, "pit_shield": 5}}

Each recipe checks what it refers to (the mob, the items, the spell line ...) and turns into ordinary edits, which
`plan` shows row by row like any other. Notes it writes (for example "this mob had no MobXLootTemplate row, so now
at most 1 random item drops") are printed under the plan. `cli.py help recipes` / `help <recipe>` print this.

Positions ("at" / "near"): {"region": 1, "x": 1, "y": 2, "z": 3, "heading": 0}, or "near": a Mob_ID or mob name
(its region, spot and heading), plus optional "offset": [dx, dy] or [dx, dy, dz].
"""
from __future__ import annotations

import re

from .edits import EditError

RECIPES = {}
PAGES, SLOTS = 5, 30                      # MerchantTradeItems.MAX_PAGES_IN_TRADEWINDOWS / MAX_ITEM_IN_TRADEWINDOWS
RING = [(0, 0), (1, 0), (-1, 0), (0, 1), (0, -1), (0.7, 0.7), (-0.7, -0.7), (0.7, -0.7), (-0.7, 0.7),
        (2, 0), (-2, 0), (0, 2), (0, -2), (1.4, 1.4), (-1.4, -1.4), (1.4, -1.4), (-1.4, 1.4)]


def recipe(name, required=(), optional=()):
    def wrap(fn):
        RECIPES[name] = {'fn': fn, 'required': set(required), 'optional': set(optional) | {'recipe', 'note'},
                         'doc': (fn.__doc__ or '').strip()}
        return fn
    return wrap


def expand(p, e, label):
    name = e.get('recipe')
    if name not in RECIPES:
        raise EditError(f'unknown recipe "{name}" (recipes: {", ".join(sorted(RECIPES))})')
    r = RECIPES[name]
    missing = r['required'] - set(e)
    if missing:
        raise EditError(f'recipe {name} needs {", ".join(sorted(missing))}')
    unknown = set(e) - r['required'] - r['optional']
    if unknown:
        raise EditError(f'recipe {name} has no field(s) {", ".join(sorted(unknown))} '
                        f'(it takes {", ".join(sorted(r["required"] | r["optional"] - {"recipe", "note"}))})')
    return r['fn'](p, e, label)


def help_text(name=None):
    if name:
        if name not in RECIPES:
            raise EditError(f'unknown recipe "{name}" (recipes: {", ".join(sorted(RECIPES))})')
        r = RECIPES[name]
        return f'recipe {name}\n  needs: {", ".join(sorted(r["required"])) or "-"}\n' \
               f'  optional: {", ".join(sorted(r["optional"] - {"recipe", "note"})) or "-"}\n\n{r["doc"]}\n'
    return '\n'.join(f'{n:<14} {r["doc"].splitlines()[0]}' for n, r in sorted(RECIPES.items()))


# ------------------------------------------------------------------ shared lookups

def one_item(p, item_id):
    """An ItemTemplate row by Id_nb, else by its exact name when only one item has it."""
    rows = p.rows('ItemTemplate', {'Id_nb': item_id})
    if not rows:
        named = p.rows('ItemTemplate', {'Name': item_id}, limit=3)
        if len(named) == 1:
            p.note(f'item "{item_id}" is {named[0]["Id_nb"]} (by name)')
            return named[0]
        if len(named) > 1:
            raise EditError(f'several items are named "{item_id}" ({", ".join(r["Id_nb"] for r in named)}...); use the Id_nb')
        close = [r['Id_nb'] for r in p.rows('ItemTemplate', {'Id_nb': {'like': f'%{str(item_id)[:12]}%'}}, limit=5)]
        raise EditError(f'no ItemTemplate {item_id}' + (f' (similar: {", ".join(close)})' if close else ''))
    return rows[0]


def find_mob(p, ref, what='mob'):
    """A Mob row by Mob_ID, else by name (the first spawn; the count is noted)."""
    rows = p.rows('Mob', {'Mob_ID': ref}) if isinstance(ref, str) else []
    if rows:
        return rows[0]
    rows = p.rows('Mob', {'Name': ref})
    if not rows:
        close = [r['Name'] for r in p.rows('Mob', {'Name': {'like': f'%{ref}%'}}, limit=5)]
        raise EditError(f'no {what} "{ref}"' + (f' (similar: {", ".join(sorted(set(close)))})' if close else ''))
    if len(rows) > 1:
        p.note(f'"{ref}" names {len(rows)} spawns; used the first ({rows[0]["Mob_ID"]}, region {rows[0]["Region"]})')
    return rows[0]


def place(p, e, fallback=None):
    """(region, x, y, z, heading) from "at" / "near" + "offset"."""
    if 'at' in e and 'near' in e:
        raise EditError('give "at" or "near", not both')
    if 'at' in e:
        at = e['at']
        if isinstance(at, list) and len(at) in (4, 5):
            at = dict(zip(('region', 'x', 'y', 'z', 'heading'), at))
        if not isinstance(at, dict) or any(k not in at for k in ('region', 'x', 'y', 'z')):
            raise EditError('"at" is {"region", "x", "y", "z", "heading"} or [region, x, y, z, heading]')
        spot = [int(at['region']), int(at['x']), int(at['y']), int(at['z']), int(at.get('heading', 0))]
    elif 'near' in e:
        m = find_mob(p, e['near'], 'mob to stand near')
        spot = [m['Region'], m['X'], m['Y'], m['Z'], m['Heading'] or 0]
    elif fallback:
        spot = [fallback['Region'], fallback['X'], fallback['Y'], fallback['Z'], fallback['Heading'] or 0]
    else:
        raise EditError('say where: "at": {...} or "near": "<mob>"')
    off = e.get('offset') or [0, 0]
    if not isinstance(off, list) or len(off) not in (2, 3):
        raise EditError('"offset" is [dx, dy] or [dx, dy, dz]')
    spot[1] += int(off[0])
    spot[2] += int(off[1])
    if len(off) == 3:
        spot[3] += int(off[2])
    return spot


def first_number(text, default=None):
    m = re.search(r'-?\d+', str(text or ''))
    return int(m.group()) if m else default


def as_map(value, what, default):
    """{"a": 5, "b": 3} or ["a", "b"] or [["a", 5]] -> [(a, n)]."""
    if isinstance(value, dict):
        return list(value.items())
    if isinstance(value, list):
        out = []
        for v in value:
            if isinstance(v, list) and len(v) == 2:
                out.append((v[0], v[1]))
            elif isinstance(v, (str, int)):
                out.append((v, default))
            else:
                raise EditError(f'{what}: each entry is an id or [id, value]')
        return out
    raise EditError(f'{what} is an object {{id: value}} or a list')


# ------------------------------------------------------------------ items

BONUS_SLOTS = 10


@recipe('item', required=('id',), optional=('like', 'name', 'level', 'realm', 'bonuses', 'keep_bonuses', 'classes',
                                             'price', 'model', 'set', 'as'))
def item(p, e, label):
    """Make a new item from a similar one ("like"), or change an existing one, with bonuses by name.

    {"recipe": "item", "id": "storm_cloak", "like": "cloak_25th_anniversary_midgard", "name": "Storm Cloak",
     "level": 50, "realm": "Midgard", "bonuses": {"Strength": 15, "Constitution": 15, "Body Resist": 10},
     "classes": ["Stormforged"], "price": 50000, "set": {"Quality": 100}}

    - without "like", "id" must already exist and is changed in place
    - "bonuses" fill Bonus1..10 / Bonus1Type..10Type in order (names from eProperty) and clear the slots after
      them; "keep_bonuses": true keeps the item's own bonuses and adds these in its free slots
    - "classes" sets AllowedClasses (names or numbers; [] = every class)
    - "set" is any other column (names work for Object_Type, Item_Type, Type_Damage ...)
    """
    sets = dict(e.get('set') or {})
    for field, column in (('name', 'Name'), ('level', 'Level'), ('realm', 'Realm'), ('price', 'Price'), ('model', 'Model')):
        if field in e:
            sets[column] = e[field]
    if 'classes' in e:
        sets['AllowedClasses'] = e['classes'] if e['classes'] else '0'
    exists = p.rows('ItemTemplate', {'Id_nb': e['id']})
    if 'like' in e:
        if exists:
            raise EditError(f'ItemTemplate {e["id"]} already exists (leave out "like" to change it)')
        base = one_item(p, e['like'])
    else:
        if not exists:
            raise EditError(f'no ItemTemplate {e["id"]}; give "like": <a similar item> to make it')
        base = exists[0]
    if 'bonuses' in e:
        bonuses = as_map(e['bonuses'], 'bonuses', None)
        if e.get('keep_bonuses'):
            free = [i for i in range(1, BONUS_SLOTS + 1) if not base.get(f'Bonus{i}Type')]
        else:
            free = list(range(1, BONUS_SLOTS + 1))
            for i in free:
                sets.setdefault(f'Bonus{i}', 0)
                sets.setdefault(f'Bonus{i}Type', 0)
        if len(bonuses) > len(free):
            raise EditError(f'{len(bonuses)} bonuses, only {len(free)} free bonus slots')
        for slot, (prop, amount) in zip(free, bonuses):
            if not isinstance(amount, int) or isinstance(amount, bool):
                raise EditError(f'bonus {prop}: the amount is a whole number')
            sets[f'Bonus{slot}Type'] = prop
            sets[f'Bonus{slot}'] = amount
    if 'like' in e:
        edit = {'table': 'ItemTemplate', 'copy': base['Id_nb'], 'key': e['id'], 'set': sets}
    else:
        if not sets:
            raise EditError('nothing to change')
        edit = {'table': 'ItemTemplate', 'key': base['Id_nb'], 'set': sets}
    if e.get('as'):
        edit['as'] = e['as']
    return [edit]


# ------------------------------------------------------------------ merchants

@recipe('merchant_list', required=('list', 'items'), optional=('prices', 'currency', 'replace', 'description'))
def merchant_list(p, e, label):
    """Put items on a merchant list in the next free slots (5 pages x 30), with prices and the currency.

    {"recipe": "merchant_list", "list": "dr_storm_gear", "items": ["storm_cloak", "storm_helm"],
     "prices": {"storm_cloak": 50000}, "currency": "Mithril"}

    - items already on the list are left where they are; "replace": true empties the list first
    - "prices" set ItemTemplate.Price (copper, or currency items on a currency list): that price is the item's,
      everywhere it is sold
    - "currency": an item Id_nb makes it an item-currency list (offline_currency_lists; the NPC needs
      DOL.GS.GameCustomCurrencyMerchant: the merchant recipe does that); "coins" removes a currency
    """
    list_id = e['list']
    if not isinstance(list_id, str) or not list_id.strip():
        raise EditError('"list" is the merchant list name (ItemListID)')
    out = []
    current = p.rows('MerchantItem', {'ItemListID': list_id})
    if e.get('replace'):
        if current:
            out.append({'table': 'MerchantItem', 'delete': True, 'where': {'ItemListID': list_id}})
        current = []
    used = {(r['PageNumber'], r['SlotPosition']) for r in current}
    have = {str(r['ItemTemplateID']).lower() for r in current}
    free = [(pg, s) for pg in range(PAGES) for s in range(SLOTS) if (pg, s) not in used]
    items = [i for i, _ in as_map(e['items'], 'items', None)]
    added = 0
    for item_id in items:
        row = one_item(p, item_id)
        if row['Id_nb'].lower() in have:
            continue
        if not free:
            raise EditError(f'merchant list {list_id} is full ({PAGES * SLOTS} slots)')
        pg, s = free.pop(0)
        have.add(row['Id_nb'].lower())
        out.append({'table': 'MerchantItem', 'insert': {'ItemListID': list_id, 'ItemTemplateID': row['Id_nb'],
                                                         'PageNumber': pg, 'SlotPosition': s}})
        added += 1
    if not added and not e.get('replace'):
        p.note(f'every item is already on {list_id}')
    for item_id, price in as_map(e.get('prices') or {}, 'prices', None):
        row = one_item(p, item_id)
        out.append({'table': 'ItemTemplate', 'key': row['Id_nb'], 'set': {'Price': price}})
        sold = {r['ItemListID'] for r in p.rows('MerchantItem', {'ItemTemplateID': row['Id_nb']})} - {list_id}
        if sold:
            p.note(f'{row["Id_nb"]} price also changes on {", ".join(sorted(sold)[:5])}')
    currency = e.get('currency')
    if currency is not None:
        existing = p.rows('offline_currency_lists', {'ItemListID': list_id})
        if str(currency).lower() == 'coins':
            if existing:
                out.append({'table': 'offline_currency_lists', 'delete': list_id})
        else:
            cur = one_item(p, currency)
            out.append({'table': 'offline_currency_lists', 'match': ['ItemListID'],
                        'upsert': {'ItemListID': list_id, 'CurrencyItem': cur['Id_nb'],
                                   **({'Description': e['description']} if 'description' in e else {})}})
    return out


MERCHANT = 'DOL.GS.GameMerchant'
CURRENCY_MERCHANT = 'DOL.GS.GameCustomCurrencyMerchant'


@recipe('merchant', required=('list', 'name'), optional=('items', 'prices', 'currency', 'guild', 'like', 'at', 'near',
                                                         'offset', 'realm', 'model', 'level', 'set', 'as', 'replace'))
def merchant(p, e, label):
    """A merchant NPC selling a list (made or filled here when "items" is given).

    {"recipe": "merchant", "name": "Ylva", "guild": "Storm Gear", "list": "dr_storm_gear",
     "items": ["storm_cloak"], "currency": "Mithril", "near": "Hrolfr the Smith", "offset": [150, 0]}

    - looks like "like" (a Mob_ID or name), else like a merchant in the same region and realm
    - ClassType GameCustomCurrencyMerchant when the list has an item currency, else GameMerchant
    - "realm" defaults to the realm of the NPC it stands near, "level" to 50
    """
    out = []
    if 'items' in e or 'currency' in e or e.get('replace'):
        out += merchant_list(p, {'list': e['list'], 'items': e.get('items') or [], 'prices': e.get('prices'),
                                 'currency': e.get('currency'), 'replace': e.get('replace')}, label)
    elif not p.rows('MerchantItem', {'ItemListID': e['list']}):
        raise EditError(f'merchant list {e["list"]} has no items (give "items")')
    currency = e.get('currency')
    if currency is None:
        currency = (p.rows('offline_currency_lists', {'ItemListID': e['list']}) or [{}])[0].get('CurrencyItem')
    cls = CURRENCY_MERCHANT if currency and str(currency).lower() != 'coins' else MERCHANT
    region, x, y, z, heading = place(p, e)
    if 'like' in e:
        base = dict(find_mob(p, e['like'], 'NPC to look like'))
    else:
        realm = e.get('realm')
        near_realm = find_mob(p, e['near'])['Realm'] if 'near' in e and realm is None else None
        want = p.names.number('Mob', 'Realm', realm) if realm is not None else (near_realm or 0)
        looks = p.rows('Mob', {'Region': region, 'Realm': want, 'ClassType': {'like': '%Merchant%'}, 'Model': {'>': 0}}, limit=1) \
            or p.rows('Mob', {'Realm': want, 'ClassType': MERCHANT, 'Model': {'>': 0}}, limit=1)
        if not looks:
            raise EditError('found no merchant to copy the look from; give "like" or "model"')
        base = dict(looks[0])
        base.update({'Flags': 0, 'Speed': 0, 'RoamingRange': 0, 'AggroLevel': 0, 'AggroRange': 0, 'PathID': '',
                     'RespawnInterval': 0,
                     'NPCTemplateID': base.get('NPCTemplateID') if base.get('NPCTemplateID') in (None, 0, -1) else -1,
                     'EquipmentTemplateID': base.get('EquipmentTemplateID') or '', 'Realm': want,
                     'PackageID': '', 'OwnerID': '', 'HouseNumber': 0, 'Brain': ''})
    sets = {k: v for k, v in base.items() if k not in ('Mob_ID', 'LastTimeRowUpdated')}
    sets.update({'Name': e['name'], 'Guild': e.get('guild', sets.get('Guild') or ''), 'ClassType': cls,
                 'ItemsListTemplateID': e['list'], 'Region': region, 'X': x, 'Y': y, 'Z': z, 'Heading': heading,
                 'Level': e.get('level', 50)})
    if 'realm' in e:
        sets['Realm'] = e['realm']
    if 'model' in e:
        sets['Model'] = e['model']
    sets.update(e.get('set') or {})
    columns = p.info('Mob')['columns']
    sets = {k: v for k, v in sets.items() if k in columns or k in (e.get('set') or {})}
    if 'NPCTemplateID' in sets and sets['NPCTemplateID'] not in (None, -1, 0, ''):
        p.note('the copied NPC uses an NPC template, which can replace its name and look at server start')
    edit = {'table': 'Mob', 'insert': {k: v for k, v in sets.items() if v is not None}}
    if e.get('as'):
        edit['as'] = e['as']
    out.append(edit)
    return out


# ------------------------------------------------------------------ spawns

@recipe('spawn', required=(), optional=('like', 'template', 'at', 'near', 'offset', 'count', 'spread', 'name', 'level',
                                       'realm', 'set', 'as'))
def spawn(p, e, label):
    """Place NPCs or monsters: copies of a mob ("like") or from an NPC template ("template"), in a ring.

    {"recipe": "spawn", "like": "forest giant", "near": "Bjorn the Fisherman", "offset": [800, 0],
     "count": 4, "spread": 250, "set": {"RoamingRange": 300}}

    - "like": a Mob_ID or name (its first spawn); "template": an NpcTemplate TemplateId (sets NPCTemplateID;
      the server fills name, model, level and size from it at start, the row gets the template's first values)
    - "count" spawns stand in a ring "spread" units apart (default 160) around the spot
    - "as" names the spawn when "count" is 1
    """
    if ('like' in e) == ('template' in e):
        raise EditError('give "like" (a mob) or "template" (an NpcTemplate id)')
    count = int(e.get('count', 1))
    if not 1 <= count <= len(RING):
        raise EditError(f'"count" is 1-{len(RING)}; use "each" for more')
    if e.get('as') and count != 1:
        raise EditError('"as" names one spawn; this makes several')
    spread = int(e.get('spread', 160))
    if 'like' in e:
        base = find_mob(p, e['like'], 'mob to copy')
        sets = {k: v for k, v in base.items() if k not in ('Mob_ID', 'LastTimeRowUpdated')}
        if base.get('PathID'):
            p.note(f'the copied mob walks path {base["PathID"]}; the copies get no path (set PathID to keep it)')
            sets['PathID'] = ''
        spot = place(p, e, base)
    else:
        t = p.rows('NpcTemplate', {'TemplateId': e['template']})
        if not t:
            raise EditError(f'no NpcTemplate {e["template"]}')
        t = t[0]
        sets = {'ClassType': t.get('ClassType') or 'DOL.GS.GameNPC', 'Name': t.get('Name') or 'New Mob',
                'Guild': t.get('GuildName') or '', 'Model': first_number(t.get('Model'), 1),
                'Size': first_number(t.get('Size'), 50), 'Level': first_number(t.get('Level'), 1),
                'NPCTemplateID': t['TemplateId'], 'Speed': t.get('MaxSpeed') or 0,
                'AggroLevel': t.get('AggroLevel') or 0, 'AggroRange': t.get('AggroRange') or 0,
                'RespawnInterval': -1, 'FactionID': t.get('FactionID') or 0, 'Realm': 0}
        spot = place(p, e)
    for field, column in (('name', 'Name'), ('level', 'Level'), ('realm', 'Realm')):
        if field in e:
            sets[column] = e[field]
    columns = p.info('Mob')['columns']
    sets = {k: v for k, v in sets.items() if k in columns}
    sets.update(e.get('set') or {})
    out = []
    for i in range(count):
        dx, dy = RING[i]
        row = dict(sets, Region=spot[0], X=spot[1] + int(dx * spread), Y=spot[2] + int(dy * spread), Z=spot[3],
                   Heading=spot[4])
        edit = {'table': 'Mob', 'insert': {k: v for k, v in row.items() if v is not None}}
        if e.get('as'):
            edit['as'] = e['as']
        out.append(edit)
    return out


@recipe('path', required=('mob', 'points'), optional=('path', 'type', 'speed', 'wait', 'replace'))
def path(p, e, label):
    """A walk path for a mob: Path row, waypoints in order, and the mob's PathID (Speed 200 if it was 0).

    {"recipe": "path", "mob": "<Mob_ID>", "type": "Loop", "speed": 180,
     "points": [[1000, 2000, 300], [1200, 2000, 300], {"x": 1200, "y": 2300, "z": 310, "wait": 50}]}

    - "type": Once / Back and forth / Loop (default Loop); "speed" caps each leg (MaxSpeed), "wait" in 1/10 s
    - "path" names the path (default "<mob name>_<first 8 of its Mob_ID>"); an existing path of that name needs
      "replace": true, which deletes its old waypoints
    """
    m = find_mob(p, e['mob'], 'mob to walk')
    pid = e.get('path') or f'{re.sub(r"[^A-Za-z0-9]+", "_", m["Name"] or "mob").strip("_")}_{str(m["Mob_ID"])[:8]}'
    out = []
    old = p.rows('Path', {'PathID': pid})
    if old and not e.get('replace'):
        raise EditError(f'path {pid} already exists (add "replace": true to rebuild it)')
    if old:
        out.append({'table': 'PathPoints', 'delete': True, 'where': {'PathID': pid}, 'allow_none': True})
        out.append({'table': 'Path', 'key': old[0]['Path_ID'], 'set': {'PathType': e.get('type', 'Loop'),
                                                                     'RegionID': m['Region']}})
    else:
        out.append({'table': 'Path', 'insert': {'PathID': pid, 'PathType': e.get('type', 'Loop'), 'RegionID': m['Region']}})
    points = e['points']
    if not isinstance(points, list) or len(points) < 2:
        raise EditError('"points" is a list of at least two [x, y, z] or {"x", "y", "z", "speed", "wait"}')
    for step, pt in enumerate(points, 1):
        if isinstance(pt, list) and len(pt) == 3:
            pt = {'x': pt[0], 'y': pt[1], 'z': pt[2]}
        if not isinstance(pt, dict) or any(k not in pt for k in 'xyz'):
            raise EditError(f'point {step}: [x, y, z] or {{"x", "y", "z"}}')
        out.append({'table': 'PathPoints', 'insert': {'PathID': pid, 'Step': step, 'X': pt['x'], 'Y': pt['y'], 'Z': pt['z'],
                                                      'MaxSpeed': pt.get('speed', e.get('speed', 0)),
                                                      'WaitTime': pt.get('wait', e.get('wait', 0))}})
    sets = {'PathID': pid}
    if not m.get('Speed'):
        sets['Speed'] = 200
    out.append({'table': 'Mob', 'key': m['Mob_ID'], 'set': sets})
    return out


# ------------------------------------------------------------------ loot

@recipe('drop', required=('mob', 'items'), optional=('chance', 'count', 'table', 'drop_count'))
def drop(p, e, label):
    """Make a mob drop items, the way LootGeneratorTemplate reads loot.

    {"recipe": "drop", "mob": "Lord of the Pit", "items": {"pit_sword": 10, "pit_shield": 5}}
    {"recipe": "drop", "mob": "forest giant", "items": ["giant_tooth"], "chance": 25, "table": "giant parts"}

    - chances are 1-100 (100 always drops, "count" of it); an item already in that table gets the new chance
    - with no "table" the items go in the mob's own table (TemplateName = mob name)
    - a mob with MobXLootTemplate rows reads only the tables those rows name: a row for the table is added when
      missing ("drop_count", default 1, caps random drops a kill). A mob with none reads its own table freely;
      giving it another "table" adds rows for both, which caps its own table's random drops too (noted)
    - a mob whose spawns use an NPC template with its own MobXLootTemplate rows reads those: refused
    """
    mob = e['mob']
    spawns = p.rows('Mob', {'Name': mob})
    if not spawns and not p.rows('NpcTemplate', {'Name': mob}):
        close = sorted({r['Name'] for r in p.rows('Mob', {'Name': {'like': f'%{mob}%'}}, limit=8)})
        raise EditError(f'no mob named "{mob}"' + (f' (similar: {", ".join(close)})' if close else ''))
    templates = {str(s['NPCTemplateID']) for s in spawns if s.get('NPCTemplateID') not in (None, 0, -1, '')}
    for t in templates:
        if p.rows('MobXLootTemplate', {'MobName': t}):
            raise EditError(f'spawns of "{mob}" use NPC template {t}, whose MobXLootTemplate rows win over the name; '
                            f'give that template\'s table instead ("mob": "{t}")')
    own = mob
    owned = p.rows('LootTemplate', {'TemplateName': mob}, limit=1)
    if owned:
        own = owned[0]['TemplateName']
    table = e.get('table') or own
    mobx = p.rows('MobXLootTemplate', {'MobName': mob})
    drop_count = int(e.get('drop_count', 1))
    out = []

    def link(name):
        if not any(str(r['LootTemplateName']).lower() == str(name).lower() for r in mobx):
            out.append({'table': 'MobXLootTemplate', 'insert': {'MobName': mob, 'LootTemplateName': name,
                                                                'DropCount': drop_count}})
    if mobx:
        link(table)
    elif str(table).lower() != str(own).lower():
        link(table)
        if p.rows('LootTemplate', {'TemplateName': own}, limit=1):
            link(own)
            p.note(f'"{mob}" had no MobXLootTemplate row: now at most {drop_count} random item(s) a kill from its own '
                   f'table too (it was every roll that hit)')
    default = e.get('chance')
    for item_id, chance in as_map(e['items'], 'items', default):
        if chance is None:
            raise EditError(f'{item_id}: give its chance ({{"{item_id}": 10}}) or "chance" for all')
        if not isinstance(chance, int) or not (1 <= chance <= 100 or chance < 0):
            raise EditError(f'{item_id}: chance is 1-100 (negative = the timed XP item drop)')
        row = one_item(p, item_id)
        values = {'TemplateName': table, 'ItemTemplateID': row['Id_nb'], 'Chance': chance, 'Count': int(e.get('count', 1))}
        out.append({'table': 'LootTemplate', 'match': ['TemplateName', 'ItemTemplateID'], 'upsert': values})
    return out


@recipe('otd', required=('mob', 'item'), optional=('min_level',))
def otd(p, e, label):
    """A one-time drop (LootOTD): the item drops once per character from that mob.

    {"recipe": "otd", "mob": "Lord of the Pit", "item": "pit_crown", "min_level": 45}
    """
    if not p.rows('Mob', {'Name': e['mob']}, limit=1):
        raise EditError(f'no mob named "{e["mob"]}"')
    row = one_item(p, e['item'])
    return [{'table': 'LootOTD', 'match': ['MobName', 'ItemTemplateID'],
             'upsert': {'MobName': e['mob'], 'ItemTemplateID': row['Id_nb'], 'MinLevel': int(e.get('min_level', 0))}}]


# ------------------------------------------------------------------ spells, crafting, settings

@recipe('spell_line', required=('line', 'spells'), optional=('level',))
def spell_line(p, e, label):
    """Put spells on a spell line at a level (LineXSpell); a spell already there gets the new level.

    {"recipe": "spell_line", "line": "Stormcalling", "spells": {"64010": 20, "64011": 30}}
    {"recipe": "spell_line", "line": "Stormcalling", "spells": [64012, 64013], "level": 40}
    """
    lines = p.rows('SpellLine', {'KeyName': e['line']})
    if not lines:
        close = sorted({r['KeyName'] for r in p.rows('SpellLine', {'KeyName': {'like': f'%{e["line"]}%'}}, limit=8)})
        raise EditError(f'no spell line "{e["line"]}"' + (f' (similar: {", ".join(close)})' if close else ''))
    line = lines[0]['KeyName']
    out = []
    for spell, level in as_map(e['spells'], 'spells', e.get('level')):
        if level is None:
            raise EditError(f'spell {spell}: give its level or "level" for all')
        sid = int(spell)
        if not p.rows('Spell', {'SpellID': sid}):
            raise EditError(f'no Spell {sid}')
        out.append({'table': 'LineXSpell', 'match': ['LineName', 'SpellID'],
                    'upsert': {'LineName': line, 'SpellID': sid, 'Level': int(level)}})
    return out


@recipe('craft', required=('item', 'skill', 'level', 'ingredients'), optional=('templated',))
def craft(p, e, label):
    """A crafting recipe: CraftedItem + its ingredients (CraftedXItem). An existing recipe for the item is replaced.

    {"recipe": "craft", "item": "storm_cloak", "skill": "Tailoring", "level": 1000,
     "ingredients": {"heavy_leather_square": 20, "lambent_thread": 10}}
    """
    row = one_item(p, e['item'])
    out = [{'table': 'CraftedItem', 'match': ['Id_nb'],
            'upsert': {'Id_nb': row['Id_nb'], 'CraftingLevel': int(e['level']), 'CraftingSkillType': e['skill'],
                       'MakeTemplated': int(bool(e.get('templated')))}}]
    ingredients = as_map(e['ingredients'], 'ingredients', None)
    if not ingredients:
        raise EditError('a recipe needs ingredients')
    if p.rows('CraftedXItem', {'CraftedItemId_nb': row['Id_nb']}, limit=1):
        out.append({'table': 'CraftedXItem', 'delete': True, 'where': {'CraftedItemId_nb': row['Id_nb']}})
    for ing, count in ingredients:
        if not isinstance(count, int) or count < 1:
            raise EditError(f'{ing}: the count is a whole number of at least 1')
        out.append({'table': 'CraftedXItem', 'insert': {'CraftedItemId_nb': row['Id_nb'],
                                                         'IngredientId_nb': one_item(p, ing)['Id_nb'], 'Count': count}})
    return out


@recipe('setting', required=('key', 'value'))
def setting(p, e, label):
    """A server setting (ServerProperty.Value) by key; the value is stored as text.

    {"recipe": "setting", "key": "xp_rate", "value": 2}
    """
    rows = p.rows('ServerProperty', {'Key': e['key']})
    if not rows:
        close = [r['Key'] for r in p.rows('ServerProperty', {'Key': {'like': f'%{e["key"]}%'}}, limit=8)]
        raise EditError(f'no server setting "{e["key"]}"' + (f' (similar: {", ".join(close)})' if close else ''))
    value = e['value']
    value = ('True' if value else 'False') if isinstance(value, bool) else str(value)
    return [{'table': 'ServerProperty', 'key': rows[0]['Key'], 'set': {'Value': value}}]
