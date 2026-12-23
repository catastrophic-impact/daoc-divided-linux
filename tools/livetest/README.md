Live test harness for the bot systems: `tools/livetest/livetest.sh [--build] --minutes 8 --bots 40 --level 50 --expect 'SIM_ skirmish kill' --forbid 'Bot simulation (step|wake) failed' pvp`.
Run from the host (not the IDE sandbox). Edit paths with LIVETEST_HOME / LIVETEST_DIST. Output in `$LIVETEST_HOME/livetest-<name>.txt`.
