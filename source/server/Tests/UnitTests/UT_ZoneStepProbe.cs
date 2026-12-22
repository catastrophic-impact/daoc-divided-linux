using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Tool: the server's zone-step planning (AutonomousZoneItinerary) on the real meshes, with a trace
    /// of every route and crossing tried. Read only.
    /// Env: OFFLINE_DAOC_NAV_ROOT (folder with navmesh/, navmesh/seams.json and lib/Detour.dll),
    /// OFFLINE_DAOC_PROOF_OUT, OFFLINE_DAOC_ZONES = "id:offsetX:offsetY:width:height;..." (the region's zones),
    /// OFFLINE_DAOC_REGION = region id, OFFLINE_DAOC_STEPS = "x,y,z>x,y,z;..." (start and goal, world units).
    /// </summary>
    [TestFixture, Explicit("Zone step probe tool"), NonParallelizable]
    public class UT_ZoneStepProbe
    {
        [Test]
        public void ProbeZoneSteps()
        {
            string root = Environment.GetEnvironmentVariable("OFFLINE_DAOC_NAV_ROOT");
            string output = Environment.GetEnvironmentVariable("OFFLINE_DAOC_PROOF_OUT");
            string zoneSpec = Environment.GetEnvironmentVariable("OFFLINE_DAOC_ZONES");
            string stepSpec = Environment.GetEnvironmentVariable("OFFLINE_DAOC_STEPS");
            Assume.That(root != null && output != null && zoneSpec != null && stepSpec != null);
            ushort region = ushort.Parse(Environment.GetEnvironmentVariable("OFFLINE_DAOC_REGION") ?? "0");
            string previous = Environment.CurrentDirectory;
            Environment.CurrentDirectory = root;
            var nav = PathfindingProvider.LocalPathfindingMgr;
            var lines = new List<string>();
            var zones = zoneSpec.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(item =>
            {
                int[] v = item.Split(':').Select(int.Parse).ToArray();
                return new Zone(null, (ushort)v[0], $"zone{v[0]}", v[1], v[2], v[3], v[4], (ushort)v[0], false, 0, false, 0, 0, 0, 0, 0);
            }).ToList();
            try
            {
                foreach (Zone zone in zones) LocalPathfindingMgr.LoadNavMesh(zone);
                Zone At(Vector3 p) => zones.FirstOrDefault(z => p.X >= z.XOffset && p.X < z.XOffset + z.Width && p.Y >= z.YOffset && p.Y < z.YOffset + z.Height);
                string mode = Environment.GetEnvironmentVariable("OFFLINE_DAOC_TRAVEL_PROBE");
                if (mode is "single" or "sliced")
                {
                    _ = AutonomousZoneRoads.ZoneCount;
                    _ = AutonomousZoneSeams.Covers(region);
                }
                foreach (string item in stepSpec.Split(';', StringSplitOptions.RemoveEmptyEntries))
                {
                    Vector3[] ends = item.Split('>').Select(p => p.Split(',').Select(float.Parse).ToArray())
                        .Select(v => new Vector3(v[0], v[1], v[2])).ToArray();
                    if (mode is "single" or "sliced")
                    {
                        lines.Add(MeasureTravel(zones, region, nav, At(ends[0]), At(ends[1]), ends[0], ends[1], mode == "sliced"));
                        continue;
                    }
                    var trace = new List<string>();
                    var watch = System.Diagnostics.Stopwatch.StartNew();
                    NavQueryProfile.Reset();
                    bool ok = AutonomousZoneItinerary.ProbeNextStep(zones, region, At(ends[0]), At(ends[1]), ends[0], ends[1], nav, out var step, trace);
                    lines.Add($"{item} => {(ok ? $"OK {step.Inside} > {step.Outside}" : "FAILED")} {watch.ElapsedMilliseconds}ms{NavQueryProfile.Summary()}");
                    lines.AddRange(trace.Select(t => "    " + t));
                }
            }
            finally
            {
                foreach (Zone zone in zones) LocalPathfindingMgr.UnloadNavMesh(zone);
                Environment.CurrentDirectory = previous;
            }
            File.WriteAllLines(output, lines);
            TestContext.Progress.WriteLine(lines.FirstOrDefault() ?? "no steps");
        }

        // DR-680. Run OFFLINE_DAOC_TRAVEL_PROBE=single and sliced in separate processes
        // so they start with equally cold corridor caches. Same-zone pairs use the vendor radius.
        private static string MeasureTravel(List<Zone> zones, ushort region, IPathfindingMgr nav,
            Zone from, Zone to, Vector3 start, Vector3 goal, bool sliced)
        {
            Assert.That(from, Is.Not.Null);
            Assert.That(to, Is.Not.Null);
            AutonomousZoneBoundaryRouting.Step step = default;
            Vector3 approach = default;
            bool Plan() => from == to
                ? AutonomousZonePointApproach.TryResolve(nav, from, start, goal, 240, out approach)
                : AutonomousZoneItinerary.ProbeNextStep(zones, region, from, to, start, goal, nav, out step, null);
            string time = MeasurePlan(nav, from, start, goal, sliced, Plan, out bool ok);
            string result = !ok ? "FAILED" : from == to ? $"OK {approach}" : $"OK {step.Inside} > {step.Outside}";
            return $"{start} > {goal} => {result} {time}";
        }

        private static string MeasurePlan(IPathfindingMgr nav, Zone from, Vector3 start, Vector3 goal,
            bool sliced, Func<bool> plan, out bool success)
        {
            AutonomousTravelSearch pending = null;
            NavQueryProfile.Reset();
            double total = 0, peak = 0;
            for (int turn = 1; turn <= 1000; turn++)
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                bool? ok = sliced ? AutonomousTravelSearch.Run(ref pending, nav, from, start, goal, plan) : plan();
                double ms = watch.Elapsed.TotalMilliseconds;
                peak = Math.Max(peak, ms);
                total += ms;
                if (!ok.HasValue) continue;
                success = ok.Value;
                return $"turns={turn} peak={peak:F2}ms active={total:F2}ms{NavQueryProfile.Summary()}";
            }
            throw new TimeoutException("Travel search still pending after 1000 turns");
        }

        /// <summary>
        /// DR-091: the floor a heightless quest point resolves to (AutonomousNavigationSurface.WalkableFloorUnder), against
        /// the old nearest-floor choice. OFFLINE_DAOC_FLOOR_POINTS = "x,y,nearZ;...", zones and root as above.
        /// </summary>
        [Test]
        public void ProbeWalkableFloors()
        {
            string root = Environment.GetEnvironmentVariable("OFFLINE_DAOC_NAV_ROOT");
            string output = Environment.GetEnvironmentVariable("OFFLINE_DAOC_PROOF_OUT");
            string zoneSpec = Environment.GetEnvironmentVariable("OFFLINE_DAOC_ZONES");
            string points = Environment.GetEnvironmentVariable("OFFLINE_DAOC_FLOOR_POINTS");
            Assume.That(root != null && output != null && zoneSpec != null && points != null);
            string previous = Environment.CurrentDirectory;
            Environment.CurrentDirectory = root;
            var nav = PathfindingProvider.LocalPathfindingMgr;
            var lines = new List<string>();
            var zones = zoneSpec.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(item =>
            {
                int[] v = item.Split(':').Select(int.Parse).ToArray();
                return new Zone(null, (ushort)v[0], $"zone{v[0]}", v[1], v[2], v[3], v[4], (ushort)v[0], false, 0, false, 0, 0, 0, 0, 0);
            }).ToList();
            try
            {
                foreach (Zone zone in zones) LocalPathfindingMgr.LoadNavMesh(zone);
                foreach (string item in points.Split(';', StringSplitOptions.RemoveEmptyEntries))
                {
                    float[] v = item.Split(',').Select(float.Parse).ToArray();
                    Zone zone = zones.FirstOrDefault(z => v[0] >= z.XOffset && v[0] < z.XOffset + z.Width && v[1] >= z.YOffset && v[1] < z.YOffset + z.Height);
                    Vector3? old = nav.GetClosestPoint(zone, new Vector3(v[0], v[1], v[2]), 300, 300, 8_000, nav.DefaultFilters);
                    Vector3? chosen = AutonomousNavigationSurface.WalkableFloorUnder(nav, zone, v[0], v[1], v[2],
                        ushort.Parse(Environment.GetEnvironmentVariable("OFFLINE_DAOC_REGION") ?? "0"));
                    ushort probeRegion = ushort.Parse(Environment.GetEnvironmentVariable("OFFLINE_DAOC_REGION") ?? "0");
                    lines.Add($"{item} zone {zone?.ID}: nearest {old} (area {(old is Vector3 o ? AutonomousZoneRoads.AreaAt(zone, o) : null)}) -> walkable {chosen} " +
                              $"(area {(chosen is Vector3 c ? AutonomousZoneRoads.AreaAt(zone, c) : null)}); main area {AutonomousZoneSeams.MainArea(probeRegion, zone.ID)}; " +
                              $"roads {AutonomousZoneRoads.FilePath} covers {AutonomousZoneRoads.Covers(zone)}");
                }
            }
            finally
            {
                foreach (Zone zone in zones) LocalPathfindingMgr.UnloadNavMesh(zone);
                Environment.CurrentDirectory = previous;
            }
            File.WriteAllLines(output, lines);
            TestContext.Progress.WriteLine(lines.FirstOrDefault() ?? "no points");
        }

        /// <summary>
        /// Whole trips: each start-goal pair is planned crossing by crossing, as a bot walks it (each step's far
        /// side is the next start), until the goal's zone is reached or a step fails (at most 16 crossings). In the
    /// goal's zone the server's corridor check must reach the goal itself.
        /// Same environment as <see cref="ProbeZoneSteps"/>; one result line per trip with the zones crossed.
        /// </summary>
        [Test]
        public void ProbeZoneRoutes()
        {
            string root = Environment.GetEnvironmentVariable("OFFLINE_DAOC_NAV_ROOT");
            string output = Environment.GetEnvironmentVariable("OFFLINE_DAOC_PROOF_OUT");
            string zoneSpec = Environment.GetEnvironmentVariable("OFFLINE_DAOC_ZONES");
            string stepSpec = Environment.GetEnvironmentVariable("OFFLINE_DAOC_STEPS");
            Assume.That(root != null && output != null && zoneSpec != null && stepSpec != null);
            ushort region = ushort.Parse(Environment.GetEnvironmentVariable("OFFLINE_DAOC_REGION") ?? "0");
            string previous = Environment.CurrentDirectory;
            Environment.CurrentDirectory = root;
            var nav = PathfindingProvider.LocalPathfindingMgr;
            var lines = new List<string>();
            var zones = zoneSpec.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(item =>
            {
                int[] v = item.Split(':').Select(int.Parse).ToArray();
                return new Zone(null, (ushort)v[0], $"zone{v[0]}", v[1], v[2], v[3], v[4], (ushort)v[0], false, 0, false, 0, 0, 0, 0, 0);
            }).ToList();
            try
            {
                foreach (Zone zone in zones) LocalPathfindingMgr.LoadNavMesh(zone);
                Zone At(Vector3 p) => zones.FirstOrDefault(z => p.X >= z.XOffset && p.X < z.XOffset + z.Width && p.Y >= z.YOffset && p.Y < z.YOffset + z.Height);
                // DR-682: compare the whole walk to a boarding point, including the final corridor.
                string mode = Environment.GetEnvironmentVariable("OFFLINE_DAOC_TRAVEL_PROBE");
                bool timed = mode is "single" or "sliced";
                if (timed)
                {
                    _ = AutonomousZoneRoads.ZoneCount;
                    _ = AutonomousZoneSeams.Covers(region);
                }
                foreach (string item in stepSpec.Split(';', StringSplitOptions.RemoveEmptyEntries))
                {
                    Vector3[] ends = item.Split('>').Select(p => p.Split(',').Select(float.Parse).ToArray())
                        .Select(v => new Vector3(v[0], v[1], v[2])).ToArray();
                    Zone goalZone = At(ends[1]);
                    string report = null;
                    bool Plan()
                    {
                        Vector3 at = ends[0];
                        var crossed = new List<string> { At(at)?.ID.ToString() ?? "?" };
                        string result = "FAILED";
                        for (int hop = 0; hop < 16; hop++)
                        {
                            Zone from = At(at);
                            if (from == null) { result = "START OFF ZONES"; break; }
                            if (from == goalZone)
                            {
                                // Entering the zone is not enough: a crossing can land on a ledge apart from the goal.
                                result = AutonomousZoneItinerary.HasCompleteCorridor(nav, goalZone, at, ends[1])
                                    ? "OK" : "IN ZONE, NO PATH TO GOAL";
                                break;
                            }
                            if (!AutonomousZoneItinerary.ProbeNextStep(zones, region, from, goalZone, at, ends[1], nav, out var step, null))
                                break;
                            at = step.Outside;
                            crossed.Add(At(at)?.ID.ToString() ?? "?");
                        }
                        report = $"{item} => {result} [{string.Join(">", crossed)}] stopped at {at.X:0},{at.Y:0},{at.Z:0}";
                        return result == "OK";
                    }
                    if (!timed)
                    {
                        Plan();
                        lines.Add(report);
                        continue;
                    }
                    string time = MeasurePlan(nav, At(ends[0]), ends[0], ends[1], mode == "sliced", Plan, out _);
                    lines.Add($"{report} {time}");
                }
            }
            finally
            {
                foreach (Zone zone in zones) LocalPathfindingMgr.UnloadNavMesh(zone);
                Environment.CurrentDirectory = previous;
            }
            File.WriteAllLines(output, lines);
            TestContext.Progress.WriteLine(lines.FirstOrDefault() ?? "no trips");
        }
    }
}
