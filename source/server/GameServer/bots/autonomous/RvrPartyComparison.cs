using System;
using System.Collections.Generic;
using DOL.AI.Brain;
using static DOL.GS.RvrPartyChoice;

namespace DOL.GS;

/// <summary>
/// Living Server 1.2.3 party tactics, observed at DR's first engagement decision only.
/// Every nomination must be on this bot's own shortlist, including after a mate called it.
/// No radius queries, additional rays, target writes, orders or aggro changes.
/// </summary>
public static class RvrPartyComparison
{
    public readonly record struct Result(GameLiving Focus, GameLiving Opener, bool Withdraw, int Allies, int Enemies, int Reports);

    /// <summary>Compare with the distributed pick. The caller supplies the final frontier scan, in its original order.</summary>
    public static Result? Evaluate(GameBot bot, GameLiving[] eligible, GameLiving actual, long now)
    {
        if (bot?.Group is not Group group || group.MemberCount < 2 || actual == null ||
            eligible is not { Length: > 0 and <= AutonomousFrontierThreatPolicy.VisibilityBudget } ||
            Array.IndexOf(eligible, actual) < 0 || !BotPvpCrowdControl.PlayerLike(actual) ||
            !AutonomousWorldBotController.MayAnswerRvrCall(bot))
            return null;

        var allies = new List<GameBot>(group.MemberCount);
        int health = 0;
        long x = 0, y = 0, z = 0;
        bool healer = false;
        foreach (GameLiving member in group.GetMembersInTheGroup())
        {
            if (member is not GameBot mate || mate.Group != group || mate.Realm != bot.Realm)
                return null;
            if (!mate.IsAlive || mate.ObjectState != GameObject.eObjectState.Active || !bot.IsWithinRadius(mate, CallRadius))
                continue;
            if (GameRelic.IsPlayerCarryingRelic(mate) || mate != bot && !AutonomousWorldBotController.MayAnswerRvrCall(mate))
                return null;
            allies.Add(mate);
            x += mate.X;
            y += mate.Y;
            z += mate.Z;
            health += mate.HealthPercent;
            healer |= Support(mate) && !mate.IsIncapacitated && !mate.IsSilenced;
        }
        if (allies.Count < 2 || !allies.Contains(bot)) return null;

        if (RvrPartyContacts.Note(bot, eligible, now) == 0) return null;
        RvrPartyContacts.Contact[] contacts = RvrPartyContacts.Candidates(bot, now);
        if (contacts.Length == 0 || bot.Group != group) return null;

        // Use a shared centre and a stable tie break so different scan orders can still agree.
        var centre = new Point3D((int)(x / allies.Count), (int)(y / allies.Count), (int)(z / allies.Count));
        Span<Candidate> choices = stackalloc Candidate[eligible.Length];
        choices.Clear(); // No nomination for filtered, stale or non-player entries.
        int enemies = 0;
        bool sawActual = false;
        long first = now;
        foreach (var contact in contacts)
        {
            // A member's report can influence timing and break ties. It cannot add another target.
            first = Math.Min(first, contact.FirstSeen);
            GameLiving target = contact.Target;
            int index = Array.IndexOf(eligible, target);
            if (index < 0) continue;
            sawActual |= target == actual;
            int distance = target.GetDistanceTo(centre);
            Traits flags = Describe(bot, target);
            if (target is IGamePlayer && distance <= CallRadius && (flags & Traits.Held) == 0)
                enemies++;
            int hitting = 0;
            foreach (GameBot ally in allies)
                if (BotBrain.Hitting(ally, target) ||
                    ally.ControlledBrain?.Body is GameNPC { IsAlive: true } pet && BotBrain.Hitting(pet, target))
                    hitting++;
            if (hitting > 0 || target.effectListComponent?.ContainsEffectForEffectType(eEffect.DamageOverTime) == true)
                flags |= Traits.UnderFire;
            long key = ((long)target.CurrentRegionID << 32) | target.ObjectID;
            choices[index] = new Candidate(key, distance, target.HealthPercent, flags, hitting, contact.Reports);
        }
        if (!sawActual) return null;

        int focus = Focus(choices);
        int opener = -1;
        if (focus >= 0 && now - first < OpenerWindowMilliseconds)
        {
            for (int i = 0; i < choices.Length; i++)
            {
                ref Candidate choice = ref choices[i];
                if (i == focus || choice.Key == 0 || (choice.Flags & (Traits.Held | Traits.UnderFire)) != 0 ||
                    eligible[i] is not IGamePlayer)
                    continue;
                foreach (GameBot ally in allies)
                {
                    if (BotCasterSurvival.Immune(ally, eligible[i], BotCasterSurvival.ControlKind.Mez) ||
                        !BotBrain.CanSuggestOpeningMez(ally, eligible[i], now)) continue;
                    choice = choice with { Flags = choice.Flags | Traits.CanControl };
                    break;
                }
            }
            opener = Opener(choices, focus);
        }
        bool withdraw = Disengage(allies.Count, enemies, health / allies.Count, healer);
        return new Result(focus < 0 ? null : eligible[focus], opener < 0 ? null : eligible[opener], withdraw,
            allies.Count, enemies, focus < 0 ? 0 : choices[focus].Reports);
    }

    private static bool Support(GameLiving actor) => actor is IGamePlayer { CharacterClass: { } cls } &&
        BotPartyRoles.For((eCharacterClass)cls.ID) == BotPartyRole.Support;

    private static Traits Describe(GameBot bot, GameLiving target)
    {
        if (PlayerGroupOrders.HeldNow(target))
            return Traits.Held;
        Traits flags = Traits.None;
        if (bot.DatabaseID % 3 == 0 && GameRelic.IsPlayerCarryingRelic(target)) flags |= Traits.Priority;
        if (Support(target)) flags |= Traits.Healer;
        if (target is IGamePlayer { CharacterClass.ClassType: eClassType.ListCaster }) flags |= Traits.Caster;
        if (target.IsCasting) flags |= Traits.Casting;
        if ((target.IsAttacking || target.IsCasting && target.castingComponent?.SpellHandler?.Spell?.IsHarmful == true) &&
            target.TargetObject is GameLiving victim && victim.Group == bot.Group)
        {
            flags |= Traits.TargetsParty;
            if (victim == bot) flags |= Traits.SelfDefense;
            if (Support(victim)) flags |= Traits.ThreatensHealer;
        }
        return flags;
    }
}
