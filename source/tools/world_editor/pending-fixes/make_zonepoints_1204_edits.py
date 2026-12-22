"""DR-225 client zone crossings with no ZonePoint row: the ones whose target is clear (agent run 2026-12-04).

Recount 2026-12-04 against the test world: 760 (point id, region) triggers in the 1.130 client's zonejump.csv files;
98 of them (84 ids) have no ZonePoint row for any realm. Only these have a clear, usable target:

- 741, 743, 746 (Labyrinth -> New Frontiers): each is the second box of the same portal as 742, 744, 745 (same name,
  1,040 apart, same height range) whose realm-0 rows already exist; copy their landing (on the navmesh, checked).
- 664, 665 (Morfesa's Gaol exits, Hibernia's Foothills chapter tunnels): Realm 1 rows only. DR-593 (11-29) gave
  Hibernians the entrance 668 (realm 3) but not these two exits, so a Hibernian who walks in cannot walk out.
  Copy the Realm 1 landing for Realm 3 (region 335 has no navmesh; client terrain height there is 7296 / 4672).

The source of each new row is the client trigger centre (zone-local box + zone offset * 8192), as in the 11-23 adds.

    python make_zonepoints_1204_edits.py <world.db>   -> zonepoints-2026-12-04.edits.json
"""
import json, sqlite3, sys
from pathlib import Path

# (new Id, new Realm, copy from (Id, Realm), client trigger (region, x, y, z), why)
ADDS = [
    (741, 0, (742, 0), (245, 48533, 41556, 30725),
     "Labyrinth -> Hadrian's Wall (NF): second box of the 742 portal ('z245to178ALB'); same landing as 742"),
    (743, 0, (744, 0), (245, 68629, 26876, 30725),
     "Labyrinth -> Jamtland Mountains (NF): second box of the 744 portal ('z245to168MID'); same landing as 744"),
    (746, 0, (745, 0), (245, 44008, 18390, 30725),
     "Labyrinth -> Emain Macha (NF): second box of the 745 portal ('z245to171HIB'); same landing as 745"),
    (664, 3, (664, 1), (352, 32429, 32000, 16050),
     "Morfesa's Gaol -> Foothills of Hibernia (BTtoCh2p2): Realm 1 row only, Hibernians (in via 668, DR-593) could not leave"),
    (665, 3, (665, 1), (352, 25150, 26406, 16050),
     "Morfesa's Gaol -> Foothills keep (BTtoBKhib): Realm 1 row only, Hibernians could not leave"),
]
TARGET = ('TargetRegion', 'TargetX', 'TargetY', 'TargetZ', 'TargetHeading', 'ClassType')


def main(db):
    con = sqlite3.connect(Path(db).resolve().as_uri() + '?mode=ro', uri=True)
    con.row_factory = sqlite3.Row
    edits = []
    for pid, realm, (src_id, src_realm), (sreg, sx, sy, sz), why in ADDS:
        have = con.execute('SELECT COUNT(*) FROM ZonePoint WHERE Id=? AND IFNULL(Realm,0)=?', (pid, realm)).fetchone()[0]
        if have:
            raise SystemExit(f'point {pid} realm {realm} already has a row')
        rows = con.execute(f'SELECT {", ".join(TARGET)} FROM ZonePoint WHERE Id=? AND IFNULL(Realm,0)=?',
                           (src_id, src_realm)).fetchall()
        if len(rows) != 1:
            raise SystemExit(f'copy source {src_id} realm {src_realm}: {len(rows)} rows')
        row = {'ZonePoint_ID': f'dr225-{pid}-{realm}', 'Id': pid, 'Realm': realm,
               'SourceRegion': sreg, 'SourceX': sx, 'SourceY': sy, 'SourceZ': sz}
        row.update({k: rows[0][k] if rows[0][k] is not None else '' for k in TARGET})
        edits.append({'table': 'ZonePoint', 'insert': row, 'note': f'DR-225 {why}'})
    out = Path(__file__).with_name('zonepoints-2026-12-04.edits.json')
    out.write_text('[\n' + ',\n'.join(' ' + json.dumps(e) for e in edits) + '\n]\n', encoding='utf-8')
    print(f'{len(edits)} edits -> {out.name}')


if __name__ == '__main__':
    main(sys.argv[1])
