using System.Collections.Generic;
using System.Linq;
using DOL.GS;
using DOL.GS.SkillHandler;

namespace DOL.AI.Brain
{
    /// <summary>
    /// Tanks use Protect, Guard and Intercept as players do (owner 2026-10-29: bots only ever taunted). In a group fight,
    /// once a second: Protect sits on the group's healer (or the squishy member being hit), so the monsters' anger at it
    /// goes to the tank; Guard, only with a shield in use, covers the squishiest member in its reach that a monster or an enemy is hitting
    /// in melee (otherwise the healer); Intercept, on its one-minute reuse, takes the blows for a squishy member below half health
    /// being hit next to the tank. The existing priority taunt still pulls monsters off group members.
    /// </summary>
    public partial class BotBrain
    {
        private long _nextTankPeelTick;
        public const int InterceptHealthPercent = 50;

        private void MaintainTankPeel()
        {
            GameBot bot = BotBody;
            long now = GameLoop.GameLoopTime;
            if (bot?.Group == null || bot.Group.MemberCount < 2 || !bot.IsAlive || bot.IsIncapacitated || now < _nextTankPeelTick)
                return;
            _nextTankPeelTick = now + 1_000;
            bool guard = bot.HasAbility(Abilities.Guard), protect = bot.HasAbility(Abilities.Protect),
                intercept = bot.HasAbility(Abilities.Intercept);
            if (!guard && !protect && !intercept)
                return;

            GameLiving[] squishies = bot.Group.GetMembersInTheGroup()
                .Where(member => member != null && member != bot && member.IsAlive &&
                    member.CurrentRegion == bot.CurrentRegion && bot.IsWithinRadius(member, ProtectAbilityHandler.PROTECT_DISTANCE) &&
                    PeelClass(member) is eCharacterClass characterClass && BotPartyRoles.For(characterClass) != BotPartyRole.Tank)
                .ToArray();
            if (squishies.Length == 0)
                return;
            GameLiving[] threatened = squishies.Where(BeingHitInMelee).OrderBy(member => member.HealthPercent).ToArray();
            GameLiving healer = squishies.FirstOrDefault(member =>
                PeelClass(member) is eCharacterClass characterClass && BotPartyRoles.IsHealingClass(characterClass));

            if (protect && (healer ?? threatened.FirstOrDefault()) is GameLiving protectTarget)
                Apply(eEffect.Protect, protectTarget);
            if (guard && ShieldInUse(bot))
            {
                Ward[] wards = squishies.Select(member => new Ward(member.HealthPercent, threatened.Contains(member),
                    member == healer, bot.IsWithinRadius(member, GuardAbilityHandler.GUARD_DISTANCE),
                    GuardedBy(member, ours: true), GuardedBy(member, ours: false))).ToArray();
                int pick = ChooseWard(wards);
                if (pick >= 0)
                    Apply(eEffect.Guard, squishies[pick]);
            }
            GameLiving hurt = threatened.FirstOrDefault(member => member.HealthPercent < InterceptHealthPercent &&
                bot.IsWithinRadius(member, InterceptAbilityHandler.INTERCEPT_DISTANCE));
            if (intercept && hurt != null &&
                bot.GetAbility(Abilities.Intercept) is Ability interceptAbility && bot.GetSkillDisabledDuration(interceptAbility) <= 0)
            {
                InterceptAbilityHandler.CheckExistingEffectsOnTarget(bot, hurt, false, out bool ours, out var other);
                if (!ours && other == null)
                {
                    InterceptAbilityHandler.CancelOurEffectThenAddOnTarget(bot, hurt);
                    bot.DisableSkill(interceptAbility, InterceptAbilityHandler.REUSE_TIMER);
                }
            }
        }

        /// <summary>A group member Guard could go on, as the choice sees them.</summary>
        public readonly record struct Ward(int HealthPercent, bool Threatened, bool Healer, bool InReach, bool Ours, bool Taken);

        /// <summary>Guard leaves a ward still being hit only for one this many health points lower.</summary>
        public const int GuardSwitchMargin = 15;

        /// <summary>
        /// Pure rule: the index of the member to guard, or -1. In order: the lowest member being hit in melee within
        /// Guard's reach (staying on the current one unless another is well below them), the healer within reach, then
        /// whoever will need it once close. A member another tank guards is left to that tank.
        /// </summary>
        public static int ChooseWard(IReadOnlyList<Ward> wards)
        {
            int best = -1, current = -1, healer = -1, hitFar = -1, healerFar = -1;
            for (int i = 0; i < wards.Count; i++)
            {
                Ward ward = wards[i];
                if (ward.Taken)
                    continue;
                if (ward.Threatened && ward.InReach)
                {
                    if (best < 0 || ward.HealthPercent < wards[best].HealthPercent)
                        best = i;
                    if (ward.Ours)
                        current = i;
                }
                else if (ward.Threatened && (hitFar < 0 || ward.HealthPercent < wards[hitFar].HealthPercent))
                    hitFar = i;
                if (ward.Healer)
                {
                    if (ward.InReach)
                        healer = i;
                    else
                        healerFar = i;
                }
            }
            if (current >= 0 && wards[current].HealthPercent - wards[best].HealthPercent < GuardSwitchMargin)
                return current;
            return best >= 0 ? best : healer >= 0 ? healer : hitFar >= 0 ? hitFar : healerFar;
        }

        private bool GuardedBy(GameLiving member, bool ours) =>
            member.effectListComponent.GetAbilityEffects(eEffect.Guard).OfType<GuardECSGameEffect>()
                .Any(effect => effect.Target == member && effect.Source == Body == ours);

        private void Apply(eEffect kind, GameLiving target)
        {
            if (kind == eEffect.Guard)
            {
                GuardAbilityHandler.CheckExistingEffectsOnTarget(Body, target, false, out bool ours, out var other);
                if (!ours && other == null)
                    GuardAbilityHandler.CancelOurEffectThenAddOnTarget(Body, target);
            }
            else
            {
                ProtectAbilityHandler.CheckExistingEffectsOnTarget(Body, target, false, out bool ours, out var other);
                if (!ours && other == null)
                    ProtectAbilityHandler.CancelOurEffectThenAddOnTarget(Body, target);
            }
        }

        private static eCharacterClass? PeelClass(GameLiving member) => member switch
        {
            GameBot { CharacterClass: not null } memberBot => (eCharacterClass)memberBot.CharacterClass.ID,
            GamePlayer { CharacterClass: not null } player => (eCharacterClass)player.CharacterClass.ID,
            _ => null,
        };

        /// <summary>A monster, or an enemy player, bot or pet, is attacking this member in melee range.</summary>
        private static bool BeingHitInMelee(GameLiving member)
        {
            foreach (GameNPC npc in member.GetNPCsInRadius(400))
                if (MeleeAttackerOn(npc, member, BotPvpCrowdControl.PlayerLike(npc)))
                    return true;
            foreach (GamePlayer player in member.GetPlayersInRadius(400))
                if (MeleeAttackerOn(player, member, true))
                    return true;
            return false;
        }

        // A groupmate healing this member also targets them while in combat, so a player-shaped attacker has to be
        // swinging and be allowed to hurt them.
        private static bool MeleeAttackerOn(GameLiving attacker, GameLiving member, bool playerLike) =>
            attacker != member && attacker.IsAlive && attacker.TargetObject == member &&
            attacker.IsWithinRadius(member, attacker.MeleeAttackRange + 50) &&
            CountsAsMeleeAttack(playerLike, attacker.IsAttacking, attacker.InCombat,
                attacker.ActiveWeaponSlot == eActiveWeaponSlot.Distance,
                !playerLike || GameServer.ServerRules.IsAllowedToAttack(attacker, member, true));

        /// <summary>Pure rule for an attacker that targets the member from melee range.</summary>
        public static bool CountsAsMeleeAttack(bool playerLike, bool attacking, bool inCombat, bool bowOut, bool hostile) =>
            playerLike ? attacking && !bowOut && hostile : attacking || inCombat;

        private static bool ShieldInUse(GameBot bot) =>
            bot.ActiveWeaponSlot == eActiveWeaponSlot.Standard &&
            bot.Inventory?.GetItem(eInventorySlot.LeftHandWeapon) is { Object_Type: (int)eObjectType.Shield };
    }
}
