using System;
using System.Collections.Concurrent;
using System.Linq;
using DOL.Logging;

namespace DOL.GS;

/// <summary>
/// daoc-divided-linux: battleground parties. An ungrouped bot inside draws a party size (solo, small, full eight) and takes
/// that many ungrouped bots of its realm with it; the group is left when the bot is no longer on a battleground tour there.
/// </summary>
public static class AutonomousBattlegroundParties
{
    private static readonly ConcurrentDictionary<Group, byte> Parties = new();
    private static readonly ConcurrentDictionary<long, long> SoloUntil = new();
    private static readonly object Sync = new();
    private static Logger _log;

    /// <summary>Party size from a 0-99 roll: 30% solo, 20% 2-3, 25% 4-7, 25% eight. Pure.</summary>
    public static int SizeFor(int roll, int spread) => roll < 30 ? 1 : roll < 50 ? 2 + spread % 2 : roll < 75 ? 4 + spread % 4 : 8;

    public static bool IsParty(Group group) => group != null && Parties.ContainsKey(group);

    /// <summary>One key for a whole party, so it takes part in a keep attempt together or not at all.</summary>
    public static long KeyOf(GameBot bot) =>
        IsParty(bot.Group) && bot.Group.LivingLeader is GameBot leader ? leader.DatabaseID : bot.DatabaseID;

    private static bool Belongs(GameBot bot, ushort region) =>
        bot.CurrentRegionID == region && AutonomousObjectiveAssignments.Is(bot, eAutonomousObjectiveKind.Battleground);

    public static void Join(GameBot bot, BattlegroundBrackets.Bracket bracket)
    {
        long now = GameLoop.GameLoopTime;
        if (bot.Group != null || bot.InCombat || SoloUntil.TryGetValue(bot.DatabaseID, out long until) && now < until)
            return;
        lock (Sync)
        {
            if (bot.Group != null) return;
            int size = SizeFor(Random.Shared.Next(100), Random.Shared.Next(8));
            // A solo draw (or nobody to take) is kept for 10-20 minutes.
            SoloUntil[bot.DatabaseID] = now + Random.Shared.Next(10 * 60_000, 20 * 60_000);
            if (size == 1) return;
            GameBot[] mates = AutonomousBotRegistry.Snapshot()
                .Where(other => other != bot && other.IsAlive && other.Group == null && !other.InCombat && other.Realm == bot.Realm &&
                                !other.IsTemporaryGroupHelper && !BotDutyLeases.IsSpokenForByPlayer(other) && Belongs(other, bracket.RegionId) &&
                                !(SoloUntil.TryGetValue(other.DatabaseID, out long solo) && now < solo))
                .OrderBy(bot.GetDistanceTo).Take(size - 1).ToArray();
            if (mates.Length == 0) { SoloUntil[bot.DatabaseID] = now + 60_000; return; }
            var group = new Group(bot);
            Parties[group] = 0; // first, so the coordinator never takes it for a task group
            GroupMgr.AddGroup(group);
            if (!group.AddMember(bot)) { GroupMgr.RemoveGroup(group); return; }
            foreach (GameBot mate in mates)
                group.AddMember(mate);
            foreach (Group gone in Parties.Keys.Where(party => party.MemberCount < 2).ToArray())
                Parties.TryRemove(gone, out _);
            (_log ??= LoggerManager.Create(typeof(AutonomousBattlegroundParties)))
                .Info($"BG_PARTY region={bracket.RegionId} realm={bot.Realm} leader={bot.Name} size={group.MemberCount}");
        }
    }

    /// <summary>Leaves the battleground party once the bot is out of the battleground or on another goal.</summary>
    public static void LeaveIfGone(GameBot bot)
    {
        Group group = bot.Group;
        if (!IsParty(group) || BattlegroundBrackets.IsBattlegroundRegion(bot.CurrentRegionID) &&
            AutonomousObjectiveAssignments.Is(bot, eAutonomousObjectiveKind.Battleground))
            return;
        lock (Sync) group.RemoveMember(bot);
    }

    /// <summary>A stealther alone, or among stealthers only, on a battleground or frontier: it stays hidden.</summary>
    public static bool StaysHidden(GameBot bot)
    {
        if (bot?.CurrentRegion == null || !bot.IsAlive || bot.InCombat || bot.IsAttacking || bot.IsCasting || bot.IsOnHorse ||
            !(BattlegroundBrackets.IsBattlegroundRegion(bot.CurrentRegionID) || bot.CurrentRegion.IsRvR) ||
            !(AutonomousObjectiveAssignments.Is(bot, eAutonomousObjectiveKind.Battleground) ||
              AutonomousObjectiveAssignments.Is(bot, eAutonomousObjectiveKind.RvR)) ||
            GameRelic.IsPlayerCarryingRelic(bot))
            return false;
        return bot.Group == null ? IsStealther(bot) : bot.Group.GetMembersInTheGroup().All(member => member is GameBot mate && IsStealther(mate));
    }

    private static bool IsStealther(GameBot bot) =>
        BotRvrAmbush.IsStealthClass((eCharacterClass)bot.CharacterClass.ID) && bot.CharacterClass.ID != (int)eCharacterClass.Minstrel &&
        CompanionStealth.CanStealth(bot);

    /// <summary>In a group with others who cannot hide: no stealth until the fight has started.</summary>
    public static bool InMixedGroup(GameBot bot) =>
        bot.Group != null && bot.Group.GetMembersInTheGroup().Any(member => member is GameBot mate && !IsStealther(mate));
}
