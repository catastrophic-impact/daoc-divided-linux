using System;
using System.Collections.Generic;

namespace DOL.GS
{
    // Adapted from Living Server v1.2.3 #667 (e0e08609c2, 4cf7b61057, 0678898e45, 44e83e64a9).
    public enum GroupOrder : byte { None, Attack, Assist, Hold, Regroup, Control, Rez }

    public readonly record struct GroupOrderFacts(bool SawFight, bool InFight, long QuietMilliseconds, long SinceGivenMilliseconds,
        bool TargetGone, bool AllBack, bool Released = false, bool Failed = false, bool NoneLeft = false);

    /// <summary>Temporary fight calls. No changes to the character's stored CompanionOrders.</summary>
    public static partial class PlayerGroupOrders
    {
        public static bool On => ServerProperties.Properties.BOT_GROUP_ORDERS;
        public const int RegroupRadius = 500;
        public const long FightOverQuietMilliseconds = 5_000;
        public const long NoFightMilliseconds = 120_000;
        public const long RegroupMinimumMilliseconds = 3_000;
        public const long RegroupMilliseconds = 20_000;
        public const long CheckIntervalMilliseconds = 500;
        public const int RegroupFightBackHealthPercent = 50;

        public static readonly IReadOnlyList<(string Word, string Does)> Help =
        [
            ("attack", "Attack my selected enemy."),
            ("assist", "Follow my attacks and switch targets with me."),
            ("hold", "Defend yourselves and keep healing."),
            ("regroup", "Break off and return to me."),
            ("cc", "One caster holds my target. Leave it alone while held."),
            ("rez", "Raise fallen group members, healers first."),
        ];

        public static string Normalize(string line)
        {
            if (string.IsNullOrWhiteSpace(line)) return string.Empty;
            string text = line.Trim().ToLowerInvariant().TrimEnd('!', '.', '?', ',');
            return string.Join(" ", text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries));
        }

        /// <summary>daoc-divided-linux: "pull" typed in group chat does what /pull does.</summary>
        public static bool IsPullCall(string line) => Normalize(line) is
            "pull" or "pull it" or "pull that" or "pull this" or "pull target" or "pull my target" or "pull now" or "pull pls" or "pls pull";

        public static GroupOrder Parse(string line) => Normalize(line) switch
        {
            "attack" or "atk" or "attack my target" or "kill my target" => GroupOrder.Attack,
            "assist" or "assist me" or "assist on me" or "assist my target" => GroupOrder.Assist,
            "hold" or "hold here" or "hold position" => GroupOrder.Hold,
            "regroup" or "regroup on me" or "on me" or "back to me" or "fall back to me" => GroupOrder.Regroup,
            "cc" or "cc that" or "cc target" or "cc my target" or "mez" or "mez that" => GroupOrder.Control,
            "rez" or "rez up" or "rez them" or "rez the dead" or "res" or "rezz" or "rez everyone" => GroupOrder.Rez,
            _ => GroupOrder.None,
        };

        public static string Word(GroupOrder order) => order switch
        {
            GroupOrder.Attack => "attack",
            GroupOrder.Assist => "assist",
            GroupOrder.Hold => "hold",
            GroupOrder.Regroup => "regroup",
            GroupOrder.Control => "cc",
            GroupOrder.Rez => "rez",
            _ => "none",
        };

        public static bool Obeys(bool inPlayersGroup, bool commanded, bool passiveStance, bool suspended, bool staying) =>
            inPlayersGroup && commanded && !passiveStance && !suspended && !staying;

        public static string Ends(GroupOrder order, in GroupOrderFacts facts)
        {
            if (order == GroupOrder.None) return "none";
            if (order == GroupOrder.Rez) return RezEnds(facts.NoneLeft, facts.SinceGivenMilliseconds);
            if (order == GroupOrder.Regroup)
            {
                if (facts.AllBack && facts.SinceGivenMilliseconds >= RegroupMinimumMilliseconds) return "back";
                return facts.SinceGivenMilliseconds >= RegroupMilliseconds ? "timeout" : null;
            }
            if (order is GroupOrder.Attack or GroupOrder.Control && facts.TargetGone) return "target";
            if (order == GroupOrder.Control)
            {
                if (facts.Released) return "released";
                if (facts.Failed) return "failed";
            }
            if (facts.SawFight && !facts.InFight && facts.QuietMilliseconds >= FightOverQuietMilliseconds) return "fight";
            return !facts.SawFight && facts.SinceGivenMilliseconds >= NoFightMilliseconds ? "timeout" : null;
        }

        public static bool MayFight(GroupOrder order, bool back, bool hitsMe, bool hitsGroup, bool cannotMove, int healthPercent) =>
            order switch
            {
                GroupOrder.Hold => hitsMe,
                GroupOrder.Regroup => back ? hitsMe || hitsGroup : hitsMe && (cannotMove || healthPercent < RegroupFightBackHealthPercent),
                _ => true,
            };

        public static bool LetsThrough(GroupOrder order, bool orderedTarget, bool playersFight) =>
            order == GroupOrder.Attack && orderedTarget || order == GroupOrder.Assist && playersFight;

        public static bool Focuses(GroupOrder order, bool support) =>
            !support && order is GroupOrder.Attack or GroupOrder.Assist;

        public static bool SuppressesOwnPick(GroupOrder order) =>
            order is GroupOrder.Attack or GroupOrder.Assist or GroupOrder.Hold or GroupOrder.Regroup;
    }
}
