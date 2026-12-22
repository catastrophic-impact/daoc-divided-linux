using System;
using System.Collections.Generic;
using DOL.GS;
using DOL.GS.Trials;

namespace DOL.AI.Brain
{
    /// <summary>
    /// The clear-adds habit in the world (rules: <see cref="CompanionClearAddsRules"/>). Only damage companions use it:
    /// tanks keep holding the leader's target and healers keep healing. A mesmerized or breakably rooted monster is never
    /// picked (IsBreakablyControlled, the same check DR-454's taunt veto uses).
    /// </summary>
    public partial class BotBrain
    {
        internal GameLiving ClearAddsTarget(GamePlayer leader, GameLiving boss)
        {
            if (BotBody == null || leader == null || BotPartyRoles.IsTank(BotBody) || BotPartyRoles.IsSupport(BotBody))
                return null;
            CompanionClearAdds habit = CompanionOrders.ClearAddsOf(BotBody);
            if (habit == CompanionClearAdds.Off)
                return null;

            TrialMob bossTrial = boss as TrialMob;
            // Auto only works inside a trial fight: skip the area search in the open world (every companion asks each turn).
            if (habit == CompanionClearAdds.Auto && bossTrial == null && Body.TargetObject is not TrialMob)
                return null;
            var monsters = new List<GameNPC>();
            var facts = new List<ClearAddsCandidate>();
            foreach (GameNPC npc in Body.GetNPCsInRadius(CompanionClearAddsRules.SearchRadius))
            {
                if (npc == null || npc == boss || npc == Body || !npc.IsAlive || npc.ObjectState != GameObject.eObjectState.Active ||
                    npc is GameBot || npc.Brain is IControlledBrain)
                    continue;
                TrialMob trial = npc as TrialMob;
                if (!CompanionOrders.ClearsAdd(habit, trial != null))
                    continue;
                bool copy = boss != null && string.Equals(npc.Name, boss.Name, StringComparison.OrdinalIgnoreCase) &&
                            npc.IsWithinRadius(boss, CompanionClearAddsRules.SearchRadius);
                bool attacksGroup = npc.InCombat && npc.TargetObject is GameLiving victim && IsOurSide(victim, leader);
                bool sameTrial = bossTrial != null && trial != null && trial.Run == bossTrial.Run;
                if (!copy && !attacksGroup && !sameTrial)
                    continue;
                bool untouchable = trial != null && (trial.Immune || trial.Finished || trial.Spec?.Objective == true) ||
                                   !CompanionEngagementMode.Allows(Body, npc) ||
                                   !GameServer.ServerRules.IsAllowedToAttack(Body, npc, true);
                monsters.Add(npc);
                facts.Add(new ClearAddsCandidate(copy, sameTrial, attacksGroup, npc.InCombat, trial != null,
                    IsBreakablyControlled(npc), untouchable, npc.HealthPercent, (int)Body.GetDistanceTo(npc), npc == Body.TargetObject));
            }

            int pick = CompanionClearAddsRules.Pick(facts, habit);
            if (pick < 0)
                return null;
            GameNPC add = monsters[pick];
            if (!AggroList.ContainsKey(add))
                AddToAggroList(add, Math.Max(100, add.EffectiveLevel * 10));
            return add;
        }

        /// <summary>The leader, a member of the bot's group, or a pet of one.</summary>
        private bool IsOurSide(GameLiving living, GamePlayer leader)
        {
            for (int depth = 0; depth < 4 && living != null; depth++)
            {
                if (living == leader || living == Body || Body.Group != null && living.Group == Body.Group)
                    return true;
                living = (living as GameNPC)?.Brain is IControlledBrain controlled ? controlled.Owner : null;
            }
            return false;
        }
    }
}
