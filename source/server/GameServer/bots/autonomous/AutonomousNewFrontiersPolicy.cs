using System;
using System.Collections.Generic;
using System.Linq;

namespace DOL.GS;

/// <summary>
/// DR-545: gamebot RvR in New Frontiers (region 163). Until 2026-12-04 the bots' frontier was Old Frontiers only
/// (regions 1, 100, 200): New Frontiers zones were not frontier zones for them, so its 105 keeps and towers were never
/// siege or defense objectives and no warband went there. A share of warbands (rvr_new_frontiers_share) now picks New
/// Frontiers as its theatre; the keep, siege, defense and travel code is the same as in Old Frontiers. Each realm walks in
/// through the New Frontiers zone point beside its own Old Frontiers portal keep.
/// </summary>
public static class AutonomousNewFrontiersPolicy
{
    public const ushort RegionId = 163;

    /// <summary>How long a warband keeps its theatre pick before it is rolled again.</summary>
    public const long TheatreWindowMilliseconds = 2 * 60 * 60_000L;

    /// <summary>
    /// daoc-divided-linux: New Frontiers has no navmeshes, so nobody is let in (players below GM, and bots). The code
    /// stays for upstream; set this to true once meshes exist (rvr_new_frontiers_share then applies).
    /// </summary>
    public static readonly bool Reachable = false;

    /// <summary>Whether a move from one region to another is refused because it enters the closed New Frontiers.</summary>
    public static bool Blocks(ushort fromRegion, ushort toRegion) => !Reachable && toRegion == RegionId && fromRegion != RegionId;

    public static int SharePercent => Reachable ? Math.Clamp(ServerProperties.Properties.RVR_NEW_FRONTIERS_SHARE, 0, 100) : 0;

    public static bool Enabled => SharePercent > 0;

    /// <summary>Old Frontiers regions, and New Frontiers while the share is on.</summary>
    public static bool IsFrontierRegion(ushort regionId) => IsFrontierRegion(regionId, SharePercent);

    public static bool IsFrontierRegion(ushort regionId, int sharePercent) =>
        regionId is 1 or 100 or 200 || sharePercent > 0 && regionId == RegionId;

    /// <summary>
    /// Whether a warband led by <paramref name="leaderId"/> fights in New Frontiers now. Stable for a leader within a
    /// two-hour window (so it does not hop between frontiers every plan review), spread evenly over leaders. Pure.
    /// </summary>
    public static bool ChoosesNewFrontiers(long leaderId, long nowTick, int sharePercent)
    {
        if (sharePercent <= 0) return false;
        if (sharePercent >= 100) return true;
        ulong window = (ulong)Math.Max(0, nowTick / TheatreWindowMilliseconds);
        ulong seed = unchecked(((ulong)leaderId + 0x9E3779B97F4A7C15UL * (window + 1)) * 11400714819323198485UL);
        seed ^= seed >> 29;
        return (int)(seed % 100) < sharePercent;
    }

    /// <summary>
    /// A bot in another realm's Old Frontiers region bound for New Frontiers rides its porter home first: only its own
    /// frontier has a zone point into New Frontiers. Pure.
    /// </summary>
    public static bool NeedsHomeFrontierFirst(ushort currentRegion, ushort destinationRegion, ushort homeFrontier) =>
        destinationRegion == RegionId && homeFrontier != 0 && currentRegion != homeFrontier && currentRegion is 1 or 100 or 200;

    /// <summary>
    /// The regions a warband plans its own objectives in: New Frontiers alone for a New Frontiers warband that can reach
    /// it, otherwise everything reachable but New Frontiers. Falls back to all reachable regions when the pick is not
    /// reachable from here (no zone point open to the realm). Pure.
    /// </summary>
    public static HashSet<ushort> Theatre(IReadOnlyCollection<ushort> reachable, bool newFrontiers)
    {
        if (newFrontiers && reachable.Contains(RegionId))
            return [RegionId];
        var oldFrontiers = new HashSet<ushort>(reachable.Where(region => region != RegionId));
        return oldFrontiers.Any(region => region is 1 or 100 or 200) ? oldFrontiers : new HashSet<ushort>(reachable);
    }
}
