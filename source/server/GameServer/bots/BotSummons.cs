using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using DOL.Database;
using DOL.Logging;

namespace DOL.GS;

/// <summary>
/// daoc-divided-linux: a free bot the player calls from anywhere (/invite, "lf healer"; owner 2026-12-25). After a few
/// seconds it appears at the teleporter or bind stone nearest the player, joins, and walks over; beside the player when no
/// such spot in the zone has a way to them.
/// </summary>
public static class BotSummons
{
    public const int DelayMs = 10_000;
    /// <summary>How long a summoned bot may take to walk over before the normal left-behind rule applies again.</summary>
    public const long WalkWindowMs = 15 * 60_000;

    private static Logger _log;
    private static Logger Log => _log ??= LoggerManager.Create(typeof(BotSummons));
    private static readonly ConcurrentDictionary<long, long> Pending = new();
    private static readonly ConcurrentDictionary<long, long> Walking = new();
    private static DbBindPoint[] _binds;

    public static bool IsWalkingOver(GameBot bot) =>
        bot != null && Walking.TryGetValue(bot.DatabaseID, out long until) && GameLoop.GameLoopTime < until;

    public static void Arrived(GameBot bot)
    {
        if (bot != null)
            Walking.TryRemove(bot.DatabaseID, out _);
    }

    /// <summary>Why the player can't take another member (null when they can).</summary>
    public static string PlayerBlocks(GamePlayer player)
    {
        if (player?.Group == null)
            return null;
        if (player.Group.Leader != player)
            return BotLedGroups.BotLeadsMessageFor(player) ?? "You are not the leader of your group.";
        return player.Group.MemberCount >= ServerProperties.Properties.GROUP_MAX_MEMBER ? "The group is full." : null;
    }

    public static void Summon(GamePlayer player, long botId, string name, eSpecType spec = eSpecType.None,
        Func<bool> stillWanted = null, Action<GameBot> joined = null)
    {
        if (PlayerBlocks(player) is { } blocked)
        {
            ChatUtil.SendSystemMessage(player, blocked);
            return;
        }
        long now = GameLoop.GameLoopTime;
        if (Pending.TryGetValue(botId, out long until) && now < until)
            return;
        Pending[botId] = now + DelayMs + 45_000;
        ChatUtil.SendSystemMessage(player, $"{name} is on the way.");
        After(DelayMs, () =>
        {
            if (stillWanted?.Invoke() == false)
                Pending.TryRemove(botId, out _);
            else
                Arrive(player, botId, name, spec, joined);
        });
    }

    private static void After(int delayMs, Action action)
    {
        Timer timer = null;
        timer = new Timer(_ =>
        {
            timer?.Dispose();
            NpcService.Instance.Post(static state =>
            {
                try
                {
                    state();
                }
                catch (Exception exception)
                {
                    Log.Warn("Bot summon failed", exception);
                }
            }, action);
        }, null, delayMs, Timeout.Infinite);
    }

    private static void Arrive(GamePlayer player, long botId, string name, eSpecType spec, Action<GameBot> joined)
    {
        if (player?.Client == null || player.ObjectState != GameObject.eObjectState.Active)
        {
            Pending.TryRemove(botId, out _);
            return;
        }
        if (AutonomousBotRegistry.TryGet(botId, out GameBot bot) && bot != null && bot.ObjectState == GameObject.eObjectState.Active)
        {
            // A bot on duty or in another player's group stays where it is: the invitation says why.
            if (!BotGroupInvite.CloseEnoughToInviteByName(player, bot) && bot.PlayerGroupLeader == null &&
                BotGroupInvite.DutyOf(bot) == BotGroupInvite.Duty.None && !AutonomousBotGroupCoordinator.LeavingEndsLockedParty(bot))
            {
                (int x, int y, int z) = ArrivalSpot(player);
                bot.MoveTo(player.CurrentRegionID, x, y, z, bot.Heading);
            }
            Join(player, bot, spec, joined);
            return;
        }
        (int sx, int sy, int sz) = ArrivalSpot(player);
        ushort region = player.CurrentRegionID;
        bool queued = AutonomousPopulationController.QueueLogin(botId, record =>
        {
            record.RegionId = region;
            record.X = sx;
            record.Y = sy;
            record.Z = sz;
            BotSim.MoveForWake(botId, region, sx, sy, sz); // else the simulated spot replaces this one at login
        });
        if (!queued)
        {
            Pending.TryRemove(botId, out _);
            ChatUtil.SendSystemMessage(player, $"{name} is not available right now. Try again in a moment.");
            return;
        }
        WaitForLogin(player, botId, name, spec, joined, 40);
    }

    private static void WaitForLogin(GamePlayer player, long botId, string name, eSpecType spec, Action<GameBot> joined, int tries)
    {
        After(1_000, () =>
        {
            if (AutonomousBotRegistry.TryGet(botId, out GameBot bot) && bot != null && bot.ObjectState == GameObject.eObjectState.Active &&
                player.ObjectState == GameObject.eObjectState.Active)
                Join(player, bot, spec, joined);
            else if (tries > 0)
                WaitForLogin(player, botId, name, spec, joined, tries - 1);
            else
            {
                Pending.TryRemove(botId, out _);
                ChatUtil.SendSystemMessage(player, $"{name} could not be reached.");
            }
        });
    }

    private static void Join(GamePlayer player, GameBot bot, eSpecType spec, Action<GameBot> joined)
    {
        Pending.TryRemove(bot.DatabaseID, out _);
        Walking[bot.DatabaseID] = GameLoop.GameLoopTime + WalkWindowMs;
        if (BotGroupInvite.TryInvite(player, bot))
        {
            if (spec != eSpecType.None)
                bot.RespecTo(spec);
            joined?.Invoke(bot);
        }
        else
            Walking.TryRemove(bot.DatabaseID, out _);
    }

    /// <summary>The nearest bind stone or teleporter in the player's zone with a way to the player, else beside the player.</summary>
    private static (int X, int Y, int Z) ArrivalSpot(GamePlayer player)
    {
        var beside = (player.X + Random.Shared.Next(-150, 151), player.Y + Random.Shared.Next(-150, 151), player.Z);
        Zone zone = player.CurrentZone;
        IPathfindingMgr nav = PathfindingProvider.Instance;
        if (zone == null || player.CurrentRegion.IsDungeon || !nav.IsAvailable || !nav.HasNavmesh(zone))
            return beside;
        _binds ??= DOLDB<DbBindPoint>.SelectAllObjects().ToArray();
        IEnumerable<Vector3> spots = _binds
            .Where(bind => bind.Region == player.CurrentRegionID && (bind.Realm == 0 || bind.Realm == (int)player.Realm))
            .Select(bind => new Vector3(bind.X, bind.Y, bind.Z))
            .Concat(AutonomousTownTeleporters.Porters(player.CurrentRegion)
                .Where(porter => porter is GameNPC npc && npc.Realm == player.Realm)
                .Select(porter => new Vector3(porter.X + AutonomousTownTeleporters.StandOffDistance, porter.Y, porter.Z)));
        var target = new Vector3(player.X, player.Y, player.Z);
        foreach (Vector3 spot in spots.Where(spot => zone.ZoneRegion.GetZone((int)spot.X, (int)spot.Y) == zone)
                     .OrderBy(spot => Vector3.DistanceSquared(spot, target)).Take(4))
            if (AutonomousZoneItinerary.HasCompleteCorridor(nav, zone, spot, target, true))
                return ((int)spot.X, (int)spot.Y, (int)spot.Z);
        return beside;
    }
}
