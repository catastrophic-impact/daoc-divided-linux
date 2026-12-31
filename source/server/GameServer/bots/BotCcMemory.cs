using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace DOL.GS;

/// <summary>
/// daoc-divided-linux: against players and bots, a gamebot does not read a target's crowd control immunity (owner
/// 2026-12-31). It remembers what it saw land, for about a minute past the end, and learns from a refused cast. A group
/// shares what any member was near enough to see. Against monsters the effect list is still read.
/// </summary>
public static class BotCcMemory
{
    public const int SightRadius = 2_500;
    public const int ImmunityMilliseconds = 60_000;
    public const double FuzzLow = 0.85, FuzzHigh = 1.15;
    /// <summary>After a refused cast: how much immunity is left is unknown.</summary>
    public const int RefusedMinMilliseconds = 15_000, RefusedMaxMilliseconds = 40_000;

    private static readonly ConditionalWeakTable<GameLiving, Dictionary<(object Who, eEffect Kind), long>> Seen = new();

    /// <summary>How long past <paramref name="endsIn"/> a witness thinks the immunity lasts. Roll in [0,1).</summary>
    public static int RememberMilliseconds(int endsIn, double roll) =>
        endsIn + (int)(ImmunityMilliseconds * (FuzzLow + roll * (FuzzHigh - FuzzLow)));

    private static object Scope(GameBot bot) => (object)bot.Group ?? bot;

    private static void Remember(GameLiving target, object who, eEffect kind, long until)
    {
        var memory = Seen.GetValue(target, static _ => new());
        lock (memory)
            memory[(who, kind)] = until;
    }

    public static bool Remembers(GameBot bot, GameLiving target, eEffect kind)
    {
        if (bot == null || target == null || !Seen.TryGetValue(target, out var memory))
            return false;
        lock (memory)
            return memory.TryGetValue((Scope(bot), kind), out long until) && until > GameLoop.GameLoopTime;
    }

    /// <summary>
    /// Whether the observer should treat the target as immune: from memory for a bot looking at a player, bot or their
    /// pet; from the effect list otherwise.
    /// </summary>
    public static bool Immune(GameLiving observer, GameLiving target, eEffect immunity)
    {
        if (target == null || immunity == eEffect.Unknown)
            return false;
        if (observer is GameBot bot && BotPvpCrowdControl.PlayerLike(target) && target.Realm != bot.Realm)
            return Remembers(bot, target, immunity);
        return EffectListService.GetEffectOnTarget(target, immunity) != null;
    }

    // ---- what teaches

    public static void Landed(ECSGameEffect effect) => Witness(effect, (int)effect.Duration);

    public static void Ended(ECSGameEffect effect) => Witness(effect, 0);

    private static void Witness(ECSGameEffect effect, int endsIn)
    {
        if (effect is not ECSGameSpellEffect { TriggersImmunity: true, SpellHandler.Spell: { } spell } ||
            effect.Owner is not GameLiving target || !BotPvpCrowdControl.PlayerLike(target))
            return;
        eEffect kind = EffectHelper.GetImmunityEffectFromSpell(spell);
        if (kind == eEffect.Unknown)
            return;
        HashSet<object> told = new();
        foreach (GameNPC npc in target.GetNPCsInRadius(SightRadius))
            if (npc is GameBot bot && bot.IsAlive && bot.Realm != target.Realm && told.Add(Scope(bot)))
                Remember(target, Scope(bot), kind,
                    GameLoop.GameLoopTime + RememberMilliseconds(endsIn, Util.RandomDouble()));
    }

    /// <summary>The bot's cast bounced off an immune target.</summary>
    public static void Refused(GameLiving caster, GameLiving target, Spell spell)
    {
        if (caster is not GameBot bot || spell == null || !BotPvpCrowdControl.PlayerLike(target))
            return;
        eEffect kind = EffectHelper.GetImmunityEffectFromSpell(spell);
        if (kind != eEffect.Unknown)
            Remember(target, Scope(bot), kind,
                GameLoop.GameLoopTime + Util.Random(RefusedMinMilliseconds, RefusedMaxMilliseconds));
    }

    /// <summary>A death clears immunity.</summary>
    public static void Forget(GameLiving target) => Seen.Remove(target);
}
