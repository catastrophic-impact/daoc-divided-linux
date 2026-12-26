using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using DOL.GS.PacketHandler;

namespace DOL.GS;

/// <summary>
/// daoc-divided-linux: "lf healer", "lf cursing warlock" (owner 2026-12-25): a free bot of the realm within five levels
/// answers by tell and offers to join; on yes it comes over (BotSummons) and takes the spec the call asks for. Sleeping
/// bots answer too.
/// </summary>
public static partial class AutonomousLivingServer
{
    public const int CallLevelGap = 5;
    private const long CallGapMs = 15_000;
    private const long CallDeclinedMs = 10 * 60_000;

    private static readonly Dictionary<string, long> NextCall = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<(long BotId, string Player), long> CallDeclined = new();

    /// <summary>True when the line was an "lf class/role" call, answered or not.</summary>
    public static bool TryAnswerCall(GamePlayer player, string message)
    {
        if (player?.Client == null || BotCallRoles.Parse(message) is not { } call)
            return false;
        if (BotSummons.PlayerBlocks(player) is { } blocked)
        {
            ChatUtil.SendSystemMessage(player, blocked);
            return true;
        }
        long now = GameLoop.GameLoopTime;
        lock (NextCall)
        {
            if (NextCall.TryGetValue(player.Name, out long next) && now < next)
                return true;
            NextCall[player.Name] = now + CallGapMs;
        }
        OfflineWorldBotRecord pick = AutonomousPopulationController.CachedRoster
            .Where(r => r is { IsRetired: false, IsAlive: true } && r.Realm == (int)player.Realm &&
                        Math.Abs(r.Level - player.Level) <= CallLevelGap && BotCallRoles.Matches(call, (eCharacterClass)r.ClassId) &&
                        FreeForCall(player, r, now))
            .OrderBy(r => BotCallRoles.Rank((eCharacterClass)r.ClassId, call.Role))
            .ThenBy(r => Math.Abs(r.Level - player.Level))
            .ThenBy(_ => Random.Shared.Next())
            .FirstOrDefault();
        if (pick == null)
        {
            ChatUtil.SendSystemMessage(player, $"No free {call.Wanted} within {CallLevelGap} levels of you answers.");
            return true;
        }
        eSpecType spec = BotCallRoles.SpecFor((eCharacterClass)pick.ClassId, call);
        long botId = pick.BotId;
        string name = pick.Name;
        string who = $"{name}, a level {pick.Level} {pick.ClassName},";
        string tell = $"{pick.Level} {pick.ClassName.ToLowerInvariant()} here, inv?";
        int delay = 3_000 + Random.Shared.Next(5_000);
        AfterCall(delay, player, () =>
        {
            ChatUtil.SendSendMessage(player.Client, "Social.ReceiveMessage.Private.Sends", name, tell);
            player.Out.SendCustomDialog($"{who} wants to join you. Accept?", (answering, response) =>
            {
                if (response == 0x01)
                    BotSummons.Summon(answering, botId, name, spec);
                else
                    lock (NextCall)
                        CallDeclined[(botId, answering.Name)] = GameLoop.GameLoopTime + CallDeclinedMs;
            });
        });
        return true;
    }

    private static bool FreeForCall(GamePlayer player, OfflineWorldBotRecord record, long now)
    {
        lock (NextCall)
            if (CallDeclined.TryGetValue((record.BotId, player.Name), out long until) && now < until)
                return false;
        if (!AutonomousBotRegistry.TryGet(record.BotId, out GameBot bot) || bot == null)
            return !(BotSim.TryGetState(record.BotId, out BotSim.State state) && state.Dead);
        return CanTalk(bot) && bot.PlayerGroupLeader == null && (bot.Group == null || bot.Group != player.Group) &&
               ServerRules.HybridCoopRules.CanGroup(player, bot) && BotGroupInvite.DutyOf(bot) == BotGroupInvite.Duty.None &&
               !AutonomousBotGroupCoordinator.LeavingEndsLockedParty(bot);
    }

    private static void AfterCall(int delayMs, GamePlayer player, Action action)
    {
        Timer timer = null;
        timer = new Timer(_ =>
        {
            timer?.Dispose();
            ClientService.Instance.Post(static state =>
            {
                if (state.Player.Client != null && state.Player.ObjectState == GameObject.eObjectState.Active)
                    state.Action();
            }, (Player: player, Action: action));
        }, null, delayMs, Timeout.Infinite);
    }
}
