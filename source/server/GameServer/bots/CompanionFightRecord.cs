using System;
using System.Collections.Generic;
using System.Linq;

namespace DOL.GS
{
    public enum CompanionCastKind
    {
        Harmful,
        Heal,
        Cure,
        Other,
    }

    /// <summary>
    /// What a bot in a player's group did over a whole fight: swings, heals, cures, harmful spells, the spells by name,
    /// the turns it spent mesmerized, and which part of its brain held each turn. /bots why shows one moment; this
    /// shows the fight, so "my Blademaster did nothing" or "the healer never cured my mez" can be read afterwards,
    /// and the companion scenarios in DevKit check it (/bots report). A fight starts with the first record while the
    /// bot or its leader is in combat and ends after <see cref="NewFightGapMilliseconds"/> without one. Diagnostic
    /// only; it never changes a decision. Pure apart from the clock it is given.
    /// </summary>
    public sealed class CompanionFightRecord
    {
        public const long NewFightGapMilliseconds = 12_000;

        public sealed class Fight
        {
            public long StartedAt, LastAt;
            public int Turns, MezzedTurns, Swings, Hits, Harmful, Heals, Cures, OtherCasts;
            public readonly Dictionary<string, int> Spells = new();
            public readonly Dictionary<string, int> Gates = new();
            public long Seconds => Math.Max(0, LastAt - StartedAt) / 1000;
        }

        private readonly object _lock = new();
        private Fight _current;
        private Fight _previous;

        /// <summary>The most recent fight (going on or over), or null before the first one.</summary>
        public Fight Latest
        {
            get { lock (_lock) return _current; }
        }

        /// <summary>The fight before <see cref="Latest"/>, or null.</summary>
        public Fight Previous
        {
            get { lock (_lock) return _previous; }
        }

        private Fight Touch(long now)
        {
            if (_current == null || now - _current.LastAt > NewFightGapMilliseconds)
            {
                if (_current != null)
                    _previous = _current;
                _current = new Fight { StartedAt = now };
            }
            _current.LastAt = now;
            return _current;
        }

        /// <summary>One brain turn: which gate took it, and whether the bot was mesmerized.</summary>
        public void Turn(long now, bool fighting, string gate, bool mezzed)
        {
            if (!fighting)
                return;
            lock (_lock)
            {
                Fight fight = Touch(now);
                fight.Turns++;
                if (mezzed)
                    fight.MezzedTurns++;
                string key = string.IsNullOrEmpty(gate) ? "fsm" : gate;
                fight.Gates[key] = fight.Gates.GetValueOrDefault(key) + 1;
            }
        }

        /// <summary>One melee or ranged attack at a target (a miss, block or parry counts as a swing; only hits as hits).</summary>
        public void Swing(long now, bool fighting, bool hit)
        {
            if (!fighting)
                return;
            lock (_lock)
            {
                Fight fight = Touch(now);
                fight.Swings++;
                if (hit)
                    fight.Hits++;
            }
        }

        /// <summary>One spell cast to the end.</summary>
        public void Cast(long now, bool fighting, CompanionCastKind kind, string spell)
        {
            if (!fighting)
                return;
            lock (_lock)
            {
                Fight fight = Touch(now);
                switch (kind)
                {
                    case CompanionCastKind.Harmful: fight.Harmful++; break;
                    case CompanionCastKind.Heal: fight.Heals++; break;
                    case CompanionCastKind.Cure: fight.Cures++; break;
                    default: fight.OtherCasts++; break;
                }
                if (!string.IsNullOrEmpty(spell))
                    fight.Spells[spell] = fight.Spells.GetValueOrDefault(spell) + 1;
            }
        }

        public void Reset()
        {
            lock (_lock)
            {
                _current = null;
                _previous = null;
            }
        }

        /// <summary>Which kind of cast a spell is for the record. Pure.</summary>
        public static CompanionCastKind Classify(bool harmful, bool healing, bool cure) =>
            cure ? CompanionCastKind.Cure : healing ? CompanionCastKind.Heal : harmful ? CompanionCastKind.Harmful : CompanionCastKind.Other;

        /// <summary>
        /// One line for /bots report. The "fought: yes/no", "nuked:", "healed:" and "cured:" words are fixed: the DevKit
        /// companion scenarios check them. Pure.
        /// </summary>
        public static string Describe(string name, Fight fight, long now)
        {
            if (fight == null || fight.Turns + fight.Swings + fight.Harmful + fight.Heals + fight.Cures + fight.OtherCasts == 0)
                return $"{name}: no fight recorded yet.";
            long ago = Math.Max(0, now - fight.LastAt) / 1000;
            string when = now - fight.LastAt <= NewFightGapMilliseconds ? "fight going on" : $"fight ended {ago} s ago";
            var parts = new List<string>
            {
                $"fought: {YesNo(fight.Swings)} ({fight.Swings} swings, {fight.Hits} hits)",
                $"nuked: {YesNo(fight.Harmful)} ({fight.Harmful})",
                $"healed: {YesNo(fight.Heals)} ({fight.Heals})",
                $"cured: {YesNo(fight.Cures)} ({fight.Cures})",
            };
            if (fight.MezzedTurns > 0)
                parts.Add($"mesmerized {Percent(fight.MezzedTurns, fight.Turns)}% of its turns");
            if (fight.Spells.Count > 0)
                parts.Add("spells: " + string.Join(", ", fight.Spells.OrderByDescending(p => p.Value).ThenBy(p => p.Key)
                    .Take(5).Select(p => $"{p.Key} x{p.Value}")));
            string[] held = fight.Gates.Where(p => p.Key != "fsm").OrderByDescending(p => p.Value).ThenBy(p => p.Key).Take(3)
                .Select(p => $"{p.Key} {Percent(p.Value, fight.Turns)}%").ToArray();
            if (held.Length > 0)
                parts.Add("turns taken by: " + string.Join(", ", held));
            return $"{name} ({fight.Seconds} s, {when}): {string.Join("; ", parts)}.";
        }

        private static string YesNo(int count) => count > 0 ? "yes" : "no";

        private static int Percent(int part, int whole) => whole <= 0 ? 0 : (int)Math.Round(100.0 * part / whole);
    }
}
