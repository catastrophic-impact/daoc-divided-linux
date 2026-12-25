using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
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
        private const int StartSpread = 3000;
        private const float Arrived = 96f;
        /// <summary>A camp this close to a waypoint that walks to it and back needs no street of its own.</summary>
        private const float CampCovered = 2500f;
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

        /// <summary>A camp no walk ends at is moved to where one does end, when that is this close.</summary>
        private const float CampMoveLimit = 700f;
        private const int RepairTries = 24;

        /// <summary>
        /// Repairs a built network in place for the audit's unreached camps (OFFLINE_DAOC_UNREACHED): draws a path from a
        /// reached piece; else moves the camp to the end of the nearest walk, if a monster of the camp
        /// (OFFLINE_DAOC_MOBS, from travel_net/campmobs.py) can be walked to or seen from there; else drops it ("campFixes").
        /// </summary>
        [Test]
        public void RepairTravelNetwork()
        {
            string root = Environment.GetEnvironmentVariable("OFFLINE_DAOC_NAV_ROOT");
            string list = Environment.GetEnvironmentVariable("OFFLINE_DAOC_UNREACHED");
            string file = Environment.GetEnvironmentVariable("OFFLINE_DAOC_NETWORK_OUT");
            string mobFile = Environment.GetEnvironmentVariable("OFFLINE_DAOC_MOBS");
            Assume.That(root != null && list != null && file != null && mobFile != null);
            var mobs = File.ReadLines(mobFile).Select(l => l.Split('\t')).ToLookup(
                f => (f[0], float.Parse(f[1]), float.Parse(f[2]), float.Parse(f[3])),
                f => new Vector3(float.Parse(f[4]), float.Parse(f[5]), float.Parse(f[6])));
            string previous = Environment.CurrentDirectory;
            Environment.CurrentDirectory = root;
            NavmeshProperties.NAVMESH_TILE_STREAMING = false;
            var nav = PathfindingProvider.LocalPathfindingMgr;
            var network = JsonNode.Parse(File.ReadAllText(file));
            var fixes = network["campFixes"]?.AsObject() ?? new JsonObject();
            network["campFixes"] = fixes;
            static Vector3 V(JsonNode a) => new((float)a[0], (float)a[1], (float)a[2]);
            static JsonArray Point(Vector3 v) => new((int)MathF.Round(v.X), (int)MathF.Round(v.Y), (int)MathF.Round(v.Z));
            try
            {
                foreach (var group in File.ReadLines(list).Select(l => l.Split('\t')).GroupBy(f => f[0]))
                {
                    ushort id = ushort.Parse(group.Key);
                    var zone = new Zone(null, id, $"zone{id}", 0, 0, 65536, 65536, id, false, 0, false, 0, 0, 0, 0, 0);
                    var data = network["zones"][group.Key];
                    var camps = group.Select(f => new Vector3(float.Parse(f[1]), float.Parse(f[2]), float.Parse(f[3]))).ToList();

                    // Start from pieces that hold a stop or a camp a bot gets to, never one holding an unreached camp.
                    var next = new Dictionary<Vector3, List<Vector3>>();
                    foreach (var path in data["paths"].AsArray())
                    {
                        var points = path["points"].AsArray().Select(V).ToArray();
                        for (int i = 0; i < points.Length; i++)
                        {
                            if (!next.ContainsKey(points[i])) next[points[i]] = new();
                            if (i == 0) continue;
                            next[points[i]].Add(points[i - 1]);
                            next[points[i - 1]].Add(points[i]);
                        }
                    }
                    var places = data["stops"].AsArray().Where(s => (string)s["kind"] is "porter" or "arrival" or "entrance").Select(s => V(s["at"]))
                        .Where(at => camps.All(c => Vector3.DistanceSquared(c, at) > 200 * 200)).ToList();
                    // Only a camp the audit found on a cut-off piece marks that piece; one it merely cannot walk to says nothing.
                    var cutOff = group.Where(f => f[4].Contains("piece")).Select(f => camps[group.ToList().IndexOf(f)]).ToList();
                    var bad = cutOff.SelectMany(c => next.Keys.Where(n => Vector3.DistanceSquared(n, c) <= 100 * 100)).ToList();
                    var seen = new HashSet<Vector3>(bad);
                    var cut = new Queue<Vector3>(bad);
                    while (cut.TryDequeue(out var at))
                        foreach (var other in next[at])
                            if (seen.Add(other)) cut.Enqueue(other);
                    var reached = new HashSet<Vector3>();
                    var open = new Queue<Vector3>(next.Keys.Where(n => !seen.Contains(n) &&
                        places.Any(p => Vector3.DistanceSquared(n, p) <= 1000 * 1000)));
                    while (open.TryDequeue(out var at))
                        if (reached.Add(at))
                            foreach (var other in next[at]) open.Enqueue(other);

                    // No stop near any piece (keeps, dungeon mouths far off): every piece not cut off will do.
                    if (reached.Count == 0) reached.UnionWith(next.Keys.Where(n => !seen.Contains(n)));

                    LocalPathfindingMgr.LoadNavMesh(zone);
                    try
                    {
                        var zoneFixes = fixes[group.Key]?.AsArray() ?? new JsonArray();
                        foreach (Vector3 camp in camps)
                        {
                            // The nearest reached waypoints, and the ones by the stops (the nearest can all be behind a wall).
                            var froms = reached.OrderBy(n => Vector3.DistanceSquared(n, camp)).Take(RepairTries)
                                .Concat(places.OrderBy(p => Vector3.DistanceSquared(p, camp)).Take(8)
                                    .SelectMany(p => reached.OrderBy(n => Vector3.DistanceSquared(n, p)).Take(1)))
                                // and the nearest of each further square of ground, as the builder's streets start.
                                .Concat(reached.OrderBy(n => Vector3.DistanceSquared(n, camp)).Skip(RepairTries)
                                    .GroupBy(n => ((int)n.X / StartSpread, (int)n.Y / StartSpread)).Select(g => g.First()).Take(RepairTries))
                                .Distinct().ToList();
                            bool Add(Vector3 from, Vector3 to)
                            {
                                Vector3[] street = Draw(nav, zone, from, to);
                                if (street == null) return false;
                                var made = new List<(int From, int To, bool Arterial, Vector3[] Points)> { (-1, -1, false, street) };
                                Verify(nav, zone, made);
                                if (made.Count != 1 || made[0].Points[0] != from || made[0].Points[^1] != to) return false;
                                data["paths"].AsArray().Add(new JsonObject
                                {
                                    ["from"] = -1, ["to"] = -1, ["arterial"] = false,
                                    ["points"] = new JsonArray(made[0].Points.Select(p => (JsonNode)Point(p)).ToArray())
                                });
                                foreach (Vector3 p in made[0].Points) reached.Add(new Vector3(MathF.Round(p.X), MathF.Round(p.Y), MathF.Round(p.Z)));
                                return true;
                            }

                            string did = null;
                            if (froms.Any(from => Add(from, camp))) did = "path added";
                            else
                            {
                                Vector3? end = froms.Select(from => End(nav, zone, from, camp))
                                    .Where(e => Vector3.Distance(e, camp) <= CampMoveLimit)
                                    .OrderBy(e => Vector3.DistanceSquared(e, camp)).Select(e => (Vector3?)e).FirstOrDefault();
                                bool Fights(Vector3 spot) => mobs[(group.Key, camp.X, camp.Y, camp.Z)].Any(mob =>
                                {
                                    Vector3 floor = nav.GetClosestPoint(zone, mob, 128, 128, 256, nav.DefaultFilters) ?? mob;
                                    return Vector3.Distance(floor, mob) < 200 && AutonomousZoneItinerary.HasDirectCorridor(nav, zone, spot, floor) ||
                                           nav.HasLineOfSight(zone, spot, floor, nav.DefaultFilters);
                                });
                                if (end is Vector3 near && Fights(near) && froms.Any(from => Add(from, near)))
                                {
                                    zoneFixes.Add(new JsonObject { ["at"] = Point(camp), ["to"] = Point(near) });
                                    did = $"moved {Vector3.Distance(near, camp):F0}";
                                }
                                else
                                {
                                    zoneFixes.Add(new JsonObject { ["at"] = Point(camp), ["to"] = null });
                                    did = "dropped";
                                }
                            }
                            TestContext.Progress.WriteLine(FormattableString.Invariant($"REPAIR {id} {camp.X:F0} {camp.Y:F0} {camp.Z:F0} {did}"));
                        }
                        if (zoneFixes.Count > 0 && zoneFixes.Parent == null) fixes[group.Key] = zoneFixes;
                    }
                    finally { LocalPathfindingMgr.UnloadNavMesh(zone); }
                }
            }
            finally { Environment.CurrentDirectory = previous; }
            File.WriteAllText(file, network.ToJsonString());
        }

        /// <summary>Where a walk towards a point gets to.</summary>
        private static Vector3 End(IPathfindingMgr nav, Zone zone, Vector3 start, Vector3 end)
        {
            var nodes = new WrappedPathfindingNode[512];
            Vector3 here = start;
            for (int segment = 0; segment < 16; segment++)
            {
                PathfindingResult result = nav.GetPathStraight(zone, here, end, nav.DefaultFilters, nodes);
                if (result.NodeCount < 1 || result.NodeCount > nodes.Length) break;
                Vector3 last = nodes[result.NodeCount - 1].Position;
                if (Vector3.Distance(last, here) < 64) break;
                here = last;
            }
            return here;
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
            int covered = 0;
            bool Covered(Stop camp) => nodes.Where(n => Vector3.DistanceSquared(n, camp.At) <= CampCovered * CampCovered)
                .OrderBy(n => Vector3.DistanceSquared(n, camp.At)).Take(4)
                .Any(n => AutonomousZoneItinerary.HasDirectCorridor(nav, zone, n, camp.At) &&
                          AutonomousZoneItinerary.HasDirectCorridor(nav, zone, camp.At, n));

            // Where a street may start: the nearest waypoints, then (the nearest can all be on a ledge or behind a wall)
            // the nearest of each further square of ground, then the nearest stops. Same walkable area first.
            IEnumerable<Vector3> Starts(Stop camp)
            {
                var sorted = nodes.OrderBy(n => Vector3.DistanceSquared(n, camp.At)).ToList();
                var spread = sorted.Skip(StreetTries)
                    .GroupBy(n => ((int)n.X / StartSpread, (int)n.Y / StartSpread)).Select(g => g.First()).Take(StreetTries);
                var area = AutonomousZoneRoads.AreaAt(zone, camp.At);
                return sorted.Take(StreetTries).Concat(spread)
                    .Concat(hubs.Select(h => h.At).OrderBy(h => Vector3.DistanceSquared(h, camp.At)).Take(4)).Distinct()
                    .OrderBy(n => AutonomousZoneRoads.AreaAt(zone, n) == area ? 0 : 1);
            }

            // Two rounds: a camp that could not be reached may be once later streets have grown towards it.
            for (int round = 0; round < 2; round++)
            {
                var failed = new List<Stop>();
                foreach (Stop camp in pending)
                {
                    // A dungeon may have no stop at all: its first camp starts the network.
                    if (nodes.Count == 0) { nodes.Add(camp.At); continue; }
                    if (Covered(camp)) { covered++; continue; }
                    Vector3[] street = null;
                    foreach (Vector3 from in Starts(camp))
                        if ((street = Draw(nav, zone, from, camp.At)) != null) break;
                    if (street == null) { failed.Add(camp); continue; }
                    paths.Add((-1, hubs.Count + connected.Count, false, street));
                    connected.Add(camp);
                    nodes.AddRange(street.Skip(1));
                }
                pending = failed;
            }
            unconnected.AddRange(pending);

            int shortcuts = AddShortcuts(nav, zone, paths);

            var (redrawn, removed) = Verify(nav, zone, paths);

            int pieces = Enumerable.Range(0, hubs.Count).Select(Find).Distinct().Count();
            int segments = paths.Sum(p => p.Points.Length - 1);
            double length = paths.Sum(p => Enumerable.Range(1, p.Points.Length - 1)
                .Sum(i => (double)Vector3.Distance(p.Points[i - 1], p.Points[i])));
            TestContext.Progress.WriteLine($"zone {zone.ID}: {hubs.Count} stops in {pieces} connected group(s), " +
                $"{paths.Count(p => p.Arterial)} arterials, {connected.Count}/{camps.Count} camps on a street, {covered} already covered, " +
                $"{segments} straight segments, average {length / Math.Max(1, segments):F0} units, " +
                $"{unconnected.Count} unconnected, {redrawn} stretches redrawn, {removed} removed, {shortcuts} shortcuts, {watch.Elapsed.TotalSeconds:F0}s");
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

        /// <summary>A stretch a bot can walk both ways, without going a long way round.</summary>
        private static bool Sound(IPathfindingMgr nav, Zone zone, Vector3 a, Vector3 b)
        {
            float limit = Vector3.Distance(a, b) * 1.5f + 500;
            return AutonomousZoneItinerary.CorridorLength(nav, zone, a, b) <= limit &&
                   AutonomousZoneItinerary.CorridorLength(nav, zone, b, a) <= limit; // NaN (no way) is never <=
        }

        /// <summary>
        /// Checks every stretch of the finished network. A bad one (a corner was cut past something, or a point added on a
        /// long line landed on other ground) is redrawn along the real walk; what still fails is left out.
        /// </summary>
        private static (int Redrawn, int Removed) Verify(IPathfindingMgr nav, Zone zone,
            List<(int From, int To, bool Arterial, Vector3[] Points)> paths)
        {
            int redrawn = 0, removed = 0;
            var result = new List<(int From, int To, bool Arterial, Vector3[] Points)>();
            foreach (var path in paths)
            {
                var run = new List<Vector3> { path.Points[0] };
                void End()
                {
                    if (run.Count > 1) result.Add((path.From, path.To, path.Arterial, run.ToArray()));
                    run = new List<Vector3>();
                }
                for (int i = 1; i < path.Points.Length; i++)
                {
                    Vector3 a = path.Points[i - 1], b = path.Points[i];
                    if (a == b || Sound(nav, zone, a, b)) { run.Add(b); continue; }
                    List<Vector3> walk = Walk(nav, zone, a, b);
                    if (walk != null && Vector3.DistanceSquared(walk[^1], b) > 1) walk.Add(b);
                    if (walk != null && walk.Count > 2 && Enumerable.Range(1, walk.Count - 1).All(k => Sound(nav, zone, walk[k - 1], walk[k])))
                    {
                        run.AddRange(walk.Skip(1));
                        redrawn++;
                        continue;
                    }
                    removed++;
                    End();
                    run.Add(b);
                }
                End();
            }
            paths.Clear();
            paths.AddRange(result);
            return (redrawn, removed);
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
