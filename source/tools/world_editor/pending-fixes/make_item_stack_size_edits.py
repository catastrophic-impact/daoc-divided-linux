"""DR-602: item templates with MaxCount or PackSize 0 cannot be bought or handed out.

GameLivingInventory.AddTemplate puts min(count, MaxCount) items into each open slot, so a
template with MaxCount 0 never fits and merchants answer "not enough inventory space"
(Exemplar Outfitters: about 90 epic armour pieces per realm). Every affected template is a
single, non-stacking item, so both columns become 1.

    python make_item_stack_size_edits.py <opendaoc.sqlite3.db> > item-stack-size-2026-11-30.edits.json
"""
import json
import sqlite3
import sys


def main(db_path: str) -> None:
    con = sqlite3.connect(f"file:{db_path}?mode=ro", uri=True)
    rows = con.execute(
        "SELECT Id_nb, MaxCount, PackSize FROM ItemTemplate "
        "WHERE MaxCount < 1 OR PackSize < 1 ORDER BY Id_nb"
    ).fetchall()
    edits = []
    for id_nb, max_count, pack_size in rows:
        values = {}
        if max_count < 1:
            values["MaxCount"] = 1
        if pack_size < 1:
            values["PackSize"] = 1
        edits.append({"table": "ItemTemplate", "key": id_nb, "set": values})
    json.dump(edits, sys.stdout, indent=1)
    sys.stdout.write("\n")


if __name__ == "__main__":
    main(sys.argv[1])
