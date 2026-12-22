import hashlib, sqlite3, sys
c = sqlite3.connect('file:' + sys.argv[1].replace(chr(92), '/') + '?mode=ro', uri=True)
for t in ('ItemTemplate', 'LootTemplate', 'LootOTD', 'MobXLootTemplate'):
    h = hashlib.sha256()
    n = 0
    for r in sorted(repr(tuple(r)) for r in c.execute(f'select * from {t}')):
        h.update(r.encode()); n += 1
    print(t, n, h.hexdigest()[:16])
