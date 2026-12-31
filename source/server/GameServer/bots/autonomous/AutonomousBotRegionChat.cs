// daoc-divided-linux: bots answer what a player says in /region (owner 2026-12-31): a greeting, a group call or a question.
using System;
using System.Collections.Generic;
using System.Linq;
using DOL.GS.PacketHandler;
using DOL.Language;

namespace DOL.GS;

public static partial class AutonomousBotChatCoordinator
{
    private static readonly Dictionary<(ushort, string), long> LastRegionPlayerResponse = new();

    /// <summary>A greeting or a line that needs an answer draws a reply; other remarks are left alone. Pure.</summary>
    public static bool RegionLineWantsReply(string message) =>
        !string.IsNullOrWhiteSpace(message) &&
        (NeedsAnswer(message) || AutonomousChatIntentModel.Predict(message) == eAutonomousChatIntent.Greeting);

    public static void OnPlayerRegionChat(GamePlayer player, string message)
    {
        using var aiProfile = AiProfile.Scope(AiSystem.ChatPlayerReply); // AI_PROFILE: measures only
        if (!AutonomousBotVoices.Enabled || player?.CurrentRegion == null || string.IsNullOrWhiteSpace(message) ||
            Screened(player, message, "region"))
            return;
        BotChatTranscript.Player("region", player, message);
        if (AutonomousLivingServer.TryAnswerCall(player, message) || AutonomousLivingServer.TryAnswerWhoIsLfg(player, message))
            return;
        if (AutonomousLivingServer.SaysLookingForGroup(message) && AutonomousLivingServer.TryInviteLookingPlayer(player))
            return;
        if (!RegionLineWantsReply(message))
            return;
        lock (Sync)
        {
            if (!TryTakeReplyTurn(LastRegionPlayerResponse, player.CurrentRegionID, ReplyKey(player), GameLoop.GameLoopTime, LocalReplyGapMs,
                    NeedsAnswer(message)))
                return;
        }
        GameBot bot = AutonomousBotRegistry.Snapshot()
            .Where(candidate => candidate.Realm == player.Realm && candidate.CurrentRegion == player.CurrentRegion && Eligible(candidate))
            .OrderByDescending(candidate => ContainsMention(message, candidate.Name))
            .ThenBy(_ => Random.Shared.Next()).FirstOrDefault();
        if (bot == null)
        {
            // Nobody awake here: a sleeping bot of the region can still say hello.
            if (AutonomousChatIntentModel.Predict(message) == eAutonomousChatIntent.Greeting)
                BotSleepRegionChat.Greet(player);
            return;
        }
        ReplyChoice choice = AsksToJoinGroup(message) || BroadcastsLfg(message)
            ? new ReplyChoice(AutonomousBotVoices.StyleFor(bot, JoinReply(bot, player, Random.Shared, message)), "join")
            : AutonomousChatKnowledge.TryAnswer(player, message, out string knowledge)
                ? new ReplyChoice(AutonomousBotVoices.StyleFor(bot, knowledge), "knowledge")
                : Budgeted(VoicedChoice(bot, message, () => null, player, addressed: false, channel: "broadcast"), bot, message, false, "broadcast", player);
        if (string.IsNullOrWhiteSpace(choice.Text))
            return;
        string text = choice.Text;
        _ = new ECSGameTimer(bot, _ =>
        {
            if (!AutonomousLivingServer.IsSpeaker(bot) || !bot.IsAlive)
                return 0;
            SendRegion(player.CurrentRegion, player.Realm, bot.Name, text);
            BotChatTranscript.Bot("region", bot.Name, bot.Realm, text);
            return 0;
        }, ReplyDelayMs(bot, message, text, 0, Random.Shared) + 1_000);
    }

    /// <summary>One /region line to the realm's players in the region.</summary>
    internal static void SendRegion(Region region, eRealm realm, string name, string text)
    {
        foreach (GamePlayer listener in ClientService.Instance.GetPlayersOfRegion(region))
            if (listener.Realm == realm)
                listener.Out.SendMessage(LanguageMgr.GetTranslation(listener.Client?.Account?.Language ?? "EN", "Scripts.Players.Region.Message", name, text),
                    eChatType.CT_Broadcast, eChatLoc.CL_ChatWindow);
    }
}
