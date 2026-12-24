using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using DOL.Logging;

namespace DOL.GS
{
    /// <summary>
    /// Walks for sleeping bots (daoc-divided-linux addition): the travel network of all zones of a region joined into
    /// one graph, followed by distance = speed x time. Nothing touches the navmesh, so no tiles are loaded for a bot nobody sees.
    /// Where there is no network (or the bot is far from it) the walk is a straight line, as before.
    /// </summary>
    public static class BotSimRoute
    {
        private const float SeamDistance = 1_500, SeamHeight = 600;
        private const int Ends = 4;
        private const int RoamSeconds = 300;
        public static long Planned, ByNetwork; // walks planned, for the SIM_ summary

        public sealed class Trip
        {
            private readonly ushort _region;
            private readonly double _goalX, _goalY;
            private readonly Vector3[] _path;
            private int _next;

            public Trip(ushort region, Vector3[] path)
            {
                _region = region;
                _path = path;
                _goalX = path[^1].X;
                _goalY = path[^1].Y;
            }

            public bool Leads(ushort region, double x, double y) =>
                region == _region && Math.Abs(x - _goalX) < 64 && Math.Abs(y - _goalY) < 64;

            /// <summary>Moves a position along the waypoints by a distance. Returns the distance still to walk.</summary>
            public double Walk(ref double x, ref double y, ref double z, double distance)
            {
                while (_next < _path.Length)
                {
                    Vector3 to = _path[_next];
                    double dx = to.X - x, dy = to.Y - y, length = Math.Sqrt(dx * dx + dy * dy);
                    if (length > distance)
                    {
                        double part = Math.Max(0, distance) / length;
                        x += dx * part;
                        y += dy * part;
                        z += (to.Z - z) * part;
                        double left = length - distance;
                        for (int i = _next + 1; i < _path.Length; i++)
                            left += Vector2.Distance(new(_path[i - 1].X, _path[i - 1].Y), new(_path[i].X, _path[i].Y));
                        return left;
                    }
                    distance -= length;
                    (x, y, z) = (to.X, to.Y, to.Z);
                    _next++;
                }
                return 0;
            }
        }

        private static readonly ConcurrentDictionary<ushort, Lazy<AutonomousTravelNetwork.Graph>> Regions = new();

        private static AutonomousTravelNetwork.Graph Region(ushort region) => Regions.GetOrAdd(region, id => new(() =>
        {
            var zones = AutonomousTravelNetwork.Zones.Where(zone => WorldMgr.GetZone(zone.Key)?.ZoneRegion?.ID == id)
                .OrderBy(zone => zone.Key).Select(zone => zone.Value).ToList();
            var graph = zones.Count == 0 ? null : AutonomousTravelNetwork.Graph.Join(zones, SeamDistance, SeamHeight);
            LoggerManager.Create(typeof(BotSimRoute)).Info($"SIM_ network region={id} zones={zones.Count} waypoints={graph?.Points.Length ?? 0}");
            return graph;
        })).Value;

        /// <summary>The walk from a position to a goal in one region. A goal without a height (NaN) takes the network's.</summary>
        public static Trip Plan(ushort region, Vector3 start, double x, double y, double z, int variant)
        {
            Vector3[] path = Route(Region(region), start, x, y, z, variant);
            System.Threading.Interlocked.Increment(ref Planned);
            if (path.Length > 1) System.Threading.Interlocked.Increment(ref ByNetwork);
            return new(region, path);
        }

        /// <summary>The waypoints of a walk, ending at the goal. Pure.</summary>
        public static Vector3[] Route(AutonomousTravelNetwork.Graph graph, Vector3 start, double x, double y, double z, int variant)
        {
            if (double.IsNaN(z))
            {
                z = start.Z;
                double nearest = double.MaxValue;
                if (graph != null)
                    foreach (Vector3 point in graph.Points)
                    {
                        double d = (point.X - x) * (point.X - x) + (point.Y - y) * (point.Y - y);
                        if (d < nearest) (nearest, z) = (d, point.Z);
                    }
            }
            var end = new Vector3((float)x, (float)y, (float)z);
            if (graph == null)
                return new[] { end };
            List<int> entries = graph.Nearby(start).Take(Ends).ToList(), exits = graph.Nearby(end).Take(Ends).ToList();
            Vector3[] via = entries.Count == 0 || exits.Count == 0 ? null : graph.Solve(start, entries, end, exits, variant, false);
            // A short hop that the network would turn into a longer walk is just walked.
            if (via == null || Vector3.Distance(start, end) <= Vector3.Distance(start, via[0]))
                return new[] { end };
            return via.Append(end).ToArray();
        }

        /// <summary>Where a roaming sleeper heads for now: a place on the region's network, a new one every few minutes. Pure choice.</summary>
        public static bool TryGetRoamSpot(ushort region, long botId, long seconds, out Vector3 spot)
        {
            AutonomousTravelNetwork.Graph graph = Region(region);
            spot = default;
            if (graph == null || graph.Points.Length == 0)
                return false;
            spot = graph.Points[RoamIndex(botId, seconds, graph.Points.Length)];
            return true;
        }

        public static int RoamIndex(long botId, long seconds, int count)
        {
            // Each bot changes at its own moment, so a whole realm does not turn around at once.
            ulong period = (ulong)(seconds + botId % RoamSeconds) / RoamSeconds;
            ulong seed = unchecked((ulong)botId * 11400714819323198485UL ^ period * 14029467366897019727UL);
            return (int)((seed >> 24) % (ulong)count);
        }
    }
}
