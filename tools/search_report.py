#!/usr/bin/env python3
"""Reads logs/searches.tsv (server run with DAOC_PATHPROBE=1) and prints who makes the searches that cost.

usage: search_report.py NEW.tsv [OLD.tsv]
Exit code 1 when any bot search is over budget (far, wide or slow; see SearchLedger.cs).
"""
import collections
import re
import sys

# Frames that only carry a question on; the cause is whoever called them.
PLUMBING = ("CalculateCompleteCorridor", "HasDirectCorridor", "HasCompleteCorridor", "AutonomousZoneRoads.",
            "AutonomousTravelNetwork.", "AutonomousCorridorCache.", "AutonomousTravelSearch.",
            "HasLocalExit", "ConnectedBothWays")
NUMBERS = ("calls", "over", "far", "wide", "slow", "incomplete", "cut", "refused", "tiles", "ms", "maxMs")


def cause(path):
    # Compiler names for lambdas and local functions contain "<", the separator: reduce them to the method's name.
    path = re.sub(r"<>c(?:__DisplayClass[\d_]+)?\.<(\w+)>[bg]__[\w|]+", r"lambda.\1", path)
    path = re.sub(r"<(\w+)>g__\w+\|[\d_]+", r"\1", path)
    frames = [f for f in path.split("<") if not any(p in f for p in PLUMBING)]
    return " < ".join(f.replace("Autonomous", "") for f in frames[:2]) or path


def read(name):
    rows = collections.defaultdict(lambda: dict.fromkeys(NUMBERS, 0))
    with open(name, encoding="utf-8") as f:
        header = f.readline().rstrip("\n").split("\t")
        for line in f:
            r = dict(zip(header, line.rstrip("\n").split("\t")))
            total = rows[(r["who"], cause(r["path"]))]
            for n in NUMBERS:
                total[n] = max(total[n], int(r[n])) if n == "maxMs" else total[n] + int(r.get(n, 0))
    return rows


def totals(rows):
    out = collections.defaultdict(collections.Counter)
    for (who, _), r in rows.items():
        out[who].update({n: r[n] for n in NUMBERS if n != "maxMs"})
    return out


def main(argv):
    new = read(argv[1])
    old = read(argv[2]) if len(argv) > 2 else None
    for who, t in sorted(totals(new).items()):
        line = f"{who:6} searches={t['calls']} over={t['over']} far={t['far']} wide={t['wide']} slow={t['slow']} ms={t['ms']}"
        if old:
            before = totals(old)[who]
            line += f"   (before: searches={before['calls']} over={before['over']} ms={before['ms']})"
        print(line)
    print("\nover budget, by cause (worst total time first):")
    print(f"{'who':6} {'over':>5} {'far':>5} {'wide':>5} {'slow':>5} {'ms':>7} {'maxMs':>6}  cause")
    for (who, name), r in sorted(new.items(), key=lambda p: -p[1]["ms"]):
        if r["over"]:
            print(f"{who:6} {r['over']:5} {r['far']:5} {r['wide']:5} {r['slow']:5} {r['ms']:7} {r['maxMs']:6}  {name}")
    if any(r["cut"] for r in new.values()):
        print("\ncut off or no way under the search limit (a path is probably missing here):")
        for (who, name), r in sorted(new.items(), key=lambda p: -p[1]["cut"])[:8]:
            if r["cut"]:
                print(f"{who:6} {r['cut']:5} of {r['calls']:5}  {name}")
    if any(r["refused"] for r in new.values()):
        print("\nlong searches refused (the network had no way, or was not asked):")
        for (who, name), r in sorted(new.items(), key=lambda p: -p[1]["refused"])[:8]:
            if r["refused"]:
                print(f"{who:6} {r['refused']:5}  {name}")
    bot = totals(new)["bot"]
    if not bot["calls"]:
        print("\nNO DATA: no bot made a search in this run")
        return 2
    bad = bot["over"]
    print(f"\n{'FAIL' if bad else 'PASS'}: {bad} of {bot['calls']} bot searches over budget")
    return 1 if bad else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
