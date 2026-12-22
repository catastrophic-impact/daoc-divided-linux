"""Zone point landings with no floor / floating / underground (DR-225, agent run 2026-12-04).

Found by checking every ZonePoint target (all realms) against the server navmeshes with World Workshop's audit
classify (the same test dr world spawncheck runs). Each fix puts the landing on the navmesh floor in front of the
portal it belongs to; spots checked again with the same classify after the change.

    python make_zone_landings_1204_edits.py <world.db>   -> zone-landings-2026-12-04.edits.json
"""
import json, sqlite3, sys
from pathlib import Path

# (point Id, realms, new values, why)
FIXES = [
    (392, (1, 2, 3), {'TargetZ': 18625}, 'Jarlsberg -> Burial Grounds: landed 2,000 under the floor (18612) beside the AW portal'),
    (393, (1, 2, 3), {'TargetZ': 18625}, 'Jarlsberg exit -> Burial Grounds: same landing as 392'),
    (238, (1, 2, 3), {'TargetX': 37085, 'TargetZ': 16020},
     "Underground Forest -> Deadlands: X 27085 had no floor; the Deadlands 'Underground Forest' portal is at X 37257, "
     'Y 29480-29757, so 37085 (Y and heading unchanged) is 170 in front of it, floor 16005'),
    (668, (1, 3), {'TargetX': 32247, 'TargetY': 32083, 'TargetZ': 16080, 'TargetHeading': 745},
     "Foothills -> Morfesa's Gaol: landed in an unmeshed corner; now in front of the paired BTtoCh2p2 portal (664), floor 16065"),
    (450, (2, 3), {'TargetX': 29501, 'TargetY': 30492, 'TargetZ': 16378, 'TargetHeading': 1024},
     'Glashtin Forges -> Forges of Flame: Mid/Hib rows had no floor; same landing as the Albion row (ok)'),
    (448, (1, 2, 3), {'TargetZ': 16380}, 'Darkspire -> Underground Forest: 9 under the floor (16367)'),
    (126, (1, 2, 3), {'TargetZ': 15760}, "Atlantis -> Cetus' Pit: 344 above the floor (15742)"),
    (169, (0,), {'TargetZ': 5255}, 'Sidi exit: 97 above the floor (5245)'),
    (179, (1, 2, 3), {'TargetX': 421257, 'TargetY': 485590, 'TargetZ': 1824},
     'NF Mount Collory -> Bri Leith: the gaheris move to 421281,483193 floats 134 over the floor; back to the '
     'live/EoD landing (floor 1827), as the 11-29 fix did for the Cruachan Gorge return'),
]


def main(db):
    con = sqlite3.connect(Path(db).resolve().as_uri() + '?mode=ro', uri=True)
    edits = []
    for pid, realms, values, why in FIXES:
        for realm in realms:
            keys = [r[0] for r in con.execute('SELECT ZonePoint_ID FROM ZonePoint WHERE Id=? AND IFNULL(Realm,0)=?', (pid, realm))]
            if len(keys) != 1:
                raise SystemExit(f'point {pid} realm {realm}: {len(keys)} rows')
            edits.append({'table': 'ZonePoint', 'key': keys[0], 'set': values, 'note': f'DR-225 {why}'})
    out = Path(__file__).with_name('zone-landings-2026-12-04.edits.json')
    out.write_text('[\n' + ',\n'.join(' ' + json.dumps(e) for e in edits) + '\n]\n', encoding='utf-8')
    print(f'{len(edits)} edits -> {out.name}')


if __name__ == '__main__':
    main(sys.argv[1])
