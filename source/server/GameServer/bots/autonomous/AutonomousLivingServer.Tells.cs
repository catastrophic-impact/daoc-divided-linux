using System;
using System.Collections.Generic;
using System.Linq;
using DOL.GS.ServerProperties;
using VC = DOL.GS.AutonomousBotVoiceCorpus;

namespace DOL.GS;

/// <summary>
/// Tells a bot starts (the talking update). Now and then, about once every 25-45 minutes at most, a bot sends the player a
/// private message: a friend saying hello or thanks for an old group, a friend passing on realm news, a guildmate's small
/// talk, a friend offering a low-level player a hand, or a solo bot of about the same level in the same zone asking to duo.
/// Each tell is the start of a thread (AutonomousChatThreads): the player's answer gets a fitting reply, and "sure" to a duo
/// offer gets "ok, invite me". A bot's own invitation is in AutonomousLivingServer.GroupInvites. Needs bot voices and bot
/// memory (an answer to the player's /lfg needs voices only).
/// </summary>
public static partial class AutonomousLivingServer
{
    public const long TellGapMinMs = 25 * 60_000;
    public const long TellPairCooldownMs = 6 * 60 * 60_000L;

    /// <summary>The invitation recorded with a duo offer, so "sure" is answered with how to group.</summary>
    public const string AskGroupInvite = "ask_group";

    private static readonly Dictionary<(long BotId, string Player), long> LastTellPair = new();
    // When a bot leader last sent an unasked invite (BotLedGroups paces them by it).
    private static readonly Dictionary<string, long> LastStartedTell = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>How long since a leader's unasked invite to the player; MaxValue when none yet.</summary>
    public static long SinceLastBotTell(GamePlayer player, long now)
    {
        lock (LastStartedTell)
            return player != null && LastStartedTell.TryGetValue(player.Name, out long at) ? now - at : long.MaxValue;
    }

    public static void CountInviteAsTell(GamePlayer player, long now)
    {
        if (player == null)
            return;
        lock (LastStartedTell)
            LastStartedTell[player.Name] = now;
    }

    public static bool TellsOn => AutonomousBotVoices.Enabled && Properties.BOT_VOICES_TELLS;

    private static readonly System.Text.RegularExpressions.Regex HereWords = new(
        @"\b(here|same area|same mobs|soloing|same zone|out here)\b|\{zone\}", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>
    /// A duo offer from a bot too far off to be invited, with where it is (RC6 on the owner's PC: "want to team up for a bit?" from
    /// another zone, then "too far away to join you"). The offer's own end mark is kept off the join. Pure.
    /// </summary>
    public static string WithWhere(string offer, string zone, bool sameZone, Random random)
    {
        if (string.IsNullOrWhiteSpace(offer))
            return offer;
        string z = AutonomousChatFieldTalk.ShortZone(zone, random);
        if (string.IsNullOrWhiteSpace(zone))
            return offer.TrimEnd() + (random.Next(2) == 0 ? " (not close tho, meet up?)" : ", gotta meet up first tho");
        string body = offer.TrimEnd().TrimEnd('?', '!', '.', ',');
        // RC7 on the owner's PC: "want to duo in Pennine Mountains? im across pennine mtns, meet up and inv". An offer that
        // already names the zone only adds that the bot is far.
        string firstWord = z.Split(' ')[0];
        if (offer.Contains(zone.Trim(), StringComparison.OrdinalIgnoreCase) || firstWord.Length > 3 && offer.Contains(firstWord, StringComparison.OrdinalIgnoreCase))
            return body + (random.Next(2) == 0 ? "? other side of it tho, meet up and inv" : "? not close tho, come find me");
        return sameZone
            ? body + (random.Next(2) == 0 ? $"? other side of {z} tho, come find me" : $"? im across {z}, meet up and inv")
            : body + (random.Next(3) switch
            {
                0 => $"? im in {z} tho, come find me",
                1 => $"? im out in {z}, meet up and inv me",
                _ => $"? in {z} atm if u wanna meet up",
            });
    }

    /// <summary>
    /// The player invited an autonomous gamebot by name from too far away: besides the system's "meet up first", a free bot
    /// answers by tell with where it is (RC6 on the owner's PC), once a minute at most.
    /// </summary>
    public static void OnInviteTooFar(GamePlayer player, GameBot bot)
    {
        if (player?.Client == null || !IsSpeaker(bot))
            return;
        Log.Info($"BOT_INVITE_RESULT bot=\"{bot.Name}\" player=\"{player.Name}\" from=player result=too_far zone=\"{PlaceOf(bot)}\"");
        if (!TellsOn)
            return;
        long now = GameLoop.GameLoopTime;
        var key = (bot.DatabaseID, player.Name + "|toofar");
        lock (LastTellPair)
        {
            if (LastTellPair.TryGetValue(key, out long at) && now - at < 60_000)
                return;
            LastTellPair[key] = now;
        }
        string line = TooFarReply(PlaceOf(bot), bot.CurrentZone != null && bot.CurrentZone == player.CurrentZone, Random.Shared);
        Later(bot, 2_000 + Random.Shared.Next(3_000), () => IsSpeaker(bot) && player.Client != null, () =>
        {
            using (AutonomousChatExchange.Tag("player", AutonomousChatExchange.NewId(), 0, "too_far", bot))
                Tell(bot, player, AutonomousBotVoices.StyleFor(bot, line));
        });
    }

    /// <summary>What a bot says to an invite from too far away: where it is, and to meet up. Pure.</summary>
    public static string TooFarReply(string zone, bool sameZone, Random random)
    {
        if (string.IsNullOrWhiteSpace(zone))
            return random.Next(2) == 0 ? "cant join from here, meet up?" : "too far, come find me and inv";
        string z = AutonomousChatFieldTalk.ShortZone(zone, random);
        return sameZone
            ? random.Next(2) == 0 ? $"im on the other side of {z}, come find me and inv" : $"other end of {z} lol, meet up?"
            : random.Next(3) switch
            {
                0 => $"im in {z}, come find me and inv",
                1 => $"cant from here, im out in {z}. meet up?",
                _ => $"in {z} atm, inv me when ur close",
            };
    }

    /// <summary>A duo-offer line that says "here" fits only a bot in the player's zone.</summary>
    public static bool OfferFits(string lineText, bool sameZone) => sameZone || !HereWords.IsMatch(lineText ?? string.Empty);

    private static readonly System.Text.RegularExpressions.Regex NearWords = new(
        @"\b(here|same mobs|soloing|out here)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>
    /// The same for a bot in the zone but too far to invite, whose offer then says where it is: a line that says it is near
    /// doesn't fit (RC12 on the owner's PC: "we keep going after the same mobs lol want to group? im across pennine
    /// mountains, meet up and inv"). Pure.
    /// </summary>
    public static bool OfferFits(string lineText, bool sameZone, bool close) =>
        OfferFits(lineText, sameZone) && (close || !NearWords.IsMatch(lineText ?? string.Empty));

    /// <summary>
    /// A duo offer that asks the player's level ("hey, im {level}, you?") doesn't answer an /lfg post that gave it (RC11 on the
    /// owner's PC: "50 lf xp grp" drew "hey, im 50, u?"). Pure.
    /// </summary>
    public static bool OfferFitsPost(string lineText, string post) =>
        !System.Text.RegularExpressions.Regex.IsMatch(post ?? string.Empty, @"\b\d{1,2}\b") ||
        !System.Text.RegularExpressions.Regex.IsMatch(lineText ?? string.Empty, @",\s*(you|u)\?\s*$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>
    /// The player looked for a group in /lfg: a solo bot of about the same level (any zone, the same zone first) may send a
    /// tell offering to group, a few seconds later. Once per bot and player in six hours.
    /// </summary>
    public static void OnPlayerLfg(GamePlayer player, string message)
    {
        // A bot close enough to come over invites the player; then (Living Server 1.2, bot-led groups) a gamebot leader
        // with room answers and invites the player within 15 seconds. The tells below are for when neither does.
        if (AsksWhoIsLfg(message))
        {
            TryAnswerWhoIsLfg(player, message);
            return;
        }
        if (TryInviteLookingPlayer(player) || BotLedGroups.OnPlayerAsked(player))
            return;
        if (!TellsOn || player?.Client == null || player.Group != null)
            return;
        long now = GameLoop.GameLoopTime;
        GameBot[] bots = AutonomousBotRegistry.Snapshot()
            .Where(bot => bot.Realm == player.Realm && CanTalk(bot) && bot.Group == null && !bot.IsOnStableMasterRoute &&
                          BotGroupInvite.DutyOf(bot) == BotGroupInvite.Duty.None && Math.Abs(bot.Level - player.Level) <= 2)
            .Where(bot =>
            {
                lock (LastTellPair)
                    return !LastTellPair.TryGetValue((bot.DatabaseID, player.Name), out long told) || now - told >= TellPairCooldownMs;
            })
            // RC6 on the owner's PC: a wizard in another zone offered "want to team up for a bit?" and the player's /invite
            // got "too far away to join you". A bot close enough to invite offers first.
            .OrderByDescending(bot => BotGroupInvite.CloseEnoughToInviteByName(player, bot))
            .ThenByDescending(bot => bot.CurrentZone == player.CurrentZone)
            .ThenBy(_ => Random.Shared.Next())
            .Take(4).ToArray();
        int offers = Random.Shared.NextDouble() < 0.3 ? 2 : 1;
        int delay = 6_000;
        foreach (GameBot bot in bots)
        {
            if (offers == 0 || Random.Shared.NextDouble() >= 0.75)
                continue;
            bool sameZone = bot.CurrentZone == player.CurrentZone;
            bool close = BotGroupInvite.CloseEnoughToInviteByName(player, bot);
            var slots = new Dictionary<string, string>(StringComparer.Ordinal) { ["player"] = player.Name };
            if (!AutonomousBotVoices.TryLine(bot, "tell", out VC.Picked picked, topic: "group_offer", slots: slots,
                    filter: line => OfferFits(line.Text, sameZone, close) && OfferFitsPost(line.Text, message)))
                continue;
            lock (LastTellPair)
                LastTellPair[(bot.DatabaseID, player.Name)] = now;
            delay += 3_000 + Random.Shared.Next(12_000);
            string invites = picked.Line?.Invites == "ask" ? AskGroupInvite : picked.Line?.Invites;
            // A bot too far off for an invite says where it is, as a player would ("..., im in avalon marsh tho, come find me?").
            string text = close ? picked.Text : WithWhere(picked.Text, PlaceOf(bot), sameZone, Random.Shared);
            Later(bot, delay, () => CanTalk(bot) && bot.Group == null && player.ObjectState == GameObject.eObjectState.Active && player.Group == null,
                () => Tell(bot, player, text, invites));
            offers--;
        }
    }
}
