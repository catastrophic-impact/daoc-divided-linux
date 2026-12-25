using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;

namespace DOL.GS;

/// <summary>
/// The bots' travel network for one zone (navmesh/travel.json, drawn offline by UT_TravelNetworkBuild): main paths
/// between stops and a side path to each camp, as waypoints joined by straight walkable lines. A long walk joins the
/// network near the bot, follows its waypoints and leaves it near the goal; only joining and leaving are checked live.
/// Without the file, for a zone it does not list, or when the network way is a big detour, nothing changes.
/// </summary>
public static class AutonomousTravelNetwork
{
    /// <summary>How many different ways bots may take between two places; 0 is the shortest.</summary>
    public const int Variants = 3;
    private const float VariantSpread = 0.35f;
    private const int NearbyWaypoints = 8;
    private const int EndpointChecks = 4;
    private const float MaximumJoinDistance = 4_000;
    public const float MaximumDetourFactor = 1.6f;
    public const float DetourAllowance = 3_000;
    private const long RouteMemoryMilliseconds = 300_000;
    private const int RouteMemoryCapacity = 20_000;

    public sealed class Graph
    {
        public readonly Vector3[] Points;
        private readonly int[][] _next;
        private readonly Dictionary<Vector3, int> _index;

        public Graph(IEnumerable<Vector3[]> paths)
        {
            var index = new Dictionary<Vector3, int>();
            var points = new List<Vector3>();
            var next = new List<HashSet<int>>();
            int Node(Vector3 point)
            {
                if (index.TryGetValue(point, out int known)) return known;
                index[point] = points.Count;
                points.Add(point);
                next.Add(new());
                return points.Count - 1;
            }
            foreach (Vector3[] path in paths)
                for (int i = 1; i < path.Length; i++)
                {
                    int a = Node(path[i - 1]), b = Node(path[i]);
                    if (a == b) continue;
                    next[a].Add(b);
                    next[b].Add(a);
                }
            Points = points.ToArray();
            _next = next.Select(set => set.ToArray()).ToArray();
            _index = index;
        }

        /// <summary>True when the two points are waypoints joined by one stretch of the network.</summary>
        public bool Linked(Vector3 a, Vector3 b) =>
            _index.TryGetValue(a, out int from) && _index.TryGetValue(b, out int to) && Array.IndexOf(_next[from], to) >= 0;

        /// <summary>One graph of several zones: their own links, plus a link wherever two zones' waypoints come close (a border).</summary>
        public static Graph Join(IReadOnlyList<Graph> zones, float seamDistance, float seamHeight)
        {
            var links = new List<Vector3[]>();
            var cells = new Dictionary<(int, int), List<(int Zone, Vector3 Point)>>();
            (int X, int Y) Cell(Vector3 p) => ((int)MathF.Floor(p.X / seamDistance), (int)MathF.Floor(p.Y / seamDistance));
            for (int zone = 0; zone < zones.Count; zone++)
            {
                Graph graph = zones[zone];
                for (int a = 0; a < graph.Points.Length; a++)
                {
                    foreach (int b in graph._next[a])
                        if (a < b) links.Add(new[] { graph.Points[a], graph.Points[b] });
                    var cell = Cell(graph.Points[a]);
                    if (!cells.TryGetValue(cell, out var list)) cells[cell] = list = new();
                    list.Add((zone, graph.Points[a]));
                }
            }
            for (int zone = 0; zone < zones.Count; zone++)
                foreach (Vector3 point in zones[zone].Points)
                {
                    var nearest = new Dictionary<int, (float Distance, Vector3 Point)>();
                    var (x, y) = Cell(point);
                    for (int dx = -1; dx <= 1; dx++)
                        for (int dy = -1; dy <= 1; dy++)
                            if (cells.TryGetValue((x + dx, y + dy), out var list))
                                foreach (var other in list)
                                {
                                    float distance = Vector2.Distance(new(point.X, point.Y), new(other.Point.X, other.Point.Y));
                                    if (other.Zone != zone && distance <= seamDistance && Math.Abs(point.Z - other.Point.Z) <= seamHeight &&
                                        (!nearest.TryGetValue(other.Zone, out var best) || distance < best.Distance))
                                        nearest[other.Zone] = (distance, other.Point);
                                }
                    foreach (var other in nearest.Values) links.Add(new[] { point, other.Point });
                }
            return new Graph(links);
        }

        /// <summary>Waypoints near a point, nearest first (height counts double).</summary>
        public List<int> Nearby(Vector3 point)
        {
            float Score(int i)
            {
                float dz = (Points[i].Z - point.Z) * 2;
                return Vector2.DistanceSquared(new(Points[i].X, Points[i].Y), new(point.X, point.Y)) + dz * dz;
            }
            return Enumerable.Range(0, Points.Length).Where(i => Score(i) <= MaximumJoinDistance * MaximumJoinDistance)
                .OrderBy(Score).Take(NearbyWaypoints).ToList();
        }

        // A fixed made-up extra length per link and variant, so the same bot always picks the same way.
        private static float Weight(int a, int b, int variant)
        {
            if (variant == 0) return 1;
            uint seed = unchecked((uint)Math.Min(a, b) * 73856093u ^ (uint)Math.Max(a, b) * 19349663u ^ (uint)variant * 83492791u);
            seed ^= seed >> 13;
            seed = unchecked(seed * 1274126177u);
            return 1 + VariantSpread * ((seed >> 16) / 65535f);
        }

        /// <summary>The shortest waypoint chain from any entry to any exit, or null when they are not joined.</summary>
        public Vector3[] Solve(Vector3 start, IReadOnlyCollection<int> entries, Vector3 end, IReadOnlyCollection<int> exits, int variant = 0,
            bool limitDetour = true)
        {
            var cost = new float[Points.Length];
            var previous = new int[Points.Length];
            Array.Fill(cost, float.MaxValue);
            Array.Fill(previous, -1);
            var open = new PriorityQueue<(int Node, float Cost), float>();
            foreach (int entry in entries)
            {
                cost[entry] = Vector3.Distance(start, Points[entry]);
                open.Enqueue((entry, cost[entry]), cost[entry] + Vector3.Distance(Points[entry], end));
            }
            float best = float.MaxValue;
            int reached = -1;
            while (open.TryDequeue(out var item, out float estimate) && estimate < best)
            {
                int current = item.Node;
                if (item.Cost > cost[current]) continue;
                if (exits.Contains(current))
                {
                    float total = item.Cost + Vector3.Distance(Points[current], end);
                    if (total < best) (best, reached) = (total, current);
                }
                foreach (int next in _next[current])
                {
                    float candidate = item.Cost + Vector3.Distance(Points[current], Points[next]) * Weight(current, next, variant);
                    if (candidate >= cost[next]) continue;
                    cost[next] = candidate;
                    previous[next] = current;
                    open.Enqueue((next, candidate), candidate + Vector3.Distance(Points[next], end));
                }
            }
            if (reached < 0) return null;
            var path = new List<Vector3>();
            for (int node = reached; node >= 0; node = previous[node]) path.Add(Points[node]);
            path.Reverse();
            // The detour limit is on the distance really walked, not on the weighted cost.
            float length = Vector3.Distance(start, path[0]) + Vector3.Distance(path[^1], end);
            for (int i = 1; i < path.Count; i++) length += Vector3.Distance(path[i - 1], path[i]);
            if (limitDetour && length > Vector3.Distance(start, end) * MaximumDetourFactor + DetourAllowance)
                return variant == 0 ? null : Solve(start, entries, end, exits);
            return path.ToArray();
        }
    }

    // Long walks by the route that served them, for the PATHPROBE line.
    public static long WalksByNetwork, WalksByRoads;

    private static Lazy<Dictionary<ushort, Graph>> _data = new(() => Load(FilePath));
    private static readonly ConcurrentDictionary<(ushort, int, int, int, int, int, int, long, int), (Vector3[] Via, long Until)> Routes = new();

    public static string FilePath => File.Exists(Path.Combine(AppContext.BaseDirectory, "navmesh", "travel.json"))
        ? Path.Combine(AppContext.BaseDirectory, "navmesh", "travel.json")
        : Path.Combine(Environment.CurrentDirectory, "navmesh", "travel.json");

    public static IReadOnlyDictionary<ushort, Graph> Zones => _data.Value;

    public static bool IsStretch(Zone zone, Vector3 start, Vector3 end) =>
        zone != null && _data.Value.TryGetValue(zone.ID, out Graph graph) && graph.Linked(start, end);

    public static bool Covers(Zone zone) => zone != null && _data.Value.ContainsKey(zone.ID);

    /// <summary>The waypoints to walk through from start to end inside one zone.</summary>
    public static bool TryRoute(IPathfindingMgr nav, Zone zone, Vector3 start, Vector3 end, out Vector3[] via, int variant = 0)
    {
        via = null;
        if (nav == null || zone == null || !_data.Value.TryGetValue(zone.ID, out Graph graph)) return false;
        long now = GameLoop.GameLoopTime;
        var key = (zone.ID, (int)start.X >> 7, (int)start.Y >> 7, (int)start.Z >> 7, (int)end.X >> 7, (int)end.Y >> 7,
            (int)end.Z >> 7, NavigationGeometryRevision.Read(zone), variant);
        if (Routes.TryGetValue(key, out var known) && now < known.Until) return (via = known.Via) != null;
        List<int> entries = Proven(nav, zone, graph, start, true);
        List<int> exits = entries.Count == 0 ? entries : Proven(nav, zone, graph, end, false);
        // Where bots may not search the whole way there is nothing to prefer over a long network way.
        if (exits.Count > 0) via = graph.Solve(start, entries, end, exits, variant, NavmeshProperties.NAVMESH_BOT_LONG_SEARCH == 0);
        if (Routes.Count > RouteMemoryCapacity) Routes.Clear();
        Routes[key] = (via, now + RouteMemoryMilliseconds);
        return via != null;
    }

    private static List<int> Proven(IPathfindingMgr nav, Zone zone, Graph graph, Vector3 point, bool entering)
    {
        var proven = new List<int>(2);
        foreach (int node in graph.Nearby(point).Take(EndpointChecks))
        {
            if (entering ? AutonomousZoneItinerary.HasDirectCorridor(nav, zone, point, graph.Points[node])
                         : AutonomousZoneItinerary.HasDirectCorridor(nav, zone, graph.Points[node], point))
                proven.Add(node);
            if (proven.Count == 2) break;
        }
        return proven;
    }

    // Camps whose point no walk ends at (travel.json "campFixes", written by UT_TravelNetworkBuild's repair step):
    // moved to where the walk does end, or dropped when that is too far off.
    private const float CampFixMatch = 64;
    private static readonly Lazy<Dictionary<ushort, (Vector3 At, Vector3? To)[]>> CampFixes = new(() => LoadCampFixes(FilePath));

    /// <summary>False when bots must not use this camp; otherwise the point is replaced if it has a fix.</summary>
    public static bool TryFixCamp(ushort zone, ref Vector3 point) =>
        !CampFixes.Value.TryGetValue(zone, out var fixes) || ApplyCampFix(fixes, ref point);

    public static bool ApplyCampFix(IEnumerable<(Vector3 At, Vector3? To)> fixes, ref Vector3 point)
    {
        foreach (var (at, to) in fixes)
        {
            if (Vector3.DistanceSquared(at, point) > CampFixMatch * CampFixMatch) continue;
            if (to is not Vector3 moved) return false;
            point = moved;
            return true;
        }
        return true;
    }

    public static Dictionary<ushort, (Vector3 At, Vector3? To)[]> LoadCampFixes(string path)
    {
        try
        {
            if (!File.Exists(path)) return new();
            using JsonDocument document = JsonDocument.Parse(File.ReadAllText(path));
            if (!document.RootElement.TryGetProperty("campFixes", out JsonElement all)) return new();
            static Vector3 Point(JsonElement v) => new(v[0].GetSingle(), v[1].GetSingle(), v[2].GetSingle());
            return all.EnumerateObject().ToDictionary(z => ushort.Parse(z.Name), z => z.Value.EnumerateArray()
                .Select(f => (Point(f.GetProperty("at")),
                    f.GetProperty("to").ValueKind == JsonValueKind.Null ? (Vector3?)null : Point(f.GetProperty("to")))).ToArray());
        }
        catch (Exception exception)
        {
            DOL.Logging.LoggerManager.Create(typeof(AutonomousTravelNetwork)).Warn("Camp fixes in navmesh/travel.json could not be read", exception);
            return new();
        }
    }

    public static Dictionary<ushort, Graph> Load(string path)
    {
        var result = new Dictionary<ushort, Graph>();
        try
        {
            if (!File.Exists(path)) return result;
            using JsonDocument document = JsonDocument.Parse(File.ReadAllText(path));
            foreach (JsonProperty zone in document.RootElement.GetProperty("zones").EnumerateObject())
                result[ushort.Parse(zone.Name)] = new Graph(zone.Value.GetProperty("paths").EnumerateArray()
                    .Select(p => p.GetProperty("points").EnumerateArray()
                        .Select(v => new Vector3(v[0].GetSingle(), v[1].GetSingle(), v[2].GetSingle())).ToArray()));
        }
        catch (Exception exception)
        {
            DOL.Logging.LoggerManager.Create(typeof(AutonomousTravelNetwork)).Warn("navmesh/travel.json could not be read; long walks use the zone roads", exception);
            result.Clear();
        }
        return result;
    }
}
