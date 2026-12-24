using System;
using System.Collections.Concurrent;
using System.Numerics;

namespace DOL.GS
{
    /// <summary>
    /// Kept walks between two zone road anchors (daoc-divided-linux addition, B3). Bots that travel along the road graph all walk the
    /// same anchor-to-anchor legs, so the Detour search for a leg runs once per navmesh revision and filter set and every later bot
    /// reuses its nodes: a long trip then costs no navmesh queries except the first and last leg.
    /// </summary>
    public static class RoadLegCache
    {
        private readonly record struct Key(ushort Zone, Vector3 From, Vector3 To, int Filters, long Revision);
        private sealed record Entry(WrappedPathfindingNode[] Nodes, PathfindingStatus Status);

        private const int Capacity = 60_000;
        private static readonly ConcurrentDictionary<Key, Entry> Legs = new();
        public static long Hits, Misses;

        public static int Count => Legs.Count;

        private static Key MakeKey(Zone zone, Vector3 from, Vector3 to, EDtPolyFlags[] filters)
        {
            int hash = filters?.Length ?? 0;
            if (filters != null)
                foreach (EDtPolyFlags flag in filters) hash = hash * 31 + (int)flag;
            return new((ushort)zone.ID, from, to, hash, NavigationGeometryRevision.Read(zone));
        }

        public static bool TryGet(Zone zone, Vector3 from, Vector3 to, EDtPolyFlags[] filters, WrappedPathfindingNode[] destination, out PathfindingResult result)
        {
            result = default;
            if (Legs.TryGetValue(MakeKey(zone, from, to, filters), out Entry entry) && entry.Nodes.Length <= destination.Length)
            {
                entry.Nodes.CopyTo(destination, 0);
                result = new(entry.Status, entry.Nodes.Length);
                System.Threading.Interlocked.Increment(ref Hits);
                return true;
            }
            System.Threading.Interlocked.Increment(ref Misses);
            return false;
        }

        public static void Store(Zone zone, Vector3 from, Vector3 to, EDtPolyFlags[] filters, WrappedPathfindingNode[] source, PathfindingResult result)
        {
            if (result.NodeCount < 1) return;
            if (Legs.Count >= Capacity) Legs.Clear();
            var nodes = new WrappedPathfindingNode[result.NodeCount];
            Array.Copy(source, nodes, result.NodeCount);
            Legs[MakeKey(zone, from, to, filters)] = new(nodes, result.Status);
        }
    }
}
