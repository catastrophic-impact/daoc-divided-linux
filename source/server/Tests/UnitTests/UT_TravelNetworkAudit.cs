using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Tool: checks that the travel network reaches every camp the bots can pick, on the real meshes, without a server.
    /// Env: OFFLINE_DAOC_NAV_ROOT (folder with navmesh/ and lib/Detour.so), OFFLINE_DAOC_CAMPS_IN (a server's data/camp-points.txt),
    /// OFFLINE_DAOC_AUDIT_OUT (one tab separated line per camp: zone, x, y, z, verdict).
    /// </summary>
    [TestFixture, Explicit("Travel network audit tool"), NonParallelizable]
    public class UT_TravelNetworkAudit
    {
        [Test]
        public void AuditCamps()
        {
            string root = Environment.GetEnvironmentVariable("OFFLINE_DAOC_NAV_ROOT");
            string campsFile = Environment.GetEnvironmentVariable("OFFLINE_DAOC_CAMPS_IN");
            string output = Environment.GetEnvironmentVariable("OFFLINE_DAOC_AUDIT_OUT");
            Assume.That(root != null && campsFile != null && output != null);

            var camps = new SortedDictionary<ushort, Dictionary<(int, int, int), Vector3>>();
            foreach (string line in File.ReadLines(campsFile))
            {
                string[] f = line.Split(' ');
                if (f.Length != 8 || f[0] != "a") continue;
                ushort id = ushort.Parse(f[1]);
                Vector3 p = new(float.Parse(f[5], CultureInfo.InvariantCulture), float.Parse(f[6], CultureInfo.InvariantCulture),
                    float.Parse(f[7], CultureInfo.InvariantCulture));
                if (!camps.TryGetValue(id, out var list)) camps[id] = list = new();
                list.TryAdd(((int)p.X >> 8, (int)p.Y >> 8, (int)p.Z >> 8), p);
            }

            string previous = Environment.CurrentDirectory;
            Environment.CurrentDirectory = root;
            NavmeshProperties.NAVMESH_TILE_STREAMING = false;
            var nav = PathfindingProvider.LocalPathfindingMgr;
            using JsonDocument network = JsonDocument.Parse(File.ReadAllText(AutonomousTravelNetwork.FilePath));
            var graphs = AutonomousTravelNetwork.Load(AutonomousTravelNetwork.FilePath);
            using var report = new StreamWriter(output);
            using var segments = new StreamWriter(output + ".segments");
            using var entrances = new StreamWriter(output + ".entrances");
            var total = new SortedDictionary<string, int>();
            var reach = new Reach("navmesh/seams.json", network.RootElement);
            try
            {
                foreach (var (id, all) in camps)
                {
                    // As the server does: a fixed camp is used at its new point, a dropped one not at all.
                    var points = new Dictionary<(int, int, int), Vector3>();
                    foreach (var (cell, anchor) in all)
                    {
                        Vector3 moved = anchor;
                        if (AutonomousTravelNetwork.TryFixCamp(id, ref moved)) points[cell] = moved;
                    }
                    var found = new SortedDictionary<string, int>();
                    void Verdict(Vector3 p, string verdict)
                    {
                        found[verdict] = found.GetValueOrDefault(verdict) + 1;
                        total[verdict] = total.GetValueOrDefault(verdict) + 1;
                        report.WriteLine(FormattableString.Invariant($"{id}\t{p.X:F0}\t{p.Y:F0}\t{p.Z:F0}\t{verdict}"));
                    }

                    if (!graphs.TryGetValue(id, out var graph))
                    {
                        foreach (Vector3 p in points.Values) Verdict(p, "no network in this zone");
                    }
                    else
                    {
                        var zone = new Zone(null, id, $"zone{id}", 0, 0, 65536, 65536, id, false, 0, false, 0, 0, 0, 0, 0);
                        Vector3[] arrivals = network.RootElement.GetProperty("zones").GetProperty(id.ToString()).GetProperty("stops")
                            .EnumerateArray().Where(s => s.GetProperty("kind").GetString() != "camp").Select(s => s.GetProperty("at"))
                            .Select(a => new Vector3(a[0].GetSingle(), a[1].GetSingle(), a[2].GetSingle())).ToArray();
                        LocalPathfindingMgr.LoadNavMesh(zone);
                        try
                        {
                            CheckSegments(nav, zone, network.RootElement.GetProperty("zones").GetProperty(id.ToString()), segments);
                            int[] component = Components(graph, network.RootElement.GetProperty("zones").GetProperty(id.ToString()));
                            var arrived = new HashSet<int>(arrivals.SelectMany(a => graph.Nearby(a).Take(4)
                                .Where(n => Walks(nav, zone, a, graph.Points[n])).Take(1)).Select(n => component[n]));
                            var usable = CheckEntrances(nav, zone, graph, component, arrivals, entrances);
                            reach.AddZone(nav, zone, graph, component,
                                network.RootElement.GetProperty("zones").GetProperty(id.ToString()), points.Values);
                            foreach (Vector3 p in points.Values)
                            {
                                List<int> near = graph.Nearby(p);
                                if (usable.Groups.Count > 1)
                                {
                                    var pieces = near.Take(4).Where(n => Walks(nav, zone, graph.Points[n], p)).Select(n => component[n]).ToHashSet();
                                    // Entrances whose ground the map joins to one that does serve this camp, but the network does not.
                                    var served = usable.Groups.Keys.Where(pieces.Contains).ToList();
                                    int main = usable.Groups.MaxBy(g => g.Value.Count).Key;
                                    if (pieces.Count > 0 && !pieces.Contains(main))
                                        entrances.WriteLine(FormattableString.Invariant($"{id}\tnot from main\t{p.X:F0}\t{p.Y:F0}\t{p.Z:F0}"));
                                    if (served.Count > 0 && usable.Groups.Keys.Any(g => !pieces.Contains(g) &&
                                            served.Any(o => usable.MapJoins.Contains((Math.Min(g, o), Math.Max(g, o))))))
                                        entrances.WriteLine(FormattableString.Invariant($"{id}\tcamp\t{p.X:F0}\t{p.Y:F0}\t{p.Z:F0}"));
                                }
                                int rank = near.FindIndex(n => Walks(nav, zone, graph.Points[n], p) && arrived.Contains(component[n]));
                                if (rank is >= 0 and < 4) { Verdict(p, "ok"); continue; }
                                string why = rank >= 4 ? "only the 5th-8th nearest waypoint works"
                                    : near.Count == 0 ? "no waypoint within 4000"
                                    : near.Any(n => Walks(nav, zone, graph.Points[n], p)) ? "its waypoints are cut off from every stop"
                                    : "no walkable way from a near waypoint";
                                bool meshWay = rank >= 4 || arrivals.OrderBy(a => Vector3.DistanceSquared(a, p)).Take(4)
                                    .Any(a => Walks(nav, zone, a, p));
                                Verdict(p, why + (meshWay ? " (map has a way: add path)" : " (no way found on map)"));
                            }
                        }
                        finally { LocalPathfindingMgr.UnloadNavMesh(zone); }
                    }
                    report.Flush();
                    TestContext.Progress.WriteLine($"AUDIT zone {id}: {string.Join(", ", found.Select(v => $"{v.Value} {v.Key}"))}");
                }
            }
            finally { Environment.CurrentDirectory = previous; }
            TestContext.Progress.WriteLine($"AUDIT REACH {reach.Report(output + ".unreached")}");
            foreach (var (verdict, count) in total) TestContext.Progress.WriteLine($"AUDIT TOTAL {count} {verdict}");
        }

        /// <summary>
        /// Can a bot get to each camp? Starting from every teleporter, teleport arrival and zone entrance, follows the
        /// network across zone borders (crossings of seams.json that walk to the network on both sides) and horse rides.
        /// </summary>
        private sealed class Reach
        {
            private readonly List<(int Crossing, ushort From, ushort To, Vector3 Inside, Vector3 Outside)> _crossings = new();
            private readonly List<(Vector2 From, Vector2 To)> _rides = new();
            private readonly Dictionary<(int Crossing, bool Inside), List<(ushort, int)>> _sides = new();
            private readonly List<(Vector2 At, (ushort, int) Node)> _stables = new();
            private readonly HashSet<(ushort, int)> _starts = new();
            private readonly List<(ushort Zone, Vector3 At, List<(ushort, int)> Nodes)> _camps = new();

            public Reach(string seamFile, JsonElement network)
            {
                var middles = network.GetProperty("zones").EnumerateObject().ToDictionary(z => ushort.Parse(z.Name), z =>
                {
                    var all = z.Value.GetProperty("paths").EnumerateArray().SelectMany(p => p.GetProperty("points").EnumerateArray()).ToList();
                    return all.Count == 0 ? Vector2.Zero
                        : new Vector2((float)all.Average(v => v[0].GetDouble()), (float)all.Average(v => v[1].GetDouble()));
                });
                using JsonDocument seams = JsonDocument.Parse(File.ReadAllText(seamFile));
                foreach (JsonProperty region in seams.RootElement.GetProperty("regions").EnumerateObject())
                    foreach (JsonElement border in region.Value.EnumerateArray())
                    {
                        ushort from = border.GetProperty("from").GetUInt16(), to = border.GetProperty("to").GetUInt16();
                        if (!middles.TryGetValue(from, out Vector2 middle) || !middles.ContainsKey(to)) continue;
                        bool vertical = border.GetProperty("vertical").GetBoolean();
                        float line = border.GetProperty("border").GetSingle();
                        float inward = (vertical ? middle.X : middle.Y) > line ? 48 : -48;
                        var points = border.GetProperty("points").EnumerateArray()
                            .Select(v => (Along: v[0].GetSingle(), Height: v[1].GetSingle())).OrderBy(v => v.Along).ToList();
                        // Every few points along the border: one that walks is enough for that stretch.
                        for (int i = 0; i < points.Count; i += 4)
                        {
                            var (along, height) = points[i];
                            Vector3 At(float side) => vertical ? new(line + side, along, height) : new(along, line + side, height);
                            _crossings.Add((_crossings.Count, from, to, At(inward), At(-inward)));
                        }
                    }
                foreach (JsonElement ride in network.GetProperty("rides").EnumerateArray())
                {
                    JsonElement a = ride.GetProperty("from"), b = ride.GetProperty("to");
                    _rides.Add((new(a[1].GetSingle(), a[2].GetSingle()), new(b[1].GetSingle(), b[2].GetSingle())));
                }
            }

            public void AddZone(IPathfindingMgr nav, Zone zone, AutonomousTravelNetwork.Graph graph, int[] component,
                JsonElement data, IEnumerable<Vector3> camps)
            {
                ushort id = zone.ID;
                List<(ushort, int)> Touching(Vector3 point, bool leaving) => graph.Nearby(point).Take(4)
                    .Where(n => leaving ? Walks(nav, zone, point, graph.Points[n]) : Walks(nav, zone, graph.Points[n], point))
                    .Select(n => (id, component[n])).Distinct().ToList();
                foreach (var crossing in _crossings)
                {
                    bool inside = crossing.From == id;
                    if (!inside && crossing.To != id) continue;
                    Vector3? floor = nav.GetClosestPoint(zone, inside ? crossing.Inside : crossing.Outside, 64, 64, 512, nav.DefaultFilters);
                    if (floor.HasValue) _sides[(crossing.Crossing, inside)] = Touching(floor.Value, !inside);
                }
                // A battleground lists no teleporter: its bots arrive at the keeps.
                bool hasWayIn = data.GetProperty("stops").EnumerateArray()
                    .Any(s => s.GetProperty("kind").GetString() is "porter" or "arrival" or "entrance" or "seam");
                foreach (JsonElement stop in data.GetProperty("stops").EnumerateArray())
                {
                    string kind = stop.GetProperty("kind").GetString();
                    if (kind is not ("porter" or "arrival" or "entrance" or "stable" or "ride-end") && !(kind == "keep" && !hasWayIn)) continue;
                    JsonElement a = stop.GetProperty("at");
                    Vector3 at = new(a[0].GetSingle(), a[1].GetSingle(), a[2].GetSingle());
                    foreach (var node in Touching(at, true))
                        if (kind is "stable" or "ride-end") _stables.Add((new(at.X, at.Y), node));
                        else _starts.Add(node);
                }
                foreach (Vector3 camp in camps)
                    _camps.Add((id, camp, Touching(camp, false)));
            }

            public string Report(string unreachedFile)
            {
                var next = new Dictionary<(ushort, int), HashSet<(ushort, int)>>();
                void Link((ushort, int) a, (ushort, int) b)
                {
                    if (!next.TryGetValue(a, out var list)) next[a] = list = new();
                    list.Add(b);
                }
                int usable = 0;
                foreach (var crossing in _crossings)
                {
                    if (!_sides.TryGetValue((crossing.Crossing, true), out var here) ||
                        !_sides.TryGetValue((crossing.Crossing, false), out var there) || here.Count == 0 || there.Count == 0) continue;
                    usable++;
                    foreach (var a in here) foreach (var b in there) Link(a, b);
                }
                int rides = 0;
                foreach (var (from, to) in _rides)
                {
                    var here = _stables.Where(s => Vector2.Distance(s.At, from) < 400).Select(s => s.Node).ToList();
                    var there = _stables.Where(s => Vector2.Distance(s.At, to) < 400).Select(s => s.Node).ToList();
                    if (here.Count == 0 || there.Count == 0) continue;
                    rides++;
                    foreach (var a in here) foreach (var b in there) Link(a, b);
                }
                var seen = new HashSet<(ushort, int)>(_starts);
                var open = new Queue<(ushort, int)>(_starts);
                while (open.TryDequeue(out var node))
                    if (next.TryGetValue(node, out var list))
                        foreach (var other in list)
                            if (seen.Add(other)) open.Enqueue(other);
                var unreached = _camps.Where(c => !c.Nodes.Any(seen.Contains)).ToList();
                File.WriteAllLines(unreachedFile, unreached.Select(c => FormattableString.Invariant(
                    $"{c.Zone}\t{c.At.X:F0}\t{c.At.Y:F0}\t{c.At.Z:F0}\t{(c.Nodes.Count == 0 ? "no waypoint walks to it" : "its network piece is not reached")}")));
                return $"{_camps.Count - unreached.Count} of {_camps.Count} camps reached; {usable} of {_crossings.Count} border crossings " +
                       $"and {rides} of {_rides.Count} horse rides usable; {_starts.Count} start pieces";
            }
        }

        /// <summary>Every straight stretch between two waypoints: walkable both ways, and not a long way round.</summary>
        private static void CheckSegments(IPathfindingMgr nav, Zone zone, JsonElement data, StreamWriter report)
        {
            var done = new HashSet<(Vector3, Vector3)>();
            foreach (JsonElement path in data.GetProperty("paths").EnumerateArray())
            {
                var points = path.GetProperty("points").EnumerateArray()
                    .Select(v => new Vector3(v[0].GetSingle(), v[1].GetSingle(), v[2].GetSingle())).ToArray();
                for (int i = 1; i < points.Length; i++)
                {
                    Vector3 a = points[i - 1], b = points[i];
                    if (a == b || !done.Add((a, b))) continue;
                    float straight = Vector3.Distance(a, b), there = AutonomousZoneItinerary.CorridorLength(nav, zone, a, b),
                        back = AutonomousZoneItinerary.CorridorLength(nav, zone, b, a);
                    string verdict = float.IsNaN(there) && float.IsNaN(back) ? "broken"
                        : float.IsNaN(there) || float.IsNaN(back) ? "one way only"
                        : Math.Max(there, back) > straight * 1.5f + 500 ? "long way round" : "ok";
                    report.WriteLine(FormattableString.Invariant(
                        $"{zone.ID}\t{verdict}\t{a.X:F0}\t{a.Y:F0}\t{a.Z:F0}\t{b.X:F0}\t{b.Y:F0}\t{b.Z:F0}"));
                }
            }
        }

        /// <summary>
        /// Which separate pieces of the network the zone's entrances stand on, and which of those the map itself joins
        /// (there a path is missing; otherwise the ground really is separate).
        /// </summary>
        private static (Dictionary<int, List<Vector3>> Groups, HashSet<(int, int)> MapJoins) CheckEntrances(IPathfindingMgr nav,
            Zone zone, AutonomousTravelNetwork.Graph graph, int[] component, Vector3[] arrivals, StreamWriter report)
        {
            var groups = new Dictionary<int, List<Vector3>>();
            foreach (Vector3 arrival in arrivals)
            {
                int node = graph.Nearby(arrival).Take(4).Where(n => Walks(nav, zone, arrival, graph.Points[n])).DefaultIfEmpty(-1).First();
                if (node < 0) { report.WriteLine(FormattableString.Invariant($"{zone.ID}\toff network\t{arrival.X:F0}\t{arrival.Y:F0}\t{arrival.Z:F0}")); continue; }
                if (!groups.TryGetValue(component[node], out var list)) groups[component[node]] = list = new();
                list.Add(arrival);
            }
            var joins = new HashSet<(int, int)>();
            foreach (int a in groups.Keys)
                foreach (int b in groups.Keys.Where(b => b > a))
                    if (groups[a].Take(3).Any(x => groups[b].Take(3).Any(y => Walks(nav, zone, x, y) || Walks(nav, zone, y, x))))
                        joins.Add((a, b));
            if (groups.Count > 1)
                report.WriteLine($"{zone.ID}\tgroups\t{groups.Count}\t{joins.Count}\t{string.Join(",", groups.Values.Select(g => g.Count).OrderByDescending(n => n))}");
            return (groups, joins);
        }

        private static bool Walks(IPathfindingMgr nav, Zone zone, Vector3 a, Vector3 b) =>
            AutonomousZoneItinerary.HasDirectCorridor(nav, zone, a, b);

        /// <summary>Which connected piece of the zone's network each waypoint of the graph belongs to.</summary>
        private static int[] Components(AutonomousTravelNetwork.Graph graph, JsonElement zone)
        {
            var index = graph.Points.Select((p, i) => (p, i)).ToDictionary(x => x.p, x => x.i);
            int[] parent = Enumerable.Range(0, graph.Points.Length).ToArray();
            int Find(int i) => parent[i] == i ? i : parent[i] = Find(parent[i]);
            foreach (JsonElement path in zone.GetProperty("paths").EnumerateArray())
            {
                int[] nodes = path.GetProperty("points").EnumerateArray()
                    .Select(v => index[new Vector3(v[0].GetSingle(), v[1].GetSingle(), v[2].GetSingle())]).ToArray();
                for (int i = 1; i < nodes.Length; i++) parent[Find(nodes[i - 1])] = Find(nodes[i]);
            }
            return Enumerable.Range(0, parent.Length).Select(Find).ToArray();
        }
    }
}
