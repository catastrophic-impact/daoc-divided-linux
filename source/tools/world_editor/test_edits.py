"""Tests for edits files v2 and recipes on a small made-up world (no game files needed).

    cd source/tools && python -m unittest world_editor.test_edits -v
"""
import sqlite3
import tempfile
import unittest
from contextlib import closing
from pathlib import Path

from world_editor import edits, recipes
from world_editor.editor import read_schema, REPO, validate_changes

DDL = """
CREATE TABLE Mob (ClassType TEXT, Name VARCHAR(255) NOT NULL DEFAULT '' COLLATE NOCASE, Guild TEXT, X INT(11) NOT NULL DEFAULT 0,
  Y INT(11) NOT NULL DEFAULT 0, Z INT(11) NOT NULL DEFAULT 0, Speed INT(11) NOT NULL DEFAULT 0,
  Heading INT(11) NOT NULL DEFAULT 0, Region INT(11) NOT NULL DEFAULT 0, Model INT(11) NOT NULL DEFAULT 0,
  Size INT(11) NOT NULL DEFAULT 0, Level INT(11) NOT NULL DEFAULT 0, Realm INT(11) NOT NULL DEFAULT 0,
  ItemsListTemplateID TEXT, NPCTemplateID INT(11) NOT NULL DEFAULT 0, Flags INT(11) NOT NULL DEFAULT 0,
  AggroLevel INT(11) NOT NULL DEFAULT 0, AggroRange INT(11) NOT NULL DEFAULT 0, RespawnInterval INT(11) NOT NULL DEFAULT 0,
  FactionID INT(11) NOT NULL DEFAULT 0, PathID TEXT, RoamingRange INT(11) NOT NULL DEFAULT 0,
  LastTimeRowUpdated DATETIME NOT NULL DEFAULT '2000-01-01 00:00:00', Mob_ID VARCHAR(255) NOT NULL PRIMARY KEY);
CREATE TABLE ItemTemplate (Id_nb VARCHAR(255) NOT NULL PRIMARY KEY COLLATE NOCASE, Name TEXT NOT NULL DEFAULT '' COLLATE NOCASE,
  Level INT(11) NOT NULL DEFAULT 0, Price BIGINT(20) NOT NULL DEFAULT 0, Realm INT(11) NOT NULL DEFAULT 0,
  Object_Type INT(11) NOT NULL DEFAULT 0, Item_Type INT(11) NOT NULL DEFAULT 0, Type_Damage INT(11) NOT NULL DEFAULT 0,
  Bonus1 INT(11) NOT NULL DEFAULT 0, Bonus2 INT(11) NOT NULL DEFAULT 0, Bonus3 INT(11) NOT NULL DEFAULT 0,
  Bonus4 INT(11) NOT NULL DEFAULT 0, Bonus5 INT(11) NOT NULL DEFAULT 0, Bonus6 INT(11) NOT NULL DEFAULT 0,
  Bonus7 INT(11) NOT NULL DEFAULT 0, Bonus8 INT(11) NOT NULL DEFAULT 0, Bonus9 INT(11) NOT NULL DEFAULT 0,
  Bonus10 INT(11) NOT NULL DEFAULT 0, Bonus1Type INT(11) NOT NULL DEFAULT 0, Bonus2Type INT(11) NOT NULL DEFAULT 0,
  Bonus3Type INT(11) NOT NULL DEFAULT 0, Bonus4Type INT(11) NOT NULL DEFAULT 0, Bonus5Type INT(11) NOT NULL DEFAULT 0,
  Bonus6Type INT(11) NOT NULL DEFAULT 0, Bonus7Type INT(11) NOT NULL DEFAULT 0, Bonus8Type INT(11) NOT NULL DEFAULT 0,
  Bonus9Type INT(11) NOT NULL DEFAULT 0, Bonus10Type INT(11) NOT NULL DEFAULT 0, AllowedClasses VARCHAR(255) NOT NULL DEFAULT '',
  LastTimeRowUpdated DATETIME NOT NULL DEFAULT '2000-01-01 00:00:00', ItemTemplate_ID VARCHAR(255) DEFAULT NULL);
CREATE TABLE LootTemplate (TemplateName VARCHAR(255) NOT NULL DEFAULT '' COLLATE NOCASE, ItemTemplateID TEXT NOT NULL DEFAULT '' COLLATE NOCASE,
  Chance INT(11) NOT NULL DEFAULT 0, Count INT(11) NOT NULL DEFAULT 0, LastTimeRowUpdated DATETIME NOT NULL DEFAULT '2000-01-01 00:00:00',
  LootTemplate_ID VARCHAR(255) NOT NULL PRIMARY KEY);
CREATE TABLE MobXLootTemplate (MobName VARCHAR(255) NOT NULL DEFAULT '' COLLATE NOCASE, LootTemplateName VARCHAR(255) NOT NULL DEFAULT '' COLLATE NOCASE,
  DropCount INT(11) NOT NULL DEFAULT 0, LastTimeRowUpdated DATETIME NOT NULL DEFAULT '2000-01-01 00:00:00',
  MobXLootTemplate_ID VARCHAR(255) NOT NULL PRIMARY KEY);
CREATE TABLE LootOTD (MobName VARCHAR(100) NOT NULL DEFAULT '' COLLATE NOCASE, ItemTemplateID VARCHAR(100) NOT NULL DEFAULT '' COLLATE NOCASE,
  MinLevel INT(11) NOT NULL DEFAULT 0, LastTimeRowUpdated DATETIME NOT NULL DEFAULT '2000-01-01 00:00:00', LootOTD_ID VARCHAR(255) NOT NULL PRIMARY KEY);
CREATE TABLE MerchantItem (ItemListID VARCHAR(255) NOT NULL DEFAULT '' COLLATE NOCASE, ItemTemplateID TEXT NOT NULL DEFAULT '' COLLATE NOCASE,
  PageNumber INT(11) NOT NULL DEFAULT 0, SlotPosition INT(11) NOT NULL DEFAULT 0,
  LastTimeRowUpdated DATETIME NOT NULL DEFAULT '2000-01-01 00:00:00', MerchantItem_ID VARCHAR(255) NOT NULL PRIMARY KEY);
CREATE TABLE SpellLine (SpellLineID INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT, KeyName VARCHAR(255) NOT NULL DEFAULT '' COLLATE NOCASE,
  LastTimeRowUpdated DATETIME NOT NULL DEFAULT '2000-01-01 00:00:00');
CREATE TABLE Spell (SpellID INT(11) NOT NULL PRIMARY KEY, Name TEXT NOT NULL DEFAULT '' COLLATE NOCASE, DamageType INT(11) NOT NULL DEFAULT 0,
  LastTimeRowUpdated DATETIME NOT NULL DEFAULT '2000-01-01 00:00:00');
CREATE TABLE LineXSpell (LineName VARCHAR(255) NOT NULL DEFAULT '' COLLATE NOCASE, SpellID INT(11) NOT NULL DEFAULT 0, Level INT(11) NOT NULL DEFAULT 0,
  LastTimeRowUpdated DATETIME NOT NULL DEFAULT '2000-01-01 00:00:00', LineXSpell_ID VARCHAR(255) NOT NULL PRIMARY KEY);
CREATE TABLE CraftedItem (CraftedItemID VARCHAR(255) NOT NULL PRIMARY KEY COLLATE NOCASE, Id_nb VARCHAR(255) NOT NULL DEFAULT '' COLLATE NOCASE,
  CraftingLevel INT(11) NOT NULL DEFAULT 0, CraftingSkillType INT(11) NOT NULL DEFAULT 0, MakeTemplated TINYINT(1) NOT NULL DEFAULT 0,
  LastTimeRowUpdated DATETIME NOT NULL DEFAULT '2000-01-01 00:00:00', CraftedItem_ID VARCHAR(255) DEFAULT NULL);
CREATE TABLE CraftedXItem (CraftedItemId_nb VARCHAR(255) NOT NULL DEFAULT '' COLLATE NOCASE, IngredientId_nb TEXT NOT NULL DEFAULT '' COLLATE NOCASE,
  Count INT(11) NOT NULL DEFAULT 0, LastTimeRowUpdated DATETIME NOT NULL DEFAULT '2000-01-01 00:00:00', CraftedXItem_ID VARCHAR(255) NOT NULL PRIMARY KEY);
CREATE TABLE ServerProperty (Category TEXT NOT NULL DEFAULT '', Key VARCHAR(255) NOT NULL PRIMARY KEY COLLATE NOCASE, Value TEXT NOT NULL DEFAULT '',
  LastTimeRowUpdated DATETIME NOT NULL DEFAULT '2000-01-01 00:00:00', ServerProperty_ID VARCHAR(255) DEFAULT NULL);
CREATE TABLE Path (PathID VARCHAR(255) NOT NULL DEFAULT '' COLLATE NOCASE, PathType INT(11) NOT NULL DEFAULT 0,
  RegionID UNSIGNED SMALLINT(5) NOT NULL DEFAULT 0, LastTimeRowUpdated DATETIME NOT NULL DEFAULT '2000-01-01 00:00:00', Path_ID VARCHAR(255) NOT NULL PRIMARY KEY);
CREATE TABLE PathPoints (PathID VARCHAR(255) NOT NULL DEFAULT '' COLLATE NOCASE, Step INT(11) NOT NULL DEFAULT 0, X INT(11) NOT NULL DEFAULT 0,
  Y INT(11) NOT NULL DEFAULT 0, Z INT(11) NOT NULL DEFAULT 0, MaxSpeed INT(11) NOT NULL DEFAULT 0, WaitTime INT(11) NOT NULL DEFAULT 0,
  LastTimeRowUpdated DATETIME NOT NULL DEFAULT '2000-01-01 00:00:00', PathPoints_ID VARCHAR(255) NOT NULL PRIMARY KEY);
CREATE TABLE NpcTemplate (TemplateId INT(11) NOT NULL PRIMARY KEY, Name TEXT NOT NULL DEFAULT '', ClassType TEXT NOT NULL DEFAULT '',
  GuildName TEXT, Model TEXT, Size TEXT, Level TEXT, MaxSpeed INT(11) NOT NULL DEFAULT 0, AggroLevel INT(11) NOT NULL DEFAULT 0,
  AggroRange INT(11) NOT NULL DEFAULT 0, FactionID INT(11) NOT NULL DEFAULT 0, LastTimeRowUpdated DATETIME NOT NULL DEFAULT '2000-01-01 00:00:00');
"""

ROWS = [
    "INSERT INTO Mob (ClassType, Name, X, Y, Z, Region, Model, Level, Realm, Mob_ID) VALUES "
    "('DOL.GS.GameNPC', 'Old Wolf', 100, 200, 300, 1, 450, 10, 0, 'wolf-1'),"
    "('DOL.GS.GameNPC', 'Old Wolf', 150, 250, 300, 1, 450, 11, 0, 'wolf-2'),"
    "('DOL.GS.GameNPC', 'Pit Lord', 900, 900, 50, 1, 600, 60, 0, 'lord-1'),"
    "('DOL.GS.GameMerchant', 'Ema', 5000, 5000, 10, 1, 165, 50, 1, 'ema-1'),"
    "('DOL.GS.GameNPC', 'Ghoul', 1, 1, 1, 1, 1, 30, 0, 'ghoul-1')",
    "INSERT INTO ItemTemplate (Id_nb, Name, Level, Price, Realm, Bonus1, Bonus1Type) VALUES "
    "('wolf_pelt', 'Wolf Pelt', 10, 100, 0, 0, 0), ('pit_sword', 'Pit Sword', 50, 5000, 0, 5, 2),"
    "('base_cloak', 'Plain Cloak', 1, 10, 1, 3, 1), ('thread', 'Thread', 1, 1, 0, 0, 0)",
    "INSERT INTO LootTemplate VALUES ('old wolf', 'wolf_pelt', 50, 1, '2000-01-01 00:00:00', 'lt-1'),"
    "('pit lord', 'pit_sword', 10, 1, '2000-01-01 00:00:00', 'lt-2'), ('ghoul', 'thread', 5, 1, '2000-01-01 00:00:00', 'lt-3')",
    "INSERT INTO MobXLootTemplate VALUES ('Pit Lord', 'pit lord', 1, '2000-01-01 00:00:00', 'mx-1')",
    "INSERT INTO MerchantItem VALUES ('ema_list', 'wolf_pelt', 0, 0, '2000-01-01 00:00:00', 'mi-1')",
    "INSERT INTO SpellLine (KeyName) VALUES ('Stormcalling')",
    "INSERT INTO Spell VALUES (100, 'Bolt', 0, '2000-01-01 00:00:00'), (101, 'Zap', 0, '2000-01-01 00:00:00')",
    "INSERT INTO LineXSpell VALUES ('Stormcalling', 100, 5, '2000-01-01 00:00:00', 'lx-1')",
    "INSERT INTO CraftedItem VALUES ('7', 'pit_sword', 500, 1, 0, '2000-01-01 00:00:00', '7')",
    "INSERT INTO CraftedXItem VALUES ('pit_sword', 'thread', 3, '2000-01-01 00:00:00', 'cx-1')",
    "INSERT INTO ServerProperty (Category, Key, Value) VALUES ('rates', 'xp_rate', '1')",
    "INSERT INTO NpcTemplate (TemplateId, Name, ClassType, Model, Size, Level) VALUES (42, 'puny skeleton', 'DOL.GS.GameNPC', '250;252', '50-58', '10-11')",
]


class FakeEditor:
    def __init__(self, db):
        self.db = db
        with closing(sqlite3.connect(db)) as con:
            self.schema = read_schema(con)

    @staticmethod
    def present_tables(con):
        return {r[0] for r in con.execute("select name from sqlite_master where type='table'")}


class EditsTest(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.tmp = tempfile.TemporaryDirectory()
        cls.db = Path(cls.tmp.name) / 'world.db'
        with closing(sqlite3.connect(cls.db)) as con:
            con.executescript(DDL)
            for sql in ROWS:
                con.execute(sql)
            con.commit()
        cls.ed = FakeEditor(cls.db)
        cls.names = edits.Names(REPO)

    @classmethod
    def tearDownClass(cls):
        cls.tmp.cleanup()

    def plan(self, entries, name='test', variables=None):
        con = sqlite3.connect(self.db)
        con.row_factory = sqlite3.Row
        try:
            changes, notes = edits.plan(self.ed, con, {'edits': entries, 'name': name, 'vars': variables}, self.names, recipes)
        finally:
            con.close()
        validate_changes(changes, self.ed.schema) if changes else None
        self.notes = notes
        return changes

    def by(self, changes, table, op=None):
        return [c for c in changes if c['table'] == table and (op is None or c['op'] == op)]

    # ---------------- version 1 still means the same
    def test_v1_edits(self):
        ch = self.plan([{'table': 'Mob', 'key': 'wolf-1', 'set': {'Level': 12}},
                        {'table': 'Mob', 'where': {'Name': 'Old Wolf'}, 'set': {'Model': 451}},
                        {'table': 'ItemTemplate', 'copy': 'wolf_pelt', 'key': 'wolf_pelt2', 'set': {'Price': 7}},
                        {'table': 'MerchantItem', 'insert': {'ItemListID': 'x', 'ItemTemplateID': 'wolf_pelt'}},
                        {'table': 'Mob', 'delete': 'ghoul-1'}])
        wolf1 = [c for c in ch if c['key'] == 'wolf-1'][0]
        self.assertEqual(wolf1['after'], {'Level': 12, 'Model': 451})
        self.assertEqual(len(self.by(ch, 'Mob', 'update')), 2)
        self.assertEqual(self.by(ch, 'ItemTemplate', 'insert')[0]['after']['Price'], 7)
        self.assertEqual(self.by(ch, 'Mob', 'delete')[0]['before']['Name'], 'Ghoul')

    def test_same_column_two_values_stops(self):
        with self.assertRaises(edits.EditError):
            self.plan([{'table': 'Mob', 'key': 'wolf-1', 'set': {'Level': 12}},
                       {'table': 'Mob', 'key': 'wolf-1', 'set': {'Level': 13}}])

    def test_unchanged_rows_drop_out(self):
        self.assertEqual(self.plan([{'table': 'Mob', 'key': 'wolf-1', 'set': {'Level': 10}}]), [])

    def test_unknown_fields_are_notes_and_why_is_quiet(self):
        self.plan([{'table': 'Mob', 'key': 'wolf-1', 'set': {'Level': 12}, 'why': 'x', 'whre': 1}])
        self.assertEqual(len(self.notes), 1)
        self.assertIn('whre', self.notes[0])

    # ---------------- names, where, set expressions
    def test_names_for_numbers(self):
        ch = self.plan([{'table': 'ItemTemplate', 'key': 'wolf_pelt',
                         'set': {'Realm': 'hib', 'Bonus1Type': 'Strength', 'Bonus2Type': 'Body Resist',
                                 'Item_Type': 'Two-handed', 'AllowedClasses': ['Stormforged', 'Warrior']}}])
        after = ch[0]['after']
        self.assertEqual(after['Realm'], 3)
        self.assertEqual(after['Bonus1Type'], 1)
        self.assertEqual(after['Item_Type'], 12)
        self.assertEqual(after['AllowedClasses'], '64;22')
        self.assertIsInstance(after['Bonus2Type'], int)
        with self.assertRaisesRegex(edits.EditError, 'closest'):
            self.plan([{'table': 'ItemTemplate', 'key': 'wolf_pelt', 'set': {'Bonus1Type': 'Strenth'}}])
        line = edits.describe(ch, self.names)[0]
        self.assertIn('(Hibernia)', line)

    def test_where_operators(self):
        ch = self.plan([{'table': 'Mob', 'where': {'Level': {'between': [10, 30]}, 'Name': {'not': 'Ghoul'}},
                         'set': {'Size': 60}, 'expect': 2}])
        self.assertEqual({c['key'] for c in ch}, {'wolf-1', 'wolf-2'})
        ch = self.plan([{'table': 'Mob', 'where': {'Name': {'like': '%wolf%'}, 'Level': {'>': 10}}, 'set': {'Size': 1}}])
        self.assertEqual([c['key'] for c in ch], ['wolf-2'])
        ch = self.plan([{'table': 'Mob', 'where': {'Mob_ID': {'in': ['ema-1', 'lord-1']}}, 'set': {'Size': 1}}])
        self.assertEqual(len(ch), 2)
        ch = self.plan([{'table': 'Mob', 'where_sql': 'Level >= 60', 'set': {'Size': 1}}])
        self.assertEqual([c['key'] for c in ch], ['lord-1'])
        with self.assertRaisesRegex(edits.EditError, 'expected 3'):
            self.plan([{'table': 'Mob', 'where': {'Name': 'Old Wolf'}, 'set': {'Size': 1}, 'expect': 3}])
        with self.assertRaisesRegex(edits.EditError, 'no row'):
            self.plan([{'table': 'Mob', 'where': {'Name': 'Nobody'}, 'set': {'Size': 1}}])
        self.assertEqual(self.plan([{'table': 'Mob', 'where': {'Name': 'Nobody'}, 'set': {'Size': 1}, 'allow_none': True}]), [])

    def test_set_expressions(self):
        ch = self.plan([{'table': 'Mob', 'where': {'Name': 'Old Wolf'},
                         'set': {'Level': {'add': 5}, 'X': {'mul': 1.5}, 'Y': {'from': 'X'}}}])
        w1 = [c for c in ch if c['key'] == 'wolf-1'][0]['after']
        self.assertEqual((w1['Level'], w1['X'], w1['Y']), (15, 150, 100))
        ch = self.plan([{'table': 'ItemTemplate', 'key': 'pit_sword', 'set': {'Name': {'replace': ['Pit', 'Abyss']},
                                                                              'Level': {'max': 40}, 'Price': {'min': 9000}}}])
        self.assertEqual(ch[0]['after'], {'Name': 'Abyss Sword', 'Level': 40, 'Price': 9000})

    def test_unknown_column_suggests(self):
        with self.assertRaisesRegex(edits.EditError, 'Level'):
            self.plan([{'table': 'Mob', 'key': 'wolf-1', 'set': {'Levle': 1}}])
        with self.assertRaisesRegex(edits.EditError, 'ItemTemplate'):
            self.plan([{'table': 'ItemTemplates', 'key': 'x', 'set': {'Level': 1}}])

    # ---------------- copy / delete many, upsert, unless, refs, each
    def test_copy_many_with_row_format(self):
        ch = self.plan([{'table': 'ItemTemplate', 'copy': True, 'where': {'Realm': 0, 'Level': {'>=': 10}},
                         'key': '{Id_nb}_hib', 'set': {'Realm': 'Hibernia', 'Name': '{Name} of Erin'}}])
        keys = {c['key']: c['after'] for c in ch}
        self.assertEqual(set(keys), {'wolf_pelt_hib', 'pit_sword_hib'})
        self.assertEqual(keys['pit_sword_hib']['Name'], 'Pit Sword of Erin')
        self.assertEqual(keys['pit_sword_hib']['Realm'], 3)
        self.assertNotEqual(keys['pit_sword_hib']['ItemTemplate_ID'], keys['wolf_pelt_hib']['ItemTemplate_ID'])
        with self.assertRaisesRegex(edits.EditError, 'name each'):
            self.plan([{'table': 'ItemTemplate', 'copy': True, 'where': {'Realm': 0}, 'key': 'same'}])

    def test_braces_that_are_not_columns_stay(self):
        ch = self.plan([{'table': 'ItemTemplate', 'copy': 'wolf_pelt', 'key': 'w2', 'set': {'Name': '{0} is hit'}}])
        self.assertEqual(ch[0]['after']['Name'], '{0} is hit')

    def test_delete_where(self):
        ch = self.plan([{'table': 'Mob', 'delete': True, 'where': {'Name': 'Old Wolf'}, 'expect': 2}])
        self.assertEqual(len(self.by(ch, 'Mob', 'delete')), 2)

    def test_upsert_and_unless(self):
        ch = self.plan([{'table': 'LootTemplate', 'match': ['TemplateName', 'ItemTemplateID'],
                         'upsert': {'TemplateName': 'old wolf', 'ItemTemplateID': 'wolf_pelt', 'Chance': 70}},
                        {'table': 'LootTemplate', 'match': ['TemplateName', 'ItemTemplateID'],
                         'upsert': {'TemplateName': 'old wolf', 'ItemTemplateID': 'thread', 'Chance': 5}}])
        self.assertEqual(self.by(ch, 'LootTemplate', 'update')[0]['after'], {'Chance': 70})
        self.assertEqual(len(self.by(ch, 'LootTemplate', 'insert')), 1)
        self.assertEqual(self.plan([{'table': 'MerchantItem', 'insert': {'ItemListID': 'ema_list', 'ItemTemplateID': 'wolf_pelt'},
                                     'unless': {'ItemListID': 'ema_list', 'ItemTemplateID': 'wolf_pelt'}}]), [])

    def test_refs_and_each_and_vars(self):
        ch = self.plan([{'table': 'ItemTemplate', 'copy': 'base_cloak', 'key': 'my_cloak', 'as': 'c'},
                        {'table': 'MerchantItem', 'insert': {'ItemListID': '${list}', 'ItemTemplateID': '@c'}},
                        {'table': 'ItemTemplate', 'key': '@c', 'set': {'Name': 'Mine'}},
                        {'each': [{'n': 2}, {'n': 3}],
                         'do': {'table': 'ItemTemplate', 'copy': '@c', 'key': 'my_cloak_${n}', 'set': {'Level': '${n}'}}}],
                       variables={'list': 'shop'})
        mine = self.by(ch, 'ItemTemplate', 'insert')
        self.assertEqual([c['key'] for c in mine], ['my_cloak', 'my_cloak_2', 'my_cloak_3'])
        self.assertEqual(mine[0]['after']['Name'], 'Mine')          # a set on a new row folds into its insert
        self.assertEqual(mine[2]['after']['Level'], 3)
        self.assertEqual(self.by(ch, 'MerchantItem')[0]['after']['ItemListID'], 'shop')
        with self.assertRaisesRegex(edits.EditError, 'no earlier edit'):
            self.plan([{'table': 'ItemTemplate', 'key': '@nope', 'set': {'Level': 1}}])

    def test_new_keys_are_the_same_on_every_plan(self):
        entry = [{'table': 'LootTemplate', 'insert': {'TemplateName': 'a', 'ItemTemplateID': 'thread'}},
                 {'table': 'CraftedItem', 'insert': {'Id_nb': 'thread'}},
                 {'table': 'CraftedItem', 'insert': {'Id_nb': 'wolf_pelt'}},
                 {'table': 'Spell', 'insert': {'Name': 'New'}}]
        a, b = self.plan(entry, 'one'), self.plan(entry, 'one')
        self.assertEqual([c['key'] for c in a], [c['key'] for c in b])
        self.assertNotEqual(a[0]['key'], self.plan(entry, 'two')[0]['key'])
        self.assertEqual([c['key'] for c in a[1:]], ['8', '9', 102])     # numeric text keys count on, no clash

    def test_delete_then_insert_same_key_is_an_update(self):
        ch = self.plan([{'table': 'ServerProperty', 'delete': 'xp_rate'},
                        {'table': 'ServerProperty', 'insert': {'Key': 'xp_rate', 'Category': 'rates', 'Value': '3'}}])
        self.assertEqual(len(ch), 1)
        self.assertEqual(ch[0]['op'], 'update')

    def test_split(self):
        parts = edits.split(list(range(45001)), 20000)
        self.assertEqual([len(p) for p in parts], [20000, 20000, 5001])

    def test_load_formats(self):
        folder = Path(self.tmp.name)
        (folder / 'a.edits.json').write_text('[{"table": "Mob", "key": "x", "set": {"Level": 1}}]', encoding='utf-8')
        (folder / 'b.edits.json').write_text('{"about": "y", "edits": []}', encoding='utf-8')
        (folder / 'c.edits.json').write_text('{"about": "y", "edit": []}', encoding='utf-8')
        self.assertEqual(edits.load(folder / 'a.edits.json')['name'], 'a')
        self.assertEqual(edits.load(folder / 'b.edits.json')['about'], 'y')
        with self.assertRaises(edits.EditError):
            edits.load(folder / 'c.edits.json')

    # ---------------- recipes
    def test_recipe_item(self):
        ch = self.plan([{'recipe': 'item', 'id': 'storm_cloak', 'like': 'base_cloak', 'name': 'Storm Cloak',
                         'realm': 'Midgard', 'bonuses': {'Strength': 15, 'Constitution': 12}, 'classes': ['Stormforged']}])
        a = ch[0]['after']
        self.assertEqual((a['Bonus1Type'], a['Bonus1'], a['Bonus2'], a['Bonus3Type'], a['Realm'], a['AllowedClasses']),
                         (1, 15, 12, 0, 2, '64'))
        ch = self.plan([{'recipe': 'item', 'id': 'base_cloak', 'bonuses': {'Dexterity': 4}, 'keep_bonuses': True}])
        self.assertEqual(ch[0]['after'], {'Bonus2Type': 2, 'Bonus2': 4})
        with self.assertRaisesRegex(edits.EditError, 'already exists'):
            self.plan([{'recipe': 'item', 'id': 'pit_sword', 'like': 'base_cloak'}])

    def test_recipe_merchant_list(self):
        ch = self.plan([{'recipe': 'merchant_list', 'list': 'ema_list', 'items': ['wolf_pelt', 'pit_sword', 'Thread'],
                         'prices': {'pit_sword': 6000}, 'currency': 'thread'}])
        slots = [(c['after']['ItemTemplateID'], c['after']['PageNumber'], c['after']['SlotPosition'])
                 for c in self.by(ch, 'MerchantItem')]
        self.assertEqual(slots, [('pit_sword', 0, 1), ('thread', 0, 2)])        # wolf_pelt already there; by name works
        self.assertEqual(self.by(ch, 'ItemTemplate')[0]['after'], {'Price': 6000})
        # offline_currency_lists is made by the editor on first save, so it can be planned before it exists
        self.assertEqual(self.by(ch, 'offline_currency_lists')[0]['after']['CurrencyItem'], 'thread')
        ch = self.plan([{'recipe': 'merchant_list', 'list': 'ema_list', 'items': ['thread'], 'replace': True}])
        self.assertEqual(len(self.by(ch, 'MerchantItem', 'delete')), 1)
        self.assertEqual(self.by(ch, 'MerchantItem', 'insert')[0]['after']['SlotPosition'], 0)

    def test_recipe_merchant_and_path(self):
        ch = self.plan([{'recipe': 'merchant', 'name': 'Ylva', 'list': 'new_list', 'items': ['pit_sword'],
                         'near': 'Ema', 'offset': [100, 0], 'as': 'y'},
                        {'recipe': 'path', 'mob': '@y', 'type': 'Loop', 'points': [[1, 2, 3], {'x': 4, 'y': 5, 'z': 6, 'wait': 10}]}])
        mob = self.by(ch, 'Mob', 'insert')[0]['after']
        self.assertEqual((mob['ClassType'], mob['ItemsListTemplateID'], mob['X'], mob['Realm']),
                         ('DOL.GS.GameMerchant', 'new_list', 5100, 1))
        self.assertTrue(mob['PathID'])
        self.assertEqual(mob['Speed'], 200)
        self.assertEqual(self.by(ch, 'Path')[0]['after']['PathType'], 3)
        self.assertEqual([c['after']['Step'] for c in self.by(ch, 'PathPoints')], [1, 2])

    def test_recipe_spawn(self):
        ch = self.plan([{'recipe': 'spawn', 'like': 'Old Wolf', 'near': 'Pit Lord', 'count': 3, 'spread': 100, 'set': {'Level': 20}}])
        spots = sorted((c['after']['X'], c['after']['Y']) for c in ch)
        self.assertEqual(spots, [(800, 900), (900, 900), (1000, 900)])
        self.assertTrue(all(c['after']['Level'] == 20 and c['after']['Name'] == 'Old Wolf' for c in ch))
        ch = self.plan([{'recipe': 'spawn', 'template': 42, 'at': [1, 10, 20, 30, 0]}])
        a = ch[0]['after']
        self.assertEqual((a['NPCTemplateID'], a['Model'], a['Size'], a['Level'], a['Name']), (42, 250, 50, 10, 'puny skeleton'))

    def test_recipe_drop_rules(self):
        # no MobX rows, own table: just the loot row
        ch = self.plan([{'recipe': 'drop', 'mob': 'Old Wolf', 'items': {'thread': 10}}])
        self.assertEqual([c['table'] for c in ch], ['LootTemplate'])
        self.assertEqual(ch[0]['after']['TemplateName'], 'old wolf')
        # existing item in the table: new chance
        ch = self.plan([{'recipe': 'drop', 'mob': 'Old Wolf', 'items': {'wolf_pelt': 80}}])
        self.assertEqual((ch[0]['op'], ch[0]['after']), ('update', {'Chance': 80}))
        # no MobX rows, other table: rows for both tables, and a note
        ch = self.plan([{'recipe': 'drop', 'mob': 'Old Wolf', 'items': ['thread'], 'chance': 5, 'table': 'wolf extras'}])
        self.assertEqual(sorted(c['after']['LootTemplateName'] for c in self.by(ch, 'MobXLootTemplate')),
                         ['old wolf', 'wolf extras'])
        self.assertTrue(any('at most 1' in n for n in self.notes))
        # MobX rows exist and name the own table: nothing to link
        ch = self.plan([{'recipe': 'drop', 'mob': 'Pit Lord', 'items': {'thread': 3}}])
        self.assertEqual([c['table'] for c in ch], ['LootTemplate'])
        # ghoul: no MobX rows and no other table -> no link
        with self.assertRaisesRegex(edits.EditError, 'chance'):
            self.plan([{'recipe': 'drop', 'mob': 'Ghoul', 'items': ['thread']}])
        with self.assertRaisesRegex(edits.EditError, 'no mob'):
            self.plan([{'recipe': 'drop', 'mob': 'Old Wolff', 'items': ['thread'], 'chance': 1}])

    def test_recipe_otd_spell_line_craft_setting(self):
        ch = self.plan([{'recipe': 'otd', 'mob': 'Pit Lord', 'item': 'pit_sword', 'min_level': 40},
                        {'recipe': 'spell_line', 'line': 'stormcalling', 'spells': {'100': 7, '101': 9}},
                        {'recipe': 'craft', 'item': 'pit_sword', 'skill': 'Weaponcraft', 'level': 600,
                         'ingredients': {'thread': 4, 'wolf_pelt': 2}},
                        {'recipe': 'setting', 'key': 'XP_RATE', 'value': 3}])
        self.assertEqual(self.by(ch, 'LootOTD')[0]['after']['MinLevel'], 40)
        lx = self.by(ch, 'LineXSpell')
        self.assertEqual((lx[0]['op'], lx[0]['after']), ('update', {'Level': 7}))
        self.assertEqual(lx[1]['after']['LineName'], 'Stormcalling')
        self.assertEqual(self.by(ch, 'CraftedItem')[0]['after'], {'CraftingLevel': 600})
        self.assertEqual(len(self.by(ch, 'CraftedXItem', 'delete')), 1)
        self.assertEqual(len(self.by(ch, 'CraftedXItem', 'insert')), 2)
        self.assertEqual(self.by(ch, 'ServerProperty')[0]['after'], {'Value': '3'})
        with self.assertRaisesRegex(edits.EditError, 'similar'):
            self.plan([{'recipe': 'setting', 'key': 'xp', 'value': 1}])
        with self.assertRaisesRegex(edits.EditError, 'no field'):
            self.plan([{'recipe': 'otd', 'mob': 'Pit Lord', 'item': 'pit_sword', 'level': 1}])

    def test_recipe_help(self):
        self.assertIn('drop', recipes.help_text())
        self.assertIn('LootGeneratorTemplate', recipes.help_text('drop'))


if __name__ == '__main__':
    unittest.main()
