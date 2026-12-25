using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using DOL.Database;
using DOL.AI.Brain;
using DOL.GS.ServerProperties;
using DOL.Logging;

namespace DOL.GS
{
    /// <summary>The regions that create their mobs lazily (ServerProperty lazy_region_mobs).</summary>
    public static class LazyRegionMobs
    {
        private static HashSet<int> _regions;
        private static bool _all;
        private static readonly List<Region> Active = new();
        private static Timer _timer;
        private static Logger _log;
        private static Logger Log => _log ??= LoggerManager.Create(typeof(LazyRegionMobs));

        /// <summary>The region IDs in a semi-colon list; blanks and junk are ignored. Pure.</summary>
        public static HashSet<int> Parse(string list)
        {
            var set = new HashSet<int>();
            foreach (string part in (list ?? string.Empty).Split(new[] { ';', ',', ' ' }, StringSplitOptions.RemoveEmptyEntries))
                if (int.TryParse(part.Trim(), out int id))
                    set.Add(id);
            return set;
        }

        public static bool Wants(int regionId)
        {
            if (_regions == null)
            {
                string list = Properties.LAZY_REGION_MOBS ?? string.Empty;
                _all = list.Trim() == "*";
                _regions = Parse(list);
            }
            return _all || _regions.Contains(regionId);
        }

        /// <summary>A plain monster that may wait as a row: default class, no realm (guards and town NPCs have one), no flags, path, owner, guild or house (the package id is only a loot tag, 90% of mobs have one), default or no brain. Pure.</summary>
        public static bool IsEligible(string classType, int realm, uint flags, string pathId, string ownerId, string guild, int house, string brain)
        {
            bool plainClass = string.IsNullOrEmpty(classType) || classType == DbMob.DEFAULT_NPC_CLASSTYPE;
            bool plainBrain = string.IsNullOrEmpty(brain) || brain.EndsWith("StandardMobBrain", StringComparison.Ordinal);
            return plainClass && plainBrain && realm == 0 && flags == 0 && house == 0 &&
                   string.IsNullOrEmpty(pathId) && string.IsNullOrEmpty(ownerId) && string.IsNullOrEmpty(guild);
        }

        public static bool IsEligible(DbMob mob) =>
            IsEligible(mob.ClassType, mob.Realm, mob.Flags, mob.PathID, mob.OwnerID, mob.Guild, mob.HouseNumber, mob.Brain);

        internal static void Register(Region region)
        {
            lock (Active)
            {
                if (!Active.Contains(region))
                    Active.Add(region);
                _timer ??= new Timer(Tick, null, 20_000, 2_000);
            }
        }

        public static void Stop()
        {
            lock (Active)
            {
                _timer?.Dispose();
                _timer = null;
                Active.Clear();
            }
        }

        private static void Tick(object unused)
        {
            try
            {
                Region[] regions;
                lock (Active)
                    regions = Active.ToArray();
                foreach (Region region in regions)
                {
                    Region target = region;
                    NpcService.Instance.Post(_ => target.LazyCells?.Sweep(), 0);
                }
            }
            catch (Exception exception)
            {
                Log.Warn("Lazy mob sweep failed", exception);
            }
        }
    }

    /// <summary>
    /// One lazy region's monsters, kept as rows in square cells of <see cref="CellSize"/> units. A cell's monsters are created when a player or bot comes
    /// within the wake distance, and removed again (only if every one of them is alive, idle and at its spawn point) after nobody was within the free
    /// distance for the free time. A dead or fighting monster keeps its cell loaded, so no respawn timer or fight state is ever lost.
    /// </summary>
    public sealed class LazyMobCells
    {
        public const int CellSize = 8192;
        private static Logger _log;
        private static Logger Log => _log ??= LoggerManager.Create(typeof(LazyMobCells));

        private sealed class Cell
        {
            public DbMob[] Rows;
            public List<GameNPC> Live;
            public long LastNear;
            /// <summary>Kept loaded for good: a script looked up a monster of this area by name and holds it.</summary>
            public bool Pinned;
            /// <summary>What the camp planner read from this area's monsters the one time they were created for it (null until then).</summary>
            public object[] Captured;
        }

        private readonly Region _region;
        private readonly Dictionary<long, Cell> _cells = new();
        private readonly Dictionary<string, List<long>> _byName = new(StringComparer.Ordinal);
        private readonly object _sync = new();

        public LazyMobCells(Region region)
        {
            _region = region;
            LazyRegionMobs.Register(region);
        }

        public static long KeyOf(int x, int y) => ((long)Math.Max(0, x) / CellSize << 32) | (uint)(Math.Max(0, y) / CellSize);

        /// <summary>Whether a cell (by its grid coordinates) is within <paramref name="radius"/> of a point. Pure.</summary>
        public static bool CellNear(int cellX, int cellY, int x, int y, int radius)
        {
            long minX = (long)cellX * CellSize, minY = (long)cellY * CellSize;
            long dx = x < minX ? minX - x : x > minX + CellSize ? x - (minX + CellSize) : 0;
            long dy = y < minY ? minY - y : y > minY + CellSize ? y - (minY + CellSize) : 0;
            return dx * dx + dy * dy <= (long)radius * radius;
        }

        /// <summary>Files the lazy-eligible rows by cell; the rest are returned in <paramref name="eager"/> to load now. Returns how many wait.</summary>
        public int Add(DbMob[] rows, List<DbMob> eager)
        {
            int kept = 0;
            var buckets = new Dictionary<long, List<DbMob>>();
            foreach (DbMob row in rows)
            {
                if (!LazyRegionMobs.IsEligible(row))
                {
                    eager.Add(row);
                    continue;
                }
                long key = KeyOf(row.X, row.Y);
                if (!buckets.TryGetValue(key, out var list))
                    buckets[key] = list = new List<DbMob>();
                list.Add(row);
                kept++;
                if (!string.IsNullOrEmpty(row.Name))
                {
                    if (!_byName.TryGetValue(row.Name, out var keys))
                        _byName[row.Name] = keys = new List<long>();
                    if (!keys.Contains(key))
                        keys.Add(key);
                }
            }
            lock (_sync)
                foreach (var pair in buckets)
                    _cells[pair.Key] = new Cell { Rows = pair.Value.ToArray(), LastNear = Environment.TickCount64 };
            return kept;
        }

        public int WaitingCells { get { lock (_sync) return _cells.Values.Count(c => c.Live == null); } }
        public int LoadedCells { get { lock (_sync) return _cells.Values.Count(c => c.Live != null); } }

        /// <summary>Creates the monsters of every unloaded cell within the wake distance of a point. Returns how many monsters were created.</summary>
        public int EnsureAround(int x, int y, int maxCells = int.MaxValue)
        {
            int radius = Math.Max(CellSize, Properties.LAZY_MOB_WAKE_DISTANCE);
            var toLoad = new List<(long Key, Cell Cell)>();
            lock (_sync)
                foreach (var pair in _cells)
                {
                    int cx = (int)(pair.Key >> 32), cy = (int)(pair.Key & 0xFFFFFFFF);
                    pair.Value.LastNear = CellNear(cx, cy, x, y, radius) ? Environment.TickCount64 : pair.Value.LastNear;
                    if (pair.Value.Live == null && CellNear(cx, cy, x, y, radius) && toLoad.Count < maxCells)
                    {
                        pair.Value.Live = new List<GameNPC>(); // claimed: a second caller will not load it again
                        toLoad.Add((pair.Key, pair.Value));
                    }
                }
            return LoadClaimed(toLoad, "woke");
        }

        private int LoadClaimed(List<(long Key, Cell Cell)> toLoad, string what)
        {
            int created = 0;
            if (toLoad.Count == 0)
                return 0;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            foreach (var (key, cell) in toLoad)
            {
                List<GameNPC> live = _region.CreateMobs(cell.Rows);
                lock (_sync)
                {
                    cell.Live = live;
                    cell.LastNear = Environment.TickCount64;
                }
                created += live.Count;
            }
            if (Log.IsInfoEnabled)
                Log.Info($"LAZY_MOBS region {_region.ID}: {toLoad.Count} areas {what}, {created} mobs created in {clock.ElapsedMilliseconds} ms");
            return created;
        }

        /// <summary>A script looked up monsters by name: the areas holding that name are created now and stay loaded, so the script's references stay valid.</summary>
        public void PinByName(string name)
        {
            if (string.IsNullOrEmpty(name))
                return;
            var toLoad = new List<(long Key, Cell Cell)>();
            lock (_sync)
            {
                if (!_byName.TryGetValue(name, out var keys))
                    return;
                foreach (long key in keys)
                {
                    Cell cell = _cells[key];
                    cell.Pinned = true;
                    if (cell.Live == null)
                    {
                        cell.Live = new List<GameNPC>();
                        toLoad.Add((key, cell));
                    }
                }
            }
            LoadClaimed(toLoad, $"pinned for \"{name}\"");
        }

        /// <summary>
        /// For readers that scan a region's monsters (the camp planner): the result of <paramref name="map"/> for every monster of the areas that are not in
        /// the world now. An area never read before and with nobody near it is created for a moment, read, and deleted again; its result is kept for good.
        /// At most <paramref name="maxNewAreas"/> areas are read per call.
        /// </summary>
        public IEnumerable<object> CaptureSleeping<T>(Func<GameNPC, T> map, int maxNewAreas)
        {
            ReadSleeping(map, maxNewAreas);
            var all = new List<object>();
            lock (_sync)
                foreach (Cell cell in _cells.Values)
                    if (cell.Live == null && cell.Captured != null)
                        all.AddRange(cell.Captured);
            return all;
        }

        /// <summary>The reading half of <see cref="CaptureSleeping"/>: reads unread areas and returns how many it read.</summary>
        public int ReadSleeping<T>(Func<GameNPC, T> map, int maxNewAreas)
        {
            List<(int X, int Y)> positions = _region.LivePositions();
            int radius = Math.Max(CellSize, Properties.LAZY_MOB_WAKE_DISTANCE) + CellSize;
            var fresh = new List<(long Key, Cell Cell)>();
            lock (_sync)
                foreach (var pair in _cells)
                {
                    Cell cell = pair.Value;
                    if (cell.Live != null || cell.Captured != null || fresh.Count >= maxNewAreas)
                        continue;
                    int cx = (int)(pair.Key >> 32), cy = (int)(pair.Key & 0xFFFFFFFF);
                    if (positions.Any(p => CellNear(cx, cy, p.X, p.Y, radius)))
                        continue;
                    cell.Live = new List<GameNPC>(); // claimed while it is read
                    fresh.Add((pair.Key, cell));
                }
            foreach (var (key, cell) in fresh)
            {
                List<GameNPC> made = _region.CreateMobs(cell.Rows);
                var results = new List<object>(made.Count);
                foreach (GameNPC npc in made)
                    results.Add(map(npc));
                foreach (GameNPC npc in made)
                    npc.Delete();
                lock (_sync)
                {
                    cell.Captured = results.ToArray();
                    cell.Live = null;
                }
            }
            return fresh.Count;
        }

        /// <summary>A monster that can be removed without losing anything: alive, in the world, not fighting, no target, at its spawn point, no pets.</summary>
        public static bool IsPristine(GameNPC npc) =>
            npc != null && npc.ObjectState == GameObject.eObjectState.Active && npc.IsAlive && !npc.InCombat && npc.TargetObject == null &&
            !npc.IsReturningToSpawnPoint && npc.IsWithinRadius(npc.SpawnPoint, 400) && (npc.ControlledNpcList == null || npc.ControlledNpcList.All(brain => brain == null)) &&
            npc.Brain is not IControlledBrain;

        /// <summary>The periodic pass (posted to the NPC service): wake the areas near players and bots, remove the ones that stayed empty.</summary>
        public void Sweep()
        {
            List<(int X, int Y)> positions = _region.LivePositions();
            if (positions.Count > 0)
                foreach ((int x, int y) in positions)
                    EnsureAround(x, y, maxCells: 6);
            long now = Environment.TickCount64;
            long freeAfter = Math.Max(30, Properties.LAZY_MOB_FREE_SECONDS) * 1000L;
            int freeRadius = Math.Max(Properties.LAZY_MOB_WAKE_DISTANCE + CellSize, Properties.LAZY_MOB_FREE_DISTANCE);
            var candidates = new List<(long Key, Cell Cell)>();
            lock (_sync)
                foreach (var pair in _cells)
                {
                    if (pair.Value.Live == null || pair.Value.Pinned)
                        continue;
                    int cx = (int)(pair.Key >> 32), cy = (int)(pair.Key & 0xFFFFFFFF);
                    if (positions.Any(p => CellNear(cx, cy, p.X, p.Y, freeRadius)))
                        pair.Value.LastNear = now;
                    else if (now - pair.Value.LastNear >= freeAfter)
                        candidates.Add((pair.Key, pair.Value));
                }
            int freedMobs = 0, freedAreas = 0;
            foreach (var (key, cell) in candidates.Take(4))
            {
                List<GameNPC> live = cell.Live;
                if (live == null || !live.All(IsPristine))
                    continue;
                foreach (GameNPC npc in live)
                    npc.Delete();
                lock (_sync)
                    cell.Live = null;
                Interlocked.Increment(ref _freed);
                freedMobs += live.Count;
                freedAreas++;
            }
            LogFreed(freedAreas, freedMobs);
            if (freedAreas > 0)
                CollectAfterFree();
        }

        private static long _lastCollect;

        private static long _heapLow;
        private const long CollectGrowthMegabytes = 400;

        /// <summary>A collect is only worth asking for once the heap has really grown above its lowest recent size.</summary>
        public static bool WorthCollecting(long heapMegabytes, long lowestSinceLastCollect) =>
            heapMegabytes >= lowestSinceLastCollect + CollectGrowthMegabytes;

        /// <summary>
        /// Freed monsters leave garbage the runtime may keep for a long time, so ask for a full collect (at most once a minute)
        /// when the heap has grown. It runs in the background and does not compact: the forced compacting collect used before
        /// stopped the whole server for up to 2 s, and was the cause of every long collection pause in the test logs.
        /// </summary>
        private static void CollectAfterFree()
        {
            long heap = GC.GetTotalMemory(false) >> 20;
            if (heap < Interlocked.Read(ref _heapLow))
                Interlocked.Exchange(ref _heapLow, heap);
            long now = Environment.TickCount64;
            if (now - Interlocked.Read(ref _lastCollect) < 60_000 || !WorthCollecting(heap, Interlocked.Read(ref _heapLow)))
                return;
            Interlocked.Exchange(ref _lastCollect, now);
            Interlocked.Exchange(ref _heapLow, heap);
            GC.Collect(2, GCCollectionMode.Forced, blocking: false);
            if (Log.IsInfoEnabled)
                Log.Info($"LAZY_GC background collect at heap {heap} MB");
        }

        private void LogFreed(int areas, int mobs)
        {
            if (areas > 0 && Log.IsInfoEnabled)
                Log.Info($"LAZY_MOBS region {_region.ID}: {areas} empty areas removed, {mobs} mobs ({LoadedCells} areas still loaded, {WaitingCells} waiting)");
        }

        private long _freed;
        public long Freed => Interlocked.Read(ref _freed);
    }
}
