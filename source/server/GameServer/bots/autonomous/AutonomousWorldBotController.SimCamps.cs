using System;
using System.Linq;

namespace DOL.GS;

public sealed partial class AutonomousWorldBotController
{
    /// <summary>
    /// daoc-divided-linux: a camp for a bot that is asleep and has none (BotSim bootstrap): a camp of the bot's realm (overland, its own frontier, or a dungeon) whose monsters fit
    /// its level (from 4 below to 2 above), with live monsters. Read from the published camp catalog; no login needed. False while the catalog is empty.
    /// </summary>
    private static long _simCampNoneLogged;

    /// <summary>daoc-divided-linux (owner 2027-01-01): how often a sleeping bot picks a dungeon when one fits it.</summary>
    public const double SimDungeonShare = 0.3;

    internal static bool TryPickSimCamp(int realm, int level, Random random, out string campId, out ushort region, out int x, out int y, out int z)
    {
        campId = null; region = 0; x = y = z = 0;
        CampCatalogCell[] catalog = CampCatalogSnapshot();
        CampCatalogCell[] fits = catalog
            .Where(cell => cell != null && cell.LiveMobCount > 0 && cell.Zone != null &&
                           cell.Levels is { Length: > 0 } && cell.Levels.Min() <= level + 2 && cell.Levels.Max() >= level - 4 &&
                           AutonomousOrdinaryPveRealmPolicy.CanAssignCamp((eRealm)realm, cell.RegionId, cell.Zone.ID, level, cell.NewbieShore) &&
                           AutonomousRealmBoundary.Allows((eRealm)realm, cell.RegionId, cell.Zone.ID)) // never another realm's lands
            .Where(cell => !cell.IsDungeon || AutonomousDungeonPolicy.IsSupportedDungeonZone(cell.Zone.ID) &&
                           AutonomousDungeonPolicy.IsReliableAutonomousGoal(cell.RegionId, cell.MonsterName) &&
                           (cell.DarknessFallsWing == eRealm.None || cell.DarknessFallsWing == (eRealm)realm))
            .ToArray();
        CampCatalogCell[] dungeons = fits.Where(cell => cell.IsDungeon).ToArray();
        if (dungeons.Length > 0 && dungeons.Length < fits.Length)
            fits = random.NextDouble() < SimDungeonShare ? dungeons : fits.Where(cell => !cell.IsDungeon).ToArray();
        if (fits.Length == 0)
        {
            if (Environment.TickCount64 - _simCampNoneLogged > 60_000)
            {
                _simCampNoneLogged = Environment.TickCount64;
                Log.Info($"SIM_ nocamp realm={realm} level={level} catalog={catalog.Length}");
            }
            return false;
        }
        CampCatalogCell pick = fits[random.Next(fits.Length)];
        campId = pick.Id; region = pick.RegionId; x = pick.X; y = pick.Y; z = pick.Z;
        return true;
    }

    /// <summary>Where a known camp is (false before the camp list is built, or for a camp no longer on it).</summary>
    internal static bool TryFindSimCamp(string campId, out ushort region, out int x, out int y, out int z)
    {
        region = 0; x = y = z = 0;
        CampCatalogCell cell = CampCatalogSnapshot().FirstOrDefault(c => c != null && string.Equals(c.Id, campId, StringComparison.OrdinalIgnoreCase));
        if (cell == null)
            return false;
        region = cell.RegionId; x = cell.X; y = cell.Y; z = cell.Z;
        return true;
    }
}
