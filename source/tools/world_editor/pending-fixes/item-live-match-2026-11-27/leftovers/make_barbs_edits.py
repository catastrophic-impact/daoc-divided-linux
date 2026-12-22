r"""Leftover 2: Spell 811077 "Barbs".

Ours is a direct 70% snare. Live spell 11077 (Herald, DAoC.gg and Buddy agree) is a 5 minute self buff:
"Function: defensive proc, Target: Self, Duration: 5:00 min", "Triggers the following spell with a 15% chance when
being attacked", sub-spell speed decrease 70% / 25 s / range 200 / Body, "Also casts" a Body damage over time of 30
per 5 s tick for 25 s (range 150).

Built the way the world's other item defensive procs are (805884 -> 855884, 803657 -> 853657):
  811077  DefensiveProc, Self, 300 s, Frequency 1500 (= 15%), Value 851077          (row changed in place)
  851077  SpeedDecrease 70%, 25 s, range 200, Body: the old 811077 numbers          (new)
  861077  DamageOverTime 30 Body every 5 s for 25 s, range 150                      (new)
  851077 casts 861077 through SpellXCustomValues MultipleSubSpells (SpellHandler.CastSubSpells; the SubSpellID
  column is skipped by that path, SpellHandler.cs 2082-2096).
No item row is touched: the seven items keep SpellID1 = 811077.

    python -I make_barbs_edits.py      -> barbs.edits.json, barbs.report.json
"""
import os
import sys
import uuid

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from common import Live, world, write  # noqa: E402

PKG = 'DR item leftovers 2026-11-28'
DATE = '2026-11-28 00:00:00'
NS = uuid.UUID('9b0d3c55-6f1e-4c8a-a2b4-1f7e5d2c9a13')   # the 2026-11-13 spells pass namespace


def main():
    con, live = world(), Live()
    spell = {r['SpellID']: dict(r) for r in con.execute('select * from Spell where SpellID in (811077, 851077, 861077, 805884, 803771)')}
    old = spell[811077]
    report = {}
    if old['Type'] == 'DefensiveProc' or 851077 in spell or 861077 in spell:
        write('barbs', [], {'note': 'already built in this world'})
        print('already built')
        return
    # the live delve, re-read here so the numbers below are checked, not typed
    holder = next(i for i in live.h.items if any(a['spell'] == 11077 for a in i.get('abilities') or []))
    block = live.h.ability_block(holder, 11077)
    for needle in ('Function: defensive proc', 'Duration: 5:00 min', 'Function: speed decrease', 'Value: 70%', 'Range: 200',
                   'Duration: 25 sec', 'Function: dmg-over-time', 'Damage per tick: 30', 'Range: 150', 'Damage: Body'):
        assert needle in block, needle
    assert '15% chance when being attacked' in live.h.META['abilities']['spell']['11077']
    pattern, dot_donor = spell[805884], spell[803771]

    snare = {k: v for k, v in old.items() if k != 'LastTimeRowUpdated'}
    snare.update({'SpellID': 851077, 'Name': 'Barbs (11077, part 2)', 'Description': 'The target is slowed by 70%.',
                  'Frequency': 0, 'PackageID': PKG, 'Spell_ID': 'offline-item-851077', 'LastTimeRowUpdated': DATE})
    dot = {k: v for k, v in dot_donor.items() if k != 'LastTimeRowUpdated'}
    dot.update({'SpellID': 861077, 'Name': 'Barbs (11077, part 3)', 'Description': 'Target takes 30 Body damage every 5 seconds.',
                'Target': 'Enemy', 'Range': 150, 'CastTime': 0.0, 'Damage': 30.0, 'DamageType': 10, 'Duration': 25,
                'Frequency': 50, 'Value': 0.0, 'SubSpellID': 0, 'PackageID': PKG, 'Spell_ID': 'offline-item-861077',
                'TooltipId': 0, 'LastTimeRowUpdated': DATE})
    proc = {'Name': 'Barbs', 'Type': 'DefensiveProc', 'Target': 'Self', 'Range': 0, 'Duration': 300, 'Frequency': 1500,
            'Value': 851077.0, 'DamageType': 0, 'Icon': pattern['Icon'], 'ClientEffect': pattern['ClientEffect'],
            'Message1': pattern['Message1'], 'Message2': pattern['Message2'], 'Message3': pattern['Message3'],
            'Message4': pattern['Message4']}
    proc = {k: v for k, v in proc.items() if old[k] != v}
    next_param = (con.execute('select max(CustomParamID) from SpellXCustomValues').fetchone()[0] or 0) + 1
    edits = [
        {'table': 'Spell', 'insert': snare},
        {'table': 'Spell', 'insert': dot},
        {'table': 'LineXSpell', 'insert': {'LineXSpell_ID': str(uuid.uuid5(NS, 'lxs|851077')), 'LineName': 'Item Effects',
                                            'SpellID': 851077, 'Level': 1}},
        {'table': 'LineXSpell', 'insert': {'LineXSpell_ID': str(uuid.uuid5(NS, 'lxs|861077')), 'LineName': 'Item Effects',
                                            'SpellID': 861077, 'Level': 1}},
        {'table': 'SpellXCustomValues', 'insert': {'CustomParamID': next_param, 'SpellID': 851077,
                                                    'KeyName': 'MultipleSubSpells', 'Value': '861077'}},
        {'table': 'Spell', 'where': {'SpellID': 811077}, 'set': proc},
    ]
    items = [dict(r) for r in con.execute(
        'select Id_nb, Name, Realm, PackageID, SpellID, SpellID1, ProcSpellID, ProcSpellID1, Charges1, MaxCharges1, CanUseEvery '
        'from ItemTemplate where 811077 in (SpellID, SpellID1, ProcSpellID, ProcSpellID1)')]
    report = {'spell_811077_before': {k: old[k] for k in proc}, 'spell_811077_after': proc, 'new_spells': [snare, dot],
              'pattern_row': {k: pattern[k] for k in ('SpellID', 'Name', 'Type', 'Target', 'Duration', 'Frequency', 'Value')},
              'items_using_811077': items, 'live_delve_block': block}
    write('barbs', edits, report)
    print(len(edits), 'edits;', len(items), 'items use 811077:', [i['Id_nb'] for i in items])


if __name__ == '__main__':
    main()
