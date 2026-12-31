using System.Collections.Generic;

namespace DOL.GS
{
    /// <summary>
    /// <c>/bots why</c>: one plain sentence on what a bot in the player's group is doing and why, from the gate that
    /// took its last turn (<see cref="DOL.AI.Brain.BotBrain.LastGate"/>) and its live state. Pure, so every wording is
    /// tested without a world.
    /// </summary>
    public static class CompanionWhy
    {
        /// <summary>A gate older than this no longer explains what the bot is doing now.</summary>
        public const long FreshGateMilliseconds = 5_000;

        public readonly record struct Facts(
            string Name, bool Alive, bool Mezzed, bool Stunned, bool Silenced,
            string Gate, long GateAgeMs, string State,
            string CastingSpell, string CastingAt, bool Attacking,
            string TargetName, bool TargetMezzed, int TargetDistance,
            string LeaderTargetName, bool LeaderTargetMezzed,
            bool Resting, int HealthPercent, int ManaPercent, int EndurancePercent, string Weapon,
            CompanionStance Stance = CompanionStance.Aggressive, bool OwnStance = false, string AssistName = null,
            CompanionRole Role = CompanionRole.Auto);

        // Gate keys set in BotBrain.Think, in plain words. Gates only world bots reach still get a sentence, because a
        // world bot can be in the player's group too.
        private static readonly Dictionary<string, string> GateWords = new()
        {
            ["released-unstick"] = "is getting back to you after being released from a group",
            ["linkdead-break"] = "is taking a short break (it went 'linkdead' and will be back within a minute or two)",
            ["beggar"] = "is begging on a street corner",
            ["encounter-displaced"] = "was thrown or teleported by the encounter and is making its way back",
            ["encounter-errand"] = "is on an errand the encounter needs done",
            ["boss-blast"] = "is getting out of the boss's blast",
            ["stuck-watchdog"] = "was stuck and is being moved free",
            ["stowed-for-ride"] = "is riding along with you (put away for the horse ride)",
            ["retreat"] = "is running: its party called a retreat, or it is saving itself to raise you",
            ["stable-route"] = "is travelling a stable master route",
            ["raid-siege-job"] = "is working its siege job (rams, engines) for the raid",
            ["player-event-army"] = "is following its /wavestart or /defstart event's orders",
            ["frontier-threat"] = "is engaging an enemy in the frontier",
            ["resurrect-player"] = "is resurrecting someone",
            ["companion-rez"] = "is following your order to raise a fallen group member",
            ["companion-cc"] = "is following your order to control the selected enemy",
            ["defensive-pull-hold"] = "is holding still for a defensive pull",
            ["necro-servant-buff"] = "is waiting for its servant to finish a buff",
            ["return-to-leader"] = "is coming back to you (or raising you)",
            ["returning-from-pull"] = "is running back to you with its pull",
            ["waiting-for-pull"] = "is waiting for the tank to pull before it joins in",
            ["endgame-upgrade"] = "is putting on its endgame gear",
            ["follow-leader-transfer"] = "is catching up with you after you changed zone",
            ["self-bladeturn"] = "is putting its bladeturn back up",
            ["bonedancer-army"] = "is summoning its pets",
            ["resting"] = "is resting to get health, power or endurance back",
            ["performer-buffs"] = "is casting its buffs before it starts a song",
            ["songs"] = "is starting its song",
            ["dungeon-pull"] = "is pulling in the dungeon",
            ["buff-upkeep"] = "is refreshing buffs",
            ["pet-upkeep"] = "is looking after its pet",
            ["merchant"] = "is at a merchant",
            ["realm-exchange"] = "is at the Realm Exchange",
            ["world-goal"] = "is busy with its own goal in the world",
        };

        /// <summary>The sentence for a gate key, or null for "fsm" and unknown keys.</summary>
        public static string GateSentence(string gate) =>
            gate != null && GateWords.TryGetValue(gate, out string words) ? words : null;

        /// <summary>All gate keys that have a sentence (the test checks every BotBrain gate is listed).</summary>
        public static IEnumerable<string> KnownGates => GateWords.Keys;

        /// <summary>One line: the headline reason, then health/power/endurance and weapon.</summary>
        public static string Describe(Facts f)
        {
            string headline = Headline(f);
            string weapon = string.IsNullOrEmpty(f.Weapon) ? "no weapon in hand" : $"holding {f.Weapon}";
            string orders = OrdersNote(f);
            return f.Alive
                ? $"{f.Name} {headline} (health {f.HealthPercent}%, power {f.ManaPercent}%, endurance {f.EndurancePercent}%, {weapon}{orders})."
                : $"{f.Name} {headline}.";
        }

        /// <summary>", orders: defensive, assisting Gwarp" when the bot has any order beyond the default.</summary>
        public static string OrdersNote(Facts f)
        {
            var parts = new List<string>();
            if (f.Stance != CompanionStance.Aggressive)
                parts.Add(f.OwnStance ? CompanionOrders.Word(f.Stance) : $"{CompanionOrders.Word(f.Stance)} (group setting)");
            if (f.AssistName != null)
                parts.Add($"assisting {f.AssistName}");
            if (f.Role != CompanionRole.Auto)
                parts.Add(f.Role == CompanionRole.Heal ? "heals first" : "fights first");
            return parts.Count == 0 ? "" : $", orders: {string.Join(", ", parts)}";
        }

        public static string Headline(Facts f)
        {
            if (!f.Alive)
                return "is dead";
            if (f.Mezzed)
                return "is mesmerized and can't act";
            if (f.Stunned)
                return "is stunned and can't act";
            if (f.CastingSpell != null)
                return f.CastingAt != null && f.CastingAt != f.Name
                    ? $"is casting {f.CastingSpell} on {f.CastingAt}"
                    : $"is casting {f.CastingSpell}";
            if (f.Attacking && f.TargetName != null)
                return $"is fighting {f.TargetName}";

            // A gate other than the ordinary state machine took the last turn and is still current.
            if (f.GateAgeMs <= FreshGateMilliseconds && GateSentence(f.Gate) is string busy)
                return busy;

            // A standing order (/bots stance) is the reason it holds back.
            if (f.Stance == CompanionStance.Passive && !f.Attacking)
                return $"is passive by your order and won't fight; /bots stance aggressive {f.Name} sends it back in";
            if (f.Stance == CompanionStance.Defensive && f.TargetName == null && f.LeaderTargetName != null)
                return $"is defensive by your order: it leaves {f.LeaderTargetName} alone until it comes within " +
                       $"{CompanionEngagementMode.DefensiveRadius} of you";

            if (f.TargetName != null && f.TargetMezzed)
                return $"is leaving {f.TargetName} alone: it is mesmerized, and hitting it would break the mez";
            if (f.TargetName == null && f.LeaderTargetName != null && f.LeaderTargetMezzed)
                return $"is leaving your target {f.LeaderTargetName} alone: it is mesmerized";
            if (f.Resting)
                return "is resting to get health, power or endurance back";
            if (f.TargetName != null)
                return f.TargetDistance > 0
                    ? $"has {f.TargetName} targeted but is not attacking yet ({f.TargetDistance} away)"
                    : $"has {f.TargetName} targeted but is not attacking yet";
            if (f.Silenced)
                return "is silenced and can't cast";
            if (f.LeaderTargetName != null)
                return $"has no target of its own; type /bots attack to send it at {f.LeaderTargetName}";
            return f.State == "PASSIVE" ? "is set to passive" : "is following you with nothing to do";
        }
    }
}
