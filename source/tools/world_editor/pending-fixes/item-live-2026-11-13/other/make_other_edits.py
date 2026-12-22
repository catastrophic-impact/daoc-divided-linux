r"""Item live pass 2026-11-13, OTHER agent: non-equipment items and crafting recipes vs the 1.130 client.

    python -I make_other_edits.py [--db <world.sqlite3.db>] [--ref <reference.sqlite3>] [--audit <audit other dir>]

Reads the test world, Research\Reference\reference.sqlite3 and the 2026-11-13 audit (all read-only) and writes,
beside this script:
  other.edits.json        World Workshop edits (plan with cli.py, nothing is applied here)
  spells-needed.json      Spell rows the items reference that the world lacks (for the spells agent)
  store-items.json        items that are bought, not crafted/dropped (for the stores agent)
  report.json             counts, every skipped recipe and why, report-only lists (dead duplicates, Fly to tickets)

Live authority for crafting is the 1.130 client recipe list (tdl.crf, table src_client_recipes): recipe id, name,
skill and ingredient names/counts. The server looks the client's recipe id up in CraftedItem and takes ingredients
from CraftedXItem rows keyed by the PRODUCT Id_nb (Recipe.LoadFromDB), matching the player's items by Name
(AbstractCraftingSkill.CheckRawMaterials). So one product template = one ingredient list.

Id conventions (RULES.md + this folder):
  lv<HeraldId>          Herald 1.126 "Other" items
  lvcr<client recipe>   a recipe product the client lists and no live item id exists for (siege, draughts, gems...)
  lvci_<slug>           a client recipe ingredient with no item and no recipe of its own (essences, demon seal fragment)
  glowing_dreaded_seal, sanguine_dreaded_seal, lambent_dreaded_seal(2), fulgent_dreaded_seal, effulgent_dreaded_seal:
                        the ids the server code already expects (DreadedSealCollector / LootGeneratorDreadedSeals)
  Spells with no live spell id (potions; the client has no spell id for them): the world's potion convention is
  SpellID = client spells.csv effect id (Elixir of Strength 8090 ...); the Draughts use 8108-8116 the same way and
  the six special draughts 870001-870006 (a free range). The spells agent creates them (spells-needed.json).
"""
import argparse
import collections
import json
import re
import sqlite3
import uuid
from pathlib import Path

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[9]                      # ...\DAoC Offline
WORLD = ROOT / 'Source' / 'artifacts' / 'modern-client-test' / 'runtime' / 'data' / 'opendaoc.sqlite3.db'
REF = ROOT / 'Research' / 'Reference' / 'reference.sqlite3'
AUDIT = ROOT / 'Research' / 'Audits' / 'Item-Gaps-2026-11-13' / 'other'
MERCHANT_PASS = HERE.parents[1] / 'merchant-pass-2026-11-13.patch.json'
PKG = 'DR live items 2026-11-13 other'
NS = uuid.UUID('0d6a3c2e-55b1-4f0e-a7d4-1113c0ffee00')

REALM = {'Albion': 1, 'Midgard': 2, 'Hibernia': 3}
SKILL = {'Siegecraft': 3, 'Alchemy': 4, 'Metalwork': 6, 'Leatherwork': 7, 'Clothwork': 8, 'Spellcraft': 13,
         'Woodwork': 14}
POISON_LIST = '77793010'


def ro(p):
    c = sqlite3.connect(f'file:{Path(p).as_posix()}?mode=ro', uri=True)
    c.row_factory = sqlite3.Row
    return c


def key(s):
    """Loose name key (as the audit): letters/digits, no plural s."""
    return ' '.join(re.sub(r's$', '', w) for w in re.sub(r"[^a-z0-9 ]", '', str(s or '').lower().replace("'s ", 's ')).split())


def slug(s):
    return re.sub(r'[^a-z0-9]+', '_', s.lower()).strip('_')


class Gen:
    def __init__(self, db, ref, audit):
        self.W, self.R = ro(db), ro(ref)
        self.audit = Path(audit)
        self.edits, self.spells, self.store = [], {}, []
        self.report = collections.defaultdict(list)
        self.counts = collections.Counter()
        self.items = {r['Id_nb'].lower(): dict(r) for r in self.W.execute('SELECT * FROM ItemTemplate')}
        self.new_ids = {}                                   # lower id -> name/realm of items this file creates
        self.by_key = collections.defaultdict(list)
        for i, it in self.items.items():
            self.by_key[key(it['Name'])].append(i)
        self.recipes = {r['CraftedItemID']: dict(r) for r in self.W.execute('SELECT * FROM CraftedItem')}
        self.recipe_of = collections.defaultdict(list)
        for r in self.recipes.values():
            self.recipe_of[r['Id_nb'].lower()].append(r['CraftedItemID'])
        self.cxi = collections.defaultdict(list)
        for r in self.W.execute('SELECT * FROM CraftedXItem'):
            self.cxi[r['CraftedItemId_nb'].lower()].append(dict(r))
        self.new_cxi = set()
        self.ing_use = collections.Counter(r['IngredientId_nb'].lower() for rows in self.cxi.values() for r in rows)
        self.sold = collections.Counter(r[0].lower() for r in self.W.execute('SELECT ItemTemplateID FROM MerchantItem'))
        self.spell_ids = {r[0] for r in self.W.execute('SELECT SpellID FROM Spell')}
        self.models = {int(r[0]) for r in self.R.execute('SELECT ID FROM src_client_objects') if str(r[0]).isdigit()}
        self.client = [dict(r) for r in self.R.execute('SELECT * FROM src_client_recipes')]
        self.client_by_id = {r['recipe_id']: r for r in self.client}
        mp = json.loads(MERCHANT_PASS.read_text(encoding='utf-8')) if MERCHANT_PASS.exists() else {'changes': []}
        self.price_locked = {str(c['key']).lower() for c in mp['changes'] if c['table'] == 'ItemTemplate'}

    # ------------------------------------------------------------------ helpers
    def exists(self, i):
        return i.lower() in self.items or i.lower() in self.new_ids

    def name_of(self, i):
        i = i.lower()
        return self.items[i]['Name'] if i in self.items else self.new_ids[i]['Name']

    def resolve(self, realm, name):
        """Client ingredient name -> item id: same loose name, recipe realm or realm 0, prefer ids recipes already
        use, then ids merchants sell, then the shortest id (same choice the 11-08 recipe pass made)."""
        k, rid = key(name), REALM.get(realm, 0)
        cands = [i for i in self.by_key.get(k, []) if self.items[i]['Realm'] in (rid, 0)]
        cands += [i for i, v in self.new_ids.items() if key(v['Name']) == k and v['Realm'] in (rid, 0)]
        if not cands:  # materials are matched by Name in CheckRawMaterials, so a wrong Realm on the row does not matter
            cands = list(self.by_key.get(k, []))
        if not cands:
            return None
        return sorted(cands, key=lambda i: (-self.ing_use[i], -self.sold[i], len(i), i))[0]

    def real_id(self, i):
        i = i.lower()
        return self.items[i]['Id_nb'] if i in self.items else self.new_ids[i]['Id_nb']

    def add_item(self, new_id, base, sets, why):
        assert not self.exists(new_id), new_id
        assert base.lower() in self.items, base
        s = dict(sets)
        s.setdefault('PackageID', PKG)
        s.setdefault('LastTimeRowUpdated', '2026-11-13 00:00:00')
        if 'Model' in s and s['Model'] and s['Model'] not in self.models and not (49 <= s.get('Object_Type', 0) <= 84):
            self.report['art problems'].append(f'{new_id}: model {s["Model"]} not in client objects.csv')
        self.edits.append({'table': 'ItemTemplate', 'copy': self.items[base.lower()]['Id_nb'], 'key': new_id, 'set': s})
        merged = dict(self.items[base.lower()]); merged.update(s); merged['Id_nb'] = new_id
        self.new_ids[new_id.lower()] = merged
        self.by_key[key(merged['Name'])]  # touch
        self.counts['items added: ' + why] += 1

    def set_item(self, i, sets, why):
        it = self.items[i.lower()]
        s = {c: v for c, v in sets.items() if it.get(c) != v}
        if 'Price' in s and i.lower() in self.price_locked:
            s.pop('Price')
        if not s:
            return False
        self.edits.append({'table': 'ItemTemplate', 'key': it['Id_nb'], 'set': s})
        self.counts['items fixed: ' + why] += 1
        return True

    def add_recipe(self, rid, product, trade, level, ingredients, why, client_name=''):
        """CraftedItem row with the client's id + CraftedXItem rows keyed by the product (if it has none yet)."""
        rid = str(rid)
        prod = self.real_id(product)
        if rid in self.recipes:
            have = self.recipes[rid]['Id_nb']
            if have.lower() == prod.lower():
                return 'present'
            self.report['recipe id taken by another product'].append(f'{rid} {client_name}: world has {have}')
            return 'conflict'
        want = collections.Counter()
        for ing, n in ingredients:
            want[ing] += n
        have_rows = self.cxi.get(prod.lower(), [])
        if have_rows:
            have = collections.Counter({r['IngredientId_nb'].lower(): r['Count'] for r in have_rows})
            if {k.lower(): v for k, v in want.items()} != dict(have) and \
                    collections.Counter({key(self.name_of(k)): v for k, v in have.items()}) != \
                    collections.Counter({key(self.name_of(k)): v for k, v in want.items()}):
                self.report['product already has other ingredients'].append(
                    f'{rid} {client_name} -> {prod}: has {dict(have)}, client {dict(want)}')
                return 'conflict'
        elif prod.lower() not in self.new_cxi:
            for n, (ing, count) in enumerate(sorted(want.items())):
                self.edits.append({'table': 'CraftedXItem', 'insert': {
                    'CraftedXItem_ID': str(uuid.uuid5(NS, f'{rid}-{n}')), 'CraftedItemId_nb': prod,
                    'IngredientId_nb': self.real_id(ing), 'Count': count, 'LastTimeRowUpdated': '2026-11-13 00:00:00'}})
                self.counts['CraftedXItem rows added'] += 1
            self.new_cxi.add(prod.lower())
        self.edits.append({'table': 'CraftedItem', 'insert': {
            'CraftedItemID': rid, 'CraftedItem_ID': rid, 'Id_nb': prod, 'CraftingLevel': level,
            'CraftingSkillType': SKILL[trade], 'MakeTemplated': 0, 'LastTimeRowUpdated': '2026-11-13 00:00:00'}})
        self.recipes[rid] = {'CraftedItemID': rid, 'Id_nb': prod}
        self.counts[f'recipes added: {trade} / {why}'] += 1
        return 'added'

    def ingredients_of(self, cr, aliases=None):
        out, missing = [], []
        for n, c in json.loads(cr['ingredients_json']):
            nm = (aliases or {}).get(n.lower(), n)
            i = self.resolve(cr['realm'], nm)
            (out if i else missing).append((i, c) if i else n)
        return out, missing

    def need_spell(self, sid, **info):
        if sid in self.spell_ids:
            return
        self.spells.setdefault(sid, {'SpellID': sid, **info, 'used_by': []})

    def use_spell(self, sid, item):
        if sid in self.spells:
            self.spells[sid]['used_by'].append(item)

    # ------------------------------------------------------------------ 1. siegecraft
    SIEGE_ART = {  # (inventory/world model, object type of the deployed weapon)
        'war ram': (2600, 83), 'fortified war ram': (2602, 83), 'catapult': (2598, 81), 'trebuchet': (2599, 84),
        'ballista': (2596, 80), 'palintone': (2645, 80)}
    AMMO_ART = {'stone shot': 1681, 'dense stone shot': 1681, 'ice ball': 2621, 'arctic ice ball': 2621,
                'boulder': 1681, 'flawless boulder': 1681, 'lava stone': 1681, 'incandescent lava stone': 1681,
                'Demon Seal Boulder': 1681, 'Demon Seal Barrage': 1681}

    def siege(self):
        recs = sorted((r for r in self.client if r['trade'] == 'Siegecraft'),
                      key=lambda r: (r['realm'], 0 if 'Apparatus' in r['category'] or 'Ammunition' in r['category'] else 1, r['recipe_id']))
        # the 3 Hibernian ballista-bolt recipe ids the world maps to spellcraft gems (client ids are global)
        wrong = {}
        for r in recs:
            rid = str(r['recipe_id'])
            if rid in self.recipes:
                prod = self.recipes[rid]['Id_nb'].lower()
                pname = self.items.get(prod, {}).get('Name', '')
                if key(pname) != key(r['name']):
                    wrong[rid] = prod
        for rid, prod in wrong.items():
            other = [x for x in self.recipe_of[prod] if x != rid]
            cr = self.client_by_id[int(rid)]
            gem_ids = [str(c['recipe_id']) for c in self.client if key(c['name']) == key(self.items[prod]['Name'])
                       or (c['realm'] == cr['realm'] and c['trade'] == 'Spellcraft' and False)]
            self.report['siege recipe ids that pointed at gems'].append(
                f'{rid} ({cr["name"]}) -> {self.items[prod]["Id_nb"]} "{self.items[prod]["Name"]}"; gem also crafted by {other or "nothing else"}')
            # repoint: the client id belongs to the bolt; the gem keeps any other recipe id it has
            self.edits.append({'table': 'CraftedItem', 'key': rid, 'set': {'Id_nb': f'lvcr{rid}', 'CraftingLevel': cr['skill'],
                                                                         'CraftingSkillType': 3}})
            self.recipes[rid] = {'CraftedItemID': rid, 'Id_nb': f'lvcr{rid}', '_repoint': True}
            self.counts['recipes repointed: Siegecraft ids that pointed at spellcraft gems'] += 1
        app_ids = {}
        for r in recs:
            rid, realm, nm, cat = str(r['recipe_id']), REALM[r['realm']], r['name'], r['category']
            if rid in self.recipes and not self.recipes[rid].get('_repoint'):
                self.counts['siege recipes already present'] += 1
                continue
            pid = f'lvcr{rid}'
            lvl = r['item_level']
            if 'Apparatus' in cat:
                kind = re.sub(r'^(field|fortified) | apparatus$', '', nm)
                model = self.SIEGE_ART['fortified war ram' if nm.startswith('fortified war ram') else kind][0]
                self.add_item(pid, 'siege_ram_apparatus', {
                    'Name': nm, 'Level': lvl, 'Model': model, 'Realm': realm, 'Price': 0, 'Object_Type': 0,
                    'Item_Type': 40, 'MaxCount': 1, 'Description': 'Siegecraft apparatus: deploy it with Siegecraft.'},
                    'siege apparatus')
                app_ids[(r['realm'], nm)] = pid
            elif 'Deployment' in cat:
                weapon = nm.replace('deploy ', '')
                kind = re.sub(r'^(field|fortified) ', '', weapon)
                model, ot = self.SIEGE_ART['fortified war ram' if weapon == 'fortified war ram' else kind]
                self.add_item(pid, 'deploy_fortified_siege_ram', {
                    'Name': weapon, 'Level': lvl, 'Model': model, 'Realm': realm, 'Price': 0, 'Object_Type': ot,
                    'Item_Type': 40, 'Description': 'Siege engine: Siegecraft builds it where the crafter stands.'},
                    'siege engine (deploy product)')
            elif 'Ammunition' in cat or cat == 'Infernal Engineering':
                model = self.AMMO_ART.get(nm, 1682 if 'bolt' in nm else 1681)
                self.add_item(pid, 'stone_shot', {
                    'Name': nm, 'Level': lvl, 'Model': model, 'Realm': realm, 'Price': 0, 'Object_Type': 0,
                    'Item_Type': 40, 'SpellID': 0, 'Charges': 0, 'MaxCharges': 0, 'MaxCount': 1,
                    'Description': 'Siege ammunition' if 'Ammunition' in cat else
                    'Infernal Engineering (no server effect yet: the live idol/boulder/barrage need code)'},
                    'siege ammunition / infernal engineering')
            elif cat == 'Siege Tent Kit':
                self.add_item(pid, 'siege_ram_apparatus', {
                    'Name': nm, 'Level': lvl, 'Model': 3422, 'Realm': realm, 'Price': 0, 'Object_Type': 0,
                    'Item_Type': 40, 'MaxCount': 1,
                    'Description': 'Siege tent kit (the server has no siege tent object yet; see README)'}, 'siege tent kit')
        # ingredients missing in the world: apparatus resolve to the new items, the demon seal fragment is new
        if not self.resolve('Albion', 'Runed Demon Seal Fragment'):
            self.add_item('lvci_runed_demon_seal_fragment', 'Ancient_Giant_Blood', {
                'Name': 'Runed Demon Seal Fragment', 'Realm': 0, 'Model': 3364 if 3364 in self.models else 488,
                'Price': 0, 'MaxCount': 1, 'Level': 1,
                'Description': 'Live: found on Agramon, destroyed on logout. Siegecraft Infernal Engineering.'},
                'client ingredient')
            self.store.append({'Id_nb': 'lvci_runed_demon_seal_fragment', 'name': 'Runed Demon Seal Fragment',
                               'live_source': 'ground spawn on Agramon island (1.90); not a store item',
                               'suggestion': 'needs a ground-spawn/loot source; no store on live'})
        for r in recs:
            rid = str(r['recipe_id'])
            if rid in self.recipes and not self.recipes[rid].get('_repoint') and not rid.startswith('x'):
                if self.recipes[rid]['Id_nb'].lower() != f'lvcr{rid}':
                    continue
            aliases = {'war ram apparatus': 'field war ram apparatus'}
            ings, miss = self.ingredients_of(r, aliases)
            if miss:
                self.report['recipes skipped: ingredient has no item'].append(f'{rid} {r["realm"]} {r["name"]}: {miss}')
                continue
            if self.recipes.get(rid, {}).get('_repoint'):
                del self.recipes[rid]
                # CraftedItem row already repointed above; only the ingredient rows are needed
                prod = f'lvcr{rid}'
                for n, (ing, count) in enumerate(sorted(collections.Counter(dict(ings)).items())):
                    self.edits.append({'table': 'CraftedXItem', 'insert': {
                        'CraftedXItem_ID': str(uuid.uuid5(NS, f'{rid}-{n}')), 'CraftedItemId_nb': prod,
                        'IngredientId_nb': self.real_id(ing), 'Count': count, 'LastTimeRowUpdated': '2026-11-13 00:00:00'}})
                    self.counts['CraftedXItem rows added'] += 1
                self.new_cxi.add(prod)
                self.recipes[rid] = {'CraftedItemID': rid, 'Id_nb': prod}
                continue
            if self.exists(f'lvcr{rid}'):
                self.add_recipe(rid, f'lvcr{rid}', 'Siegecraft', r['skill'], ings, r['category'], r['name'])
        # the 4 Alb/Mid ammo rows the world has use the generic bag icon 488 and level 0
        for i, m in (('ice_ball2', 2621), ('ice_ball3', 2621), ('stone_shot2', 1681), ('stone_shot3', 1681)):
            if i in self.items:
                self.set_item(i, {'Model': m, 'Level': 30, 'Item_Type': 40}, 'siege ammo art/level')

    # ------------------------------------------------------------------ 2. alchemy
    DRAUGHT_SPELL = {  # name -> (spell id, spell type, value, client effect, components)
        'Draught of Strength': (8111, 'StrengthBuff', 38), 'Draught of Fortitude': (8112, 'ConstitutionBuff', 38),
        'Draught of Dexterity': (8113, 'DexterityBuff', 38), 'Draught of Enlightenment': (8114, 'AcuityBuff', 50),
        'Draught of Might': (8115, 'StrengthConstitutionBuff', 57), 'Draught of Deftness': (8116, 'DexterityQuicknessBuff', 57),
        'Draught of Courage': (8108, 'multiple: 8111 + 8112 + 8113', None),
        'Draught of Superior Courage': (8109, 'multiple: 8114 + 8115 + 8116', None),
        'Draught of Heroism': (8110, 'multiple: 8111 + 8112 + 8113 + 8114 + 8115 + 8116', None),
        'Draught of Supremacy': (870001, 'multiple: full capped base buffs (live 1.115; 2022: original AF/acuity + resists)', None),
        'Draught of Omni-Healing': (870002, 'Heal + PowerHeal + EnduranceHeal (health/end/power heal)', None),
        'Draught of Omni-Regen': (870003, 'HealthRegenBuff + PowerRegenBuff + EnduranceRegenBuff', None),
        'Draught of Tenacity': (870004, 'FatigueConsumptionBuff (endurance reduction)', None),
        'Draught of Celerity': (870005, 'CelerityBuff 15% for 600 s (1.115b)', 15),
        'Draught of Restoration': (870006, 'cure resurrection sickness', None),
    }
    POTION_MODEL = {'Strength': 2547, 'Fortitude': 2544, 'Dexterity': 2546, 'Enlightenment': 2548, 'Might': 2547,
                    'Deftness': 2546, 'Courage': 2550, 'Superior Courage': 2550, 'Heroism': 2550, 'Supremacy': 2550,
                    'Omni-Healing': 2547, 'Omni-Regen': 2549, 'Tenacity': 2544, 'Celerity': 2549, 'Restoration': 2543}

    def alchemy(self):
        recs = [r for r in self.client if r['trade'] == 'Alchemy']
        # 2a. essences (draught reagents) the world lacks
        for nm in ('Essence of Supremacy', 'Essence of Omni-Healing', 'Essence of Omni-Regen', 'Essence of Tenacity',
                   'Essence of Celerity', 'Essence of Restoration'):
            if not self.resolve('Albion', nm):
                iid = 'lvci_' + slug(nm)
                self.add_item(iid, 'Ancient_Giant_Blood', {'Name': nm, 'Realm': 0, 'Model': 528 if 528 in self.models else 529,
                                                            'Price': 0, 'Level': 1,
                                                            'Description': 'Otherworldly essence: Alchemy draught/cauldron reagent'},
                              'client ingredient')
                self.store.append({'Id_nb': iid, 'name': nm,
                                   'live_source': 'Otherworlds essence plants -> Otherworldly Clipping (1.125); '
                                                  'Supremacy/Celerity essences also on the Bounty Point store (2018 grab bag)',
                                   'currency': 'bounty points (suggested)', 'price': None})
        for r in sorted(recs, key=lambda r: r['recipe_id']):
            rid, realm, cat = str(r['recipe_id']), REALM[r['realm']], r['category']
            if rid in self.recipes:
                continue
            ings, miss = self.ingredients_of(r)
            if miss:
                self.report['recipes skipped: ingredient has no item'].append(f'{rid} {r["realm"]} {r["name"]}: {miss}')
                continue
            nm = r['name'].replace('Enlightment', 'Enlightenment')
            prod = None
            if cat == 'Crafted Weapon Lusters':
                prod = self.luster_id(r)
            elif cat in ('Stat Buff Draughts', 'Healing Potions', 'Regen Potions', 'Special Potions',
                         'Specialty Potion Cauldrons', 'Stat Buff Potions'):
                prod = self.find_product(realm, nm) or self.new_draught(r, nm)
            else:
                prod = self.find_product(realm, nm)
                if not prod:
                    a = self.audit_product.get(int(rid))
                    prod = a if a and a.lower() in self.items else None
            if not prod:
                self.report['recipes skipped: no product'].append(f'{rid} {r["realm"]} {cat} / {nm}')
                continue
            self.add_recipe(rid, prod, 'Alchemy', r['skill'], ings, cat, nm)
        # 2b. dyes/enamels: ours add "ancient troll blood" x1 the client does not list (189 recipes)
        troll = {i for i in self.items if key(self.items[i]['Name']) == key('ancient troll blood')}
        fixed = 0
        for r in recs:
            if r['category'] not in ('Unique Cloth Dyes', 'Unique Leather Dyes', 'Unique Enamels'):
                continue
            rid = str(r['recipe_id'])
            if rid not in self.recipes:
                continue
            prod = self.recipes[rid]['Id_nb'].lower()
            if any(key(n) == key('ancient troll blood') for n, _ in json.loads(r['ingredients_json'])):
                continue
            for row in self.cxi.get(prod, []):
                if row['IngredientId_nb'].lower() in troll:
                    self.edits.append({'table': 'CraftedXItem', 'delete': row['CraftedXItem_ID']})
                    fixed += 1
        self.counts['CraftedXItem rows removed: dye/enamel extra ancient troll blood'] += fixed
        # 2c. lusters: stack 50 (archive), and the Mid/Hib copies have Color 0 (they dye nothing)
        alb = {}
        for i, it in self.items.items():
            if re.search(r' weapon luster$', it['Name'] or '') and it['Object_Type'] == 0:
                if it['Realm'] == 1:
                    alb[re.sub(r'\d$', '', i)] = it['Color']
        for i, it in self.items.items():
            if re.search(r' weapon luster$', it['Name'] or '') and it['Object_Type'] == 0:
                sets = {'MaxCount': 50}
                if it['Realm'] in (2, 3) and not it['Color'] and alb.get(re.sub(r'\d$', '', i)):
                    sets['Color'] = alb[re.sub(r'\d$', '', i)]
                self.set_item(i, sets, 'weapon luster stack 50 / Mid-Hib colour')
        # 2d. existing recipe with no ingredients (Hib 14388 stable cold fine alloy tincture)
        for r in recs:
            rid = str(r['recipe_id'])
            if rid in self.recipes and '_new' not in self.recipes[rid]:
                prod = self.recipes[rid]['Id_nb'].lower()
                if prod in self.items and not self.cxi.get(prod) and prod not in self.new_cxi:
                    ings, miss = self.ingredients_of(r)
                    if miss:
                        continue
                    for n, (ing, count) in enumerate(sorted(collections.Counter(dict(ings)).items())):
                        self.edits.append({'table': 'CraftedXItem', 'insert': {
                            'CraftedXItem_ID': str(uuid.uuid5(NS, f'{rid}-{n}')), 'CraftedItemId_nb': self.items[prod]['Id_nb'],
                            'IngredientId_nb': self.real_id(ing), 'Count': count, 'LastTimeRowUpdated': '2026-11-13 00:00:00'}})
                        self.counts['CraftedXItem rows added'] += 1
                    self.new_cxi.add(prod)
                    self.counts['recipes fixed: had no ingredient rows'] += 1

    LUSTER_ALIAS = {'bright rose': 'bright_rose', 'light red': 'red', 'yellow': 'gold', 'deep-forest green': 'forest_green',
                    'ocean blue': 'blue'}

    def luster_id(self, r):
        base = self.LUSTER_ALIAS.get(r['name'], slug(r['name']))
        suffix = {1: '', 2: '2', 3: '3'}[REALM[r['realm']]]
        i = f'{base}_weapon_luster{suffix}'
        if i in self.items:
            want = f'{r["name"]} weapon luster'
            if self.items[i]['Name'] != want and r['name'] in self.LUSTER_ALIAS:
                self.set_item(i, {'Name': want}, 'weapon luster renamed to the client recipe name')
            return i
        return None

    def find_product(self, realm, nm):
        k = key(nm)
        c = [i for i in self.by_key.get(k, []) if self.items[i]['Realm'] in (realm, 0) and i not in self.recipe_of]
        c += [i for i, v in self.new_ids.items() if key(v['Name']) == k and v['Realm'] in (realm, 0)]
        return sorted(c, key=lambda i: (self.items.get(i, {}).get('Realm', 9) != realm, len(i)))[0] if c else None

    def new_draught(self, r, nm):
        rid, realm = str(r['recipe_id']), REALM[r['realm']]
        cauldron = nm.startswith('Cauldron of ')
        tier = 'Superior' if nm.startswith('Superior ') else 'Greater' if nm.startswith('Greater ') else ''
        base_name = re.sub(r'^(Greater|Superior) ', '', nm.replace('Cauldron of ', 'Draught of '))
        if base_name not in self.DRAUGHT_SPELL:
            self.report['recipes skipped: no product'].append(f'{rid} {r["realm"]} {nm} (unknown potion)')
            return None
        sid, typ, val = self.DRAUGHT_SPELL[base_name]
        # live 1.110: draughts 10/20/30 charges by tier; 1.115b+ special draughts 30; 1.125 cauldrons 99
        charges = 99 if cauldron else {'': 10, 'Greater': 20, 'Superior': 30}[tier]
        if base_name in ('Draught of Courage', 'Draught of Superior Courage', 'Draught of Heroism', 'Draught of Supremacy',
                         'Draught of Omni-Healing', 'Draught of Omni-Regen', 'Draught of Tenacity', 'Draught of Celerity',
                         'Draught of Restoration') and not cauldron:
            charges = 30
        word = base_name.replace('Draught of ', '')
        self.need_spell(sid, Name=base_name, Type=typ, Value=val, ClientEffect=sid if sid < 870000 else None,
                        Icon=None, Duration=600 if 'Celerity' in base_name else None, Target='Self',
                        source='1.110 / 1.115b / 1.125 patch notes', note='value/duration not in any live data we have'
                        if val is None else 'value from the patch notes; duration assumed like the Elixirs (1200 s) unless given')
        pid = f'lvcr{rid}'
        self.add_item(pid, 'Draught_of_Speed', {
            'Name': nm, 'Level': 50, 'Realm': realm, 'Model': self.POTION_MODEL.get(word, 2550), 'SpellID': sid,
            'Charges': charges, 'MaxCharges': charges, 'Price': 0, 'CanUseEvery': 5, 'PackageID': PKG,
            'Description': ''}, 'Alchemy draught/cauldron')
        self.use_spell(sid, pid)
        return pid

    # ------------------------------------------------------------------ 3. conversions, saddlebags, other trades
    def other_trades(self):
        for r in sorted(self.client, key=lambda r: r['recipe_id']):
            if r['trade'] not in ('Clothwork', 'Leatherwork', 'Metalwork', 'Woodwork', 'Spellcraft'):
                continue
            rid, realm, cat = str(r['recipe_id']), REALM[r['realm']], r['category']
            if rid in self.recipes:
                continue
            if cat == 'Horse Bardings':
                self.report['not done: horse bardings (custom horses stay as they are)'].append(f'{rid} {r["realm"]} {r["name"]}')
                continue
            ings, miss = self.ingredients_of(r)
            if miss:
                self.report['recipes skipped: ingredient has no item'].append(f'{rid} {r["realm"]} {r["name"]}: {miss}')
                continue
            prod = None
            if 'Conversion' in cat:
                src, dst = r['name'].split(' to ')
                prod = self.conversion_product(r, src, dst, ings)
            elif cat in ('saddlebag', 'tooled leather saddlebag', 'crushed diamond seal dust'):
                prod = self.find_product(realm, r['name']) or self.audit_product.get(int(rid))
            elif cat == 'Dreaded Seal Transmutation':
                prod = self.seal_id(r['name'])
            elif '(' in cat:  # gem families: "Wicked Primal Rune (Witchcraft Skill)" + "Faceted +7"
                prod = self.gem(r)
            if not prod:
                self.report['recipes skipped: no product'].append(f'{rid} {r["realm"]} {cat} / {r["name"]}')
                continue
            res = self.add_recipe(rid, prod, r['trade'], r['skill'], ings, cat, r['name'])
            if res == 'conflict' and 'saddlebag' in cat:
                # Hibernia saddlebags take Hibernian ore bars; the shared template keeps the Alb/Mid list
                self.report['product already has other ingredients'].pop()
                pid = f'lvcr{rid}'
                self.add_item(pid, prod, {'Realm': realm}, 'Hibernian saddlebag (own ingredient list)')
                self.add_recipe(rid, pid, r['trade'], r['skill'], ings, cat, r['name'])
        # Woodwork: "plain wooded bench/desk/table" typo on the base furniture (client and recipes say wooden)
        for i, it in self.items.items():
            if re.match(r'plain wooded (bench|desk|table)$', it['Name'] or ''):
                self.set_item(i, {'Name': it['Name'].replace('wooded', 'wooden')}, 'furniture name typo')

    def conversion_product(self, r, src, dst, ings):
        realm = REALM[r['realm']]
        # the target material's full name is the source ingredient's name with the tier word swapped
        src_name = self.name_of(ings[0][0])
        word = {'oak': 'oaken'}.get(dst, dst)
        sword = {'oak': 'oaken'}.get(src, src)
        dst_name = re.sub(r'^' + re.escape(sword), word, src_name, flags=re.I)
        k = key(dst_name)
        # the world keeps dedicated conversion templates named like the material (rawhide_to_tanned1, wool_to_linen2...)
        conv = [i for i in self.by_key.get(k, []) if '_to_' in i and i not in self.recipe_of]
        realm_tag = {1: ('1', ''), 2: ('2',), 3: ('3',)}[realm]
        pick = [i for i in conv if i[-1:] in realm_tag or (realm == 1 and not i[-1:].isdigit())]
        if pick:
            i = sorted(pick)[0]
            mc = max((self.items[x]['MaxCount'] for x in self.by_key[k] if '_to_' not in x), default=200)
            if self.items[i]['MaxCount'] < mc:
                self.set_item(i, {'MaxCount': mc}, 'conversion product stack size')
            return i
        base = [i for i in self.by_key.get(k, []) if '_to_' not in i and self.items[i]['Realm'] in (realm, 0)]
        if not base:
            return None
        b = sorted(base, key=lambda i: (-self.ing_use[i], len(i)))[0]
        pid = f'lvcr{r["recipe_id"]}'
        self.add_item(pid, b, {'Name': self.items[b]['Name'], 'Realm': realm, 'Price': self.items[b]['Price'],
                               'Description': f'{r["name"]} conversion'}, 'conversion product')
        return pid

    SEALS = {'Glowing Dreaded Seal': 'glowing_dreaded_seal', 'Sanguine Dreaded Seal': 'sanguine_dreaded_seal',
             'Lambent Dreaded Seal - Glowing': 'lambent_dreaded_seal', 'Lambent Dreaded Seal - Sanguine': 'lambent_dreaded_seal2',
             'Lambent Dreaded Seal': 'lambent_dreaded_seal', 'Fulgent Dreaded Seal': 'fulgent_dreaded_seal',
             'Effulgent Dreaded Seal': 'effulgent_dreaded_seal'}

    def seals(self):
        # ids are what ServerProperties dreadedseals_bp/rp_values and LootGeneratorDreadedSeals expect
        for nm, iid, model in (('Glowing Dreaded Seal', 'glowing_dreaded_seal', 484), ('Sanguine Dreaded Seal', 'sanguine_dreaded_seal', 484),
                               ('Lambent Dreaded Seal', 'lambent_dreaded_seal', 484), ('Lambent Dreaded Seal', 'lambent_dreaded_seal2', 484),
                               ('Fulgent Dreaded Seal', 'fulgent_dreaded_seal', 484), ('Effulgent Dreaded Seal', 'effulgent_dreaded_seal', 484)):
            if not self.exists(iid):
                self.add_item(iid, 'Ancient_Giant_Blood', {'Name': nm, 'Realm': 0, 'Model': model, 'Price': 0, 'Level': 1,
                                                           'MaxCount': 1000, 'IsTradable': 1,
                                                           'Description': 'Hand to a Dreaded Seal Collector for realm and bounty points.'},
                              'Dreaded Seal')
        self.store.append({'Id_nb': 'glowing_dreaded_seal / sanguine_dreaded_seal', 'name': 'Dreaded Seals',
                           'live_source': 'drops (LootGeneratorDreadedSeals: level 25+ mobs glowing, keep/tower lords and '
                                          'Agramon sanguine); turned in at Dreaded Seal Collector NPCs',
                           'suggestion': 'owner decision: add LootGenerator row DOL.GS.LootGeneratorDreadedSeals and '
                                         'DreadedSealCollector NPCs (ClassType DOL.GS.DreadedSealCollector); not store items'})

    def seal_id(self, name):
        return self.SEALS.get(name)

    GEM_TIER = ['raw', 'uncut', 'rough', 'flawed', 'imperfect', 'polished', 'faceted', 'precious', 'flawless', 'perfect']
    GEM_SKILL = {'Magnetism': 112, 'Witchcraft': 108}

    def gem(self, r):
        realm = REALM[r['realm']]
        m = re.match(r'(.+) \((\w+) Skill\)', r['category'])
        family, skill = m.group(1).lower(), m.group(2)
        tier = r['name'].split()[0].lower()
        value = int(r['name'].split('+')[1])
        nm = f'{tier} {family}'
        i = f'{tier}_{slug(family)}'
        if i in self.items:
            if self.items[i]['Name'] != nm:
                self.set_item(i, {'Name': nm}, 'gem name typo (facted)')
            return i
        found = self.find_product(realm, nm)
        if found:
            return found
        if skill not in self.GEM_SKILL:
            return None
        base = f'{tier}_magnetic_primal_rune' if realm == 2 else None
        if not base or base not in self.items:
            return None
        self.add_item(i, base, {'Name': nm, 'Realm': realm, 'Bonus1': value, 'Bonus1Type': self.GEM_SKILL[skill]},
                      f'spellcraft gem ({skill})')
        return i

    # ------------------------------------------------------------------ 4. broken items
    def broken(self):
        b = json.loads((self.audit / 'broken.json').read_text(encoding='utf-8'))
        # trophy (taxidermy) potions: live they are handed to a taxidermist with remains; they have no spell.
        for x in b['items']:
            if x['problem'] == 'usable with no spell' and re.search(r'(avian|carnivorous|herpetology|mammalogy|mammology|behemoth) potion', x['name']):
                self.set_item(x['id_nb'], {'Object_Type': 0}, 'taxidermy potion is a turn-in item, not a magical potion')
        # Weak Elixir of Power (Hibernia): 0/3 charges; Alb/Mid copies are 10/10 (1.110: 3-charge potions became 10)
        self.set_item('Weak_Elixir_of_Power3', {'Charges': 10, 'MaxCharges': 10}, 'potion charges')
        # tinctures with no effect: take the same-named sibling's spell/model/level
        sib = collections.defaultdict(list)
        for i, it in self.items.items():
            if it['Object_Type'] == 47:
                sib[key(it['Name'])].append(i)
        for x in b['items']:
            if x['problem'] not in ('tincture has no effect', 'no model/icon'):
                continue
            i = x['id_nb'].lower()
            if i not in self.items or self.items[i]['Object_Type'] != 47:
                continue
            it = self.items[i]
            donors = [self.items[d] for d in sib[key(it['Name'])] if d != i]
            sets = {}
            for col in ('ProcSpellID', 'SpellID'):
                vals = {d[col] for d in donors if d[col]}
                if not (it['ProcSpellID'] or it['SpellID']) and len(vals) == 1:
                    sets[col] = vals.pop()
            if 'SpellID' in sets:
                sets['Charges'] = sets['MaxCharges'] = max((d['MaxCharges'] for d in donors if d['SpellID']), default=10)
            if not it['Model']:
                sets['Model'] = max((d['Model'] for d in donors), default=0) or 488
            if not it['Level']:
                lv = max((d['Level'] for d in donors), default=0)
                if lv:
                    sets['Level'] = lv
                    sets['LevelRequirement'] = lv
            if not it['Item_Type']:
                sets['Item_Type'] = 40
            if not (it['ProcSpellID'] or it['SpellID']) and not ('ProcSpellID' in sets or 'SpellID' in sets):
                if f'{it["Id_nb"]} {it["Name"]}' not in self.report['tinctures left without a spell (no live or sibling data)']:
                    self.report['tinctures left without a spell (no live or sibling data)'].append(f'{it["Id_nb"]} {it["Name"]}')
            if sets:
                self.set_item(i, sets, 'tincture spell/model from its same-named sibling')
        # item poisons: off merchant list 77793010 and out of Alchemy (live 1.121); the items stay
        for r in self.W.execute('SELECT m.MerchantItem_ID, m.ItemTemplateID FROM MerchantItem m JOIN ItemTemplate i '
                                'ON i.Id_nb = m.ItemTemplateID WHERE m.ItemListID = ? AND i.Object_Type = 46', (POISON_LIST,)):
            self.edits.append({'table': 'MerchantItem', 'delete': r[0]})
            self.counts['merchant rows removed: item poisons on 77793010'] += 1
        for rid, rec in list(self.recipes.items()):
            p = rec['Id_nb'].lower()
            if p in self.items and self.items[p]['Object_Type'] == 46:
                self.edits.append({'table': 'CraftedItem', 'delete': rid})
                self.counts['recipes removed: item poisons'] += 1
                if len(self.recipe_of[p]) == 1:
                    for row in self.cxi.get(p, []):
                        self.edits.append({'table': 'CraftedXItem', 'delete': row['CraftedXItem_ID']})
                        self.counts['CraftedXItem rows removed: item poison recipes'] += 1

    # ------------------------------------------------------------------ 5. Herald 1.126 "Other" items
    HERALD_MODEL = [(r'hammer', 510), (r'knife|chisel|file|etching|planing', 4277), (r'needle|scissors', 537),
                    (r'pestle|stirring|herb', 534), (r'focus|favor|charm|eye|jewel|essence', 117)]
    BONUS = {('Stats', 'Strength'): 1, ('Resistance', 'Heat'): 15, ('Resistance', 'Cold'): 12, ('Resistance', 'Body'): 11,
             ('Toa Overcap', 'Strength'): 201}

    def herald_other(self):
        rows = self.R.execute("SELECT * FROM ref_items WHERE category='Other' AND COALESCE(slot,'') NOT IN ('Mythirian','Helm')").fetchall()
        for r in rows:
            iid = f'lv{r["id"]}'
            if self.exists(iid) or r['our_ids']:
                continue
            if r['slot'] or re.search(r'staff$', r['name']):
                self.report['herald other: left to the weapons/accessories agents'].append(f'{r["id"]} {r["name"]}')
                continue
            realm = {'Albion': 1, 'Midgard': 2, 'Hibernia': 3}.get(r['realm'], 0)
            sets = {'Name': r['name'].strip(), 'Realm': realm, 'Level': 1, 'Object_Type': 0, 'Item_Type': 40,
                    'Price': 0, 'MaxCount': 1, 'SpellID': 0, 'Charges': 0, 'MaxCharges': 0}
            model = next((m for rx, m in self.HERALD_MODEL if re.search(rx, r['name'], re.I)), 117)
            sets['Model'] = model
            n, unsupported = 1, []
            for b in self.R.execute('SELECT bonus, sub_type, value FROM ref_item_bonuses WHERE item_id=? ORDER BY ordinal', (r['id'],)):
                p = self.BONUS.get((b[0], b[1]))
                if p and n <= 10:
                    sets[f'Bonus{n}'], sets[f'Bonus{n}Type'] = int(b[2]), p
                    n += 1
                else:
                    unsupported.append(f'{b[0]} {b[1] or ""} {b[2]:g}'.replace('  ', ' '))
            fr = self.R.execute('SELECT flags FROM src_herald_items WHERE id=?', (r['id'],)).fetchone()
            flags = json.loads((fr[0] if fr else None) or '{}')
            if flags.get('no_trade'):
                sets['IsTradable'] = 0
            if flags.get('no_sell'):
                sets['IsDropable'] = 0
            sets['Description'] = ('Live: ' + '; '.join(unsupported) + ' (no server support)') if unsupported else ''
            self.add_item(iid, 'Ancient_Giant_Blood', sets, 'Herald 1.126 Other item')
            self.store.append({'Id_nb': iid, 'name': r['name'], 'live_source': r['drop_source'] or 'unknown',
                               'suggestion': 'quest/task reward on live; no source here yet'})

    # ------------------------------------------------------------------ 6. housing client art with no item
    def housing(self):
        have = collections.defaultdict(list)
        for i, it in self.items.items():
            if 49 <= (it['Object_Type'] or 0) <= 71 or i.startswith('housing_'):
                have[it['Model']].append(i)
        base = {'Trophy': 'housing_trophy_int_floor_trophy_ant_01', 'Floor decoration': 'housing_trophy_int_floor_trophy_ant_01',
                'Wall decoration': 'housing_decor_int_wall_10yrshield', 'Garden / exterior': 'housing_trophy_ext_trophy_garden_headhuntingdisplay_albion'}
        for r in self.R.execute('SELECT Asset, Category, ModelIDs, ClientNames FROM src_housing_client_assets'):
            models = [int(m) for m in (r['ModelIDs'] or '').split(';') if m.strip().isdigit()]
            if not models or r['Category'] == 'House structure':
                continue
            m = models[0]
            if have.get(m):
                continue
            cat = r['Category']
            if cat not in base:
                self.report['housing art not added (seasonal/other: owner choice)'].append(f'{r["Asset"]} model {m} ({cat})')
                continue
            if m not in self.models:
                self.report['art problems'].append(f'housing {r["Asset"]}: model {m} not in objects.csv')
                continue
            wall = 'wall' in r['Asset'] or cat == 'Wall decoration'
            ot = 50 if wall else 49 if cat == 'Garden / exterior' or r['Asset'].startswith('ext_') else 51
            nm = (r['ClientNames'] or r['Asset']).replace('_', ' ').strip()
            iid = 'lvhs_' + slug(r['Asset'])
            self.add_item(iid, base[cat], {'Name': nm, 'Model': m, 'Object_Type': ot, 'Realm': 0, 'Price': 500000},
                          'housing item from client art')
            have[m].append(iid)
            self.store.append({'Id_nb': iid, 'name': nm, 'live_source': 'housing ' + cat.lower(),
                               'suggestion': 'Taxidermy Supplies (trophies) or the house decor shop', 'price': 500000,
                               'currency': 'copper'})

    # ------------------------------------------------------------------ 7. store-only + report-only lists
    def store_and_report(self):
        b = json.loads((self.audit / 'broken.json').read_text(encoding='utf-8'))
        for x in b['blocking_materials']:
            self.store.append({'Id_nb': x['id_nb'], 'name': x['name'], 'blocks_recipes': x['recipes'],
                               'live_source': 'housing merchant (base furniture) / see audit',
                               'suggestion': 'sell on the realm housing/woodworking supply merchants', 'currency': 'copper',
                               'price': self.items.get(x['id_nb'].lower(), {}).get('Price')})
        self.store.append({'Id_nb': 'respec_full', 'name': 'Luminescent Exerpise Stone',
                           'note': 'sold with Price 0 (archive 25); name typo "Exerpise"; stores agent owns its merchant row'})
        u = json.loads((self.audit / 'unobtainable.json').read_text(encoding='utf-8'))
        self.report['report only: dead duplicates (not deleted)'] = [f'{x["id_nb"]} {x["name"]} -> {x["twin"]}' for x in u
                                                                      if x['kind'].startswith('dead duplicate')]
        self.report['report only: Fly to tickets on no merchant list (not deleted)'] = [
            x['id_nb'] for x in u if x['category'] == 'travel ticket' and x['id_nb'].lower().startswith('fl_')]

    def run(self):
        miss = json.loads((self.audit / 'missing.json').read_text(encoding='utf-8'))
        self.audit_product = {d['recipe_id']: d['product_item_exists'] for d in miss['client_recipes'] if d['product_item_exists']}
        self.seals()
        self.siege()
        self.alchemy()
        self.other_trades()
        self.broken()
        self.herald_other()
        self.housing()
        self.store_and_report()


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--db', default=str(WORLD))
    ap.add_argument('--ref', default=str(REF))
    ap.add_argument('--audit', default=str(AUDIT))
    a = ap.parse_args()
    g = Gen(a.db, a.ref, a.audit)
    g.run()
    (HERE / 'other.edits.json').write_text(json.dumps(g.edits, indent=1) + '\n', encoding='utf-8')
    (HERE / 'spells-needed.json').write_text(json.dumps(sorted(g.spells.values(), key=lambda s: s['SpellID']), indent=1) + '\n', encoding='utf-8')
    (HERE / 'store-items.json').write_text(json.dumps(g.store, indent=1) + '\n', encoding='utf-8')
    rep = {'counts': dict(sorted(g.counts.items())), 'edits': len(g.edits),
           'lists': {k: v for k, v in g.report.items()}}
    (HERE / 'report.json').write_text(json.dumps(rep, indent=1) + '\n', encoding='utf-8')
    for k, v in sorted(g.counts.items()):
        print(f'{v:6} {k}')
    for k, v in g.report.items():
        print(f'{len(v):6} [list] {k}')
    print(len(g.edits), 'edits')


if __name__ == '__main__':
    main()
