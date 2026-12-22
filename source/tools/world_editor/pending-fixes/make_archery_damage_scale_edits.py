"""DR-031: the live archery shots (PackageID local-archery-live-v1, Scout / Hunter / Ranger) carry 1.78x live damage.

daoc.gg gives spell damage in tenths (Wizard Ice Blast (Major) 1795 -> our 179.5, every nuke). source/tools/archery.py
scaled the shots by x0.178 instead of x0.1, so Critical Shot 9 is 521.5 where live is 293 (patch 1.123: 290), and its
damage cap (3 x Damage x effectiveness) is about 1,560: the 1,459 Scout one-shot of playtest 11-07 #22.
This sets every Archery and SiegeArrow row of that package back to live's figure / 10 (live's figure recovered as
round(Damage / 0.178); checked against the reference DB's daoc.gg compare: 264 of 264 rows agree within 1, and the
Standard Solo Shot's own record is 1,914 -> 191.4).

    python make_archery_damage_scale_edits.py <world.db> > archery-damage-scale-2026-12-04.edits.json
"""
import json
import sqlite3
import sys

SCALE_USED = 0.178
PACKAGE = 'local-archery-live-v1'
SOLO_SHOT_LIVE = 1914  # daoc.gg's Standard Solo Shot record


def main(db_path):
    con = sqlite3.connect(f'file:{db_path}?mode=ro', uri=True)
    edits = []
    for spell_id, name, damage in con.execute(
            "SELECT SpellID, Name, Damage FROM Spell WHERE PackageID = ? AND Type IN ('Archery', 'SiegeArrow') "
            "AND Damage > 0 ORDER BY SpellID", (PACKAGE,)):
        live = SOLO_SHOT_LIVE if name == 'Standard Solo Shot' else round(damage / SCALE_USED)
        new = round(live / 10, 1)
        if abs(new - damage) > 0.05:
            edits.append({'table': 'Spell', 'where': {'SpellID': spell_id}, 'set': {'Damage': new}})
    json.dump(edits, sys.stdout, indent=1)
    print(file=sys.stderr, end=f'{len(edits)} spells\n')


if __name__ == '__main__':
    main(sys.argv[1])
