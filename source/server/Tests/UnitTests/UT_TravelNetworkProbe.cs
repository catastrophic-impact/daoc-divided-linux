using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Tool: asks the built network for walks between random camps and stops, on the real meshes, as the server does.
    /// Env: OFFLINE_DAOC_NAV_ROOT (its navmesh/travel.json is read), OFFLINE_DAOC_STOPS_IN.
    /// </summary>
    [TestFixture, Explicit("Travel network probe tool"), NonParallelizable]
    public class UT_TravelNetworkProbe
    {
        [Test]
        public void ProbeNetwork()
        {
            string root = Environment.GetEnvironmentVariable("OFFLINE_DAOC_NAV_ROOT");
            string input = Environment.GetEnvironmentVariable("OFFLINE_DAOC_STOPS_IN");
            Assume.That(root != null && input != null);
            string previous = Environment.CurrentDirectory;
            Environment.CurrentDirectory = root;
            var nav = PathfindingProvider.LocalPathfindingMgr;
            using JsonDocument stops = JsonDocument.Parse(File.ReadAllText(input));
            using JsonDocument network = JsonDocument.Parse(File.ReadAllText(AutonomousTravelNetwork.FilePath));
            var random = new Random(1);
            var graphs = AutonomousTravelNetwork.Load(AutonomousTravelNetwork.FilePath);
            int asked = 0, routed = 0, walkable = 0, walkableRouted = 0, roadsOnly = 0, netOnly = 0, unjoinedStart = 0, unjoinedEnd = 0;
            double direct = 0, walked = 0, milliseconds = 0;
            try
            {
                foreach (JsonProperty entry in network.RootElement.GetProperty("zones").EnumerateObject())
                {
                    JsonElement data = stops.RootElement.GetProperty("zones").GetProperty(entry.Name);
                    ushort id = ushort.Parse(entry.Name);
                    var zone = new Zone(null, id, $"zone{id}", data.GetProperty("x").GetInt32(), data.GetProperty("y").GetInt32(),
                        data.GetProperty("w").GetInt32(), data.GetProperty("h").GetInt32(), id, false, 0, false, 0, 0, 0, 0, 0);
                    Vector3[] places = entry.Value.GetProperty("stops").EnumerateArray().Select(s => s.GetProperty("at"))
                        .Select(a => new Vector3(a[0].GetSingle(), a[1].GetSingle(), a[2].GetSingle())).ToArray();
                    if (places.Length < 2) continue;
                    LocalPathfindingMgr.LoadNavMesh(zone);
                    try
                    {
                        for (int i = 0; i < 40; i++)
                        {
                            Vector3 a = places[random.Next(places.Length)], b = places[random.Next(places.Length)];
                            if (Vector3.Distance(a, b) < 6000) continue;
                            asked++;
                            var watch = System.Diagnostics.Stopwatch.StartNew();
                            bool found = AutonomousTravelNetwork.TryRoute(nav, zone, a, b, out Vector3[] via);
                            milliseconds += watch.Elapsed.TotalMilliseconds;
                            bool roads = AutonomousZoneRoads.TryRoute(nav, zone, a, b, out _);
                            bool reachable = roads || AutonomousZoneItinerary.HasDirectCorridor(nav, zone, a, b);
                            if (reachable) { walkable++; if (found) walkableRouted++; }
                            if (roads && !found) roadsOnly++;
                            if (found && !roads) netOnly++;
                            if (!found && reachable)
                            {
                                var graph = graphs[id];
                                if (!graph.Nearby(a).Take(4).Any(n => AutonomousZoneItinerary.HasDirectCorridor(nav, zone, a, graph.Points[n]))) unjoinedStart++;
                                else if (!graph.Nearby(b).Take(4).Any(n => AutonomousZoneItinerary.HasDirectCorridor(nav, zone, graph.Points[n], b))) unjoinedEnd++;
                            }
                            if (!found) continue;
                            routed++;
                            direct += Vector3.Distance(a, b);
                            Vector3 from = a;
                            foreach (Vector3 to in via.Append(b)) { walked += Vector3.Distance(from, to); from = to; }
                        }
                    }
                    finally { LocalPathfindingMgr.UnloadNavMesh(zone); }
                }
            }
            finally { Environment.CurrentDirectory = previous; }
            TestContext.Progress.WriteLine($"PROBE routed {routed}/{asked} long walks, length {walked / Math.Max(1, direct):F2}x straight line, " +
                $"{milliseconds / Math.Max(1, asked):F1} ms per route choice");
            TestContext.Progress.WriteLine($"PROBE walkable {walkable}, network routed {walkableRouted} of them, roads-only {roadsOnly}, network-only {netOnly}, " +
                $"missed: start not joined {unjoinedStart}, goal not joined {unjoinedEnd}, rest unjoined or detour {walkable - walkableRouted - unjoinedStart - unjoinedEnd}");
        }
    }
}
