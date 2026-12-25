using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using DOL.GS.ServerProperties;
using DOL.Logging;

namespace DOL.GS
{
    /// <summary>
    /// daoc-divided-linux: makes a slow bot turn name itself (debug aid, off unless slow_turn_log_ms is set). While a
    /// turn runs, its navmesh queries are totalled per asking code path; a turn over the limit writes one SLOW_TURN line.
    /// All state is per thread.
    /// </summary>
    public static class SlowTurnLog
    {
        // Naming the asker needs a stack walk: done for every path search and slow query, else for every 16th. The
        // queries between two walks are credited to the next one, so totals are exact and the split is approximate.
        private const int SampleEvery = 16;
        private const int AskersShown = 3;

        private sealed class Asker { public int Count; public long Ticks, Tiles; }

        private static Logger _log;
        private static Logger Log => _log ??= LoggerManager.Create(typeof(SlowTurnLog));

        [ThreadStatic] private static bool _active;
        [ThreadStatic] private static Dictionary<string, Asker> _askers;
        [ThreadStatic] private static Asker _last;
        [ThreadStatic] private static int _count, _pending;
        [ThreadStatic] private static long _ticks, _pendingTicks, _tiles, _pendingTiles, _waitTicks;
        [ThreadStatic] private static TimeSpan _gcAtStart;

        public static bool Active => _active;

        /// <summary>Starts a turn. Does nothing when the limit is 0.</summary>
        public static void Begin(int limitMs)
        {
            _active = limitMs > 0;
            if (!_active)
                return;
            (_askers ??= new()).Clear();
            _last = null;
            _count = _pending = 0;
            _ticks = _pendingTicks = _tiles = _pendingTiles = _waitTicks = 0;
            _gcAtStart = GC.GetTotalPauseDuration();
        }

        /// <summary>One finished navmesh query. asker is only called when this one is sampled.</summary>
        public static void AddQuery(bool pathSearch, long ticks, Func<string> asker)
        {
            if (!_active)
                return;
            _ticks += ticks;
            _pending++;
            _pendingTicks += ticks;
            _last = null;
            if (!pathSearch && _count++ % SampleEvery != 0 && ticks * 1000 < Stopwatch.Frequency)
                return;
            string name = asker();
            if (!_askers.TryGetValue(name, out Asker a))
                _askers[name] = a = new Asker();
            a.Count += _pending;
            a.Ticks += _pendingTicks;
            a.Tiles += _pendingTiles;
            _pending = 0;
            _pendingTicks = _pendingTiles = 0;
            _last = a;
        }

        /// <summary>Navmesh tiles the last query read from disk.</summary>
        public static void AddTiles(long tiles)
        {
            if (!_active || tiles <= 0)
                return;
            _tiles += tiles;
            if (_last != null) _last.Tiles += tiles;
            else _pendingTiles += tiles;
        }

        /// <summary>Time spent getting a zone's mesh before a query could run.</summary>
        public static void AddMeshWait(long ticks)
        {
            if (_active)
                _waitTicks += ticks;
        }

        /// <summary>Ends the turn; the line to log, or null when it was not over the limit.</summary>
        public static string End(long elapsedMs, int limitMs, Func<string> who)
        {
            if (!_active)
                return null;
            _active = false;
            if (elapsedMs <= limitMs)
                return null;

            var line = new StringBuilder("SLOW_TURN ").Append(who())
                .Append(" ms=").Append(elapsedMs)
                .Append(" gcPauseMs=").Append((long)(GC.GetTotalPauseDuration() - _gcAtStart).TotalMilliseconds)
                .Append(" searches=").Append(_askers.Values.Sum(a => a.Count) + _pending)
                .Append(" searchMs=").Append(Ms(_ticks))
                .Append(" meshWaitMs=").Append(Ms(_waitTicks))
                .Append(" tilesLoaded=").Append(_tiles);
            foreach (var (name, a) in _askers.OrderByDescending(p => p.Value.Ticks).Take(AskersShown))
                line.Append(" | n=").Append(a.Count).Append(" ms=").Append(Ms(a.Ticks))
                    .Append(" tiles=").Append(a.Tiles).Append(' ').Append(name);
            return line.ToString();
        }

        private static long Ms(long ticks) => ticks * 1000 / Stopwatch.Frequency;

        public static int Limit => AutonomousPopulationProperties.SLOW_TURN_LOG_MS;

        /// <summary>Ends a bot's turn and logs it if it was slow. Other actors are dropped.</summary>
        public static void EndTurn(string turn, GameNPC npc, long elapsedMs)
        {
            if (!_active)
                return;
            if (npc is not GameBot bot)
            {
                _active = false;
                return;
            }
            string line = End(elapsedMs, Limit, () =>
                $"turn={turn} bot=\"{bot.Name}\" level={bot.Level} zone={bot.CurrentZone?.ID} region={bot.CurrentRegionID} pos={bot.X},{bot.Y},{bot.Z} activity=\"{bot.PersistentRecord?.Activity}\"");
            if (line != null)
                Log.Warn(line);
        }
    }
}
