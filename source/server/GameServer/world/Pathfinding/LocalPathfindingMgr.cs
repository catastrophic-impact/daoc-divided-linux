using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using DOL.Logging;

namespace DOL.GS
{
    public sealed partial class LocalPathfindingMgr : PathfindingMgrBase
    {
        private class NavMeshQuery : IDisposable
        {
            private IntPtr _query;

            public NavMeshQuery(IntPtr navMesh)
            {
                if (!CreateNavMeshQuery(navMesh, ref _query))
                    throw new Exception($"Can't create {nameof(NavMeshQuery)}");
                Interlocked.Increment(ref _queriesCreated);
                Interlocked.Increment(ref _queriesLive);
            }

            public void Dispose()
            {
                Free();
                GC.SuppressFinalize(this);
            }

            // A query lost without its lease being returned (a thread killed mid-call) still gives its native memory back.
            ~NavMeshQuery() => Free();

            private void Free()
            {
                IntPtr query = Interlocked.Exchange(ref _query, IntPtr.Zero);
                if (query == IntPtr.Zero) return;
                FreeNavMeshQuery(query);
                Interlocked.Decrement(ref _queriesLive);
            }

            public static implicit operator IntPtr(NavMeshQuery query)
            {
                return query._query;
            }
        }

        private const int MAX_POLY = 256;

        private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        /// <summary>
        /// One loaded zone mesh. Leases count the queries and door updates using the native pointer: the mesh is freed
        /// only when none is left, so an idle sweep can never pull it out from under a running query.
        /// </summary>
        private sealed class ZoneMesh
        {
            public readonly Zone Zone;
            public readonly nint Ptr;
            public int Leases;        // guarded by lock (this)
            public bool Retired;      // guarded by lock (this)
            public long LastUsedMs;   // Environment.TickCount64 at the last lease taken or returned

            public ZoneMesh(Zone zone, nint ptr)
            {
                Zone = zone;
                Ptr = ptr;
                LastUsedMs = Environment.TickCount64;
            }
        }

        private const int DOOR_POLY_LIMIT = 12;
        private const int SweepIntervalMs = 60_000;

        private static readonly ConcurrentDictionary<ushort, ZoneMesh> _meshes = new();

        // navmesh_lazy_load: zones that have a .nav file (loaded on their first query), a per-zone load gate, doors
        // waiting for their zone's mesh (guarded by _doorPolyRefsLock) and the idle sweep timer.
        private static bool _lazyLoad;
        private static readonly ConcurrentDictionary<ushort, byte> _lazyAvailable = new();
        private static readonly ConcurrentDictionary<ushort, object> _loadGates = new();
        private static readonly Dictionary<ushort, List<GameDoorBase>> _pendingDoors = new();
        private static Timer _sweeper;
        private static int _traceCount; // TEMP

        /// <summary>navmesh_lazy_load is on: meshes are read on demand and freed when idle.</summary>
        public static bool LazyLoading => _lazyLoad;

        /// <summary>True while the zone's mesh is in memory.</summary>
        public static bool IsLoaded(Zone zone) => zone != null && _meshes.ContainsKey(zone.ID);

        /// <summary>With navmesh_lazy_load: frees a zone's mesh now unless a query is using it (for a one-shot task that had to read it).</summary>
        public static void ReleaseIfIdle(Zone zone)
        {
            if (_lazyLoad && zone != null && _meshes.TryGetValue(zone.ID, out ZoneMesh mesh))
                Retire(mesh);
        }

        private static readonly Dictionary<GameDoorBase, ulong[]> _doorPolyRefs = new();
        private static readonly Lock _doorPolyRefsLock = new();

        // Native Detour queries (about 0.7 MB each, MAX_NODES 16,384), pooled per zone and lent for one call.
        // Owner, 2026-10-20: they were kept per thread and zone and never freed. Every .NET pool thread that ran a
        // town-route check built its own set, which leaked when the thread retired, and every game-loop worker kept
        // one for each zone it ever touched: native memory grew about 250 MB an hour in every 600-per-realm run.
        private sealed class ZoneQueries
        {
            private readonly System.Collections.Concurrent.ConcurrentBag<NavMeshQuery> _idle = new();
            private int _idleCount;
            private volatile bool _retired;

            public NavMeshQuery Rent(nint meshPtr)
            {
                if (_idle.TryTake(out NavMeshQuery query))
                {
                    Interlocked.Decrement(ref _idleCount);
                    return query;
                }
                return new(meshPtr);
            }

            public void Return(NavMeshQuery query)
            {
                if (_retired)
                {
                    query.Dispose();
                    return;
                }
                if (Interlocked.Increment(ref _idleCount) > MaxIdleQueriesPerZone)
                {
                    // More threads than usual met in this zone at once: keep the usual number, free the rest.
                    Interlocked.Decrement(ref _idleCount);
                    query.Dispose();
                    return;
                }
                _idle.Add(query);
                if (_retired) Drain();
            }

            /// <summary>The zone's navmesh is gone: free every idle query, and each lent one when it comes back.</summary>
            public void Retire()
            {
                _retired = true;
                Drain();
            }

            private void Drain()
            {
                while (_idle.TryTake(out NavMeshQuery query))
                {
                    Interlocked.Decrement(ref _idleCount);
                    query.Dispose();
                }
            }
        }

        /// <summary>One query lent for one call; disposing it hands the query back to its zone's pool.</summary>
        private readonly ref struct QueryLease
        {
            private readonly ZoneQueries _pool;
            private readonly ZoneMesh _mesh;
            public readonly NavMeshQuery Query;
            private readonly long _tilesBefore; // daoc-divided-linux: SlowTurnLog
            public IntPtr MeshPtr => _mesh?.Ptr ?? IntPtr.Zero; // daoc-divided-linux: PathProbe

            public QueryLease(ZoneQueries pool, NavMeshQuery query, ZoneMesh mesh)
            {
                _pool = pool;
                Query = query;
                _mesh = mesh;
                _tilesBefore = SlowTurnLog.Active ? TilesRead(mesh) : -1;
            }

            public void Dispose()
            {
                // Other threads reading the same zone's tiles are counted too: close enough to name the zone and asker.
                if (_mesh != null && _tilesBefore >= 0) SlowTurnLog.AddTiles(TilesRead(_mesh) - _tilesBefore);
                if (Query != null) _pool.Return(Query);
                if (_mesh != null) Release(_mesh);
            }
        }

        private static readonly int MaxIdleQueriesPerZone = Math.Max(4, Environment.ProcessorCount);
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<ushort, ZoneQueries> _queryPools = new();
        private static long _queriesCreated;
        private static long _queriesLive;

        /// <summary>Native Detour queries alive now (SERVER_MEMORY).</summary>
        public static long LiveQueries => Interlocked.Read(ref _queriesLive);
        /// <summary>Native Detour queries made since start (SERVER_MEMORY).</summary>
        public static long QueriesCreated => Interlocked.Read(ref _queriesCreated);

        private static readonly float[] _defaultHalfExtents = GetRecastFloats(new(32f, 32f, 64f)); // 1f, 2f, 1f in recast space.
        private static readonly EDtPolyFlags[] _doorMask = [EDtPolyFlags.Door, 0];

        [LibraryImport("lib/Detour", StringMarshalling = StringMarshalling.Custom, StringMarshallingCustomType = typeof(System.Runtime.InteropServices.Marshalling.AnsiStringMarshaller))]
        [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool LoadNavMesh(string file, ref IntPtr meshPtr);

        [LibraryImport("lib/Detour")]
        [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool FreeNavMesh(IntPtr meshPtr);

        // Tile streaming: the mesh holds an index of its tiles; queries read the tiles they need, the sweep frees idle ones.
        [LibraryImport("lib/Detour", StringMarshalling = StringMarshalling.Custom, StringMarshallingCustomType = typeof(System.Runtime.InteropServices.Marshalling.AnsiStringMarshaller))]
        [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool LoadNavMeshStreaming(string file, ref IntPtr meshPtr);

        [LibraryImport("lib/Detour")]
        [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
        private static partial int SweepNavMeshTiles(IntPtr meshPtr, int maxIdleSeconds);

        [LibraryImport("lib/Detour")]
        [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
        private static partial int SetNavMeshKeepWhole(IntPtr meshPtr, [MarshalAs(UnmanagedType.I1)] bool keep);

        [LibraryImport("lib/Detour")]
        [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool GetNavStreamStats(IntPtr meshPtr, Span<long> stats);

        [LibraryImport("lib/Detour")]
        [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool CreateNavMeshQuery(IntPtr meshPtr, ref IntPtr queryPtr);

        [LibraryImport("lib/Detour")]
        [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool FreeNavMeshQuery(IntPtr queryPtr);

        [LibraryImport("lib/Detour")]
        [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
        private static partial EDtStatus PathStraight(
            IntPtr queryPtr,
            ReadOnlySpan<float> start,
            ReadOnlySpan<float> end,
            ReadOnlySpan<float> polyPickExt,
            ReadOnlySpan<EDtPolyFlags> queryFilter,
            EDtStraightPathOptions pathOptions,
            out int pointCount,
            Span<float> pointBuffer,
            Span<EDtPolyFlags> pointFlags);

        [LibraryImport("lib/Detour")]
        [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
        private static partial EDtStatus MoveAlongSurface(
            IntPtr query,
            ReadOnlySpan<float> start,
            ReadOnlySpan<float> end,
            ReadOnlySpan<float> polyPickExt,
            ReadOnlySpan<EDtPolyFlags> filter,
            Span<float> outputVector);

        [LibraryImport("lib/Detour")]
        [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
        private static partial EDtStatus FindRandomPointAroundCircle(
            IntPtr queryPtr,
            ReadOnlySpan<float> center,
            float radius,
            ReadOnlySpan<float> polyPickExt,
            ReadOnlySpan<EDtPolyFlags> queryFilter,
            Span<float> outputVector);

        [LibraryImport("lib/Detour")]
        [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
        private static partial EDtStatus FindClosestPoint(
            IntPtr queryPtr,
            ReadOnlySpan<float> center,
            ReadOnlySpan<float> polyPickExt,
            ReadOnlySpan<EDtPolyFlags> queryFilter,
            Span<float> outputVector);

        [LibraryImport("lib/Detour")]
        [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
        private static partial EDtStatus FindClosestPointInBox(
            IntPtr queryPtr,
            ReadOnlySpan<float> boxCenter,
            ReadOnlySpan<float> boxExtents,
            ReadOnlySpan<float> referencePos,
            ReadOnlySpan<EDtPolyFlags> filter,
            Span<float> outputVector);

        [LibraryImport("lib/Detour")]
        [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
        private static partial EDtStatus HasLineOfSight(
            IntPtr query,
            ReadOnlySpan<float> start,
            ReadOnlySpan<float> end,
            ReadOnlySpan<float> polyPickExt,
            ReadOnlySpan<EDtPolyFlags> queryFilters,
            [MarshalAs(UnmanagedType.I1)] out bool hasLos,
            Span<float> outputVector);

        [LibraryImport("lib/Detour")]
        [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
        private static partial EDtStatus UpdateFlags(
            IntPtr meshPtr,
            ReadOnlySpan<ulong> polyRefs,
            int polyCount,
            EDtPolyFlags flagsToRemove,
            EDtPolyFlags flagsToAdd);

        [LibraryImport("lib/Detour")]
        [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
        private static partial EDtStatus GetPolyAt(
            IntPtr queryPtr,
            ReadOnlySpan<float> center,
            ReadOnlySpan<float> polyPickExt,
            ReadOnlySpan<EDtPolyFlags> queryFilter,
            out ulong outputPolyRef,
            Span<float> outputVector);

        [LibraryImport("lib/Detour")]
        [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
        private static partial EDtStatus GetPolysInBox(
            IntPtr queryPtr,
            ReadOnlySpan<float> center,
            ReadOnlySpan<float> polyPickExt,
            ReadOnlySpan<EDtPolyFlags> queryFilter,
            Span<ulong> outputPolyRefs,
            out int outputPolyCount,
            int maxPolyCount);

        public override bool Init()
        {
            try
            {
                nint dummy = IntPtr.Zero;
                LoadNavMesh("this file does not exists!", ref dummy);
            }
            catch (Exception e)
            {
                if (log.IsErrorEnabled)
                    log.Error($"{nameof(LocalPathfindingMgr)} did not find the Detour library", e);

                return false;
            }

            if (NavmeshProperties.NAVMESH_LAZY_LOAD)
            {
                _lazyLoad = true;

                foreach (Zone zone in WorldMgr.Zones.Values)
                {
                    if (FindNavFile(zone.ID) == null)
                        continue;

                    _lazyAvailable[zone.ID] = 0;
                    zone.IsPathfindingEnabled = true; // The mesh itself is read on the first query.
                }

                _sweeper = new Timer(static _ => SweepIdle(), null, SweepIntervalMs, SweepIntervalMs);

                if (log.IsInfoEnabled)
                    log.Info($"Navmeshes load on demand: {_lazyAvailable.Count} zones have a file; an idle mesh is freed after {Math.Max(1, NavmeshProperties.NAVMESH_IDLE_UNLOAD_MINUTES)} minutes.");

                return true;
            }

            Parallel.ForEach(WorldMgr.Zones.Values, LoadNavMesh);

            if (NavmeshProperties.NAVMESH_TILE_STREAMING)
            {
                _sweeper = new Timer(static _ => SweepIdle(), null, SweepIntervalMs, SweepIntervalMs);
                _wholeZones = new Timer(static _ => KeepPlayerZonesWhole(), null, WholeZoneCheckMs, Timeout.Infinite);

                if (log.IsInfoEnabled)
                    log.Info($"Navmesh tile streaming is on: {_meshes.Count} zones indexed; an unused tile is freed after {Math.Max(30, NavmeshProperties.NAVMESH_TILE_IDLE_SECONDS)} seconds.");
            }

            return true;
        }

        private static string FindNavFile(ushort id)
        {
            string path = Path.GetFullPath(Path.Join("navmesh", $"zone{id:D3}.nav"));

            if (File.Exists(path))
                return path;

            // Fall back to old "pathing" folder for backwards compatibility.
            path = Path.GetFullPath(Path.Join("pathing", $"zone{id:D3}.nav"));
            return File.Exists(path) ? path : null;
        }

        /// <summary>Reads one zone's .nav file into native memory. Null when the file is missing or unusable.</summary>
        private static ZoneMesh ReadMesh(Zone zone)
        {
            ushort id = zone.ID;
            string path = FindNavFile(id);

            if (path == null)
            {
                if (log.IsDebugEnabled)
                    log.Debug($"Loading NavMesh failed for zone {id}! (No zone{id:D3}.nav in navmesh or pathing)");

                return null;
            }

            // DR-376: the native loader never checks its reads or addTile, so a short or damaged file loads as tiles
            // of zeros that crash Detour only when a path reaches them. Refuse such a file here.
            string invalid = NavMeshFileCheck.Problem(path);
            if (invalid != null)
            {
                if (log.IsErrorEnabled)
                    log.Error($"Loading NavMesh refused for zone {id}: {path} is damaged ({invalid}). The zone runs without a navmesh.");

                return null;
            }

            nint meshPtr = IntPtr.Zero;

            bool loaded = NavmeshProperties.NAVMESH_TILE_STREAMING ? LoadNavMeshStreaming(path, ref meshPtr) : LoadNavMesh(path, ref meshPtr);

            if (!loaded)
            {
                if (log.IsErrorEnabled)
                    log.Error($"Loading NavMesh failed for zone {id}!");

                return null;
            }

            if (meshPtr == IntPtr.Zero)
            {
                if (log.IsErrorEnabled)
                    log.Error($"Loading NavMesh failed for zone {id}! (Pointer was zero!)");

                return null;
            }

            return new ZoneMesh(zone, meshPtr);
        }

        public static void LoadNavMesh(Zone zone)
        {
            ZoneMesh mesh = ReadMesh(zone);

            if (mesh == null)
                return;

            if (log.IsInfoEnabled)
                log.Info($"Loading NavMesh successful for zone {zone.ID}");

            _meshes[zone.ID] = mesh;
            zone.IsPathfindingEnabled = true;
            NavigationGeometryRevision.Changed(zone);
        }

        /// <summary>navmesh_lazy_load: reads a zone's mesh on the first query that needs it (one thread loads, the others wait).</summary>
        private static bool LoadLazily(Zone zone)
        {
            object gate = _loadGates.GetOrAdd(zone.ID, static _ => new object());

            lock (gate)
            {
                if (_meshes.ContainsKey(zone.ID))
                    return true;

                long started = Environment.TickCount64;
                ZoneMesh mesh = ReadMesh(zone);

                if (mesh == null)
                {
                    // Unreadable: stop asking on every query.
                    _lazyAvailable.TryRemove(zone.ID, out _);
                    zone.IsPathfindingEnabled = false;
                    return false;
                }

                _meshes[zone.ID] = mesh;
                if ((_meshes.Count == 14 || _meshes.Count == 30 || _meshes.Count == 60) && log.IsInfoEnabled) log.Info("TEMP-NAVTRACE zone " + zone.ID + "\n" + Environment.StackTrace); // TEMP
                ApplyPendingDoors(zone);
                NavigationGeometryRevision.Changed(zone);

                if (log.IsInfoEnabled)
                    log.Info($"Loaded NavMesh for zone {zone.ID} on demand in {Environment.TickCount64 - started} ms ({_meshes.Count} zones loaded)");

                return true;
            }
        }

        /// <summary>Takes a lease on a zone's mesh, loading it first when navmesh_lazy_load is on. Pair with Release.</summary>
        private static bool TryAcquire(Zone zone, out ZoneMesh mesh)
        {
            mesh = null;

            if (zone == null)
                return false;

            for (int attempt = 0; attempt < 3; attempt++)
            {
                if (!_meshes.TryGetValue(zone.ID, out mesh))
                {
                    if (!_lazyLoad || !_lazyAvailable.ContainsKey(zone.ID) || !LoadLazily(zone))
                        return false;

                    continue;
                }

                lock (mesh)
                {
                    if (!mesh.Retired)
                    {
                        mesh.Leases++;
                        mesh.LastUsedMs = Environment.TickCount64;
                        return true;
                    }
                }
            }

            mesh = null;
            return false;
        }

        private static void Release(ZoneMesh mesh)
        {
            lock (mesh)
            {
                mesh.Leases--;
                mesh.LastUsedMs = Environment.TickCount64;
            }
        }

        /// <summary>A lazily loaded zone's doors register here until the mesh exists, then get their polygons and flags.</summary>
        private static void ApplyPendingDoors(Zone zone)
        {
            lock (_doorPolyRefsLock)
            {
                if (!_pendingDoors.Remove(zone.ID, out List<GameDoorBase> doors))
                    return;

                foreach (GameDoorBase door in doors)
                {
                    ulong[] polyRefs = GetNearestPolys(zone, new(door.X, door.Y, door.Z), _doorMask, DOOR_POLY_LIMIT);

                    if (polyRefs.Length == 0)
                    {
                        if (log.IsWarnEnabled)
                            log.Warn($"Door {door.DoorId} ({door.Name}) found no navmesh polygons in zone {zone.ID} when its mesh loaded.");

                        continue;
                    }

                    _doorPolyRefs[door] = polyRefs;
                    UpdateDoorFlags(zone, door);
                }
            }
        }

        /// <summary>Frees a zone's mesh when no query holds it (or at once with force). False if it is still in use.</summary>
        private static bool Retire(ZoneMesh mesh, bool force = false)
        {
            ushort id = mesh.Zone.ID;

            lock (mesh)
            {
                if (mesh.Retired || (mesh.Leases != 0 && !force))
                    return false;

                // Inside the lock: no query can start on this mesh, and the pool of queries built on it is gone before
                // any new mesh for the zone can be read.
                mesh.Retired = true;
                _meshes.TryRemove(new KeyValuePair<ushort, ZoneMesh>(id, mesh));

                if (_queryPools.TryRemove(id, out ZoneQueries queries))
                    queries.Retire();
            }

            if (_lazyLoad)
            {
                // The runtime door flags lived in the freed mesh: park the doors until the next load re-applies them.
                lock (_doorPolyRefsLock)
                {
                    List<GameDoorBase> zoneDoors = null;

                    foreach (GameDoorBase door in _doorPolyRefs.Keys)
                    {
                        if (door.CurrentZone != mesh.Zone)
                            continue;

                        (zoneDoors ??= new()).Add(door);
                    }

                    if (zoneDoors != null)
                    {
                        foreach (GameDoorBase door in zoneDoors)
                            _doorPolyRefs.Remove(door);

                        if (!_pendingDoors.TryGetValue(id, out List<GameDoorBase> pending))
                            _pendingDoors[id] = pending = new();

                        pending.AddRange(zoneDoors);
                    }
                }
            }

            NavigationGeometryRevision.Changed(mesh.Zone);
            FreeNavMesh(mesh.Ptr);
            return true;
        }

        private static void SweepIdle()
        {
            try
            {
                long idleMs = Math.Max(1, NavmeshProperties.NAVMESH_IDLE_UNLOAD_MINUTES) * 60_000L;
                long now = Environment.TickCount64;
                int freed = 0;

                foreach (ZoneMesh mesh in _meshes.Values)
                {
                    if (_lazyLoad && now - Volatile.Read(ref mesh.LastUsedMs) >= idleMs && Retire(mesh))
                        freed++;
                }

                if (NavmeshProperties.NAVMESH_TILE_STREAMING)
                    SweepIdleTiles();

                if (freed > 0 && log.IsInfoEnabled)
                    log.Info($"Freed {freed} idle NavMeshes ({_meshes.Count} zones still loaded)");
            }
            catch (Exception e)
            {
                if (log.IsErrorEnabled)
                    log.Error("Navmesh idle sweep failed", e);
            }
        }

        /// <summary>How close to a zone a player must be for it to be read whole: it is ready before they cross the border.</summary>
        public const int WholeZoneMargin = 8_192;
        // A zone stays whole this long after the last player left, so walking along a border does not reload it.
        private const long WholeZoneLingerMs = 120_000;
        private const int WholeZoneCheckMs = 3_000;
        private static Timer _wholeZones;
        private static readonly int NavSlowMilliseconds = int.TryParse(Environment.GetEnvironmentVariable("DAOC_NAV_SLOW_MS"), out int slow) ? slow : 200;
        private static readonly Dictionary<ushort, long> _wholeSince = new(); // zone -> last time a player was near; one check at a time

        /// <summary>The points that decide which zones are near a position: itself and eight around it. Pure.</summary>
        public static IEnumerable<(int X, int Y)> WholeZoneProbes(int x, int y)
        {
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                    yield return (x + dx * WholeZoneMargin, y + dy * WholeZoneMargin);
        }

        // Player positions are read on the game thread; the map files are read on a pool thread.
        private static void KeepPlayerZonesWhole()
        {
            NpcService.Instance.Post(static _ =>
            {
                HashSet<ushort> near = ZonesNearPlayers();
                ThreadPool.QueueUserWorkItem(static zones => ApplyWholeZones((HashSet<ushort>)zones), near);
            }, 0);
        }

        private static HashSet<ushort> ZonesNearPlayers()
        {
            var near = new HashSet<ushort>();

            if (!NavmeshProperties.NAVMESH_WHOLE_ZONES_NEAR_PLAYERS)
                return near;

            foreach (GamePlayer player in ClientService.Instance.GetPlayers())
            {
                Region region = player.CurrentRegion;

                if (region == null)
                    continue;

                foreach ((int x, int y) in WholeZoneProbes(player.X, player.Y))
                {
                    if (region.GetZone(x, y) is { } zone)
                        near.Add(zone.ID);
                }
            }

            // For measuring without a client: zone ids to treat as if a player were there.
            foreach (string id in (Environment.GetEnvironmentVariable("DAOC_NAV_WHOLE_ZONES") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                if (ushort.TryParse(id, out ushort forced))
                    near.Add(forced);
            }

            return near;
        }

        private static void ApplyWholeZones(HashSet<ushort> near)
        {
            try
            {
                long now = Environment.TickCount64;

                foreach (ushort id in near)
                {
                    bool already = _wholeSince.ContainsKey(id);
                    _wholeSince[id] = now;

                    if (!already)
                        SetWhole(id, true);
                }

                foreach (ushort id in _wholeSince.Where(p => now - p.Value >= WholeZoneLingerMs).Select(p => p.Key).ToArray())
                {
                    _wholeSince.Remove(id);
                    SetWhole(id, false);
                }
            }
            catch (Exception e)
            {
                if (log.IsErrorEnabled)
                    log.Error("Keeping player zones whole failed", e);
            }
            finally
            {
                // The next check is only set once this one is done, so two never run at once.
                try { _wholeZones?.Change(WholeZoneCheckMs, Timeout.Infinite); }
                catch (ObjectDisposedException) { }
            }
        }

        private static void SetWhole(ushort id, bool keep)
        {
            if (!TryAcquire(WorldMgr.GetZone(id), out ZoneMesh mesh))
                return;

            try
            {
                long started = Environment.TickCount64;
                int read = SetNavMeshKeepWhole(mesh.Ptr, keep);

                if (log.IsInfoEnabled)
                    log.Info(keep
                        ? $"NAV_WHOLE zone {id} kept whole for a nearby player ({read} tiles read in {Environment.TickCount64 - started} ms)"
                        : $"NAV_WHOLE zone {id} released");
            }
            finally
            {
                Release(mesh);
            }
        }

        /// <summary>Tile streaming: frees tiles nobody has queried for navmesh_tile_idle_seconds, zone by zone.</summary>
        private static void SweepIdleTiles()
        {
            int maxIdle = Math.Max(30, NavmeshProperties.NAVMESH_TILE_IDLE_SECONDS);
            int freedTiles = 0;
            long tilesLoaded = 0, bytesLoaded = 0;
            Span<long> stats = stackalloc long[5];

            foreach (ZoneMesh mesh in _meshes.Values)
            {
                // A lease that leaves LastUsedMs alone: this sweep must not keep an idle zone's mesh alive.
                lock (mesh)
                {
                    if (mesh.Retired)
                        continue;

                    mesh.Leases++;
                }

                try
                {
                    freedTiles += SweepNavMeshTiles(mesh.Ptr, maxIdle);

                    if (GetNavStreamStats(mesh.Ptr, stats))
                    {
                        tilesLoaded += stats[1];
                        bytesLoaded += stats[2];
                    }
                }
                finally
                {
                    lock (mesh)
                        mesh.Leases--;
                }
            }

            if (log.IsInfoEnabled)
                log.Info($"Navmesh tiles: {tilesLoaded} in memory ({bytesLoaded / 1048576} MB), {freedTiles} idle ones freed.");
        }

        public static void UnloadNavMesh(Zone zone)
        {
            if (!_meshes.TryGetValue(zone.ID, out ZoneMesh mesh))
                return;

            zone.IsPathfindingEnabled = false;
            Retire(mesh, force: true);
        }

        public override void Stop()
        {
            _sweeper?.Dispose();
            _sweeper = null;
            _wholeZones?.Dispose();
            _wholeZones = null;
            _wholeSince.Clear();

            foreach (ushort zoneId in _queryPools.Keys)
                if (_queryPools.TryRemove(zoneId, out ZoneQueries queries))
                    queries.Retire();

            foreach (ZoneMesh mesh in _meshes.Values)
                FreeNavMesh(mesh.Ptr);

            _meshes.Clear();
        }

        public override bool RegisterDoor(GameDoorBase door)
        {
            const int MAX_DOOR_POLYS = DOOR_POLY_LIMIT;

            Zone zone = door.CurrentZone;

            if (zone == null)
                return false;

            if (_lazyLoad && _lazyAvailable.ContainsKey(zone.ID))
            {
                // Do not read a whole zone's mesh just to register one door: wait for the zone's first query.
                lock (_doorPolyRefsLock)
                {
                    if (!_meshes.ContainsKey(zone.ID))
                    {
                        if (!_pendingDoors.TryGetValue(zone.ID, out List<GameDoorBase> pending))
                            _pendingDoors[zone.ID] = pending = new();

                        if (!pending.Contains(door))
                            pending.Add(door);

                        return true;
                    }
                }
            }

            ulong[] polyRefs = GetNearestPolys(zone, new(door.X, door.Y, door.Z), _doorMask, MAX_DOOR_POLYS);

            if (polyRefs.Length == 0)
                return false;

            lock (_doorPolyRefsLock)
            {
                _doorPolyRefs.Add(door, polyRefs);
            }

            UpdateDoorFlags(zone, door);
            return true;
        }

        public override bool UpdateDoorFlags(GameDoorBase door)
        {
            Zone zone = door.CurrentZone;

            return zone != null && UpdateDoorFlags(zone, door);
        }

        private static bool UpdateDoorFlags(Zone zone, GameDoorBase door)
        {
            ulong[] polyRef;

            lock (_doorPolyRefsLock)
            {
                if (!_doorPolyRefs.TryGetValue(door, out polyRef))
                    return _pendingDoors.TryGetValue(zone.ID, out List<GameDoorBase> pending) && pending.Contains(door); // Applied when its mesh loads.
            }

            if (!TryAcquire(zone, out ZoneMesh mesh))
                return false;

            bool updated;

            try
            {
                updated = UpdateDoorFlags(mesh.Ptr, polyRef, door);
            }
            finally
            {
                Release(mesh);
            }

            if (updated) NavigationGeometryRevision.Changed(zone);
            return updated;
        }

        private static bool UpdateDoorFlags(nint meshPtr, ulong[] polyRefs, GameDoorBase door)
        {
            bool isBlockingDoor = door.State is eDoorState.Closed && !door.CanBeOpenedViaInteraction;
            EDtPolyFlags flagsToRemove = isBlockingDoor ? EDtPolyFlags.Door : EDtPolyFlags.BlockingDoor;
            EDtPolyFlags flagsToAdd = isBlockingDoor ? EDtPolyFlags.BlockingDoor : EDtPolyFlags.Door;
            EDtStatus status = UpdateFlags(meshPtr, polyRefs, polyRefs.Length, flagsToRemove, flagsToAdd);

            return (status & EDtStatus.DT_SUCCESS) != 0;
        }

        /// <summary>daoc-divided-linux: tiles this zone's mesh has read from disk so far (0 without tile streaming).</summary>
        private static long TilesRead(ZoneMesh mesh)
        {
            Span<long> stats = stackalloc long[5];
            return GetNavStreamStats(mesh.Ptr, stats) ? stats[1] : 0;
        }

        private static QueryLease RentQuery(Zone zone)
        {
            long waited = SlowTurnLog.Active ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            bool acquired = TryAcquire(zone, out ZoneMesh mesh);
            if (waited != 0)
                SlowTurnLog.AddMeshWait(System.Diagnostics.Stopwatch.GetTimestamp() - waited);
            if (!acquired)
                return default;

            try
            {
                ZoneQueries pool = _queryPools.GetOrAdd(zone.ID, static _ => new());
                return new(pool, pool.Rent(mesh.Ptr), mesh);
            }
            catch
            {
                Release(mesh);
                throw;
            }
        }

        [LibraryImport("lib/Detour")]
        [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
        private static partial void SetPathSearchLimit(int maxNodes, int maxPad);

        /// <summary>Test and measurement tools only: this limit instead of the one for whoever is asking.</summary>
        public static (int Nodes, int Pad)? SearchLimitOverride;

        /// <summary>
        /// The one limit on how much a search may cost, here because every path search goes through this class.
        /// Bots are limited during their own turns; monsters, and the server's own startup checks (whose answers are
        /// kept), are not. A search that hits the limit answers "partial".
        /// </summary>
        private static (int Nodes, int Pad) SearchLimit() => SearchLimitOverride ??
            (NavQueryProfile.Actor is GameBot
                ? (NavmeshProperties.NAVMESH_BOT_SEARCH_NODES, NavmeshProperties.NAVMESH_BOT_SEARCH_PAD) : (0, 0));

        /// <summary>True on this thread when the last search asked for was refused, not run: its "no way" is not a fact about the map.</summary>
        [ThreadStatic] public static bool LastSearchRefused;

        /// <summary>The rule that keeps bots from searching a long way: they follow the travel network there. Pure.</summary>
        public static bool RefusesLongSearch(bool bot, double distance, int limit, bool zoneHasNetwork, bool networkStretch,
            bool ordinaryFilters) =>
            bot && limit > 0 && distance >= limit && zoneHasNetwork && !networkStretch && ordinaryFilters;

        public override PathfindingResult GetPathStraight(Zone zone, Vector3 start, Vector3 end, EDtPolyFlags[] filters, Span<WrappedPathfindingNode> destination)
        {
            // Door detours keep their own filters and still search; Darkness Falls has its own strict navigation.
            double apart = Vector3.Distance(start, end);
            LastSearchRefused = NavQueryProfile.Actor is GameBot && apart >= NavmeshProperties.NAVMESH_BOT_LONG_SEARCH &&
                RefusesLongSearch(true, apart, NavmeshProperties.NAVMESH_BOT_LONG_SEARCH,
                    zone.ZoneRegion?.ID != AutonomousDarknessFallsPolicy.RegionId && AutonomousTravelNetwork.Covers(zone),
                    AutonomousTravelNetwork.IsStretch(zone, start, end), ReferenceEquals(filters, DefaultFilters));
            if (LastSearchRefused)
            {
                if (PathProbe.Enabled) SearchLedger.Refuse();
                return new(PathfindingStatus.NoPathFound, 0);
            }

            long probeStart = PathProbe.Enabled ? System.Diagnostics.Stopwatch.GetTimestamp() : 0; // daoc-divided-linux: PathProbe
            using QueryLease lease = RentQuery(zone);
            long probeRent = PathProbe.Enabled ? System.Diagnostics.Stopwatch.GetTimestamp() - probeStart : 0;
            long probeTiles = 0;
            if (PathProbe.Enabled && lease.MeshPtr != IntPtr.Zero)
            {
                Span<long> before = stackalloc long[5];
                if (GetNavStreamStats(lease.MeshPtr, before)) probeTiles = before[1];
            }
            NavMeshQuery query = lease.Query;
            if (query == null)
                return new(PathfindingStatus.NoPathFound, 0);

            Span<float> startFloats = stackalloc float[3];
            FillRecastFloats(start, startFloats);

            Span<float> endFloats = stackalloc float[3];
            FillRecastFloats(end, endFloats);

            EDtStraightPathOptions options = EDtStraightPathOptions.DT_STRAIGHTPATH_ALL_CROSSINGS;

            float[] rentedBuffer = ArrayPool<float>.Shared.Rent(MAX_POLY * 3);
            EDtPolyFlags[] rentedFlags = ArrayPool<EDtPolyFlags>.Shared.Rent(MAX_POLY);

            try
            {
                Span<float> buffer = rentedBuffer.AsSpan(0, MAX_POLY * 3);
                Span<EDtPolyFlags> flags = rentedFlags.AsSpan(0, MAX_POLY);

                (int limitNodes, int limitPad) = SearchLimit();
                SetPathSearchLimit(limitNodes, limitPad);
                long profiled = NavQueryProfile.Start();
                EDtStatus status = PathStraight(query, startFloats, endFloats, _defaultHalfExtents, filters, options, out int numNodes, buffer, flags);
                NavQueryProfile.Stop(NavQueryProfile.Kind.PathStraight, profiled);
                if (PathProbe.Enabled)
                {
                    long queryTicks = System.Diagnostics.Stopwatch.GetTimestamp() - profiled;
                    long after = probeTiles;
                    if (lease.MeshPtr != IntPtr.Zero)
                    {
                        Span<long> st = stackalloc long[5];
                        if (GetNavStreamStats(lease.MeshPtr, st)) after = st[1];
                    }
                    if (queryTicks > System.Diagnostics.Stopwatch.Frequency * NavSlowMilliseconds / 1000 && log.IsInfoEnabled) // NAV_SLOW: which zone a slow search is in
                        log.Info($"NAV_SLOW zone={zone.ID} region={zone.ZoneRegion?.ID} ms={queryTicks * 1000 / System.Diagnostics.Stopwatch.Frequency} tilesRead={after - probeTiles} straight={(int)Vector3.Distance(start, end)} {NavQueryProfile.DescribeAsker()}");
                    SearchLedger.Record(Vector3.Distance(start, end), after - probeTiles, queryTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency,
                        (status & EDtStatus.DT_SUCCESS) == 0 || (status & EDtStatus.DT_PARTIAL_RESULT) != 0, limitNodes > 0 || limitPad > 0);
                    PathProbe.Record(zone.ID, start, end, probeRent, queryTicks, after - probeTiles, (status & EDtStatus.DT_SUCCESS) == 0,
                        (status & EDtStatus.DT_PARTIAL_RESULT) != 0);
                }

                if ((status & EDtStatus.DT_SUCCESS) == 0)
                    return new(PathfindingStatus.NoPathFound, 0);

                if (destination.Length < numNodes)
                    return new(PathfindingStatus.BufferTooSmall, numNodes);

                // ALL_CROSSINGS emits one node per polygon edge crossed. Where several
                // polygons share a vertex (a four-tile corner on the Iarnwood slope has
                // five) those crossings coincide, giving the same point two or three
                // times. A zero-length step has no direction, so line-of-sight checks
                // toward it fail and actors stalled on the corner. Merge them.
                for (int i = 0; i < numNodes; i++)
                    destination[i] = new(new(buffer[i * 3 + 0] * INV_FACTOR, buffer[i * 3 + 2] * INV_FACTOR, buffer[i * 3 + 1] * INV_FACTOR), flags[i]);
                int kept = MergeCoincidentNodes(destination, numNodes);

                PathfindingStatus pathfindingStatus = (status & EDtStatus.DT_PARTIAL_RESULT) != 0 ? PathfindingStatus.PartialPathFound : PathfindingStatus.PathFound;
                return new(pathfindingStatus, kept);
            }
            finally
            {
                ArrayPool<float>.Shared.Return(rentedBuffer);
                ArrayPool<EDtPolyFlags>.Shared.Return(rentedFlags);
            }
        }

        [LibraryImport("lib/Detour")]
        [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
        private static partial EDtStatus MoveAlongSurfaceGrounded(IntPtr query, ReadOnlySpan<float> start,
            ReadOnlySpan<float> end, ReadOnlySpan<float> polyPickExt, ReadOnlySpan<EDtPolyFlags> filter, Span<float> outputVector);

        public Vector3? GetMoveAlongSurfaceGrounded(Zone zone, Vector3 start, Vector3 end, EDtPolyFlags[] filters)
        {
            using QueryLease lease = RentQuery(zone);
            NavMeshQuery query = lease.Query;
            if (query == null) return null;
            Span<float> a = stackalloc float[3], b = stackalloc float[3], result = stackalloc float[3];
            FillRecastFloats(start, a);
            FillRecastFloats(end, b);
            EDtStatus status = MoveAlongSurfaceGrounded(query, a, b, _defaultHalfExtents, filters, result);
            return (status & EDtStatus.DT_SUCCESS) == 0 ? null :
                new(result[0] * INV_FACTOR, result[2] * INV_FACTOR, result[1] * INV_FACTOR);
        }

        public override Vector3? GetMoveAlongSurface(Zone zone, Vector3 start, Vector3 end, EDtPolyFlags[] filters)
        {
            // Confusing name, see Detour docs for what it does.
            // Should not be used for pathfinding, only for small adjustments to positions.

            using QueryLease lease = RentQuery(zone);
            NavMeshQuery query = lease.Query;
            if (query == null)
                return null;

            Span<float> startFloats = stackalloc float[3];
            FillRecastFloats(start, startFloats);

            Span<float> endFloats = stackalloc float[3];
            FillRecastFloats(end, endFloats);

            Span<float> outVec = stackalloc float[3];
            long profiled = NavQueryProfile.Start();
            EDtStatus status = MoveAlongSurface(query, startFloats, endFloats, _defaultHalfExtents, filters, outVec);
            NavQueryProfile.Stop(NavQueryProfile.Kind.OtherQuery, profiled);

            return (status & EDtStatus.DT_SUCCESS) == 0 ? null : new(outVec[0] * INV_FACTOR, outVec[2] * INV_FACTOR, outVec[1] * INV_FACTOR);
        }

        public override Vector3? GetRandomPoint(Zone zone, Vector3 position, float radius, EDtPolyFlags[] filters)
        {
            using QueryLease lease = RentQuery(zone);
            NavMeshQuery query = lease.Query;
            if (query == null)
                return null;

            Span<float> center = stackalloc float[3];
            FillRecastFloats(position, center);

            Span<float> outVec = stackalloc float[3];
            long profiled = NavQueryProfile.Start();
            EDtStatus status = FindRandomPointAroundCircle(query, center, radius * CONVERSION_FACTOR, _defaultHalfExtents, filters, outVec);
            NavQueryProfile.Stop(NavQueryProfile.Kind.OtherQuery, profiled);

            return (status & EDtStatus.DT_SUCCESS) == 0 ? null : new(outVec[0] * INV_FACTOR, outVec[2] * INV_FACTOR, outVec[1] * INV_FACTOR);
        }

        public override Vector3? GetClosestPoint(Zone zone, Vector3 position, EDtPolyFlags[] filters)
        {
            using QueryLease lease = RentQuery(zone);
            NavMeshQuery query = lease.Query;
            if (query == null)
                return null;

            Span<float> center = stackalloc float[3];
            FillRecastFloats(position, center);

            Span<float> outVec = stackalloc float[3];
            long profiled = NavQueryProfile.Start();
            EDtStatus status = FindClosestPoint(query, center, _defaultHalfExtents, filters, outVec);
            NavQueryProfile.Stop(NavQueryProfile.Kind.ClosestPoint, profiled);

            return (status & EDtStatus.DT_SUCCESS) == 0 ? null : new(outVec[0] * INV_FACTOR, outVec[2] * INV_FACTOR, outVec[1] * INV_FACTOR);
        }

        public override Vector3? GetClosestPoint(Zone zone, Vector3 position, float xRange, float yRange, float zRange, EDtPolyFlags[] filters)
        {
            using QueryLease lease = RentQuery(zone);
            NavMeshQuery query = lease.Query;
            if (query == null)
                return null;

            Span<float> center = stackalloc float[3];
            FillRecastFloats(position, center);

            Span<float> polyPickEx = stackalloc float[3];
            FillRecastFloats(new(xRange, yRange, zRange), polyPickEx);

            Span<float> outVec = stackalloc float[3];
            long profiled = NavQueryProfile.Start();
            EDtStatus status = FindClosestPoint(query, center, polyPickEx, filters, outVec);
            NavQueryProfile.Stop(NavQueryProfile.Kind.ClosestPoint, profiled);

            return (status & EDtStatus.DT_SUCCESS) == 0 ? null : new(outVec[0] * INV_FACTOR, outVec[2] * INV_FACTOR, outVec[1] * INV_FACTOR);
        }

        public override Vector3? GetClosestPointInBounds(Zone zone, Vector3 origin, Vector3 minOffset, Vector3 maxOffset, EDtPolyFlags[] filters)
        {
            if (minOffset.X > maxOffset.X || minOffset.Y > maxOffset.Y || minOffset.Z > maxOffset.Z)
                throw new ArgumentException($"{nameof(minOffset)} must be <= {nameof(maxOffset)} in all components");

            using QueryLease lease = RentQuery(zone);
            NavMeshQuery query = lease.Query;
            if (query == null)
                return null;

            Vector3 relativeCenter = (minOffset + maxOffset) * 0.5f;
            Vector3 worldCenter = origin + relativeCenter;
            Vector3 extents = (maxOffset - minOffset) * 0.5f;

            Span<float> centerArr = stackalloc float[3];
            FillRecastFloats(worldCenter, centerArr);

            Span<float> extentsArr = stackalloc float[3];
            FillRecastFloats(extents, extentsArr);

            Span<float> refPosArr = stackalloc float[3];
            FillRecastFloats(origin, refPosArr);

            Span<float> outVec = stackalloc float[3];
            EDtStatus status = FindClosestPointInBox(query, centerArr, extentsArr, refPosArr, filters, outVec);

            return (status & EDtStatus.DT_SUCCESS) == 0 ?  null : new(outVec[0] * INV_FACTOR, outVec[2] * INV_FACTOR, outVec[1] * INV_FACTOR);
        }

        public override Vector3? GetRoofAbove(Zone zone, Vector3 position, float maxHeight, EDtPolyFlags[] filters)
        {
            const float RADIUS = 3f;

            return GetClosestPointInBounds(
                zone, position,
                new(-RADIUS, -RADIUS, 20f), // Slightly above current position to avoid getting the current floor.
                new(RADIUS, RADIUS, maxHeight),
                filters
            );
        }

        public override Vector3? GetFloorBeneath(Zone zone, Vector3 position, float maxDepth, EDtPolyFlags[] filters)
        {
            const float RADIUS = 3f;

            return GetClosestPointInBounds(
                zone, position,
                new(-RADIUS, -RADIUS, -maxDepth),
                new(RADIUS, RADIUS, 20f), // Slightly above current position to allow getting the current floor.
                filters
            );
        }

        public override bool TrySnapToMesh(Zone zone, ref Vector3 position, float range)
        {
            Vector3? closestPoint = PathfindingProvider.Instance.GetClosestPoint(
                zone,
                position,
                range,
                range,
                range,
                PathfindingProvider.Instance.DefaultFilters);

            if (!closestPoint.HasValue)
                return false;

            position = closestPoint.Value;
            return true;
        }

        public override bool HasLineOfSight(Zone zone, Vector3 position, Vector3 target, EDtPolyFlags[] filters)
        {
            using QueryLease lease = RentQuery(zone);
            NavMeshQuery query = lease.Query;
            if (query == null)
                return false;

            Span<float> startFloats = stackalloc float[3];
            FillRecastFloats(position, startFloats);

            Span<float> endFloats = stackalloc float[3];
            FillRecastFloats(target, endFloats);

            Span<float> outVec = stackalloc float[3];
            EDtStatus status = HasLineOfSight(query, startFloats, endFloats, _defaultHalfExtents, filters, out bool hasLos, outVec);
            if ((status & EDtStatus.DT_SUCCESS) != 0 && hasLos)
                return true;

            // A ray starting exactly on a vertex shared by several polygons can start
            // in a neighbour whose edge is a wall, and report no sight to a point that
            // is plainly visible (seen at the Iarnwood four-tile corner). Retry once from
            // 2 units along the same ray; the ray itself is unchanged.
            Vector3 direction = target - position;
            if (direction.LengthSquared() <= VERTEX_RETRY_MIN_DISTANCE * VERTEX_RETRY_MIN_DISTANCE)
                return false;
            FillRecastFloats(position + Vector3.Normalize(direction) * VERTEX_RETRY_OFFSET, startFloats);
            status = HasLineOfSight(query, startFloats, endFloats, _defaultHalfExtents, filters, out hasLos, outVec);
            return (status & EDtStatus.DT_SUCCESS) != 0 && hasLos;
        }

        public const float DUPLICATE_NODE_DISTANCE = 1f;

        /// <summary>
        /// Merges consecutive nodes less than 1 unit apart into the first (flags combined, so a
        /// door crossing is kept). The final node is always kept. Returns the new count.
        /// </summary>
        public static int MergeCoincidentNodes(Span<WrappedPathfindingNode> nodes, int count)
        {
            int kept = 0;
            for (int i = 0; i < count; i++)
            {
                WrappedPathfindingNode node = nodes[i];
                if (kept > 0 && i < count - 1 &&
                    Vector3.DistanceSquared(nodes[kept - 1].Position, node.Position) < DUPLICATE_NODE_DISTANCE * DUPLICATE_NODE_DISTANCE)
                {
                    nodes[kept - 1] = new(nodes[kept - 1].Position, nodes[kept - 1].Flags | node.Flags);
                    continue;
                }
                nodes[kept++] = node;
            }
            return kept;
        }
        public const float VERTEX_RETRY_OFFSET = 2f;
        public const float VERTEX_RETRY_MIN_DISTANCE = 4f;

        private static Vector3? GetNearestPoly(Zone zone, Vector3 point, EDtPolyFlags[] filters, out ulong polyRef)
        {
            polyRef = 0;

            using QueryLease lease = RentQuery(zone);
            NavMeshQuery query = lease.Query;
            if (query == null)
                return null;

            Span<float> center = stackalloc float[3];
            FillRecastFloats(point, center);

            Span<float> outVec = stackalloc float[3];
            EDtStatus status = GetPolyAt(query, center, _defaultHalfExtents, filters, out polyRef, outVec);

            return (status & EDtStatus.DT_SUCCESS) == 0 || polyRef == 0 ? null : new(outVec[0] * INV_FACTOR, outVec[2] * INV_FACTOR, outVec[1] * INV_FACTOR);
        }

        private static ulong[] GetNearestPolys(Zone zone, Vector3 point, EDtPolyFlags[] filters, int maxPolyCount)
        {
            using QueryLease lease = RentQuery(zone);
            NavMeshQuery query = lease.Query;
            if (query == null)
                return [];

            Span<float> center = stackalloc float[3];
            FillRecastFloats(point, center);

            Span<float> extents = stackalloc float[3];
            FillRecastFloats(new(64f, 64f, 128f), extents);

            Span<ulong> polyRefs = stackalloc ulong[maxPolyCount];
            EDtStatus status = GetPolysInBox(query, center, extents, filters, polyRefs, out int outputPolyCount, maxPolyCount);

            if ((status & EDtStatus.DT_BUFFER_TOO_SMALL) != 0)
            {
                if (log.IsWarnEnabled)
                    log.Warn($"{nameof(GetNearestPolys)} found more than {maxPolyCount} polygons near point {point} in zone {zone.ID}");
            }

            return (status & EDtStatus.DT_SUCCESS) == 0 || outputPolyCount == 0 ? [] : polyRefs[..outputPolyCount].ToArray();
        }

        public override bool HasNavmesh(Zone zone)
        {
            return zone != null && (_meshes.ContainsKey(zone.ID) || (_lazyLoad && _lazyAvailable.ContainsKey(zone.ID)));
        }

        public override bool IsAvailable => true;
    }
}
