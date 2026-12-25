using System;
using System.Collections.Generic;
using System.Linq;

namespace DOL.GS;

public enum eAutonomousActivity
{
    Rest,
    Grind,
    GroupGrind,
    Dungeon,
    RvR,
    Vendor,
    Bank,
    RealmExchange,
    Trainer,
    Craft,
    Travel,
    TownDowntime,
}

public enum eWorldServiceKind
{
    Vendor,
    Trainer,
    StableMaster,
    VaultKeeper,
    RealmExchange,
    CraftStation,
    // A Darkness Falls seals merchant: seal gear bought with the bot's own looted seals (owner 2026-10-30).
    SealMerchant,
}

/// <summary>
/// Camp draws: which of the level-fit, reachable camps a bot grinds at.
/// </summary>
public static class AutonomousBotDecisionEngine
{
    public const int SoloDungeonPreferencePermille = 100;
    public const int GroupDungeonPreferencePermille = 300;
    public const int Level50GroupDungeonPreferencePermille = 400;

    public enum PveEnvironment
    {
        None,
        Outdoor,
        Dungeon,
    }

    public sealed record Camp(
        string Id,
        string ZoneName,
        string MonsterName,
        eRealm Realm,
        ushort RegionId,
        ConColor LowestCon,
        ConColor TypicalCon,
        bool Reachable,
        bool IsDungeon,
        bool IsFrontier,
        int LiveMobCount,
        int RecentDeaths,
        double TravelMinutes,
        int AverageMobLevel = 0,
        int DungeonPopulation = 0,
        int DungeonSoftCapacity = 0,
        int SpreadWeight = 0);

    public sealed record Decision(eAutonomousActivity Activity, string TargetId, string Reason);

    /// <summary>A trained crafter with materials to work takes a craft break now and then (AutonomousBotCrafting).</summary>
    public static bool RollsCraft(bool canCraft, int materialStacks, double roll) =>
        canCraft && materialStacks >= 3 && roll < 0.16;

    /// <summary>
    /// Makes exactly one equiprobable draw after the live caller has applied its
    /// realm, reachability, level and con filters.  Travel time, mob count,
    /// monster name, and camp population intentionally never participate.
    /// </summary>
    public static Camp SelectUniformGrindCamp(IEnumerable<Camp> camps, Random random = null)
    {
        Camp[] choices = camps?.Where(camp => camp != null).ToArray() ?? Array.Empty<Camp>();
        if (choices.Length == 0)
            return null;
        random ??= Random.Shared;
        return choices[random.Next(choices.Length)];
    }

    /// <summary>
    /// Chooses dungeon versus outdoor only after callers have applied realm,
    /// reachability, level, con, route and live-spawn checks. Population is a
    /// soft pressure, never a hard ban, so a full dungeon naturally yields to
    /// outdoor camps while an otherwise-empty candidate set remains usable.
    /// </summary>
    public static Camp SelectBalancedPveCamp(IEnumerable<Camp> camps, int groupSize = 1,
        int level = 1, Random random = null)
    {
        Camp[] choices = camps?.Where(camp => camp != null).ToArray() ?? Array.Empty<Camp>();
        if (choices.Length == 0)
            return null;

        random ??= Random.Shared;
        PveEnvironment environment = SelectPveEnvironment(choices, groupSize, level, random);
        return SelectWithinEnvironment(choices, environment, random);
    }

    public static PveEnvironment SelectPveEnvironment(IEnumerable<Camp> camps, int groupSize,
        int level, Random random = null)
    {
        Camp[] choices = camps?.Where(camp => camp != null).ToArray() ?? Array.Empty<Camp>();
        bool hasDungeon = choices.Any(camp => camp.IsDungeon);
        bool hasOutdoor = choices.Any(camp => !camp.IsDungeon);
        if (!hasDungeon) return hasOutdoor ? PveEnvironment.Outdoor : PveEnvironment.None;
        if (!hasOutdoor) return PveEnvironment.Dungeon;

        random ??= Random.Shared;
        int preference = groupSize >= 2
            ? level >= 50 ? Level50GroupDungeonPreferencePermille : GroupDungeonPreferencePermille
            : SoloDungeonPreferencePermille;
        int availability = choices.Where(camp => camp.IsDungeon)
            .GroupBy(camp => camp.RegionId)
            .Select(group => DungeonAvailability(group))
            .DefaultIfEmpty(0)
            .Max();
        int effectivePreference = Math.Min(950, preference) * availability / 1_000;
        return random.Next(1_000) < effectivePreference ? PveEnvironment.Dungeon : PveEnvironment.Outdoor;
    }

    /// <summary>
    /// A levelling solo bot's camp-con taste by role, in percent. The 2026-10-27 run (levels 1-10, solo): damage casters
    /// lost 2-5% of fights and levelled 4-5 levels an hour, mostly on green monsters (67% of pulls were green); melee
    /// lost 10-14% and levelled about 2.7. Casters lean to blue and yellow for the experience, melee to green and blue.
    /// Healers, sovereigns and level 50 keep the plain draw.
    /// </summary>
    public static int RoleConWeightPercent(bool damageCaster, bool melee, ConColor typicalCon)
    {
        if (damageCaster)
            return typicalCon switch { ConColor.GREEN => 70, ConColor.BLUE => 120, ConColor.YELLOW => 150, _ => 100 };
        if (melee)
            return typicalCon switch { ConColor.GREEN => 130, ConColor.YELLOW => 60, _ => 100 };
        return 100;
    }

    public static Camp SelectWithinEnvironment(IEnumerable<Camp> camps, PveEnvironment environment,
        Random random = null, Func<Camp, int> personalWeightPercent = null)
    {
        Camp[] choices = camps?.Where(camp => camp != null &&
            (environment == PveEnvironment.Dungeon ? camp.IsDungeon : !camp.IsDungeon)).ToArray()
            ?? Array.Empty<Camp>();
        if (choices.Length == 0)
            return null;
        random ??= Random.Shared;
        if (environment != PveEnvironment.Dungeon)
            return SelectByLiveSpawns(choices, random, personalWeightPercent);

        var regions = choices.GroupBy(camp => camp.RegionId)
            .Select(group => new
            {
                Camps = group.ToArray(),
                Weight = Math.Max(1, DungeonCapacity(group) * DungeonAvailability(group)),
            }).ToArray();
        int totalWeight = regions.Sum(region => region.Weight);
        int draw = random.Next(totalWeight);
        foreach (var region in regions)
        {
            if (draw < region.Weight)
                return region.Camps[random.Next(region.Camps.Length)];
            draw -= region.Weight;
        }

        return regions[^1].Camps[^1];
    }

    /// <summary>
    /// Outdoor camps are drawn in proportion to their live spawns, capped, so a
    /// one-spawn spot is picked a sixth as often as a full camp. A uniform draw
    /// sent Midgard's fresh bots to 1-2 spawn camps 61% of the time, where kills
    /// run about 35 an hour against 43-48 at fuller camps. Bots spread in
    /// proportion to what a camp can feed; distance and name still play no part.
    /// </summary>
    public const int OutdoorSpawnWeightCap = 6;

    /// <summary>
    /// Travel time's share of a levelling solo bot's camp draw, in percent: full weight within a few minutes, a
    /// third at 10 minutes, never under a tenth. The overnight log of 2026-10-19 (5,046 solo tasks of levels 1-9):
    /// camps under 10,000 units away were productive 65% of the time with 3% of tasks ending in a death on the way;
    /// camps 50,000+ away (most draws, as distance played no part) 38-41% and 13-15%, with a third less experience a
    /// task. A real player levels near where they are; the live-spawn weight still spreads bots over nearby camps.
    /// </summary>
    public const double NearTravelMinutes = 7;

    public static int TravelWeightPercent(double travelMinutes)
    {
        if (double.IsNaN(travelMinutes) || travelMinutes < 0) return 100;
        double ratio = travelMinutes / NearTravelMinutes;
        return (int)Math.Round(Math.Clamp(100 / (1 + ratio * ratio), 10, 100));
    }

    public static int OutdoorSpawnWeight(Camp camp) => Math.Clamp(camp.LiveMobCount, 1, OutdoorSpawnWeightCap);

    /// <summary>A camp's draw weight: live spawns, times an optional taste (percent).</summary>
    public static int OutdoorDrawWeight(Camp camp, Func<Camp, int> personalWeightPercent) =>
        personalWeightPercent == null ? SpreadOrSpawnWeight(camp)
            : Math.Max(1, SpreadOrSpawnWeight(camp) * Math.Max(1, personalWeightPercent(camp)));

    /// <summary>The draw weight before taste: the spread weight when the planner set one (spawns, nearness, bots already
    /// there; True 1.65), otherwise the capped live spawns.</summary>
    private static int SpreadOrSpawnWeight(Camp camp) => camp.SpreadWeight > 0 ? camp.SpreadWeight : OutdoorSpawnWeight(camp);

    private static Camp SelectByLiveSpawns(Camp[] choices, Random random, Func<Camp, int> personalWeightPercent = null)
    {
        int total = 0;
        foreach (Camp camp in choices)
            total += OutdoorDrawWeight(camp, personalWeightPercent);
        int draw = random.Next(total);
        foreach (Camp camp in choices)
        {
            int weight = OutdoorDrawWeight(camp, personalWeightPercent);
            if (draw < weight)
                return camp;
            draw -= weight;
        }

        return choices[^1];
    }

    private static int DungeonCapacity(IEnumerable<Camp> camps)
    {
        Camp[] region = camps.ToArray();
        int published = region.Max(camp => camp.DungeonSoftCapacity);
        return published > 0 ? published : AutonomousDungeonPopulationPolicy.SoftCapacity(
            region.Sum(camp => Math.Max(0, camp.LiveMobCount)));
    }

    private static int DungeonAvailability(IEnumerable<Camp> camps)
    {
        Camp[] region = camps.ToArray();
        int population = region.Max(camp => camp.DungeonPopulation);
        return AutonomousDungeonPopulationPolicy.AvailabilityPermille(population, DungeonCapacity(region));
    }

    /// <summary>
    /// A death-reduced ceiling can be impossible at very low levels (for
    /// example, level one has no XP-bearing blue creature in some realms).
    /// Select the lowest available non-grey con instead of leaving the actor in
    /// an endless planning state. Prefer a different camp/name when one exists.
    /// </summary>
    public static Camp SelectSafestAvailableAfterDeath(
        IEnumerable<Camp> camps,
        string failedCampId,
        string failedMonsterName,
        Random random = null)
    {
        Camp[] safe = camps?
            .Where(camp => camp != null && camp.Reachable && camp.LiveMobCount > 0 &&
                           camp.LowestCon > ConColor.GREY)
            .ToArray() ?? Array.Empty<Camp>();
        if (safe.Length == 0)
            return null;

        Camp[] alternatives = safe.Where(camp =>
                !string.Equals(camp.Id, failedCampId, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(camp.MonsterName, failedMonsterName, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        Camp[] pool = alternatives.Length > 0 ? alternatives : safe;
        ConColor safestCon = pool.Min(camp => camp.TypicalCon);
        return SelectUniformGrindCamp(pool.Where(camp => camp.TypicalCon == safestCon), random);
    }
}

/// <summary>
/// Low-frequency policy for real, persistent world bots taking short town breaks.
/// Temporary helpers and player-led bots are categorically excluded.
/// </summary>
public static class AutonomousTownDowntime
{
    public const double StartChancePerEligibilityCheck = 0.15;
    public static readonly TimeSpan MinimumDuration = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan MaximumDuration = TimeSpan.FromMinutes(30);

    public static bool RollAtTaskBoundary(double roll) => roll >= 0 && roll < StartChancePerEligibilityCheck;

    // Travel and higher-priority services consume the same original budget.
    // Never promise a fifteen-minute break if that much time no longer remains.
    public static TimeSpan? RollWithinBudget(TimeSpan remaining, Random random = null)
    {
        if (remaining < MinimumDuration) return null;
        random ??= Random.Shared;
        double maximum = Math.Min(MaximumDuration.TotalMilliseconds, remaining.TotalMilliseconds);
        return TimeSpan.FromMilliseconds(MinimumDuration.TotalMilliseconds +
            random.NextDouble() * (maximum - MinimumDuration.TotalMilliseconds));
    }
}

/// <summary>
/// Resource recovery is a combat-readiness action, never a travel prerequisite.
/// Callers decide that they are at a legitimate rest point and use this policy
/// only to determine whether a real player resource is still missing.
/// </summary>
public static class AutonomousRestPolicy
{
    public const byte HealthRestThreshold = 70;
    public const byte PowerRestThreshold = 45;
    public const byte EnduranceRestThreshold = 35;

    public static bool NeedsRecovery(
        byte healthPercent,
        byte manaPercent,
        byte endurancePercent,
        bool usesPower) =>
        healthPercent < HealthRestThreshold ||
        (usesPower && manaPercent < PowerRestThreshold) ||
        endurancePercent < EnduranceRestThreshold;

    public static bool IsFullyRecovered(
        byte healthPercent,
        byte manaPercent,
        byte endurancePercent,
        bool usesPower) =>
        healthPercent >= 100 && (!usesPower || manaPercent >= 100) && endurancePercent >= 100;

    // Cosmetic movement around an idle real-player leader must never suppress
    // recovery. Actual leader travel and all non-ambient bot movement retain
    // the normal movement block.
    public static bool MovementBlocksRest(
        bool botMoving,
        bool leaderMoving,
        bool ambientWanderMovement) =>
        leaderMoving || botMoving && !ambientWanderMovement;

    // Starting recovery uses the existing low-resource thresholds; once seated,
    // finish recovering instead of standing as soon as those thresholds are crossed.
    public static bool ShouldRest(
        bool atRestPoint, bool moving, bool inCombat, bool alreadyResting,
        byte healthPercent, byte manaPercent, byte endurancePercent, bool usesPower) =>
        atRestPoint && !moving && !inCombat &&
        (alreadyResting
            ? !IsFullyRecovered(healthPercent, manaPercent, endurancePercent, usesPower)
            : NeedsRecovery(healthPercent, manaPercent, endurancePercent, usesPower));
}

public static class AutonomousFormation
{
    public sealed record Offset(int Distance, int AngleDegrees);

    public static Offset For(string botName, bool dungeonOrTightInterior)
    {
        int hash = StringComparer.OrdinalIgnoreCase.GetHashCode(botName ?? string.Empty) & int.MaxValue;
        // Keep player-led party members in the same loose circular formation, but
        // at 30% of the former radius (70% closer to their leader).
        int formerDistance = dungeonOrTightInterior ? 90 + hash % 90 : 210 + hash % 310;
        int minimumDistance = dungeonOrTightInterior ? 40 : 60;
        int distance = Math.Max(minimumDistance, (int)Math.Round(formerDistance * 0.30));
        int angle = (hash / 17) % 360;
        return new(distance, angle);
    }

    public static Offset ForIdleWander(string botName, bool dungeonOrTightInterior, int wanderCycle)
    {
        Offset formation = For(botName, dungeonOrTightInterior);
        int hash = HashCode.Combine(
            StringComparer.OrdinalIgnoreCase.GetHashCode(botName ?? string.Empty),
            wanderCycle);
        hash &= int.MaxValue;

        // Ambient wandering stays close: at most 30% beyond the normal circle,
        // with a small sideways drift so party members do not march in a line.
        double radialScale = 1.0 + (hash % 31) / 100d;
        int angleDrift = (hash / 31) % 71 - 35;
        int distance = (int)Math.Round(formation.Distance * radialScale);
        int angle = (formation.AngleDegrees + angleDrift + 360) % 360;
        return new(distance, angle);
    }
}

