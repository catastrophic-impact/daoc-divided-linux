using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace DOL.GS;

/// <summary>
/// daoc-divided-linux: "lf healer", "lf cursing warlock" (owner 2026-12-25): what the player is calling for, which classes
/// answer and which spec they switch to. Pure.
/// </summary>
public static class BotCallRoles
{
    public enum CallRole { Any, Tank, Healer, Buffer, Speed, Dps }

    /// <param name="Class">The class named, or null for a role call.</param>
    /// <param name="Spec">The spec named; None when the call names none.</param>
    public readonly record struct Call(CallRole Role, eCharacterClass? Class, eSpecType Spec, string Wanted)
    {
        /// <summary>Every class the named word covers (null for a role call).</summary>
        public eCharacterClass[] Classes { get; init; }
    }

    private static readonly Dictionary<string, CallRole> Roles = new()
    {
        ["tank"] = CallRole.Tank, ["healer"] = CallRole.Healer, ["heals"] = CallRole.Healer, ["heal"] = CallRole.Healer,
        ["buffer"] = CallRole.Buffer, ["buffs"] = CallRole.Buffer, ["speed"] = CallRole.Speed, ["dps"] = CallRole.Dps,
        ["damage"] = CallRole.Dps,
    };

    private static readonly Dictionary<string, eCharacterClass[]> Classes = BuildClasses();

    private static Dictionary<string, eCharacterClass[]> BuildClasses()
    {
        var names = new Dictionary<string, eCharacterClass[]>();
        foreach (eCharacterClass c in Enum.GetValues<eCharacterClass>())
            if (c != eCharacterClass.Unknown && BotSpec.GetSpecializationChoices(c) != null)
                names[c.ToString().ToLowerInvariant()] = [c];
        names.Remove("healer"); // "lf healer" asks for any healer; "lf mending healer" names the class (Parse)
        names["death knight"] = [eCharacterClass.DeathKnight];
        names["mauler"] = [eCharacterClass.MaulerAlb, eCharacterClass.MaulerMid, eCharacterClass.MaulerHib];
        names["sovereign"] = [eCharacterClass.PendragonSovereign, eCharacterClass.TuathaSovereign];
        foreach ((string alias, eCharacterClass c) in new[]
                 {
                     ("sorc", eCharacterClass.Sorcerer), ("necro", eCharacterClass.Necromancer), ("theurg", eCharacterClass.Theurgist),
                     ("merc", eCharacterClass.Mercenary), ("arms", eCharacterClass.Armsman), ("pally", eCharacterClass.Paladin),
                     ("pala", eCharacterClass.Paladin), ("champ", eCharacterClass.Champion), ("chanter", eCharacterClass.Enchanter),
                     ("menta", eCharacterClass.Mentalist), ("ment", eCharacterClass.Mentalist), ("sm", eCharacterClass.Spiritmaster),
                     ("rm", eCharacterClass.Runemaster), ("bd", eCharacterClass.Bonedancer), ("sb", eCharacterClass.Shadowblade),
                     ("ns", eCharacterClass.Nightshade), ("zerk", eCharacterClass.Berserker), ("bm", eCharacterClass.Blademaster),
                 })
            names[alias] = [c];
        return names;
    }

    private static readonly HashSet<string> Filler = ["a", "an", "the", "for", "pls", "plz", "and", "group", "grp", "one", "more"];

    /// <summary>A spec line's full name as the short one the spec is called by ("mending" is MendShaman). Pure.</summary>
    private static string Short(string word)
    {
        foreach (string start in new[] { "mend", "aug", "subt", "rejuv", "pac" })
            if (word.StartsWith(start, StringComparison.Ordinal))
                return start;
        return word;
    }

    /// <summary>Null unless the line is "lf" followed by a class or a role ("lfg ..." and "lf group" are not).</summary>
    public static Call? Parse(string message)
    {
        if (string.IsNullOrWhiteSpace(message))
            return null;
        Match line = Regex.Match(message.Trim().ToLowerInvariant(), @"^lf(\s*\d+m?)?\s+(.+)$");
        if (!line.Success)
            return null;
        string rest = Regex.Replace(line.Groups[2].Value, @"[^a-z ]", " ");
        List<string> words = rest.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(word => !Filler.Contains(word)).Select(Short).ToList();
        CallRole role = CallRole.Any;
        eCharacterClass[] classes = null;
        string wanted = null;
        for (int i = 0; i < words.Count; i++)
        {
            string pair = i + 1 < words.Count ? words[i] + " " + words[i + 1] : null;
            if (classes == null && pair != null && Classes.TryGetValue(pair, out eCharacterClass[] two))
            {
                (classes, wanted) = (two, pair);
                words.RemoveRange(i, 2);
                i--;
            }
            else if (classes == null && Classes.TryGetValue(words[i], out eCharacterClass[] one))
            {
                (classes, wanted) = (one, words[i]);
                words.RemoveAt(i--);
            }
            else if (role == CallRole.Any && Roles.TryGetValue(words[i], out CallRole named))
            {
                (role, wanted) = (named, wanted ?? words[i]);
                words.RemoveAt(i--);
            }
        }
        eSpecType spec = eSpecType.None;
        if (classes == null && role == CallRole.Healer && rest.Contains("healer") &&
            words.Any(word => word.Length >= 3 && BotSpec.TryResolveSpecialization(eCharacterClass.Healer, word, out spec)))
            (classes, role, wanted) = ([eCharacterClass.Healer], CallRole.Any, "healer");
        if (classes == null && role == CallRole.Any)
            return null;
        if (classes != null && spec == eSpecType.None)
            foreach (string word in words)
                if (word.Length >= 3 && BotSpec.TryResolveSpecialization(classes[0], word, out spec))
                    break;
        return new Call(role, classes?.Length == 1 ? classes[0] : null, spec, wanted) { Classes = classes };
    }

    public static bool IsMainHealer(eCharacterClass c) => c is eCharacterClass.Cleric or eCharacterClass.Healer or eCharacterClass.Druid;
    public static bool IsBackupHealer(eCharacterClass c) => c is eCharacterClass.Friar or eCharacterClass.Shaman or eCharacterClass.Warden;
    public static bool IsSpeed(eCharacterClass c) => BotRoleQuota.IsRunSpeedClass(c);
    public static bool IsTank(eCharacterClass c) => BotPartyRoles.For(c) == BotPartyRole.Tank;

    public static bool Fills(eCharacterClass c, CallRole role) => role switch
    {
        CallRole.Tank => IsTank(c),
        CallRole.Healer => IsMainHealer(c) || IsBackupHealer(c),
        CallRole.Buffer => IsBackupHealer(c),
        CallRole.Speed => IsSpeed(c),
        CallRole.Dps => !IsTank(c) && !IsMainHealer(c) && !IsBackupHealer(c) && !IsSpeed(c),
        _ => true,
    };

    /// <summary>Lower answers first: a main healer before a backup one.</summary>
    public static int Rank(eCharacterClass c, CallRole role) => role == CallRole.Healer && !IsMainHealer(c) ? 1 : 0;

    public static bool Matches(in Call call, eCharacterClass c) =>
        (call.Classes == null || call.Classes.Contains(c)) &&
        (call.Role == CallRole.Any || call.Classes != null || Fills(c, call.Role)) &&
        (call.Spec == eSpecType.None || BotSpec.GetSpecializationChoices(c).Contains(call.Spec));

    /// <summary>The spec a bot of this class takes for the call; None = it stays as it is.</summary>
    public static eSpecType SpecFor(eCharacterClass c, in Call call)
    {
        if (call.Spec != eSpecType.None)
            return call.Spec;
        return (call.Role, c) switch
        {
            (CallRole.Healer, eCharacterClass.Cleric) => eSpecType.RejuvCleric,
            (CallRole.Healer, eCharacterClass.Healer) => eSpecType.MendHealer,
            (CallRole.Healer, eCharacterClass.Druid) => eSpecType.RegrowthDruid,
            (CallRole.Healer, eCharacterClass.Friar) => eSpecType.RejuvFriar,
            (CallRole.Healer, eCharacterClass.Shaman) => eSpecType.MendShaman,
            (CallRole.Healer, eCharacterClass.Warden) => eSpecType.RegrowthWarden,
            (CallRole.Buffer, eCharacterClass.Friar) => eSpecType.EnhanceFriar,
            (CallRole.Buffer, eCharacterClass.Shaman) => eSpecType.AugShaman,
            (CallRole.Buffer, eCharacterClass.Warden) => eSpecType.NurtureWarden,
            (CallRole.Dps, eCharacterClass.Shaman) => eSpecType.SubtShaman,
            _ => eSpecType.None,
        };
    }
}
