using System.Collections.Generic;
using DOL.GS;

namespace DOL.AI.Brain;

// Living #531 (9312133112, 5331ac8d70). DR requires a secondary target and a safe, confirmed area.
public partial class BotBrain
{
    // The ordinary instant and cast-time rotations run after the control turn. They must not
    // independently mez or root the enemy the party is about to hit.
    private bool SkipUnplannedMez(Spell spell) =>
        (IsMezSpell(spell) || BotCasterSurvival.KindOf(spell) == BotCasterSurvival.ControlKind.Root) &&
        RvrPartyTactics.TryPlan(BotBody, GameLoop.GameLoopTime, out _, out _);

    private bool ReadyForPartyMez(Spell spell, GameLiving centre, long now) =>
        spell is { SpellType: eSpellType.Mesmerize, Target: eSpellTarget.ENEMY, Range: > 0 } &&
        spell.Level <= Body.Level && Body.GetSkillDisabledDuration(spell) <= 0 && Body.Mana >= BotBody.PowerCost(spell) &&
        (spell.CastTime <= 0 || spell.Uninterruptible || !Body.IsBeingInterrupted) &&
        (spell.Radius <= 0 || BotPvpCrowdControlPolicy.AreaMezReady(now, _lastPvpAreaMez)) &&
        Body.IsWithinRadius(centre, spell.CalculateEffectiveRange(Body)) && !LivingHasEffect(centre, spell);

    private bool PartyMezTarget(GameLiving target, GameLiving focus, long now) =>
        target is IGamePlayer && target != focus && !target.IsStealthed && !PlayerGroupOrders.HeldNow(target) &&
        RvrPartyTactics.HasSeen(BotBody, target, now) && BotSiegeRuntime.LegalEnemy(Body, target) &&
        !BotCasterSurvival.Immune(Body, target, BotCasterSurvival.ControlKind.Mez) &&
        !target.HasAbility(Abilities.CCImmunity) && !target.HasAbility(Abilities.MezzImmunity) &&
        // The native MesmerizeSpellHandler rejects an enraged NPC, which includes GameBot.
        (target is not GameNPC || target.HealthPercent >= 75) &&
        !target.effectListComponent.ContainsEffectForEffectType(eEffect.Vanish) &&
        !target.effectListComponent.ContainsEffectForEffectType(eEffect.DamageOverTime) &&
        !target.effectListComponent.ContainsEffectForEffectType(eEffect.Bleed) &&
        !Hitting(Body, target) && !GroupIsHitting(target) &&
        !(Body.ControlledBrain?.Body is GameNPC { IsAlive: true } pet && Hitting(pet, target));

    // Only inspect the footprint of the actual learned spell. An unreported enemy in it vetoes
    // the area cast outright and can never be promoted to a target by the proximity check.
    private bool PartyMezCluster(List<GameLiving> targets, GameLiving focus, Spell spell, long now)
    {
        GameLiving centre = targets[0];
        if (spell.Radius <= 0)
            return true;
        if (spell.Radius > ushort.MaxValue || centre.IsWithinRadius(focus, spell.Radius))
            return false;
        ushort radius = (ushort)spell.Radius;
        bool Include(GameLiving other)
        {
            if (other == centre || other.Realm == Body.Realm || !other.IsAlive || other.ObjectState != GameObject.eObjectState.Active)
                return true;
            if (!PartyMezTarget(other, focus, now) || !BotSiegeRuntime.Visible(Body, other))
                return false;
            targets.Add(other);
            return true;
        }
        foreach (GamePlayer player in centre.GetPlayersInRadius(radius))
            if (!Include(player)) return false;
        foreach (GameNPC npc in centre.GetNPCsInRadius(radius))
            if (!Include(npc)) return false;
        return BotPvpCrowdControlPolicy.AreaClusterWorthCasting(targets.Count);
    }

    private bool TryPartyOpeningMez(GameLiving focus, GameLiving centre, long now)
    {
        GameBot bot = BotBody;
        if (centre == null || bot.IsSilenced || !PartyMezTarget(centre, focus, now) || !BotSiegeRuntime.Visible(bot, centre))
            return false;

        var targets = new List<GameLiving>(4);
        foreach (Spell spell in BotPvpCrowdControlPolicy.Order(bot.CrowdControlSpells))
        {
            if (!ReadyForPartyMez(spell, centre, now)) continue;
            targets.Clear();
            targets.Add(centre);
            if (!PartyMezCluster(targets, focus, spell, now)) continue;

            // The centre is always reserved first. A competing controller cannot start another cast
            // on it. Release only the claims acquired by this attempt if even one reservation fails.
            int claimed = 0;
            bool started = false;
            GameObject previous = Body.TargetObject;
            try
            {
                foreach (GameLiving target in targets)
                {
                    if (!BotPvpCrowdControl.ReserveOpeningMez(bot, target, focus, spell.CastTime + 2_000, spell.ID))
                        break;
                    claimed++;
                }
                if (claimed != targets.Count) continue;
                if (!RvrPartyTactics.TryPlan(bot, now, out var currentFocus, out var currentCentre) ||
                    currentFocus != focus || currentCentre != centre || !PartyMezTarget(centre, focus, now))
                    return false;

                Body.StopAttack();
                Body.StopFollowing();
                Body.TargetObject = centre;
                if (spell.CastTime > 0)
                {
                    Body.StopMovingOnPath();
                    Body.StopMoving();
                }
                started = CheckOffensiveSpells(spell);
                if (!started) continue;
                _pvpControlSpellId = spell.ID;
                _pvpControlCastUntil = now + spell.CastTime + 2_000;
                if (spell.Radius > 0) _lastPvpAreaMez = now;
                if (BotDiagnostics.Enabled && log.IsInfoEnabled)
                    log.Info($"RVR_BOT_PARTY_MEZ realm={GlobalConstants.RealmToName(bot.Realm)} bot={bot.DatabaseID} " +
                        $"region={bot.CurrentRegionID} focus={focus.ObjectID} centre={centre.ObjectID} spell={spell.ID} reserved={claimed}");
                return true;
            }
            finally
            {
                if (!started)
                {
                    for (int i = 0; i < claimed; ++i)
                        BotPvpCrowdControl.Release(bot, targets[i]);
                    if (Body.TargetObject == centre) Body.TargetObject = previous;
                }
            }
        }
        return false;
    }
}
