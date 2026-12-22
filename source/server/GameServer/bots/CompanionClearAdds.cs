using System.Collections.Generic;

namespace DOL.GS
{
    /// <summary>What the clear-adds habit knows about one monster near the fight.</summary>
    public readonly record struct ClearAddsCandidate(
        bool CopyOfBoss,            // same name as the leader's target (Ghillan's and Hapy's copies)
        bool SameTrialAsBoss,       // spawned by the same Master Level trial run
        bool AttacksGroup,          // in combat with a group member or the leader
        bool InCombat,
        bool TrialMonster,
        bool Controlled,            // mesmerized or breakably rooted: never woken (BotBrain.CrowdControlRespect)
        bool Untouchable,           // immune trial phase, an objective, or not attackable
        int HealthPercent,
        int Distance,
        bool CurrentTarget);

    /// <summary>
    /// The clear-adds habit (/bots adds, owner 2026-12-05): damage companions used to hit only the leader's target, so in
    /// ML 4.6 Ghillan and 5.3 Hapy the boss's copies healed it unless the player targeted them first. With the habit a
    /// damage companion first takes a monster attacking the group, a copy of the boss, or a fighting add of the same trial.
    /// Pure rules here; BotBrain.ClearAdds reads the world.
    /// </summary>
    public static class CompanionClearAddsRules
    {
        public const int SearchRadius = 1500;

        /// <summary>Whether the habit takes this monster. Pure.</summary>
        public static bool IsAdd(in ClearAddsCandidate candidate, CompanionClearAdds habit)
        {
            if (candidate.Controlled || candidate.Untouchable || !CompanionOrders.ClearsAdd(habit, candidate.TrialMonster))
                return false;
            return candidate.CopyOfBoss || candidate.AttacksGroup || candidate.SameTrialAsBoss && candidate.InCombat;
        }

        /// <summary>
        /// The add to kill, or -1: the bot's current target while it is still an add (no flip-flopping), else the most
        /// hurt one (the whole group converges and copies die before they flow back), then the nearest. Pure.
        /// </summary>
        public static int Pick(IReadOnlyList<ClearAddsCandidate> candidates, CompanionClearAdds habit)
        {
            int best = -1;
            for (int i = 0; i < candidates.Count; i++)
            {
                ClearAddsCandidate candidate = candidates[i];
                if (!IsAdd(candidate, habit))
                    continue;
                if (candidate.CurrentTarget)
                    return i;
                if (best < 0 || candidate.HealthPercent < candidates[best].HealthPercent ||
                    candidate.HealthPercent == candidates[best].HealthPercent && candidate.Distance < candidates[best].Distance)
                    best = i;
            }
            return best;
        }
    }
}
