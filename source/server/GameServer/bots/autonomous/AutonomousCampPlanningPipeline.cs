using System;
using DOL.AI.Brain;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Linq;
using System.Numerics;
using System.Threading;

namespace DOL.GS
{
    public sealed partial class AutonomousWorldBotController
    {
        // No live NPC or GameBot is handed to the planning worker. Zone
        // metadata is world-lifetime data; mesh queries remain on the game loop.
        private sealed record CampMonster(string InternalId, string Name, int X, int Y, int Z,
            int EffectiveLevel, ushort CurrentRegionID, Zone CurrentZone,
            AutonomousDungeonGoalCatalog.Point DungeonPoint, bool Aggressive = false, bool Flying = false,
            // True 1.65: what the background builder needs for camp traits (AutonomousCampKnowledge)
            int AggroRange = 0, bool Caster = false, byte BodyType = 0, int Race = 0);

        // Aggressive Shrouded Isles monsters, named ones included, for the home shore check in the catalog builder.
        private static volatile (ushort RegionId, int X, int Y, int Level)[] _shroudedIslesAggressors = [];

        private static BackgroundSnapshotBuilder<CampMonster[], CampCatalogCell[]> _campBuilder;
        private static CampCatalogCell[] _campDraft;
        private static CampCatalogCell[] _campProjected;
        private static int _projectionCursor;
        // daoc-divided-linux: the navmesh projection of a batch runs on the thread pool (cold streamed tiles made one projection take 40-700 ms,
        // a batch of 128 up to 3 s inside the NPC tick); the tick only checks whether the batch is done.
        private static System.Threading.Tasks.Task _projectionTask;
        private static int _projectionEnd;
        private static readonly List<int> ProjectionWork = new(128);
        private static bool _campBuildInFlight;
        private static bool _hasCampCatalog;
        private static long _nextCampCaptureTick;
        private static long _campCapturedTick;
        private static Exception _campProjectionError;
        private static int _lastLoggedCatalogCellCount;
        private readonly record struct ProjectionKey(Zone Zone, int X, int Y, int Z, long Revision);
        // Retain only the previous/current generation, never an ever-growing
        // location cache. Live counts and levels are rebuilt for every snapshot.
        private static ConcurrentDictionary<ProjectionKey, Vector3> _previousProjections = new();
        private static ConcurrentDictionary<ProjectionKey, Vector3> _buildingProjections = new();
        private static IPathfindingMgr _projectionProvider;

        private static CampPointCache _pointCache;
        // The server runs from bin/; data/ beside it is what survives an upgrade.
        private static readonly string PointCachePath = System.IO.Path.Combine(AppContext.BaseDirectory, "..", "data", "camp-points.txt");

        private static long NavMeshSize(ushort zoneId)
        {
            var file = new System.IO.FileInfo(System.IO.Path.Join("navmesh", $"zone{zoneId:D3}.nav"));
            return file.Exists ? file.Length : 0;
        }

        private static CampPointCache LoadPointCache()
        {
            var cache = new CampPointCache(NavMeshSize);
            try { cache.Load(PointCachePath); }
            catch (Exception exception) { Log.Warn("Camp points could not be read; they are worked out again.", exception); }
            return cache;
        }

        private static void SavePointCache()
        {
            CampPointCache cache = _pointCache;
            System.Threading.Tasks.Task.Run(() =>
            {
                try { lock (cache) cache.SaveIfChanged(PointCachePath); }
                catch (Exception exception) { Log.Warn("Camp points could not be saved.", exception); }
            });
        }

        // The geometry revision each zone had when first looked at: loading a mesh and setting its doors raise it. Saved
        // points are for that state only, so a zone whose doors change afterwards is checked live again.
        private static readonly ConcurrentDictionary<ushort, long> StartRevisions = new();

        private static bool TryChooseCampPoint(Zone zone, int x, int y, int z, long revision, out Vector3 point) =>
            TryChooseWalkablePoint(zone, x, y, z, revision, out point) && AutonomousTravelNetwork.TryFixCamp(zone.ID, ref point);

        private static bool TryChooseWalkablePoint(Zone zone, int x, int y, int z, long revision, out Vector3 point)
        {
            IPathfindingMgr nav = PathfindingProvider.Instance;
            bool keep = nav.HasNavmesh(zone) && StartRevisions.GetOrAdd(zone.ID, revision) == revision;
            if (keep && _pointCache.TryGet(zone.ID, x, y, z, out Vector3? known))
            {
                point = known ?? default;
                return known.HasValue;
            }
            bool found = AutonomousRendezvousNavigation.TryChoosePoint(nav, zone, new Vector3(x, y, z), out point);
            if (keep) _pointCache.Store(zone.ID, x, y, z, found ? point : null);
            return found;
        }

        /// <summary>Called once by the NPC service owner, before actor dispatch.
        /// Pure grouping/filtering happens independently; bounded native checks
        /// run in the existing parallel phase, never across movement/door phases.</summary>
        public static void PrepareCampPlanningTick()
        {
            try { PrepareCampPlanningTickCore(); }
            catch (Exception exception)
            {
                _campDraft = _campProjected = null;
                _nextCampCaptureTick = GameLoop.GameLoopTime + 5_000;
                Log.Error("Camp snapshot capture failed; retaining the previous catalog and retrying.", exception);
            }
        }

        private static void PrepareCampPlanningTickCore()
        {
            long now = GameLoop.GameLoopTime;
            _pointCache ??= LoadPointCache();
            _campBuilder ??= new("CampSnapshotPlanner", BuildCampCatalogDraft);
            if (_campBuilder.TryTake(out CampCatalogCell[] draft, out Exception error))
            {
                _campBuildInFlight = false;
                if (error != null)
                {
                    Log.Error("Camp snapshot planning failed; retaining the previous catalog and retrying.", error);
                    _nextCampCaptureTick = now + 5_000;
                }
                else
                {
                    if (!ReferenceEquals(_projectionProvider, PathfindingProvider.Instance))
                    {
                        _previousProjections.Clear();
                        _projectionProvider = PathfindingProvider.Instance;
                    }
                    _buildingProjections = new();
                    _campDraft = draft;
                    _campProjected = new CampCatalogCell[draft.Length];
                    _projectionCursor = 0;
                    _campProjectionError = null;
                }
            }

            if (_campDraft != null)
            {
                if (_projectionTask != null)
                {
                    if (!_projectionTask.IsCompleted)
                        return;
                    _projectionTask = null;
                    _projectionCursor = _projectionEnd;
                }
                if (_campProjectionError != null)
                {
                    Log.Error("Camp navigation validation failed; retaining the previous complete catalog.", _campProjectionError);
                    _campDraft = _campProjected = null;
                    _campProjectionError = null;
                    _nextCampCaptureTick = now + 5_000;
                    return;
                }
                if (_projectionCursor < _campDraft.Length)
                {
                    int from = _projectionCursor, to = Math.Min(_campDraft.Length, from + 128);
                    _projectionEnd = to;
                    _projectionTask = System.Threading.Tasks.Task.Run(() => System.Threading.Tasks.Parallel.For(from, to,
                        new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 2 }, ProjectCamp));
                    return;
                }
                if (_projectionCursor >= _campDraft.Length)
                {
                    // Publish an entire generation, including a genuinely empty
                    // result. A worker can never expose a partly built catalog.
                    CampCatalogCell[] published = _campProjected.Where(cell => cell != null).ToArray();
                    Volatile.Write(ref _campCatalog, published);
                    if (published.Length != Interlocked.Exchange(ref _lastLoggedCatalogCellCount, published.Length))
                        Log.Info($"camp catalog: {published.Length} cells");
                    PublishCampSafeSpots(published);
                    AutonomousCampCompetition.PublishCatalogWithPools(published.Select(cell =>
                        (cell.Id, cell.RegionId, cell.X, cell.Y, cell.MonsterName, cell.LiveMobCount, cell.IsDungeon, cell.PoolMobs)));
                    AutonomousDungeonPopulationPolicy.PublishCatalog(published
                        .Where(cell => cell.IsDungeon)
                        .Select(cell => (cell.Id, cell.RegionId, cell.LiveMobCount)));
                    _previousProjections = _buildingProjections;
                    SavePointCache();
                    _hasCampCatalog = true;
                    _campDraft = _campProjected = null;
                    // Start ahead of the previous 45-second expiry, preserving
                    // freshness while projection proceeds across short batches.
                    _nextCampCaptureTick = _campCapturedTick + 40_000;
                }
            }

            if (_campBuildInFlight || _campDraft != null || now < _nextCampCaptureTick) return;
            if (ReadSleepingAreas()) return; // more next tick; the list is built once they are all read
            CampMonster[] snapshot = CaptureCampMonsters();
            _campCapturedTick = now;
            _campBuildInFlight = _campBuilder.TryRequest(snapshot);
        }

        private const long AreaReadBudgetMilliseconds = 25;
        private static int _areasReadThisRound;

        // daoc-divided-linux: creating every sleeping area in one tick stalled the server about 4 s at start, so they are
        // read a slice per tick. True while this tick read something.
        private static bool ReadSleepingAreas()
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            int read = 0;
            foreach (Region region in WorldMgr.GetAllRegions())
            {
                if (!IsCampRegion(region) || region.LazyCells is not { } lazy) continue;
                int got;
                do
                {
                    got = lazy.ReadSleeping(CampMonstersOf(region), 4);
                    read += got;
                }
                while (got > 0 && clock.ElapsedMilliseconds < AreaReadBudgetMilliseconds);
                if (clock.ElapsedMilliseconds >= AreaReadBudgetMilliseconds) break;
            }
            _areasReadThisRound += read;
            if (read == 0 && _areasReadThisRound > 0)
            {
                Log.Info($"LAZY_CAPTURE {_areasReadThisRound} sleeping areas read for the camp list");
                _areasReadThisRound = 0;
            }
            return read > 0;
        }

        private static bool IsCampRegion(Region region) =>
            region != null && (AutonomousCapnBryGoalCatalog.IsClassicOrShroudedIslesExpansion(region.Expansion) ||
                               AutonomousAtlantisPolicy.IsAtlantisRegion(region.ID));

        private static Func<GameNPC, (List<CampMonster>, List<(ushort RegionId, int X, int Y, int Level)>)> CampMonstersOf(Region region) => npc =>
        {
            var m = new List<CampMonster>();
            var a = new List<(ushort RegionId, int X, int Y, int Level)>();
            AddCampMonster(npc, region, m, a);
            return (m, a);
        };

        private static CampMonster[] CaptureCampMonsters()
        {
            var monsters = new List<CampMonster>();
            var aggressors = new List<(ushort RegionId, int X, int Y, int Level)>();
            foreach (Region region in WorldMgr.GetAllRegions())
            {
                if (!IsCampRegion(region)) continue;
                foreach (GameObject actor in region.Objects)
                {
                    if (actor is GameNPC npc)
                        AddCampMonster(npc, region, monsters, aggressors);
                }
                // daoc-divided-linux: monsters of lazy_region_mobs areas that nobody is near are not in the world: each such area is created once for a moment,
                // read the same way, and its result kept (a few hundred bytes a monster instead of 10 KB), so camps in sleeping areas still exist for bots.
                if (region.LazyCells is { } lazy)
                    foreach (object captured in lazy.CaptureSleeping(CampMonstersOf(region), 0))
                    {
                        var (m, a) = ((List<CampMonster>, List<(ushort RegionId, int X, int Y, int Level)>))captured;
                        monsters.AddRange(m);
                        aggressors.AddRange(a);
                    }
            }
            _shroudedIslesAggressors = aggressors.ToArray();
            return monsters.ToArray();
        }

        private static void AddCampMonster(GameNPC npc, Region region, List<CampMonster> monsters, List<(ushort RegionId, int X, int Y, int Level)> aggressors)
        {
            if (npc.ObjectState != GameObject.eObjectState.Active ||
                !npc.IsAlive || npc.CurrentZone == null || !IsExperienceMonster(npc)) return;
            if (AutonomousOrdinaryPveRealmPolicy.IsShroudedIsles(region.ID) &&
                npc.Brain is StandardMobBrain { AggroLevel: > 0, AggroRange: > 0 })
                aggressors.Add((region.ID, npc.X, npc.Y, npc.EffectiveLevel));
            if (npc.Name != npc.Name.ToLowerInvariant() ||
                AutonomousAuditedCampPolicy.IsBotExcludedNpc(npc)) return;
            AutonomousDungeonGoalCatalog.Point point = null;
            if (npc.CurrentZone.IsDungeon) AutonomousDungeonGoalCatalog.TryGet(npc, out point);
            monsters.Add(new(npc.InternalID ?? string.Empty, npc.Name, npc.X, npc.Y, npc.Z, npc.EffectiveLevel,
                npc.CurrentRegionID, npc.CurrentZone, point,
                // owner 2026-11-08: camps among much stronger aggressive monsters (AutonomousCampThreatPolicy)
                npc.Brain is DOL.AI.Brain.StandardMobBrain mob && mob.AggroLevel > 0 && mob.AggroRange > 0,
                // True 1.65 (its owner 2026-11-10): flyer camps are skipped by solo bots with no ranged attack (AutonomousFlyerCampPolicy)
                (npc.Flags & GameNPC.eFlags.FLYING) != 0,
                (npc.Brain as DOL.AI.Brain.IOldAggressiveBrain)?.AggroRange ?? 0,
                npc.CanCastHarmfulSpells || npc.CanCastInstantHarmfulSpells,
                (byte)Math.Min(byte.MaxValue, (int)npc.BodyType),
                npc.Race));
        }

        private static void ProjectCamp(int index)
        {
            try { ProjectCampCore(index); }
            catch (Exception exception) { Interlocked.CompareExchange(ref _campProjectionError, exception, null); }
        }

        private static void ProjectCampCore(int index)
        {
            CampCatalogCell cell = _campDraft[index];
            if (!cell.NeedsProjection)
            {
                if (PathfindingProvider.Instance.HasNavmesh(cell.Zone)) _campProjected[index] = cell;
                return;
            }
            var key = new ProjectionKey(cell.Zone, cell.X, cell.Y, cell.Z, NavigationGeometryRevision.Read(cell.Zone));
            // Reuse only exact anchor/geometry matches. Doors changing state,
            // mesh reloads, new anchors and failed projections get real checks.
            bool starter = cell.Id.StartsWith(StarterCampPrefix, StringComparison.Ordinal);
            if (starter && StarterRouteFailures.ContainsKey(key))
                return;
            if (_previousProjections.TryGetValue(key, out Vector3 point) ||
                TryChooseCampPoint(cell.Zone, cell.X, cell.Y, cell.Z, key.Revision, out point) &&
                (!starter || HasStarterRouteFromZoneHub(cell.Zone, point, key)))
            {
                _buildingProjections.TryAdd(key, point);
                _campProjected[index] = cell with
                {
                    X = (int)Math.Round(point.X), Y = (int)Math.Round(point.Y), Z = (int)Math.Round(point.Z)
                };
                return;
            }
            // owner 2026-11-08: a merged camp whose own anchor has no walkable point uses a member's anchor instead of
            // vanishing with all its members (AutonomousCampDedupe)
            int[] fallback = cell.FallbackAnchors;
            for (int i = 0; !starter && fallback != null && i + 2 < fallback.Length; i += 3)
            {
                var alternate = new ProjectionKey(cell.Zone, fallback[i], fallback[i + 1], fallback[i + 2], key.Revision);
                if (_previousProjections.TryGetValue(alternate, out point) ||
                    TryChooseCampPoint(cell.Zone, fallback[i], fallback[i + 1], fallback[i + 2], key.Revision, out point))
                {
                    _buildingProjections.TryAdd(alternate, point);
                    _campProjected[index] = cell with
                    {
                        X = (int)Math.Round(point.X), Y = (int)Math.Round(point.Y), Z = (int)Math.Round(point.Z)
                    };
                    return;
                }
            }
        }

        // Starter camps are new, unaudited live clusters, so beyond the ordinary
        // walkable-anchor projection they must also be reachable on the navmesh
        // from where bots actually arrive in that zone: a complete corridor
        // from at least one stable master in the same zone. A zone without a
        // stable master keeps the ordinary projection rule used by every camp.
        private static readonly ConcurrentDictionary<ProjectionKey, bool> StarterRouteFailures = new();
        private static readonly ConcurrentDictionary<ushort, Vector3[]> ZoneHubs = new();

        private static bool HasStarterRouteFromZoneHub(Zone zone, Vector3 point, ProjectionKey key)
        {
            IPathfindingMgr nav = PathfindingProvider.Instance;
            Vector3[] hubs = ZoneHubs.GetOrAdd(zone.ID, _ =>
            {
                var found = new List<Vector3>();
                foreach (GameStableMaster master in zone.ZoneRegion?.Objects?.OfType<GameStableMaster>() ??
                                                     Enumerable.Empty<GameStableMaster>())
                {
                    if (master?.CurrentZone != zone) continue;
                    Vector3? floor = nav.GetClosestPoint(zone, new Vector3(master.X, master.Y, master.Z), 128, 128, 256,
                        nav.DefaultFilters);
                    if (floor.HasValue) found.Add(floor.Value);
                }
                return found.ToArray();
            });
            if (hubs.Length == 0)
                return true;
            foreach (Vector3 hub in hubs)
                if (AutonomousRendezvousNavigation.CanReachFrom(nav, zone, hub, point))
                    return true;
            StarterRouteFailures[key] = true;
            return false;
        }

        public static void StopCampPlanning()
        {
            StarterRouteFailures.Clear();
            ZoneHubs.Clear();
            PrepareRvrPlanningTick();
            _campBuilder?.Dispose();
            _campBuilder = null;
            _campDraft = _campProjected = null;
            _campCatalog = [];
            PublishCampSafeSpots([]);
            AutonomousCampCompetition.PublishCatalog([]);
            AutonomousDungeonPopulationPolicy.PublishCatalog(null);
            _campBuildInFlight = _hasCampCatalog = false;
            _campProjectionError = null;
            _nextCampCaptureTick = 0;
            ProjectionWork.Clear();
            _previousProjections.Clear();
            _buildingProjections.Clear();
            _projectionProvider = null;
            _pointCache = null;
            StartRevisions.Clear();
        }
    }
}
