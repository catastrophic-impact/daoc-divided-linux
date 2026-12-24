using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using DOL.Logging;

namespace DOL.GS
{
    /// <summary>
    /// Measurement probe for path queries (daoc-divided-linux addition, B3 diagnosis). Off unless the environment variable
    /// DAOC_PATHPROBE=1 is set; then LocalPathfindingMgr.GetPathStraight reports each call here and a PATHPROBE line is
    /// logged every 30 seconds: calls, time and tiles loaded by straight-line distance bucket, and how many goals repeat.
    /// </summary>
    public static class PathProbe
    {
        public static readonly bool Enabled = Environment.GetEnvironmentVariable("DAOC_PATHPROBE") == "1";
        private static Logger _log;
        private static Logger Log => _log ??= LoggerManager.Create(typeof(PathProbe));
        private static readonly object Gate = new();
        private static readonly string[] Names = { "<1500", "1500-6000", ">6000" };
        private static readonly long[] Calls = new long[3], Fails = new long[3], Tiles = new long[3];
        private static readonly double[] QueryMs = new double[3], RentMs = new double[3], MaxMs = new double[3];
        private static readonly Dictionary<(ushort, int, int), int> Goals = new();
        private static readonly Dictionary<string, (int Calls, double Ms)> Callers = new();
        // Every 50th query of any length, by caller: who makes the many short ones.
        private static readonly Dictionary<string, (int Calls, double Ms)> Sampled = new();
        private static long _count, _partials, _partialTicks;
        private static long _next = Environment.TickCount64 + 30_000;

        private static string Stack(int depth) => string.Join("<", new StackTrace(2, false).GetFrames().Take(depth)
            .Select(f => { var m = f.GetMethod(); return (m?.DeclaringType?.Name ?? "?") + "." + (m?.Name ?? "?"); }));

        public static void Record(ushort zoneId, Vector3 start, Vector3 end, long rentTicks, long queryTicks, long tilesLoaded, bool failed, bool partial)
        {
            if (partial)
            {
                System.Threading.Interlocked.Increment(ref _partials);
                System.Threading.Interlocked.Add(ref _partialTicks, queryTicks);
            }
            string sample = System.Threading.Interlocked.Increment(ref _count) % 50 == 0 ? Stack(7) : null;
            float dx = end.X - start.X, dy = end.Y - start.Y;
            double dist = Math.Sqrt(dx * dx + dy * dy);
            int b = dist < 1500 ? 0 : dist < 6000 ? 1 : 2;
            double q = queryTicks * 1000.0 / Stopwatch.Frequency, r = rentTicks * 1000.0 / Stopwatch.Frequency;
            string who = null;
            if (b == 2)
                who = Stack(4);
            lock (Gate)
            {
                if (who != null)
                {
                    var cur = Callers.GetValueOrDefault(who);
                    Callers[who] = (cur.Calls + 1, cur.Ms + q);
                }
                if (sample != null)
                {
                    var seen = Sampled.GetValueOrDefault(sample);
                    Sampled[sample] = (seen.Calls + 1, seen.Ms + q);
                }
                Calls[b]++;
                if (failed) Fails[b]++;
                Tiles[b] += Math.Max(0, tilesLoaded);
                QueryMs[b] += q;
                RentMs[b] += r;
                if (q > MaxMs[b]) MaxMs[b] = q;
                var key = (zoneId, (int)end.X >> 9, (int)end.Y >> 9);
                Goals[key] = Goals.GetValueOrDefault(key) + 1;
                long now = Environment.TickCount64;
                if (now < _next) return;
                _next = now + 30_000;
                long total = Calls.Sum();
                int top = Goals.Values.OrderByDescending(v => v).Take(10).Sum();
                var parts = Enumerable.Range(0, 3).Select(i =>
                    $"[{Names[i]} calls={Calls[i]} fail={Fails[i]} queryMs={QueryMs[i]:F0} rentMs={RentMs[i]:F0} maxMs={MaxMs[i]:F0} tilesLoaded={Tiles[i]}]");
                Log.Info($"PATHPROBE roadLegCache hit={RoadLegCache.Hits} miss={RoadLegCache.Misses} size={RoadLegCache.Count} walksByNetwork={AutonomousTravelNetwork.WalksByNetwork} walksByRoads={AutonomousTravelNetwork.WalksByRoads}"); Log.Info($"PATHPROBE total={total} distinctGoals={Goals.Count} top10goalsShare={(total == 0 ? 0 : 100 * top / total)}% {string.Join(" ", parts)}");
                Array.Clear(Calls); Array.Clear(Fails); Array.Clear(Tiles); Array.Clear(QueryMs); Array.Clear(RentMs); Array.Clear(MaxMs);
                var top3 = string.Join(" | ", Callers.OrderByDescending(c => c.Value.Ms).Take(4).Select(c => $"{c.Key} n={c.Value.Calls} ms={c.Value.Ms:F0}"));
                if (top3.Length > 0) Log.Info($"PATHPROBE long callers: {top3}");
                foreach (var c in Sampled.OrderByDescending(c => c.Value.Calls).Take(5))
                    Log.Info($"PATHPROBE sampled caller n={c.Value.Calls} ms={c.Value.Ms:F0} {c.Key}");
                Log.Info($"PATHPROBE partial={System.Threading.Interlocked.Exchange(ref _partials, 0)} partialMs={System.Threading.Interlocked.Exchange(ref _partialTicks, 0) * 1000.0 / Stopwatch.Frequency:F0}");
                Sampled.Clear();
                Callers.Clear();
                Goals.Clear();
            }
        }
    }
}
