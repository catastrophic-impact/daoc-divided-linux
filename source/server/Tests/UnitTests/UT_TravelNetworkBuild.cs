using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Tool: draws the bot travel network of each zone on the real meshes. Arterials join the stops
    /// (teleporters, stables, ride ends, zone crossings, keeps); local streets join every camp to the
    /// nearest drawn path. Every path is cut down to as few straight segments as the mesh allows.
    /// Env: OFFLINE_DAOC_NAV_ROOT (folder with navmesh/ and lib/Detour.so), OFFLINE_DAOC_STOPS_IN
    /// (tools/travel_net/travelstops.py output), OFFLINE_DAOC_NETWORK_OUT.
    /// </summary>
    [TestFixture, Explicit("Travel network build tool"), NonParallelizable]
    public class UT_TravelNetworkBuild
    {
        /// <summary>Each stop gets an arterial to this many of its nearest stops, so there are alternative ways.</summary>
        private const int ArterialNeighbours = 3;
        private const int StreetTries = 6;
        private const float Arrived = 96f;
        /// <summary>Long segments get a waypoint about this often, so a bot can join the line near where it stands.</summary>
        private const float WaypointSpacing = 2000f;
        /// <summary>Waypoints this close with a clear straight line get a shortcut when the network way is much longer.</summary>
        private const float ShortcutRange = 5000f;
        private const float ShortcutWorthIt = 1.25f;
        /// <summary>Waypoints this close but this far apart on the network get a drawn walk around whatever is between.</summary>
        private const float DetourRange = 7000f;
        private const float DetourTooLong = 1.6f;

        [Test]
        public void BuildTravelNetwork()
        {
            string root = Environment.GetEnvironmentVariable("OFFLINE_DAOC_NAV_ROOT");
            string input = Environment.GetEnvironmentVariable("OFFLINE_DAOC_STOPS_IN");
            string output = Environment.GetEnvironmentVariable("OFFLINE_DAOC_NETWORK_OUT");
            Assume.That(root != null && input != null && output != null);
            string previous = Environment.CurrentDirectory;
            Environment.CurrentDirectory = root;
            var nav = PathfindingProvider.LocalPathfindingMgr;
            using JsonDocument document = JsonDocument.Parse(File.ReadAllText(input));
            var zonesOut = new Dictionary<string, object>();
            try
            {
                foreach (JsonProperty entry in document.RootElement.GetProperty("zones").EnumerateObject())
                {
                    JsonElement data = entry.Value;
                    ushort id = ushort.Parse(entry.Name);
                    var zone = new Zone(null, id, $"zone{id}", data.GetProperty("x").GetInt32(), data.GetProperty("y").GetInt32(),
                        data.GetProperty("w").GetInt32(), data.GetProperty("h").GetInt32(), id, false, 0, false, 0, 0, 0, 0, 0);
                    LocalPathfindingMgr.LoadNavMesh(zone);
                    try { zonesOut[entry.Name] = Build(nav, zone, data.GetProperty("stops")); }
                    finally { LocalPathfindingMgr.UnloadNavMesh(zone); }
                }
            }
            finally { Environment.CurrentDirectory = previous; }
            File.WriteAllText(output, JsonSerializer.Serialize(new
            {
                version = 1,
                rides = document.RootElement.GetProperty("rides"),
                zones = zonesOut
            }));
        }

        private sealed record Stop(string Kind, string Name, Vector3 At);

        private static object Build(IPathfindingMgr nav, Zone zone, JsonElement stopData)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var hubs = new List<Stop>();
            var camps = new List<Stop>();
            var unconnected = new List<Stop>();
            foreach (JsonElement s in stopData.EnumerateArray())
            {
                var raw = new Vector3(s.GetProperty("x").GetInt32(), s.GetProperty("y").GetInt32(), s.GetProperty("z").GetInt32());
                var stop = new Stop(s.GetProperty("kind").GetString(), s.GetProperty("name").GetString(), raw);
                Vector3? floor = nav.GetClosestPoint(zone, raw, 256, 256, 512, nav.DefaultFilters);
                if (floor == null) { unconnected.Add(stop); continue; }
                stop = stop with { At = floor.Value };
                (stop.Kind == "camp" ? camps : hubs).Add(stop);
            }

            // Arterials: the shortest links first, so long ones are only drawn where they add a way.
            var paths = new List<(int From, int To, bool Arterial, Vector3[] Points)>();
            var group = Enumerable.Range(0, hubs.Count).ToArray();
            int Find(int i) => group[i] == i ? i : group[i] = Find(group[i]);
            var tried = new HashSet<(int, int)>();
            var links = new int[hubs.Count];
            var candidates = from a in Enumerable.Range(0, hubs.Count)
                             from b in Enumerable.Range(a + 1, hubs.Count - a - 1)
                             orderby Vector3.DistanceSquared(hubs[a].At, hubs[b].At)
                             select (a, b);
            var neighbours = Enumerable.Range(0, hubs.Count).Select(a => Enumerable.Range(0, hubs.Count).Where(b => b != a)
                .OrderBy(b => Vector3.DistanceSquared(hubs[a].At, hubs[b].At)).Take(ArterialNeighbours).ToHashSet()).ToArray();
            foreach (var (a, b) in candidates.ToList())
            {
                bool near = neighbours[a].Contains(b) || neighbours[b].Contains(a);
                if (!near && Find(a) == Find(b)) continue;
                Vector3[] path = Draw(nav, zone, hubs[a].At, hubs[b].At);
                if (path == null) continue;
                paths.Add((a, b, true, path));
                links[a]++; links[b]++;
                group[Find(a)] = Find(b);
            }

            // Local streets: nearest camps first; a street's points can carry the next one.
            var nodes = paths.SelectMany(p => p.Points).Concat(hubs.Select(h => h.At)).Distinct().ToList();
            var pending = camps.OrderBy(c => nodes.Count == 0 ? 0 : nodes.Min(n => Vector3.DistanceSquared(n, c.At))).ToList();
            var connected = new List<Stop>();
            foreach (Stop camp in pending)
            {
                Vector3[] street = null;
                foreach (Vector3 from in nodes.OrderBy(n => Vector3.DistanceSquared(n, camp.At)).Take(StreetTries))
                    if ((street = Draw(nav, zone, from, camp.At)) != null) break;
                if (street == null) { unconnected.Add(camp); continue; }
                paths.Add((-1, hubs.Count + connected.Count, false, street));
                connected.Add(camp);
                nodes.AddRange(street.Skip(1));
            }

            int shortcuts = AddShortcuts(nav, zone, paths);

            int pieces = Enumerable.Range(0, hubs.Count).Select(Find).Distinct().Count();
            int segments = paths.Sum(p => p.Points.Length - 1);
            double length = paths.Sum(p => Enumerable.Range(1, p.Points.Length - 1)
                .Sum(i => (double)Vector3.Distance(p.Points[i - 1], p.Points[i])));
            TestContext.Progress.WriteLine($"zone {zone.ID}: {hubs.Count} stops in {pieces} connected group(s), " +
                $"{paths.Count(p => p.Arterial)} arterials, {connected.Count}/{camps.Count} camps on a street, " +
                $"{segments} straight segments, average {length / Math.Max(1, segments):F0} units, " +
                $"{unconnected.Count} unconnected, {shortcuts} shortcuts, {watch.Elapsed.TotalSeconds:F0}s");
            foreach (var isolated in Enumerable.Range(0, hubs.Count).GroupBy(Find).OrderByDescending(g => g.Count()).Skip(1))
                TestContext.Progress.WriteLine($"  cut off: {string.Join(", ", isolated.Select(i => $"{hubs[i].Kind} {hubs[i].Name}"))}");

            static int[] Point(Vector3 v) => new[] { (int)MathF.Round(v.X), (int)MathF.Round(v.Y), (int)MathF.Round(v.Z) };
            return new
            {
                stops = hubs.Concat(connected).Select(s => new { kind = s.Kind, name = s.Name, at = Point(s.At) }),
                paths = paths.Select(p => new { from = p.From, to = p.To, arterial = p.Arterial, points = p.Points.Select(Point) }),
                unconnected = unconnected.Select(s => new { kind = s.Kind, name = s.Name, at = Point(s.At) })
            };
        }

        /// <summary>Streets alone form a tree; shortcuts give short ways between branches, and alternative ways.</summary>
        private static int AddShortcuts(IPathfindingMgr nav, Zone zone, List<(int From, int To, bool Arterial, Vector3[] Points)> paths)
        {
            var next = new Dictionary<Vector3, HashSet<Vector3>>();
            void Join(Vector3 a, Vector3 b)
            {
                if (!next.TryGetValue(a, out var from)) next[a] = from = new();
                if (!next.TryGetValue(b, out var to)) next[b] = to = new();
                from.Add(b); to.Add(a);
            }
            foreach (var path in paths)
                for (int i = 1; i < path.Points.Length; i++) Join(path.Points[i - 1], path.Points[i]);

            bool Within(Vector3 start, Vector3 goal, float limit)
            {
                var best = new Dictionary<Vector3, float> { [start] = 0 };
                var open = new PriorityQueue<Vector3, float>();
                open.Enqueue(start, 0);
                while (open.TryDequeue(out Vector3 here, out float cost))
                {
                    if (here == goal) return true;
                    if (cost > best[here]) continue;
                    foreach (Vector3 to in next[here])
                    {
                        float walked = cost + Vector3.Distance(here, to);
                        if (walked > limit || best.TryGetValue(to, out float known) && known <= walked) continue;
                        best[to] = walked;
                        open.Enqueue(to, walked);
                    }
                }
                return false;
            }

            var nodes = next.Keys.ToArray();
            var pairs = from a in Enumerable.Range(0, nodes.Length)
                        from b in Enumerable.Range(a + 1, nodes.Length - a - 1)
                        let chord = Vector3.Distance(nodes[a], nodes[b])
                        where chord <= ShortcutRange
                        orderby chord
                        select (a, b, chord);
            int added = 0;
            foreach (var (a, b, chord) in pairs.ToList())
            {
                if (Within(nodes[a], nodes[b], chord * ShortcutWorthIt) ||
                    !nav.HasLineOfSight(zone, nodes[a], nodes[b], nav.DefaultFilters) ||
                    !nav.HasLineOfSight(zone, nodes[b], nodes[a], nav.DefaultFilters))
                    continue;
                Vector3[] line = Space(nav, zone, new[] { nodes[a], nodes[b] });
                paths.Add((-1, -1, false, line));
                for (int i = 1; i < line.Length; i++) Join(line[i - 1], line[i]);
                added++;
            }

            // Around hills, water and walls: no straight line, so draw the real walk. Same walkable area only
            // (a search between two mesh islands reads the whole island before it gives up).
            var area = nodes.Select(n => AutonomousZoneRoads.AreaAt(zone, n)).ToArray();
            foreach (var (a, b, chord) in pairs.Concat(from a in Enumerable.Range(0, nodes.Length)
                         from b in Enumerable.Range(a + 1, nodes.Length - a - 1)
                         let chord = Vector3.Distance(nodes[a], nodes[b])
                         where chord > ShortcutRange && chord <= DetourRange
                         orderby chord
                         select (a, b, chord)).ToList())
            {
                if (chord < WaypointSpacing || area[a] != area[b] || Within(nodes[a], nodes[b], chord * DetourTooLong)) continue;
                var walk = Walk(nav, zone, nodes[a], nodes[b]);
                if (walk == null) continue;
                float length = Enumerable.Range(1, walk.Count - 1).Sum(i => Vector3.Distance(walk[i - 1], walk[i]));
                if (length > chord * DetourTooLong || Within(nodes[a], nodes[b], length * ShortcutWorthIt)) continue;
                Vector3[] line = Space(nav, zone, Straighten(nav, zone, walk));
                paths.Add((-1, -1, false, line));
                for (int i = 1; i < line.Length; i++) Join(line[i - 1], line[i]);
                added++;
            }
            return added;
        }

        /// <summary>The walk from start to end as straight segments, or null when the mesh does not join them.</summary>
        private static Vector3[] Draw(IPathfindingMgr nav, Zone zone, Vector3 start, Vector3 end)
        {
            var points = Walk(nav, zone, start, end);
            if (points == null && AutonomousZoneRoads.TryRoute(nav, zone, start, end, out Vector3[] via))
            {
                // Detour gave up on the long search: draw it leg by leg along the proven zone roads.
                points = new List<Vector3> { start };
                Vector3 from = start;
                foreach (Vector3 to in via.Append(end))
                {
                    var leg = Walk(nav, zone, from, to);
                    if (leg == null) return null;
                    points.AddRange(leg.Skip(1));
                    from = to;
                }
            }
            return points == null ? null : Space(nav, zone, Straighten(nav, zone, points));
        }

        private static Vector3[] Space(IPathfindingMgr nav, Zone zone, Vector3[] points)
        {
            var result = new List<Vector3> { points[0] };
            for (int i = 1; i < points.Length; i++)
            {
                int pieces = (int)MathF.Ceiling(Vector3.Distance(points[i - 1], points[i]) / WaypointSpacing);
                for (int piece = 1; piece < pieces; piece++)
                    if (nav.GetClosestPoint(zone, Vector3.Lerp(points[i - 1], points[i], piece / (float)pieces),
                            64, 64, 1024, nav.DefaultFilters) is { } floor)
                        result.Add(floor);
                result.Add(points[i]);
            }
            return result.ToArray();
        }

        private static List<Vector3> Walk(IPathfindingMgr nav, Zone zone, Vector3 start, Vector3 end)
        {
            var nodes = new WrappedPathfindingNode[512];
            var points = new List<Vector3> { start };
            for (int segment = 0; segment < 16; segment++)
            {
                Vector3 here = points[^1];
                PathfindingResult result = nav.GetPathStraight(zone, here, end, nav.DefaultFilters, nodes);
                if (result.NodeCount < 1 || result.NodeCount > nodes.Length) return null;
                for (int i = 0; i < result.NodeCount; i++)
                    if (Vector3.DistanceSquared(points[^1], nodes[i].Position) > 1) points.Add(nodes[i].Position);
                if (Vector3.Distance(points[^1], end) <= Arrived) return points;
                if (Vector3.Distance(points[^1], here) < 64) return null;
            }
            return null;
        }

        /// <summary>Drops every corner the mesh lets a walker cut straight past.</summary>
        private static Vector3[] Straighten(IPathfindingMgr nav, Zone zone, List<Vector3> points)
        {
            var result = new List<Vector3> { points[0] };
            for (int i = 0; i < points.Count - 1;)
            {
                int next = points.Count - 1;
                while (next > i + 1 && !nav.HasLineOfSight(zone, points[i], points[next], nav.DefaultFilters)) next--;
                result.Add(points[next]);
                i = next;
            }
            return result.ToArray();
        }
    }
}
