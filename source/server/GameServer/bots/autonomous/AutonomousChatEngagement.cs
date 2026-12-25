using System;
using System.Collections.Generic;
using System.Linq;

namespace DOL.GS;

/// <summary>
/// 1.1.3, bots that take notice of you (owner's PC, RC3: in 2.5 hours with the player online only 5 bot lines named them, and
/// nobody reacted to a level, a death, a new piece of gear or the player arriving in a zone). This is the pure part: the
/// pacing of unprompted lines aimed at a player and the words for each moment. AutonomousLivingServer.Engage.cs decides who
/// says them, and only an autonomous gamebot of the player's realm that is free, isn't "cool" towards the player and is
/// really there (or really a friend) does. Every line stays behind its existing switch: grats (bot_living_grats), death
/// (bot_living_death), memory (bot_living_memory) and tells (bot_voices_tells).
/// </summary>
public static class AutonomousChatEngagement
{
    #region Pacing

    /// <summary>
    /// Unprompted lines aimed at one player (a tell, a /say line naming them, a guild hello), solo in a busy realm: about five
    /// an hour, five minutes apart at the least. Replies to the player's own lines are not counted (they are answers).
    /// </summary>
    public const int SoloPerHour = 5;
    public const long SoloGapMs = 5 * 60_000;

    /// <summary>Grouped: about nine an hour, three minutes apart.</summary>
    public const int WarmPerHour = 9;
    public const long WarmGapMs = 3 * 60_000;

    /// <summary>The player's hourly allowance and the shortest gap between two lines. Pure.</summary>
    public static (int PerHour, long GapMs) Allowance(bool grouped) =>
        grouped ? (WarmPerHour, WarmGapMs) : (SoloPerHour, SoloGapMs);

    /// <summary>
    /// A reaction to something the bot saw happen to the player in front of it (their death) only needs this long since the last
    /// line to them, whatever the hour already held: it is an answer to the moment, not small talk.
    /// </summary>
    public const long WitnessedGapMs = 60_000;

    /// <summary>
    /// Whether one more unprompted line may be aimed at the player now, given when the earlier ones were said.
    /// <paramref name="witnessed"/>: a reaction to what the bot just saw happen to them (see <see cref="WitnessedGapMs"/>). Pure.
    /// </summary>
    public static bool MayTake(IReadOnlyList<long> said, long now, bool grouped, bool witnessed = false)
    {
        (int perHour, long gap) = Allowance(grouped);
        if (witnessed)
        {
            perHour = int.MaxValue;
            gap = WitnessedGapMs;
        }
        int inHour = 0;
        long last = long.MinValue / 2;
        if (said != null)
            foreach (long at in said)
            {
                if (at > now)
                    continue;
                if (now - at < 60 * 60_000)
                    inHour++;
                last = Math.Max(last, at);
            }
        return inHour < perHour && now - last >= gap;
    }

    /// <summary>The unprompted lines said to each player in the last hour.</summary>
    public sealed class Pacer
    {
        private readonly Dictionary<string, List<long>> _said = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Takes a turn for a line to the player when <see cref="MayTake"/> allows one (and notes it).</summary>
        public bool TryTake(string player, long now, bool grouped, bool witnessed = false)
        {
            if (string.IsNullOrEmpty(player))
                return false;
            lock (_said)
            {
                List<long> said = Of(player, now);
                if (!MayTake(said, now, grouped, witnessed))
                    return false;
                said.Add(now);
                return true;
            }
        }

        /// <summary>Notes a line said to the player by another path (a bot's tell, gossip), so it counts against the allowance.</summary>
        public void Note(string player, long now)
        {
            if (string.IsNullOrEmpty(player))
                return;
            lock (_said)
                Of(player, now).Add(now);
        }

        public int LastHour(string player, long now)
        {
            lock (_said)
                return _said.TryGetValue(player ?? string.Empty, out List<long> said) ? said.Count(at => now - at < 60 * 60_000 && at <= now) : 0;
        }

        public void Clear()
        {
            lock (_said)
                _said.Clear();
        }

        private List<long> Of(string player, long now)
        {
            if (!_said.TryGetValue(player, out List<long> said))
            {
                if (_said.Count > 256)
                    _said.Clear();
                _said[player] = said = new List<long>();
            }
            said.RemoveAll(at => now - at >= 60 * 60_000 || at > now);
            return said;
        }
    }

    /// <summary>The live pacer of the server's players.</summary>
    public static readonly Pacer Live = new();

    #endregion

    #region Lines

    private static string Pick(Random random, params string[] lines) => lines[random.Next(lines.Length)];

    /// <summary>A bot standing near the player when they die, not in their group (the groupmates have their own lines).</summary>
    public static string DeathSympathy(Random random) => Pick(random, "ouch, that looked nasty", "that mob hit hard, u ok?", "rip, saw that one coming too late", "ugh, sorry man");

    /// <summary>
    /// A healer near the player's body that has really set out to rez them (BotBrain claimed the corpse): "need a rez? omw".
    /// <paramref name="close"/>: within /say range.
    /// </summary>
    public static string RezOffer(Random random) => Pick(random, "need a rez? omw", "hold on, ill rez u", "dont release, rez coming", "sec, coming to rez");

    /// <summary>A bot that sees the player in a new item (only an item really just put on, of note: high quality or a named drop).</summary>
    public static string GearLine(string item, Random random) => Pick(random, $"nice {item}", $"is that a {item}? nice", $"jealous of that {item} lol");

    /// <summary>What a bot says by tell when it turns an invite down (the system line says why; this is how a player would put it). Pure.</summary>
    public static string DeclineReply(BotGroupInvite.Duty duty, bool inAnotherPlayersGroup, string zone, Random random)
    {
        string place = string.IsNullOrWhiteSpace(zone) ? null : zone;
        if (inAnotherPlayersGroup)
            return Pick(random, "in a grp, maybe later?", "sry, already grouped", "grouped atm, next time?");
        return duty switch
        {
            BotGroupInvite.Duty.RealmRaid => (place != null ? Pick(random, $"sry, on the raid in {place} atm", $"cant, raiding {place} right now")
                : Pick(random, "sry, signed up for the raid", "cant, raid in progress")),
            BotGroupInvite.Duty.Siege => Pick(random, "cant, holding a keep atm", "on a siege right now, sry"),
            BotGroupInvite.Duty.Relic => Pick(random, "carrying a relic, cant stop lol", "cant, relic run"),
            BotGroupInvite.Duty.RvrEvent => Pick(random, "out with the realm army, maybe later?", "marching with the zerg atm, sry"),
            BotGroupInvite.Duty.StableRoute => Pick(random, "on a horse, inv me when i land", "riding atm, try again in a min"),
            BotGroupInvite.Duty.Dead => Pick(random, "dead atm lol, sec", "need to release first, sec"),
            _ => null,
        };
    }

    /// <summary>An item worth a remark when the player puts it on: of 99-100% quality, or a level above the player's. Pure.</summary>
    public static bool NotableGear(int quality, int itemLevel, int playerLevel, bool equippable) =>
        equippable && (quality >= 99 || itemLevel > playerLevel && itemLevel >= 10);

    #endregion

    #region Group chat that fits the group

    private static readonly System.Text.RegularExpressions.Regex Crowd = new(
        @"\b(you all|u all|y'?all|you guys|u guys|guys|everyone|every1|everybody|all of you|ppl)\b|\b(hi|hey|hello|yo|ty|thx|thanks|night|gn|cya|evening|morning|o/) all\b|\ball\W*$",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);

    private static readonly System.Text.RegularExpressions.Regex GroupRoles = new(
        @"main assist|\bma\b|\bassist (train|order)\b|who.?s (pulling|assisting|the puller|leading)|who is (pulling|main|leading|ma)\b|who pulls|\bassist on\b",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);

    private static readonly System.Text.RegularExpressions.Regex BackLine = new(
        @"^\W*(back|bk|re|b|back now|im back|i'?m back|sorry,? back|ok,? back|k,? back|back,? sorry|back,? sry|back from afk)\W*$",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);

    private static readonly System.Text.RegularExpressions.Regex AwayLine = new(
        @"\b(brb|afk|bio|biobreak|door|phone|sec,? (kid|dog|cat|wife|mom))\b",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>
    /// Whether a /group line fits the group as it really is (RC5 on the owner's PC, a duo of the player and one bot: "ty for the
    /// inv, where are you all?", "who is main assist?", and "back" with nothing to be back from). A line to several people
    /// needs three or more in the group, a main-assist or puller question too, and "back" needs the bot to have been away
    /// (a "brb" of its own, or a death). <paramref name="groupSize"/> counts the player. Pure.
    /// </summary>
    public static bool FitsGroup(string text, int groupSize, bool wasAway)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;
        if (groupSize < 3 && (Crowd.IsMatch(text) || GroupRoles.IsMatch(text)))
            return false;
        return wasAway || !BackLine.IsMatch(text);
    }

    /// <summary>"brb, door", "afk a sec": a line that says the bot steps away. Pure.</summary>
    public static bool SaysAway(string text) => !string.IsNullOrWhiteSpace(text) && AwayLine.IsMatch(text) && !BackLine.IsMatch(text);

    /// <summary>"back", "re": a line that says the bot is back. Pure.</summary>
    public static bool SaysBack(string text) => !string.IsNullOrWhiteSpace(text) && BackLine.IsMatch(text);

    /// <summary>How long after its "brb" a bot may say "back".</summary>
    public const long AwayMs = 15 * 60_000;

    private static readonly Dictionary<long, long> AwaySince = new();

    /// <summary>Notes a bot's /group line (and, 1.1.3 after RC6, its /faction and field lines): a "brb" starts its time away, a "back" ends it.</summary>
    public static void NoteGroupLine(long botId, string text, long now)
    {
        lock (AwaySince)
        {
            if (SaysAway(text))
            {
                if (AwaySince.Count > 2_048)
                    AwaySince.Clear();
                AwaySince[botId] = now;
            }
            else if (SaysBack(text))
                AwaySince.Remove(botId);
        }
    }

    /// <summary>Whether the bot said "brb" in the last <see cref="AwayMs"/> (or <paramref name="diedRecently"/>).</summary>
    public static bool WasAway(long botId, long now, bool diedRecently)
    {
        if (diedRecently)
            return true;
        lock (AwaySince)
            return AwaySince.TryGetValue(botId, out long at) && now - at >= 0 && now - at < AwayMs;
    }

    #endregion
}
