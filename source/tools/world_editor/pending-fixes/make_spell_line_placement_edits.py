"""Edits for the spell line placement audit of 2026-11-13 (Research/Audits/Spell-Line-Placement-2026-11-13).

Moves class spells to the line live 1.130a has them in. Writes spell-line-placement-2026-11-13.edits.json
next to this file; run `cli.py plan` on it. Changes nothing itself.
"""
import json
import os

MOVES = [
    # (from line, to line, spell ids, why)
    # Cure Poison / Cure Disease are baseline on live (planner + Class Library).
    ('Rebirth (Cleric)', 'Rejuvenation', [1371, 1372]),      # Cleric, Friar, Heretic, Acolyte
    ('Healer Mending Spec', 'Mending', [3071, 3072]),        # Healer, Shaman, Seer
    # Druid Nature damage over time is baseline (planner + Class Library).
    ('Druid Nature Spec', 'Druid Nature Magic', [5262, 5265, 5267, 5269, 5270]),
    # Heretic absorb buffs are baseline Enhancement (planner + Class Library).
    ('Heretic Enhancement Spec', 'Heretic Enhancement', [70089, 70090]),
    # Warden style fatigue chant is Nurture spec, not Regrowth (planner + Class Library).
    ('Regrowth Warden Spec', 'Nurture Warden Spec', [4931, 4932, 4933, 4934, 4935]),
    # Nightshade damage shields, DoTs and Caltrops follow level, not Stealth (planner + Class Library).
    ('Nightshade Stealth', 'Nightshade', [77463, 77464, 77465, 77466, 77467, 77468, 77469, 77470, 77471, 77478]),
    # Bonedancer: every sub-pet summon is Bone Army spec (planner only).
    ('Bone Guardians', 'Bone Army (Summons)', [10054, 10056]),
    ('Bone Mystics', 'Bone Army (Summons)', [10006]),
]

# The second copy of a shared spell: the baseline line now serves both classes.
DELETES = ['Rebirth_6', 'Rebirth_7', 'Shaman Mend Spec_6', 'Shaman Mend Spec_7']

EXTRA = [
    # Bonedancer commanders (planner only): Bone Army spec also gives Dread Guardian at 40 and Dread Lich at 45;
    # Darkness gives Dread Lich at 40, not 45.
    {'table': 'LineXSpell', 'insert': {'LineXSpell_ID': 'local-bd-legion-77281', 'LineName': 'Bone Army (Summons)',
                                       'SpellID': 77281, 'Level': 40}},
    {'table': 'LineXSpell', 'insert': {'LineXSpell_ID': 'local-bd-legion-77287', 'LineName': 'Bone Army (Summons)',
                                       'SpellID': 77287, 'Level': 45}},
    {'table': 'LineXSpell', 'where': {'LineName': 'Bone Mystics (Totems)', 'SpellID': 77287}, 'set': {'Level': 40}},
]


def main():
    edits = []
    for src, dst, ids in MOVES:
        for sid in ids:
            edits.append({'table': 'LineXSpell', 'where': {'LineName': src, 'SpellID': sid}, 'set': {'LineName': dst}})
    edits += [{'table': 'LineXSpell', 'delete': key} for key in DELETES]
    edits += EXTRA
    out = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'spell-line-placement-2026-11-13.edits.json')
    with open(out, 'w', encoding='utf-8') as f:
        json.dump(edits, f, indent=1)
    print(len(edits), 'edits ->', out)


if __name__ == '__main__':
    main()
