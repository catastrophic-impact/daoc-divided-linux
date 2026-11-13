using System.Numerics;

namespace DOL.GS
{
    /// <summary>
    /// daoc-divided-linux addition, not part of DividedRealms. A companion's formation slot is the leader's X/Y plus an offset
    /// and, upstream, the leader's own Z. On a hill the ground at the slot is up to dozens of units above or below the leader,
    /// so the bot stood on its slot's X/Y but stayed outside the 3D arrival tolerance, kept walking toward a point under the
    /// ground and was snapped back up every tick (measured 2026-11-13: real Z alternating 2177 / 2216 at one spot). The slot
    /// takes the floor's height instead. Hook: BotBrain's formation destination (marked "daoc-divided-linux:"); see UPSTREAM.md.
    /// </summary>
    public static class FormationGround
    {
        /// <summary>How far above or below the leader's height a floor may be and still be this slot's ground.</summary>
        public const float Reach = 300f;

        /// <summary>The slot's height: the navmesh floor nearest the leader's height at (x, y), else the leader's own Z. Pure choice.</summary>
        public static int Choose(float? floorZ, int leaderZ) =>
            floorZ.HasValue && System.Math.Abs(floorZ.Value - leaderZ) <= Reach ? (int) System.Math.Round(floorZ.Value) : leaderZ;

        public static int SlotZ(Zone zone, int x, int y, int leaderZ)
        {
            if (zone == null || !PathfindingProvider.Instance.IsAvailable || !PathfindingProvider.Instance.HasNavmesh(zone))
                return leaderZ;
            Vector3? floor = PathfindingProvider.Instance.GetClosestPoint(zone, new Vector3(x, y, leaderZ), 8, 8, Reach,
                PathfindingProvider.Instance.DefaultFilters);
            return Choose(floor?.Z, leaderZ);
        }
    }
}
