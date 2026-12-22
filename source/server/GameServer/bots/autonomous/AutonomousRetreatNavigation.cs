using System;
using System.Numerics;
using Monster = DOL.GS.AutonomousSoloPackPolicy.Monster;

namespace DOL.GS
{
    public static class AutonomousRetreatNavigation
    {
        // A point 1,000-1,800 units away can lie uphill or downhill from the bot.
        private const int RetreatFloorSearch = 1_536;

        /// <summary>
        /// DR-647: a solo fighter may already be in another monster's reach. Every segment contains its
        /// starting point, so testing for a completely clear segment rejected even a straight run away.
        /// Keep the five original directions and at most one corridor search per candidate.
        /// </summary>
        public static Vector3? FindFloor(IPathfindingMgr nav, Zone zone, Vector3 start, Vector2 center, float radius,
            ReadOnlySpan<Monster> hazards, int margin, bool soloFlee)
        {
            Vector2 here = new(start.X, start.Y);
            bool escaping = false;
            foreach (Monster monster in hazards)
            {
                if (AutonomousReplanGuardPolicy.Slack(start, monster, margin) >= 0)
                    continue;
                if (!soloFlee)
                    return null;
                escaping = true;
                break;
            }

            foreach (Vector2 candidate in AutonomousRouteThreatPolicy.RetreatCandidates(here, center, radius))
            {
                if (!SafeLeg(here, candidate, hazards, margin, final: true))
                    continue;
                Vector3? found = nav.GetClosestPoint(zone, new(candidate, start.Z), 64, 64, RetreatFloorSearch, nav.DefaultFilters);
                if (found is not { } floor || Vector2.DistanceSquared(new(floor.X, floor.Y), candidate) > 96 * 96)
                    continue;
                if (escaping
                    ? HasSafeExit(nav, zone, start, floor, hazards, margin)
                    : AutonomousZoneItinerary.HasCompleteCorridor(nav, zone, start, floor))
                    return floor;
            }
            return null;
        }

        // Only newly possible escapes need an inspection of every bend. A partial path cannot prove
        // that the bot gets out. Keep the certified Darkness Falls traversal checks on the same nodes.
        private static bool HasSafeExit(IPathfindingMgr nav, Zone zone, Vector3 start, Vector3 floor,
            ReadOnlySpan<Monster> hazards, int margin)
        {
            Span<WrappedPathfindingNode> nodes = stackalloc WrappedPathfindingNode[256];
            PathfindingResult path = nav.GetPathStraight(zone, start, floor, nav.DefaultFilters, nodes);
            if (path.Status != PathfindingStatus.PathFound || path.NodeCount < 1 || path.NodeCount > nodes.Length ||
                Vector3.DistanceSquared(nodes[path.NodeCount - 1].Position, floor) > 48 * 48)
                return false;
            if (zone?.ZoneRegion?.ID == AutonomousDarknessFallsPolicy.RegionId &&
                !AutonomousDarknessFallsNavigation.MayQueueRuntimePath(path, nodes, start, floor))
                return false;

            Vector2 previous = new(start.X, start.Y);
            for (int i = 0; i < path.NodeCount; i++)
            {
                Vector2 next = new(nodes[i].Position.X, nodes[i].Position.Y);
                if (!SafeLeg(previous, next, hazards, margin, final: i == path.NodeCount - 1))
                    return false;
                previous = next;
            }
            return SafeLeg(previous, new(floor.X, floor.Y), hazards, margin, final: true);
        }

        private static bool SafeLeg(Vector2 from, Vector2 to, ReadOnlySpan<Monster> hazards, int margin, bool final)
        {
            foreach (Monster monster in hazards)
            {
                Vector2 at = new(monster.Position.X, monster.Position.Y);
                float reach = monster.AggroRange + margin;
                if (Vector2.DistanceSquared(from, at) < reach * reach)
                {
                    // Inside the margin, distance must never decrease, even partway along this leg.
                    if (Vector2.Dot(from - at, to - from) < 0 || final && Vector2.DistanceSquared(to, at) < reach * reach)
                        return false;
                }
                else if (AutonomousRouteThreatPolicy.DistanceToSegment(from, to, at) < reach)
                    return false;
            }
            return true;
        }
    }
}
