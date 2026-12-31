using DOL.GS.ServerProperties;
using System.Linq;
using System.Collections.Generic;
using DOL.GS;

namespace DOL.AI.Brain
{
    public class TurretBrain : ControlledMobBrain
    {
        protected readonly List<GameLiving> _defensiveSpellTargets;

        protected virtual bool CheckLosBeforeCastingDefensiveSpells => false;
        protected virtual bool CheckLosBeforeCastingOffensiveSpells => true;

        public TurretBrain(GameLiving owner) : base(owner)
        {
            _defensiveSpellTargets = new();
        }

        public override int AggroRange
        {
            get
            {
                TurretPet body = Body as TurretPet;
                Spell spell = body.TurretSpell;
                return spell.IsPBAoE ? spell.Radius : spell.CalculateEffectiveRange(body);
            }
        }

        public override bool CheckSpells(eCheckSpellType type)
        {
            if (Body == null || AggressionState is eAggressionState.Passive)
                return false;

            Spell spell = (Body as TurretPet).TurretSpell;

            if (AnimistSingleTargetPolicy.AppliesTo(Owner))
            {
                if (!AnimistSingleTargetPolicy.IsSingleTargetPayload(spell)) return false;
                if (Body.IsCasting) return true;
            }

            if (spell == null || Body.GetSkillDisabledDuration(spell) != 0)
                return false;

            switch (type)
            {
                case eCheckSpellType.Defensive:
                {
                    if (spell.IsHarmful)
                        return false;

                    GameLiving target = FindTargetForDefensiveSpell(spell);

                    if (target != null)
                        return TrustCast(spell, eCheckSpellType.Defensive, target, CheckLosBeforeCastingDefensiveSpells);

                    break;
                }
                case eCheckSpellType.Offensive:
                {
                    if (!spell.IsHarmful)
                        return false;

                    GameLiving target = CalculateNextAttackTarget();

                    if (target != null)
                        return TrustCast(spell, eCheckSpellType.Offensive, target, CheckLosBeforeCastingOffensiveSpells);

                    break;
                }
            }

            return false;
        }

        protected override GameLiving CalculateNextAttackTarget()
        {
            bool singleTarget = AnimistSingleTargetPolicy.AppliesTo(Owner);
            GameLiving target = singleTarget ? AnimistSingleTargetPolicy.AssistTarget(Owner) : base.CalculateNextAttackTarget();
            Spell spell = (Body as TurretPet)?.TurretSpell;
            if (target == null || spell == null || spell.IsPBAoE)
                return target;

            // A rooted turret cannot close the distance. The owner's target or the attack order can be beyond its
            // reach, and casting at it anyway was refused as "too far" (overnight runs 2026-11-08 and 11-09: 82-95% of
            // gamebot turret casts; autonomous gamebots use BotAnimistPolicy, so the single-target check alone missed them).
            int range = spell.CalculateEffectiveRange(Body);
            if (Body.IsWithinRadius(target, range))
                return target;
            return singleTarget ? null : NearestAggroTargetInRange(range);
        }

        /// <summary>The closest living attacker on the aggro list that this turret can reach, or null.</summary>
        protected GameLiving NearestAggroTargetInRange(int range)
        {
            GameLiving best = null;
            int bestDistance = int.MaxValue;
            foreach (GameLiving living in AggroList.Keys)
            {
                if (living == null || !living.IsAlive || living.ObjectState != GameObject.eObjectState.Active ||
                    living.CurrentRegion != Body.CurrentRegion || !GameServer.ServerRules.IsAllowedToAttack(Body, living, true))
                    continue;
                int distance = Body.GetDistanceTo(living);
                if (distance <= range && distance < bestDistance)
                {
                    best = living;
                    bestDistance = distance;
                }
            }
            return best;
        }

        protected override GameLiving FindTargetForDefensiveSpell(Spell spell)
        {
            // daoc-divided-linux: a healing turret heals the most hurt of its group and their pets (owner 2026-12-30);
            // stock picked its owner whatever their health
            if (spell.SpellType is eSpellType.Heal or eSpellType.HealOverTime)
                return HealCandidates(spell, false)
                    .Where(living => living.HealthPercent < Properties.PET_HEAL_THRESHOLD && !LivingHasEffect(living, spell))
                    .OrderBy(living => living.HealthPercent)
                    .FirstOrDefault();

            int spellRange = spell.CalculateEffectiveRange(Body);

            // Clear the current list of invalid or already buffed targets before checking nearby players and NPCs.
            for (int i = _defensiveSpellTargets.Count - 1; i >= 0; i--)
            {
                GameLiving living = _defensiveSpellTargets[i];

                if (GameServer.ServerRules.IsAllowedToAttack(Body, living, true) ||
                    !living.IsAlive ||
                    LivingHasEffect(living, spell) ||
                    !Body.IsWithinRadius(living, (ushort) spellRange))
                {
                    _defensiveSpellTargets.SwapRemoveAt(i);
                }
            }

            foreach (GamePlayer player in Body.GetPlayersInRadius((ushort) spellRange))
            {
                if (GameServer.ServerRules.IsAllowedToAttack(Body, player, true) || !player.IsAlive || LivingHasEffect(player, spell))
                    continue;

                if (player == GetPlayerOwner())
                    return player;

                if (!_defensiveSpellTargets.Contains(player))
                    _defensiveSpellTargets.Add(player);
            }

            foreach (GameNPC npc in Body.GetNPCsInRadius((ushort) spellRange))
            {
                if (GameServer.ServerRules.IsAllowedToAttack(Body, npc, true) || !npc.IsAlive || LivingHasEffect(npc, spell))
                    continue;

                if (npc == Body || npc == GetLivingOwner())
                    return npc;

                if (!_defensiveSpellTargets.Contains(npc))
                    _defensiveSpellTargets.Add(npc);
            }

            return _defensiveSpellTargets.Count != 0 ? _defensiveSpellTargets[Util.Random(_defensiveSpellTargets.Count - 1)] : null;
        }

        protected virtual bool TrustCast(Spell spell, eCheckSpellType type, GameLiving target, bool checkLos)
        {
            if (AnimistSingleTargetPolicy.AppliesTo(Owner) &&
                (!AnimistSingleTargetPolicy.IsSingleTargetPayload(spell) ||
                 spell.IsHarmful && target != AnimistSingleTargetPolicy.AssistTarget(Owner)))
                return false;

            // A non-player caster still under an interrupt is refused without a message; wait it out instead.
            if (!spell.IsInstantCast && !spell.Uninterruptible && Body.InterruptRemainingDuration > 0)
                return false;

            if (spell.IsPBAoE)
                return Body.CastSpell(spell, m_mobSpellLine);

            if (target != null)
            {
                Body.TargetObject = target;
                Body.StopAttack();
                return Body.CastSpell(spell, m_mobSpellLine, checkLos);
            }

            return false;
        }

        public override bool Stop()
        {
            if (!base.Stop())
                return false;

            _defensiveSpellTargets.Clear();
            return true;
        }

        #region AI

        public override void FollowOwner() { }

        public override void Follow(GameObject target) { }

        public override void Goto(GameObject target) { }

        public override void ComeHere() { }

        public override void Stay() { }

        #endregion
    }
}
