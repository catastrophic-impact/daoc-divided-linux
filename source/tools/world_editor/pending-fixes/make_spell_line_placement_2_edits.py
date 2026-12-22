"""Second batch of the spell line placement audit of 2026-11-13 (DR-306).

Owner rule 2026-11-13: the daoc.gg planner is current live and is the target. These are the groups only the planner
backs. Writes spell-line-placement-2-2026-11-13.edits.json next to this file; run `cli.py plan` on it.

    python make_spell_line_placement_2_edits.py <opendaoc.sqlite3.db>     (read-only)
"""
import json
import os
import sqlite3
import sys

MOVES = [
    # Healer: Suspend Charge and the Eir's offensive procs are baseline Pacification.
    ('Pacification Spec', 'Pacification', [3375, 77590, 77592, 77594, 77596, 77598, 77600]),
    # Shaman: Fungal damage shields are baseline Cave.
    ('Subterranean Spec', 'Subterranean Incantations', [3452, 3454, 3455, 3456, 3457]),
    # Enchanter: Scintillation attack speed debuffs are Mana spec, not Light spec.
    ('Bedazzling', 'Empowering', [4251, 4253, 4254, 4255, 4256]),
    # Mentalist Speedwarp and Wizard Flame Cocoon are baseline.
    ('Mind Mastery (Live)', 'Mentalism', [77751]),
    ('Pyromancy (Live)', 'Path of Fire', [77755]),
    # Sorcerer Mass Gateway is Mind spec, not baseline.
    ('Mind Twisting (Live)', 'Domination (Live)', [77698]),
    # Bainshee Ethereal Shriek (level 50) is in Phantasmal Wail.
    ('Ethereal Shriek', 'Phantasmal Wail', [68100]),
    # Bard speed songs are baseline Music.
    ('Bard Nurture Spec', 'Bard Music', [5151, 5152, 5153, 5154, 5155]),
    # Warden speed chants are baseline Nurture, for the Warden only (line made below).
    ('Nurture Warden Spec', 'Warden Nurture', [5131, 5132, 5133, 5134, 5135]),
]

WARDEN = 46


def main():
    db = sqlite3.connect('file:' + sys.argv[1].replace('\\', '/') + '?mode=ro', uri=True)
    edits = []
    # The shared baseline "Nurture" also serves Druid, Bard and Naturalist, who do not get the Warden chants. A
    # class-hinted baseline replaces the shared one for that class (Specialization.GetSpellLinesForLiving), so the
    # Warden line carries a copy of every shared row - the same pattern as "Valkyrie Mending".
    edits.append({'table': 'SpellLine', 'insert': {'KeyName': 'Warden Nurture', 'Name': 'Nurture', 'Spec': 'Nurture',
                                                   'IsBaseLine': 1, 'ClassIDHint': WARDEN}})
    for sid, level in db.execute("select SpellID, Level from LineXSpell where LineName='Nurture' order by Level, SpellID"):
        edits.append({'table': 'LineXSpell', 'insert': {'LineXSpell_ID': f'local-warden-nurture-{sid}',
                                                        'LineName': 'Warden Nurture', 'SpellID': sid, 'Level': level}})
    for src, dst, ids in MOVES:
        for sid in ids:
            edits.append({'table': 'LineXSpell', 'where': {'LineName': src, 'SpellID': sid}, 'set': {'LineName': dst}})
    # Enchanter Dazzling Flash (melee damage debuff) is Light spec 11; ours sat at 34, the level of the unrelated
    # Enchantment spell of the same name.
    edits.append({'table': 'LineXSpell', 'where': {'LineName': 'Bedazzling', 'SpellID': 4280}, 'set': {'Level': 11}})
    out = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'spell-line-placement-2-2026-11-13.edits.json')
    with open(out, 'w', encoding='utf-8') as f:
        json.dump(edits, f, indent=1)
    print(len(edits), 'edits ->', out)


if __name__ == '__main__':
    main()
