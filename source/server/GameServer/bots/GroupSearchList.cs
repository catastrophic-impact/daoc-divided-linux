using System;
using System.Collections.Generic;
using System.Linq;

namespace DOL.GS;

/// <summary>One line of the client's Group Search window. Not always a live object: a bot logged out by level-of-detail has one too.</summary>
public readonly record struct GroupSearchRow(string Name, byte Level, string ClassName, Zone Zone, bool Grouped);

/// <summary>
/// daoc-divided-linux: who the Group Search window lists (owner 2026-12-31): every ungrouped player and gamebot of the
/// player's realm within five levels, wherever they are. /invite by name brings a far or logged-out bot over.
/// </summary>
public static class GroupSearchList
{
    public const int LevelRange = 5;

    /// <summary>The packet counts rows in one byte and numbers solo rows from 30.</summary>
    public const int MaximumRows = 200;

    public static bool FitsLevel(int other, int own) => Math.Abs(other - own) <= LevelRange;

    /// <summary>Ungrouped players, then ungrouped bots; within each the closest levels first. Never the player.</summary>
    public static List<GroupSearchRow> SoloRows(GamePlayer player)
    {
        if (player == null)
            return [];

        IEnumerable<GroupSearchRow> players = ClientService.Instance.GetPlayers()
            .Where(other => other != player && other.Realm == player.Realm && other.Group == null && FitsLevel(other.Level, player.Level))
            .Select(Row);

        // Bots on a duty (siege, raid, stable route ...) would only refuse, so they are left out.
        IEnumerable<GroupSearchRow> awake = AutonomousBotRegistry.Snapshot()
            .Where(bot => AutonomousLivingServer.IsSpeaker(bot) && bot.IsAlive && bot.Realm == player.Realm && bot.Group == null &&
                          bot.PlayerGroupLeader == null && FitsLevel(bot.Level, player.Level) &&
                          BotGroupInvite.DutyOf(bot) == BotGroupInvite.Duty.None)
            .Select(Row);

        IEnumerable<GroupSearchRow> asleep = BotLod.Sleeping((int)player.Realm)
            .Where(record => record.IsAlive && FitsLevel(record.Level, player.Level))
            .Select(record => new GroupSearchRow(record.Name, (byte)record.Level,
                ScriptMgr.FindCharacterClass(record.ClassId)?.Name ?? record.ClassName,
                WorldMgr.GetRegion((ushort)record.RegionId)?.GetZone(record.X, record.Y), false));

        return Closest(players, player.Level).Concat(Closest(awake.Concat(asleep), player.Level)).Take(MaximumRows).ToList();
    }

    public static GroupSearchRow Row(GameLiving living) => new(living.Name, living.Level,
        ((IGamePlayer)living).CharacterClass.Name, living.CurrentZone, living.Group != null);

    private static IEnumerable<GroupSearchRow> Closest(IEnumerable<GroupSearchRow> rows, int level) =>
        rows.OrderBy(row => Math.Abs(row.Level - level)).ThenBy(row => row.Name, StringComparer.OrdinalIgnoreCase);
}
