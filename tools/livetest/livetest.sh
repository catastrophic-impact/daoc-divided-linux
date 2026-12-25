#!/bin/bash
# HOST-side live test harness: starts the dev server from a built dist, sets properties, creates bots, lets them run,
# then checks the log against expectations and prints PASS/FAIL lines. Never touches the owner's play server (port 10300 is
# the dev dist's own port here; stop the play server first if it runs from the same machine).
#
#   livetest.sh [--build] [--minutes N] [--bots N] [--level 1|50] [--realm all|alb|mid|hib] [--prop key=value ...]
#               [--expect REGEX ...] [--forbid REGEX ...] [--keep-running] <name>
# Defaults give a "sim" run: LOD + sim + horse + recycle on, no player, bots sleep and are simulated.
# Output: $B/livetest-<name>.txt (summary) and the server log copy $B/livetest-<name>.log.
B=${LIVETEST_HOME:?set LIVETEST_HOME to the box home}; D=${LIVETEST_DIST:?set LIVETEST_DIST to the dist folder holding daoc-server.sh}
SQL=""; MIN=8; BOTS=40; LEVEL=50; REALM=all; BUILD=0; KEEP=0; PROPS=(); EXPECT=(); FORBID=()
while [ $# -gt 1 ]; do case "$1" in
  --build) BUILD=1; shift;; --minutes) MIN=$2; shift 2;; --bots) BOTS=$2; shift 2;; --level) LEVEL=$2; shift 2;;
  --realm) REALM=$2; shift 2;; --prop) PROPS+=("$2"); shift 2;; --expect) EXPECT+=("$2"); shift 2;;
  --forbid) FORBID+=("$2"); shift 2;; --keep-running) KEEP=1; shift;; --sql) SQL=$2; shift 2;; *) echo "unknown $1"; exit 2;; esac; done
LOG=logs/console.out; NAME=$1; OUT=$B/livetest-$NAME.txt; : > "$OUT"
say() { echo "$*" | tee -a "$OUT"; }
if pgrep -f CoreServer >/dev/null; then say "ABORT: a server is already running (stop it first)"; exit 3; fi
if [ $BUILD = 1 ]; then
  say "building..."; rm -f $B/stream-build.log
  if command -v flatpak-spawn >/dev/null; then flatpak-spawn --host distrobox enter divided-box -- bash $B/stream-build.sh
  else distrobox enter divided-box -- bash $B/stream-build.sh; fi
  tail -1 $B/stream-build.log | grep -q "exit 0" || { say "ABORT: build failed, see $B/stream-build.log"; exit 4; }
fi
cd "$D" || exit 5
setp() { sqlite3 data/opendaoc.sqlite3.db "delete from ServerProperty where Key='$1'; insert into ServerProperty (Category,Key,Description,DefaultValue,Value,LastTimeRowUpdated,ServerProperty_ID) values ('bots','$1','x','x','$2',datetime('now'),lower(hex(randomblob(16))));"; }
for kv in startup_ramp_minutes=1 bots_only_with_players=False load_governor_enabled=False bot_lod_enabled=True bot_sim_enabled=True \
          bot_horse_enabled=True bot_sim_interval_seconds=2 "${PROPS[@]}"; do setp "${kv%%=*}" "${kv#*=}"; done
start() { setsid nohup ./daoc-server.sh start --detach >/dev/null 2>&1 </dev/null &
  i=0; while [ $i -lt 90 ]; do (exec 3<>/dev/tcp/127.0.0.1/10300) 2>/dev/null && break; i=$((i+1)); sleep 5; done; sleep 15; PID=$(pgrep -f CoreServer | head -1); }
start
./daoc-admin bots delete-all --yes >> "$OUT" 2>&1
sleep 20
for ((left=BOTS; left>0; left-=100)); do ./daoc-admin bots create --realm $REALM --count $((left<100?left:100)) --level $LEVEL >> "$OUT" 2>&1; sleep 2; done  # the admin command takes at most 100
sleep 10
if [ -n "$SQL" ]; then  # edit the saved bot records offline, then restart so the roster reloads
  ./daoc-server.sh stop >/dev/null 2>&1; sleep 15
  sqlite3 data/opendaoc.sqlite3.db "$SQL" >> "$OUT" 2>&1
  start
fi
: > /dev/null
./daoc-admin population on >> "$OUT" 2>&1
for t in $(seq 1 $((MIN*2))); do
  sleep 30
  say "t+$((t*30))s rss=$(( $(grep VmRSS /proc/$PID/status 2>/dev/null | tr -dc 0-9) / 1024 ))MB $(./daoc-admin status 2>&1 | tr '\n' ' ' | sed -E 's/.*Bots: +([0-9]+) in the world.*/in_world=\1/' | cut -c1-40) sim_lines=$(grep -c 'SIM_' $LOG) lod_lines=$(grep -c 'LOD_' $LOG)"
done
cp $LOG "$B/livetest-$NAME.log"
say "--- SIM_/LOD_ summary"
grep -ohE "(SIM|LOD)_ ?[A-Za-z]+( [a-z]+)?" $LOG | sort | uniq -c | sort -rn | head -15 | tee -a "$OUT"
say "--- last tracking line: $(grep 'SIM_ tracking' $LOG | tail -1 | cut -c1-200)"
say "--- TPS: $(grep -h 'Game loop TPS' $LOG | tail -1 | cut -c1-160)"
say "--- exceptions: $(grep -ciE 'exception' $LOG)"; grep -iE 'exception' $LOG | cut -c1-200 | sort | uniq -c | sort -rn | head -5 | tee -a "$OUT"
FAILS=0
for r in "${EXPECT[@]}"; do if grep -qE "$r" $LOG; then say "PASS expect /$r/"; else say "FAIL expect /$r/"; FAILS=$((FAILS+1)); fi; done
for r in "${FORBID[@]}"; do if grep -qE "$r" $LOG; then say "FAIL forbid /$r/ ($(grep -cE "$r" $LOG)x)"; FAILS=$((FAILS+1)); else say "PASS forbid /$r/"; fi; done
[ $KEEP = 1 ] || { ./daoc-server.sh stop >/dev/null 2>&1; sleep 8; pgrep -f "CoreServer|VBCSCompiler" >/dev/null && say "WARNING: process still running"; }
say "done fails=$FAILS"; exit $FAILS
