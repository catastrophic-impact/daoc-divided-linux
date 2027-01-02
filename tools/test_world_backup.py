"""Run: python3 -I tools/test_world_backup.py"""
import os
import sqlite3
import sys
import tempfile
from pathlib import Path

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import world_backup as w


def value(path):
    db = sqlite3.connect(path)
    try:
        return db.execute("SELECT v FROM t").fetchone()[0]
    finally:
        db.close()


home = Path(tempfile.mkdtemp())
(home / "data").mkdir()
(home / "run").mkdir()
live = w.database(home)
db = sqlite3.connect(live)
db.execute("PRAGMA journal_mode=WAL")
db.execute("CREATE TABLE t(v)")
db.execute("INSERT INTO t VALUES ('first')")
db.commit()

made = w.create(home)  # with the database open, as on a running server
assert value(made) == "first" and w.NAME.match(made.name)
db.execute("UPDATE t SET v='second'")
db.commit()
db.close()

(home / "run" / "server.pid").write_text(str(os.getpid()))
try:
    w.restore(home, made.name)
    raise AssertionError("restored under a running server")
except w.BackupError:
    pass
(home / "run" / "server.pid").unlink()

saved = w.restore(home, made.name)
assert value(live) == "first" and value(saved) == "second"
assert {name for name, _, _ in w.backups(home)} == {made.name, saved.name}

live.write_bytes(b"not a database" * 100)  # a damaged world can still be replaced
saved = w.restore(home, made.name)
assert value(live) == "first" and saved.is_dir()

made.write_bytes(b"junk" * 100)
try:
    w.restore(home, made.name)
    raise AssertionError("restored a damaged backup")
except w.BackupError:
    pass
assert value(live) == "first"
print("OK")
