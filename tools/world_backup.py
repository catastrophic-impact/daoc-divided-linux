#!/usr/bin/env python3
"""Back up and restore the world database (every character, guild, house and item).

    world_backup.py <server folder> create        copy the world to data/backups/ (safe while the server runs)
    world_backup.py <server folder> list          newest first
    world_backup.py <server folder> restore NAME  put a backup back (server stopped; the current world is backed up first)

Names follow the server's own daily backups (UTC time). The server only ever deletes "daily" ones.
"""
import os
import re
import sqlite3
import sys
import time
from pathlib import Path

NAME = re.compile(r"^opendaoc-(\d{8}-\d{6})-([a-z0-9]+)\.sqlite3\.db$")


class BackupError(Exception):
    pass


def server_running(home):
    try:
        pid = int((home / "run" / "server.pid").read_text().strip())
        os.kill(pid, 0)
    except (OSError, ValueError):
        return False
    return True


def database(home):
    return home / "data" / "opendaoc.sqlite3.db"


def check(path):
    try:
        db = sqlite3.connect(f"file:{path}?mode=ro", uri=True)
        try:
            result = db.execute("PRAGMA quick_check").fetchone()[0]
        finally:
            db.close()
    except sqlite3.Error as e:
        raise BackupError(f"{path.name} is not a readable database: {e}")
    if result != "ok":
        raise BackupError(f"{path.name} is damaged: {result}")


def copy(source, target):
    """A consistent copy through SQLite's backup API, checked before it takes its final name."""
    part = Path(str(target) + ".part")
    part.unlink(missing_ok=True)
    try:
        src = sqlite3.connect(f"file:{source}?mode=ro", uri=True)
        dst = sqlite3.connect(part)
        try:
            src.backup(dst)
            dst.execute("PRAGMA journal_mode=DELETE")  # one standalone file, no -wal to carry
        finally:
            dst.close()
            src.close()
        check(part)
        os.replace(part, target)
    finally:
        part.unlink(missing_ok=True)


def create(home, label="manual"):
    if not database(home).is_file():
        raise BackupError("There is no world yet.")
    folder = home / "data" / "backups"
    folder.mkdir(parents=True, exist_ok=True)
    while True:
        target = folder / f"opendaoc-{time.strftime('%Y%m%d-%H%M%S', time.gmtime())}-{label}.sqlite3.db"
        if not target.exists():
            break
        time.sleep(1)
    copy(database(home), target)
    return target


def backups(home):
    """-> [(name, path, size)], newest first: data/backups/ and the copies made before world updates."""
    found = []
    for path in (home / "data" / "backups").glob("*.db"):
        match = NAME.match(path.name)
        if match:
            found.append((match[1], path.name, path))
    for path in (home / "backups").glob("world-update-*/opendaoc.sqlite3.db"):
        stamp = time.strftime("%Y%m%d-%H%M%S", time.gmtime(path.stat().st_mtime))
        found.append((stamp, path.parent.name, path))
    return [(name, path, path.stat().st_size) for _, name, path in sorted(found, reverse=True)]


def local_time(path):
    return time.strftime("%Y-%m-%d %H:%M", time.localtime(path.stat().st_mtime))


def restore(home, name):
    """-> the backup made of the world that was replaced (None if there was none)."""
    if server_running(home):
        raise BackupError("Stop the server first.")
    match = [path for found, path, _ in backups(home) if found == name]
    if not match:
        raise BackupError(f"No backup called {name}.")
    check(match[0])
    live = database(home)
    saved = None
    if live.is_file():
        try:
            saved = create(home, "beforerestore")
        except (BackupError, sqlite3.Error):  # a damaged world is why one restores: keep the files as they are
            stamp = time.strftime("%Y%m%d-%H%M%S", time.gmtime())
            saved = home / "data" / "backups" / f"damaged-{stamp}"
            saved.mkdir(parents=True)
            for suffix in ("", "-wal", "-shm"):
                part = Path(str(live) + suffix)
                if part.is_file():
                    (saved / part.name).write_bytes(part.read_bytes())
    live.parent.mkdir(parents=True, exist_ok=True)
    incoming = Path(str(live) + ".restore")
    copy(match[0], incoming)
    for suffix in ("-wal", "-shm"):  # they belong to the replaced world
        Path(str(live) + suffix).unlink(missing_ok=True)
    os.replace(incoming, live)
    return saved


def main(argv):
    if len(argv) < 3 or argv[2] not in ("create", "list", "restore") or (argv[2] == "restore") != (len(argv) == 4):
        print(__doc__, file=sys.stderr)
        return 2
    home, command = Path(argv[1]).resolve(), argv[2]
    try:
        if command == "create":
            print(f"Backed up to {create(home)}")
            if server_running(home):
                print("The server is running: changes since its last save (every 10 minutes by default) are not in this copy.")
        elif command == "list":
            for name, path, size in backups(home):
                print(f"{local_time(path)}  {size // (1024 * 1024):>5} MB  {name}")
        else:
            saved = restore(home, argv[3])
            print(f"Restored {argv[3]}." + (f" The world it replaced is in {saved}" if saved else ""))
    except (BackupError, OSError, sqlite3.Error) as e:
        print(f"world backup: {e}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
