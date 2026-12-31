using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using DOL.GS.PacketHandler;
using VC = DOL.GS.AutonomousBotVoiceCorpus;

namespace DOL.GS;

/// <summary>
/// Talk inside the real player's group (bot voices, 0.36-se.4). Gamebots in a player's group never said
/// anything unprompted (BotBrain skipped them), so a group of bots felt like a group of pets. Now, out of
/// combat, one of them says a corpus "group" line in /group every 4-8 minutes (the first one or two minutes
/// after the group forms), and a groupmate may answer it. Never during a fight, and only with bot voices on.
/// </summary>
public static class AutonomousBotGroupChatter
{
    public const int FirstLineMinMs = 60_000;
    public const int FirstLineMaxMs = 120_000;
    public const int MinGapMs = 4 * 60_000;
    public const int MaxGapMs = 8 * 60_000;

    private sealed class Next
    {
        public long LastPlayerReply;
    }

    /// <summary>A player's /group lines are answered at most this often per group.</summary>
    public const int PlayerReplyCooldownMs = 5_000;

    private static readonly ConditionalWeakTable<Group, Next> Groups = new();

    /// <summary>The next gap: a first line soon after the group forms, then every 4-8 minutes.</summary>
    public static long NextGapMs(bool first, Random random) =>
        first ? FirstLineMinMs + random.Next(FirstLineMaxMs - FirstLineMinMs + 1) : MinGapMs + random.Next(MaxGapMs - MinGapMs + 1);

    /// <summary>The budget meter's key for a group.</summary>
    internal static long KeyOf(Group group) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(group);

    /// <summary>True when it is this group's turn to hear a line now (and books the next turn).</summary>
    public static bool TakeTurn(object sync, Func<long> get, Action<long> set, long now, Random random, bool known)
    {
        lock (sync)
        {
            if (!known)
            {
                set(now + NextGapMs(true, random));
                return false;
            }
            if (now < get())
                return false;
            set(now + NextGapMs(false, random));
            return true;
        }
    }

    /// <summary>"can u come to mularn?", "come here", "meet me at the bridge": the player asks a groupmate to come. Pure.</summary>
    public static bool AsksToCome(string message)
    {
        if (string.IsNullOrWhiteSpace(message))
            return false;
        string text = " " + new string(message.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : ' ').ToArray()) + " ";
        while (text.Contains("  "))
            text = text.Replace("  ", " ");
        return new[] { " can u come ", " can you come ", " could u come ", " could you come ", " come to me ", " come here ", " meet me ",
            " come help ", " come with me ", " join me ", " get over here ", " come find me ", " u coming ", " you coming ", " r u coming ", " are you coming " }.Any(text.Contains);
    }

    /// <summary>What a groupmate asked to come says. Same region: it is on its way (it follows the player there). Pure.</summary>
    public static string ComeReply(bool sameRegion, int distance, string zone, Random random)
    {
        string where = string.IsNullOrEmpty(zone) ? "the other side of the realm" : zone;
        if (sameRegion && distance <= 3_000)
            return random.Next(3) switch { 0 => "right behind you", 1 => "here", _ => "coming" };
        if (sameRegion)
            return random.Next(2) == 0 ? "omw" : $"omw, im over in {where}, give me a few";
        return random.Next(2) == 0 ? $"im over in {where}, cant get to you from here. come find me?" : $"stuck over in {where} for now, meet up later?";
    }

    /// <summary>From the bot's ambient chat check: maybe say a group line. True when the bot spoke.</summary>
    public static bool TryGroupLine(GameBot bot)
    {
        if (!AutonomousBotVoices.Enabled || bot?.Group == null || !bot.IsAutonomousWorldBot || bot.IsTemporaryGroupHelper ||
            !bot.IsAlive || bot.InCombat || bot.IsCasting || !AutonomousLivingServer.GroupHasPlayer(bot.Group))
            return false;
        Group group = bot.Group;
        GameLiving[] members = group.GetMembersInTheGroup().ToArray();
        if (members.Any(member => member.IsAlive && member.InCombat))
            return false;
        // Group talk is about the hunt the bot shares with the player ("nice pull", "pulling in 5"). Play test 2026-10-27: a
        // groupmate across the zone said "you have the patience of a saint with these pulls" while the player stood in town.
        if (!AutonomousBotCombatCalls.SawTheFight(bot.InCombat, members.Where(member => member is GamePlayer && member.CurrentRegion == bot.CurrentRegion)
                .Select(member => (int?)bot.GetDistanceTo(member)).Min()))
            return false;
        bool known = Groups.TryGetValue(group, out Next next);
        next ??= Groups.GetValue(group, _ => new Next());
        // Beta 1.1.2: the group channel's budget paces the banter (chat-budget.json "group"), after a first quiet minute or two.
        long now = GameLoop.GameLoopTime;
        long key = KeyOf(group);
        if (!known)
        {
            AutonomousChatBudget.Meter.Delay(AutonomousChatBudget.Channel.Group, key, now + NextGapMs(true, Random.Shared));
            return false;
        }
        var verdict = AutonomousChatBudget.Meter.TryStart(AutonomousChatBudget.Channel.Group, key, now,
            AutonomousChatBudget.LiveBand(AutonomousChatBudget.Channel.Group, 0), Random.Shared);
        if (verdict is AutonomousChatBudget.Verdict.HoldCeiling or AutonomousChatBudget.Verdict.HoldGap)
        {
            AutonomousChatWhy.CountHeld(AutonomousChatBudget.Channel.Group,
                verdict == AutonomousChatBudget.Verdict.HoldCeiling ? AutonomousChatWhy.Held.Ceiling : AutonomousChatWhy.Held.Gap);
            return false;
        }
        // daoc-divided-linux: the line fits the moment (GroupMoments); the most particular moment's own lines come first.
        GamePlayer player = members.OfType<GamePlayer>().FirstOrDefault();
        List<string> moments = GroupMoments.Now(group, player);
        bool hunted = moments.Contains(GroupMoments.Hunted);
        // 1.1.3: a line that fits the group's real size and the bot's state ("who is main assist?" not in a duo).
        int size = members.Length;
        bool away = AutonomousChatEngagement.WasAway(bot.DatabaseID, now, bot.IsReturningAfterRelease);
        // RC6 on the owner's PC: "oom, give me a minute" and "need a quick med" from a wizard at full power. A line about the bot's
        // own power or a rest fits only when it is low.
        bool low = bot.MaxMana > 0 && bot.ManaPercent < 40 || bot.EndurancePercent < 30 || bot.HealthPercent < 50;
        var slots = new Dictionary<string, string>(StringComparer.Ordinal) { ["player"] = player?.Name ?? "" };
        bool Fits(VC.Line line) =>
            // A line with no moment of its own that talks of the hunt still waits for one.
            (hunted || line.Needs.Any(need => need.StartsWith("grp_", StringComparison.Ordinal)) || !AutonomousBotCombatCalls.IsHuntTalk(line.Text)) &&
            (low || !AutonomousBotCombatCalls.ClaimsLow(line.Text)) && AutonomousChatEngagement.FitsGroup(line.Text, size, away);
        VC.Picked picked = null;
        if (moments.Count > 0 && (moments[0] == GroupMoments.Afk || Random.Shared.NextDouble() < 0.75))
        {
            string moment = moments[0] == GroupMoments.Afk ? moments[0] : moments[Random.Shared.Next(moments.Count)];
            AutonomousBotVoices.TryLine(bot, "group", out picked, slots: slots, flags: moments, filter: line => line.Needs.Contains(moment) && Fits(line));
            if (picked != null && moment == GroupMoments.Afk)
                GroupMoments.SaidAfk(group);
        }
        if (picked == null && !AutonomousBotVoices.TryLine(bot, "group", out picked, slots: slots, flags: moments,
                filter: line => !line.Needs.Contains(GroupMoments.Afk) && Fits(line)))
            return false;
        Send(bot, picked.Text, picked.Line?.Invites ?? "");
        AutonomousChatWhy.Record(bot, "group", "ambient", "said", AutonomousBotChatCoordinator.RuleOf(picked.Line, "group"), VC.Specificity(picked.Line),
            "the group channel's turn, out of combat", picked.Text, picked.Line?.Id);
        if (!string.IsNullOrEmpty(picked.Correction))
            AutonomousLivingServer.Later(bot, 1_200 + Random.Shared.Next(1_400), () => bot.Group == group, () => Send(bot, picked.Correction, remember: false));
        Answer(bot, group, picked);
        return true;
    }

    /// <summary>
    /// The talking update audit: the player dies in a group of gamebots and nobody said a word. Now a groupmate does, a moment
    /// later: one that can rez says it will ("rez coming, dont release"), another "ouch, sorry". Not during a wipe call.
    /// </summary>
    public static void OnPlayerDying(GamePlayer player)
    {
        if (!AutonomousBotVoices.Enabled || player?.Group == null || Random.Shared.NextDouble() >= 0.75)
            return;
        Group group = player.Group;
        GameBot[] mates = group.GetMembersInTheGroup().OfType<GameBot>()
            .Where(mate => mate.IsAutonomousWorldBot && !mate.IsTemporaryGroupHelper && mate.IsAlive)
            // Play test 2026-10-27: Yrilda, in Aegir, said "that one came out of nowhere" when the player died in Midgard.
            .Where(mate => AutonomousBotCombatCalls.SawTheFight(mate.InCombat,
                mate.CurrentRegion == player.CurrentRegion ? (int?)mate.GetDistanceTo(player) : null))
            .OrderByDescending(mate => mate.ResurrectionSpell != null && mate.ResurrectionSpell.Level <= mate.Level)
            .ThenBy(_ => Random.Shared.Next()).ToArray();
        if (mates.Length == 0)
            return;
        GameBot speaker = mates[0];
        AutonomousLivingServer.Later(speaker, 1_500 + Random.Shared.Next(2_000), () => speaker.Group == group && speaker.IsAlive && !player.IsAlive,
            () =>
            {
                // Not in a wipe, which has its own call; and "ill rez you" only from a bot that will come and do it (review 2026-10-26).
                var members = group.GetMembersInTheGroup();
                if (members.Count(member => member.IsAlive) * 2 < members.Count)
                    return;
                bool willRez = AutonomousBotChatCoordinator.WillComeRez(speaker, player);
                if (AutonomousBotVoices.TryLine(speaker, "combat", out VC.Picked picked, topic: "player_down", relax: true,
                        withoutFlags: willRez ? null : ["can_rez"]))
                    Send(speaker, picked.Text, "none", player.Name);
            });
    }

    /// <summary>
    /// The talking update: a gamebot that joins the player's group says hello in /group a moment later ("hi all, ty for the
    /// inv"), most of the time. Lines of kind lfg, topic join.
    /// </summary>
    public static void OnJoinedPlayerGroup(GameBot bot)
    {
        if (!AutonomousBotVoices.Enabled || bot?.IsAutonomousWorldBot != true || bot.IsTemporaryGroupHelper || Random.Shared.NextDouble() >= 0.75)
            return;
        Group group = bot.Group;
        AutonomousLivingServer.Later(bot, 2_500 + Random.Shared.Next(3_500), () => bot.Group == group && bot.IsAlive && !bot.InCombat, () =>
        {
            // 1.1.3: "where are you all?" only to a group of three or more.
            int size = bot.Group?.MemberCount ?? 0;
            if (AutonomousBotVoices.TryLine(bot, "lfg", out VC.Picked picked, topic: "join", relax: true,
                    filter: line => AutonomousChatEngagement.FitsGroup(line.Text, size, false)))
                Send(bot, picked.Text, "none");
        });
    }

    /// <summary>A groupmate may pick the line up, as in /faction (a question nearly always, a remark sometimes).</summary>
    private static void Answer(GameBot speaker, Group group, VC.Picked opener)
    {
        string[] chain = VC.AnswerChain(opener.Line.Invites);
        if (chain.Length == 0)
            return;
        GameBot[] mates = group.GetMembersInTheGroup().OfType<GameBot>()
            .Where(mate => mate != speaker && mate.IsAutonomousWorldBot && !mate.IsTemporaryGroupHelper && mate.IsAlive)
            .OrderBy(_ => Random.Shared.Next()).ToArray();
        if (AutonomousBotChatCoordinator.BotReplyCount(opener.Line.Invites, Math.Min(1, mates.Length), Random.Shared) == 0)
            return;
        GameBot mate = mates[0];
        var slots = new Dictionary<string, string>(StringComparer.Ordinal) { ["player"] = speaker.Name };
        foreach (string answers in chain)
        {
            int size = group.MemberCount;
            bool away = AutonomousChatEngagement.WasAway(mate.DatabaseID, GameLoop.GameLoopTime, mate.IsReturningAfterRelease);
            if (!AutonomousBotVoices.TryLine(mate, "reply", out VC.Picked reply, answers: answers, slots: slots,
                    filter: line => AutonomousChatShortTalk.ReplyFits(opener.Text, line.Text) && AutonomousChatEngagement.FitsGroup(line.Text, size, away)))
                continue;
            int delay = AutonomousBotChatCoordinator.ReplyDelayMs(reply.Text, 0, Random.Shared);
            AutonomousLivingServer.Later(mate, delay, () => mate.Group == group && mate.IsAlive && !mate.InCombat, () => Send(mate, reply.Text));
            return;
        }
    }

    /// <summary>
    /// The player said something in /group: a groupmate answers in /group, as /faction and /say do (live test 2026-10-18:
    /// "hi" and "where to next?" in /group got no answer). Bots that are fighting or casting stay quiet.
    /// </summary>
    public static void OnPlayerGroupChat(GamePlayer player, string message)
    {
        if (player?.Group != null && !string.IsNullOrWhiteSpace(message))
            BotChatTranscript.Player("group", player, message);
        GroupMoments.Active(player?.Group); // daoc-divided-linux
        if (BotSpecCall.TryHandle(player, message))
            return;
        if (player?.Group != null && PlayerGroupOrders.IsPullCall(message) && player.Group.GetMembersInTheGroup().OfType<GameBot>().Any())
        {
            Commands.PullGroupCommandHandler.Pull(player);
            return;
        }
        if (player?.Group != null && PlayerRunOrder.IsRunCall(message) && player.Group.GetMembersInTheGroup().OfType<GameBot>().Any())
        {
            ChatUtil.SendSystemMessage(player, PlayerRunOrder.Give(player));
            return;
        }
        if (!AutonomousBotVoices.Enabled || player?.Group is not Group group || string.IsNullOrWhiteSpace(message))
            return;
        // Beta 1.1.2: the screen runs before every route, the thread follow-ups too (round 3).
        if (AutonomousBotChatCoordinator.Screened(player, message, "group"))
            return;
        GameBot[] mates = group.GetMembersInTheGroup().OfType<GameBot>()
            .Where(mate => mate.IsAutonomousWorldBot && !mate.IsTemporaryGroupHelper && mate.IsAlive && !mate.InCombat && !mate.IsCasting)
            .OrderBy(_ => Random.Shared.Next()).ToArray();
        if (mates.Length == 0)
            return;
        GameBot[] named = mates.Where(mate => AutonomousBotChatCoordinator.ContainsMention(message, mate.Name)).ToArray();
        string query = named.Length > 0 && AutonomousChatThreads.WithoutName(message, named[0].Name) is { Length: > 0 } unnamed ? unnamed : message;
        var question = AutonomousChatKnowledge.FollowUp(query);
        // A party's general thread also holds other players' replies. Never borrow one for "where is that?".
        var prior = question == AutonomousChatKnowledge.DirectionQuestion.None ? null :
            AutonomousChatKnowledge.Places.Recent(player, group, player.Realm, GameLoop.GameLoopTime);
        if (question != AutonomousChatKnowledge.DirectionQuestion.None && prior == null)
            return;
        if (prior == null && !AutonomousChatKnowledge.DirectQuestion(query) &&
            AutonomousBotChatCoordinator.TryThreadReply(player, message, AutonomousChatThreads.GroupChannel(group),
                AutonomousBotChatCoordinator.ThreadScope.Group))
            return;
        Next next = Groups.GetValue(group, _ => new Next());
        lock (next)
        {
            // A follow-up can come immediately after delivery. Repeating it before the next reply still hits the cooldown.
            if (next.LastPlayerReply > 0 && GameLoop.GameLoopTime - next.LastPlayerReply < PlayerReplyCooldownMs &&
                (prior == null || prior.At <= next.LastPlayerReply))
                return;
            next.LastPlayerReply = GameLoop.GameLoopTime;
        }
        // Beta 1.1.2, second pass: a line to someone else in the group draws at most a laugh (light teasing).
        if (named.Length == 0 && AutonomousChatScreen.OtherAddressee(message, null) is { } other)
        {
            eAutonomousChatIntent toOther = AutonomousChatIntentModel.Predict(message);
            if (AutonomousChatScreen.MayReactToOthers("group", toOther) && Random.Shared.NextDouble() < 0.4)
            {
                GameBot teaser = mates[0];
                string laugh = AutonomousBotVoices.StyleFor(teaser, AutonomousChatReplyBudget.Reaction("laugh", Random.Shared));
                AutonomousLivingServer.Later(teaser, AutonomousBotChatCoordinator.ReplyDelayMs(teaser, message, laugh, 0, Random.Shared),
                    () => teaser.Group == group && teaser.IsAlive, () => Send(teaser, laugh, "", player.Name));
            }
            else
                AutonomousChatWhy.RecordSilence(player.Realm, "group", "player " + player.Name, "none other", 0, $"said to {other}", player.Name);
            return;
        }
        GameBot[] pool = named.Length > 0 ? named : mates;
        message = query;
        AutonomousChatKnowledge.Spot place;
        string knowledge;
        if (prior != null)
        {
            knowledge = AutonomousChatKnowledge.FollowUpAnswer(player, question, prior.Place, out place);
            if (knowledge == null)
                return;
        }
        else if (!AutonomousChatKnowledge.TryAnswer(player, message, out knowledge, out place))
            knowledge = null;
        if (!string.IsNullOrWhiteSpace(knowledge))
        {
            GameBot answerer = pool.FirstOrDefault(mate => mate.DatabaseID == prior?.Speaker) ?? pool[0];
            AutonomousLivingServer.Later(answerer, AutonomousBotChatCoordinator.ReplyDelayMs(knowledge, 0, Random.Shared),
                () => player.Group == group && answerer.Group == group && AutonomousLivingServer.CanTalk(answerer), () =>
                {
                    if (player.Group == group && Send(answerer, AutonomousBotVoices.StyleFor(answerer, knowledge),
                        "", player.Name, expectedGroup: group))
                        AutonomousChatKnowledge.Places.Note(player, group, place, answerer.DatabaseID, player.Realm, GameLoop.GameLoopTime);
                });
            return;
        }
        eAutonomousChatIntent intent = AutonomousChatIntentModel.Predict(message);
        // The talking update audit: "adds!!", "INC", "train coming RUN" in a PvE group drew "im nowhere near the frontier". A
        // groupmate takes the warning ("got it", "on it").
        if (AutonomousChatReplyBudget.IsAlarm(message, intent))
        {
            GameBot heard = pool[0];
            // Beta 1.1.2, round 2: an inc call gets a terse "where" or "on it", not "ty for the heads up" (too polite for a call).
            if (AutonomousChatContext.Reply(message, intent, AutonomousChatShortTalk.QuestionShape(message),
                    AutonomousBotChatCoordinator.ContextFor(heard, player, "group"), Random.Shared) is { } call)
            {
                string callText = AutonomousBotVoices.StyleFor(heard, call.Text);
                AutonomousLivingServer.Later(heard, AutonomousBotChatCoordinator.ReplyDelayMs(heard, message, callText, 0, Random.Shared) / 2,
                    () => heard.Group == group && heard.IsAlive, () => Send(heard, callText, "none", player.Name));
            }
            else if (AutonomousBotVoices.TryLine(heard, "reply", out VC.Picked ok, answers: "player_headsup", relax: true))
                AutonomousLivingServer.Later(heard, AutonomousBotChatCoordinator.ReplyDelayMs(ok.Text, 0, Random.Shared) / 2,
                    () => heard.Group == group && heard.IsAlive, () => Send(heard, ok.Text, "none", player.Name));
            return;
        }
        // Play test 2026-10-27: "can u come to mularn?" to Yrilda drew nothing (read as banter). A groupmate asked to come says
        // honestly whether it can: it follows the player within a region, it can't cross into another region on its own.
        if (AsksToCome(message))
        {
            GameBot asked = pool[0];
            string answer = ComeReply(asked.CurrentRegion == player.CurrentRegion,
                asked.CurrentRegion == player.CurrentRegion ? asked.GetDistanceTo(player) : int.MaxValue, asked.CurrentZone?.Description, Random.Shared);
            AutonomousLivingServer.Later(asked, AutonomousBotChatCoordinator.ReplyDelayMs(answer, 0, Random.Shared),
                () => asked.Group == group && asked.IsAlive, () => Send(asked, AutonomousBotVoices.StyleFor(asked, answer), "", player.Name));
            return;
        }
        // daoc-divided-linux: "ready?" is answered from the bot's own state.
        if (GroupMoments.AsksIfReady(message))
        {
            GameBot worn = pool.FirstOrDefault(mate => mate.HealthPercent < 70 || mate.MaxMana > 0 && mate.ManaPercent < 50);
            GameBot mate = worn ?? pool[0];
            if (AutonomousBotVoices.TryLine(mate, "reply", out VC.Picked state, answers: worn == null ? "player_ready" : "player_ready_wait", relax: true))
            {
                AutonomousLivingServer.Later(mate, AutonomousBotChatCoordinator.ReplyDelayMs(state.Text, 0, Random.Shared),
                    () => mate.Group == group && mate.IsAlive, () => Send(mate, state.Text, "none", player.Name));
                return;
            }
        }
        // A group is small: one answer, two for a hello or a ding.
        int count = Math.Min(AutonomousBotChatCoordinator.PlayerReplyCount(intent, false, named.Length > 0, pool.Length, Random.Shared),
            intent is eAutonomousChatIntent.Greeting or eAutonomousChatIntent.Ding ? 2 : 1);
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int due = 0;
        string lastRoute = null;
        for (int i = 0; i < pool.Length && used.Count < count; i++)
        {
            GameBot mate = pool[i];
            AutonomousBotChatCoordinator.ReplyChoice choice = AutonomousBotChatCoordinator.ReplyChoiceToPlayer(mate, player, message, named.Length > 0);
            lastRoute = choice.Route;
            if (string.IsNullOrEmpty(choice.Text) || !AutonomousBotChatCoordinator.TryAddDistinctResponse(used, choice.Text, out string reply))
                continue;
            due = AutonomousBotChatCoordinator.ReplyDelayMs(mate, message, reply, due, Random.Shared);
            string text = reply;
            AutonomousLivingServer.Later(mate, due, () => mate.Group == group && mate.IsAlive && !mate.InCombat, () =>
            {
                Send(mate, text, "", player.Name);
                AutonomousChatWhy.Record(mate, "group", "player " + player.Name, "said", choice.Route, AutonomousChatReplyFit.Of(choice.Route, message),
                    named.Length > 0 ? "named in the line" : "a groupmate answers", text, choice.Line?.Id, player.Name);
            });
        }
        // daoc-divided-linux: a line meant to be answered that nothing fits gets "what was that?" rather than silence.
        if (used.Count == 0 && count > 0 && intent is not eAutonomousChatIntent.Abuse &&
            AutonomousBotVoices.TryLine(pool[0], "reply", out VC.Picked unclear, answers: "player_unclear", relax: true))
        {
            GameBot puzzled = pool[0];
            AutonomousLivingServer.Later(puzzled, AutonomousBotChatCoordinator.ReplyDelayMs(unclear.Text, 0, Random.Shared),
                () => puzzled.Group == group && puzzled.IsAlive && !puzzled.InCombat, () => Send(puzzled, unclear.Text, "none", player.Name));
            return;
        }
        if (used.Count == 0)
            AutonomousChatWhy.RecordSilence(player.Realm, "group", "player " + player.Name, lastRoute ?? "none", AutonomousChatReplyFit.Of(lastRoute, message),
                count == 0 ? $"a line like this ({intent}) draws no answer" : "no reply fits it", player.Name);
    }

    /// <summary>A bot's line in /group. The talking update: remembered in the group's thread (with what it invites, and the
    /// player it answered), so "why?", "ty" and answers to its questions follow on as in /faction.</summary>
    internal static bool Send(GameBot bot, string text, string invites = "", string to = null, bool remember = true,
        Group expectedGroup = null)
    {
        // 1.1.3, after RC6: the time-of-day pass every bot line takes (AutonomousBotVoiceCorpus.ForNow).
        text = AutonomousBotVoiceCorpus.ForNow(text);
        Group group = bot.Group;
        if (group != null && (expectedGroup == null || expectedGroup == group) && AutonomousLivingServer.GroupHasPlayer(group))
        {
            group.SendMessageToGroupMembers(bot, text, eChatType.CT_Group, eChatLoc.CL_ChatWindow);
            BotChatTranscript.Bot("group", bot.Name, bot.Realm, text);
            AutonomousChatEngagement.NoteGroupLine(bot.DatabaseID, text, GameLoop.GameLoopTime);
            AutonomousChatBudget.Meter.Count(AutonomousChatBudget.Channel.Group, KeyOf(group), GameLoop.GameLoopTime);
            if (remember)
                AutonomousChatThreads.Log.Record(AutonomousChatThreads.GroupChannel(group), bot.DatabaseID, bot.Name, text, invites,
                    GameLoop.GameLoopTime, to);
            return true;
        }
        return false;
    }
}
