"""Restore live spell ranks the 2026-11-01 owner-decisions patch cut by mistake (class + icon pass 2026-11-08).
Rows are copied exactly from that patch's LineXSpell deletes. Bonedancer 10066/10016 are left out: the class keeps
the live 1.130 Summon Bone Mender 77277 / Bone Hexer 77279 on Bone Army (Summons)."""
import json, os
HERE = os.path.dirname(os.path.abspath(__file__))
SPELLS = {306, 309, 315, 318, 366, 207, 88,      # Wizard
          402, 462, 465,                          # Theurgist
          67134, 67136,                           # Mauler (all realms, Magnetism)
          71127, 70106, 70070,                    # Death Knight, Heretic
          66150, 75462,                           # Warlock, Shaman
          69027, 11462}                           # Vampiir, Animist
p = json.load(open(os.path.join(HERE, 'owner-decisions-2026-11-01.patch.json')))
edits = []
for c in p['changes']:
    b = c['before']
    if c['table'] == 'LineXSpell' and c['op'] == 'delete' and int(b['SpellID']) in SPELLS:
        edits.append({'table': 'LineXSpell', 'insert': {k: b[k] for k in ('LineXSpell_ID', 'LineName', 'SpellID', 'Level')}})
assert len(edits) == len(SPELLS), len(edits)
# Grove's Assailant missed the 2026-11-01 live pet model its sibling turrets got (Damage -100, Value 50)
edits.append({'table': 'Spell', 'where': {'SpellID': 11462}, 'set': {'Damage': -100.0, 'Value': 50.0, 'Name': "Grove's Assailant"}})
edits.append({'table': 'Spell', 'where': {'SpellID': 11427}, 'set': {'Name': "Grove's Assailant"}})
# live names (Heretic)
edits.append({'table': 'Spell', 'where': {'SpellID': 70106}, 'set': {'Name': 'Heat Swell'}})
edits.append({'table': 'Spell', 'where': {'SpellID': 70070}, 'set': {'Name': 'Chthonic Might'}})
json.dump(edits, open(os.path.join(HERE, 'restore-cut-ranks-2026-11-08.edits.json'), 'w'), indent=1)
print(len(edits), 'edits')
