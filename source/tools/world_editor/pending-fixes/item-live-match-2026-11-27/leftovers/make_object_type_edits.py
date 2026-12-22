r"""Leftover 5: weapon skill / armor class (Object_Type) on the 21 rows the first patch left for review.

Each row was looked at by hand (2026-11-28): the row's realm against the live item's realm, the name, the row's
other numbers (hand, damage type, absorption) and the client's name for the row's Model (objects.csv, `dr art check`).
DECISIONS holds the outcome; the script re-checks every fact it can against the world and the live records and
refuses to write a row whose facts no longer hold.

    python -I make_object_type_edits.py      -> object-type.edits.json, object-type.report.json
"""
import json
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from common import HERE, Live, is_custom, merged, official_type, old_version_rows, world, write  # noqa: E402

OT = {2: 'Crush (Albion)', 3: 'Slash (Albion)', 4: 'Thrust (Albion)', 5: 'Shortbow', 7: 'Polearm', 8: 'Staff', 9: 'Longbow',
      11: 'Sword (Midgard)', 12: 'Hammer (Midgard)', 19: 'Blades', 20: 'Blunt', 21: 'Piercing', 22: 'Large Weapons',
      23: 'Celtic Spear', 24: 'Flexible', 28: 'Mauler Staff', 33: 'Leather', 34: 'Studded', 35: 'Chain', 36: 'Plate'}

# Id_nb -> ('change', extra columns, why)  or  ('leave', None, why)
DECISIONS = {
    '3Dragonsworn_Dagger_Hib': ('change', {}, 'Hibernia row, live Hibernia Piercing dagger (thrust); model 3838 is the client\'s '
                                '"Dragonsworn 1h thrust offhand"'),
    'Azure Crusher': ('change', {}, 'Hibernia one-hand crush weapon; model 3897 "Hib DragonSlayer 1h hammer"; the twin row '
                      'md_azure_crusher_hib is already Blunt on the same model. Large Weapons on a one-hand row was wrong'),
    "Boglach's_Blade": ('change', {}, 'Hibernia slash sword held as Staff; model 460 "Celtick hooked sword" (32 Blades rows)'),
    'Bow of the Stonewatch': ('change', {'Model': 132}, 'Albion level 49 bow, live skill Longbow (the twin Public_DB row is Longbow). '
                              'Model 569 is the client\'s "Briton shortbow": set to 132 "briton longbow", the plain longbow '
                              'model 35 Longbow rows use'),
    'Conquering_Armsman_Stone_Render': ('change', {}, 'Albion one-hand crush hammer held as Polearm; model 3974 "Alb DragonSlayer 1h '
                                        'hammer" (18 Crush rows)'),
    'Conquering_Heretic_Stone_Render': ('change', {}, 'Albion one-hand crush hammer held as Flexible; same model 3974'),
    'cq_alb_gloves_of_prestidigitation': ('change', {'SPD_ABS': 19, 'Model': 85}, 'Albion quest gloves, live Studded (absorb 19, AF 26 = '
                                          'ours). The row is Leather with absorb 10 and model 39 "Hard Leather Gloves": absorb '
                                          'goes with the class, model 85 "Studded Studs Gloves" is what lv4706 (the import of '
                                          'the same live item) uses'),
    'Cuiseags_Steel': ('change', {}, 'Hibernia thrust weapon held as Blades; model 455 "Celtic Rapier" (132 Piercing rows)'),
    'LightfootBoots': ('change', {}, 'Albion boots, live Leather; the row already has Leather absorb 10 and model 133 "Leather '
                       'Boots", only the class said Studded'),
    'Maleficent_Darkspire_Shortbow': ('change', {}, 'Albion, named Shortbow, live skill Shortbow; model 569 "Briton shortbow"'),
    'Staff of the Icesplinter': ('change', {}, 'Midgard two-hand crush staff, live Mauler Staff; model 3927 "Mid DragonSlayer Quarter '
                                 'Staff"; the twin md_staff_of_the_icesplinter_mid is already Mauler Staff on the same model'),
    'Succor_Lab': ('change', {}, 'Albion two-hand staff held as Hammer (a Midgard skill); model 3666 "Lab Quarter Staff"; the twin '
                   'md_succor_alb is already Staff on the same model'),
    'Venom_Veil_Dagger': ('change', {}, 'Hibernia thrust dagger held as Blades; model 457 "Curved Dagger" (48 Piercing rows)'),

    'Apocalypse Spaulders': ('leave', None, 'the row is the chain piece under the plate piece\'s name: chain absorb 27, chain model 1248 '
                             '(the model lv57833 "Apocalypse Arms" uses), other bonuses and a use spell live does not have. The '
                             'live plate Spaulders exist as lv58112. Needs a whole-row decision, not a class flip'),
    'Arcanium_Kirkleiss_Helm': ('leave', None, 'old ToA material-word row: chain absorb 27 and chain cap model 63, bonuses and proc '
                                'differ from live. Class alone would leave a plate row with chain numbers; whole-row replacement'),
    'Arcanium_Mysterium_Gantelet1': ('leave', None, 'one of three same-name rows (Gantelet = Midgard chain, Gantelet2 = Albion plate); '
                                     'this one is realm 1 with chain numbers and other bonuses. Which live version it stands for '
                                     'is unclear'),
    'boots_of_shadow': ('leave', None, 'all-realm row (Realm 0) matched to an Albion item; leather absorb 10 and model 180 "Special '
                        'Leather Boots". The live Studded boots exist as lv30370'),
    'Iapetuss_Lab_Alb': ('leave', None, 'wrong match: an Albion row (Polearm, Albion polearm model 3714) matched to the Hibernia / '
                         'all-realm Celtic Spear record; Iapetuss_Lab_Hib is the Celtic Spear row'),
    'k109_recruits_short_sword': ('leave', None, 'wrong match: all-realm starter row matched to the Hibernia record'),
    'recruits_dirk': ('leave', None, 'wrong match: all-realm starter row matched to the Hibernia record'),
    'recruits_short_sword': ('leave', None, 'wrong match: all-realm starter row matched to the Midgard record'),
}


def main():
    con, live, records = world(), Live(), merged()
    old = old_version_rows(records)
    review = json.load(open(os.path.join(os.path.dirname(HERE), 'report.json'), encoding='utf-8'))['object_type_review']
    names = {int(i): n for i, n in live.ref.execute('select id, name from ref_client_item_models') if str(i).isdigit()}
    edits, changed, left = [], [], []
    for x in review:
        row = con.execute('select * from ItemTemplate where Id_nb = ?', (x['Id_nb'],)).fetchone()
        item = live.items[x['live_id']]
        what, extra, why = DECISIONS[x['Id_nb']]
        want = official_type(item)[0]
        info = {'Id_nb': x['Id_nb'], 'name': row['Name'], 'row_realm': row['Realm'], 'live_id': x['live_id'],
                'live_realm': item['realm'], 'from': f"{row['Object_Type']} {OT.get(row['Object_Type'], '')}",
                'to': f"{want} {OT.get(want, '')}", 'model': row['Model'], 'client_model_name': names.get(row['Model']), 'why': why}
        problem = None
        if what == 'change':
            if row['Object_Type'] != x['Object_Type'] or want != x['live_Object_Type']:
                problem = 'the row or the live reading changed since the review'
            elif row['Realm'] != item['realm']:
                problem = 'row realm is not the live realm'
            elif is_custom(row) or x['Id_nb'].lower() in old:
                problem = 'custom content or a row another patch replaces'
            elif 'Model' in extra and extra['Model'] not in names:
                problem = 'proposed model is not in the client'
            elif 'SPD_ABS' in extra and (item.get('type_data') or {}).get('absorption') != extra['SPD_ABS']:
                problem = 'absorb does not match the live record'
        if what == 'leave' or problem:
            left.append(dict(info, why=problem or why))
            continue
        change = dict({'Object_Type': want}, **extra)
        if 'Model' in extra:
            info['new_model'] = f"{extra['Model']} {names[extra['Model']]}"
        edits.append({'table': 'ItemTemplate', 'key': x['Id_nb'], 'set': change})
        changed.append(dict(info, set=change))
    write('object-type', edits, {'rows_changed': len(edits), 'rows_left': len(left), 'changed': changed, 'left': left})
    print(len(edits), 'changed;', len(left), 'left')
    for r in left:
        print('  left', r['Id_nb'], '-', r['why'][:90])


if __name__ == '__main__':
    main()
