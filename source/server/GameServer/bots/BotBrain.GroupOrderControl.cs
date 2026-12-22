// Living Server 1.2.3 #667, adapted to DR spell immunity and reservation rules.
using System.Collections.Generic;
using System.Linq;
using DOL.GS;

namespace DOL.AI.Brain
{
    public partial class BotBrain
    {
        /// <summary>
        /// This bot's best hold on <paramref name="target"/> now: a mez, else a stun, else a root, that it can cast (level,
        /// timer, power) and the target isn't immune to; single-target before area. Null: none.
        /// </summary>
        public Spell BestOrderedHold(GameLiving target)
        {
            GameBot bot = BotBody;
            if (bot == null || target == null || !bot.IsAlive) return null;
            IEnumerable<Spell> spells = (bot.CrowdControlSpells ?? new List<Spell>()).Concat(bot.InstantCrowdControlSpells ?? new List<Spell>());
            return spells.Where(spell => spell != null && spell.Target == eSpellTarget.ENEMY && spell.Level <= Body.Level &&
                    PlayerGroupOrders.ControlRank(BotCasterSurvival.KindOf(spell)) >= 0 &&
                    Body.GetSkillDisabledDuration(spell) <= 0 && Body.Mana >= bot.PowerCost(spell) && !HoldImmune(target, spell))
                .OrderBy(spell => PlayerGroupOrders.ControlRank(BotCasterSurvival.KindOf(spell)))
                .ThenBy(spell => spell.Radius > 0 ? 1 : 0)
                .ThenByDescending(spell => spell.Level)
                .FirstOrDefault();
        }

        private static bool HoldImmune(GameLiving target, Spell spell) =>
            BotCasterSurvival.Immune(target, BotCasterSurvival.KindOf(spell));

        // Runs from Think even if the party has no current damage target. Only the designated caster diverts.
        private bool TryGroupOrderControl()
        {
            GameBot bot = BotBody;
            if (bot?.IsTemporaryGroupHelper != true || !bot.IsAlive || bot.IsIncapacitated || bot.IsSilenced) return false;
            GamePlayer leader = PlayerGroupOrders.ControlLeader(bot, out GameLiving target);
            if (leader == null || target is not { IsAlive: true, ObjectState: GameObject.eObjectState.Active } ||
                target.CurrentRegionID != bot.CurrentRegionID || !GameServer.ServerRules.IsAllowedToAttack(bot, target, true))
                return false;
            if (bot.IsCasting || bot.castingComponent.HasPendingSkillRequests) return true;
            (int tries, long since) = PlayerGroupOrders.ControlProgress(leader);
            if (!PlayerGroupOrders.CastsNow(PlayerGroupOrders.HeldNow(target), tries, since)) return false;
            Spell spell = BestOrderedHold(target);
            if (spell == null) return false;
            int range = spell.Range <= 0 ? spell.Radius : spell.CalculateEffectiveRange(Body);
            if (!Body.IsWithinRadius(target, range) || !BotGroupSupport.HasCorpseLineOfSight(bot, target))
            {
                Body.StopAttack();
                Body.StopFollowing();
                if (!Body.IsMoving)
                    Body.PathTo(new Point3D(target.X, target.Y, target.Z), Body.MaxSpeed);
                return true;
            }
            if (!BotPvpCrowdControl.Reserve(bot, target, spell.CastTime + 2_000, spell.ID, BotCasterSurvival.KindOf(spell)))
                return false;
            Body.StopAttack();
            Body.StopFollowing();
            GameObject previous = Body.TargetObject;
            Body.TargetObject = target;
            if (spell.CastTime > 0)
            {
                Body.StopMovingOnPath();
                Body.StopMoving();
            }
            if (!CheckOffensiveSpells(spell))
            {
                BotPvpCrowdControl.Release(bot, target);
                Body.TargetObject = previous;
                return false;
            }
            _pvpControlSpellId = spell.ID;
            _pvpControlCastUntil = GameLoop.GameLoopTime + spell.CastTime + 2_000;
            PlayerGroupOrders.ControlCast(leader);
            return true;
        }
    }
}
