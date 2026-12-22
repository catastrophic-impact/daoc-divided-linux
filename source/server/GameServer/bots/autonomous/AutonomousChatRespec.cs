using System;
using DOL.GS.ServerProperties;

namespace DOL.GS;

/// <summary>Explain the local RespecCommandHandler. Answers may be heard by everyone in the group.</summary>
public static class AutonomousChatRespec
{
    private static readonly char[] Separators = [' ', '\t', '\r', '\n', ',', '.', '?', '!', '/', ':', '(', ')', '-'];

    public static bool IsQuestion(string message)
    {
        if (string.IsNullOrWhiteSpace(message) || !message.Contains("respec", StringComparison.OrdinalIgnoreCase))
            return false;
        string[] words = message.ToLowerInvariant().Split(Separators, StringSplitOptions.RemoveEmptyEntries);
        // Avoid "respect", build opinions, and Master Level or Champion Level resets with their own rules.
        if (!Array.Exists(words, w => w is "respec" or "respecs") ||
            Array.Exists(words, w => w is "ml" or "cl" or "champion" or "master" or "build" or "tips" or "advice"))
            return false;
        return words.Length == 1 || message.Contains('?') ||
            Array.Exists(words, w => w is "how" or "where" or "when" or "what" or "can" or "does" or "free" or "cost" or "help");
    }

    public static bool TryAnswer(GamePlayer player, string query, out string answer)
    {
        answer = string.Empty;
        if (player == null || !IsQuestion(query)) return false;
        string[] words = query.ToLowerInvariant().Split(Separators, StringSplitOptions.RemoveEmptyEntries);
        bool Has(params string[] options) => Array.Exists(words, w => Array.IndexOf(options, w) >= 0);

        // GamePlayer.HasFreeRespec counts played time since levelling. Never report another player's credits.
        if (Has("free", "cost", "costs", "pay", "when"))
            answer = Properties.FREE_RESPEC
                ? "respecs are free here. target your class trainer and type /respec for the options"
                : "free for 24 hours of play at your current level. at level 5 you also get a one-time full respec. check /respec";
        else if (Has("stone", "stones", "many", "left", "credits"))
            answer = "type /respec to check your options. give a respec stone to your class trainer for another credit";
        else if (Has("realm", "ra", "ras", "abilities"))
            answer = "target your class trainer and type /respec realm to reset realm abilities";
        else if (Has("one", "single", "line", "skill"))
            answer = "target your class trainer and type /respec followed by the full line name. the line must be trained to 2 or higher";
        else
            answer = "target your class trainer. /respec all resets your skill lines, /respec realm resets realm abilities. /respec lists options";
        return true;
    }
}
