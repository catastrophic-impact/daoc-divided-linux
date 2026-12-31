using System.Collections.Generic;

namespace DOL.GS;

public partial class GameBot
{
    private sealed record Hesitation(Spell Spell, SpellLine Line, GameObject Target, bool CheckLos, ushort Region, long Due);

    /// <summary>A timer that never fired (the bot left the world) stops counting this long after it was due.</summary>
    private const int HesitationStaleMilliseconds = 2_000;
    private Hesitation _hesitation;
    private int _hesitatedSpellId;
    private long _hesitationRolledUntil;
    private Dictionary<string, long> _abilityHesitations;

    private Hesitation CurrentHesitation =>
        _hesitation is { } h && GameLoop.GameLoopTime < h.Due + HesitationStaleMilliseconds ? h : null;

    /// <summary>The cast-time spell the bot is about to cast; null when none. Instants do not hold the bot's turn.</summary>
    public Spell HesitatingCast => CurrentHesitation is { Spell.IsInstantCast: false } h ? h.Spell : null;

    /// <summary>Rolls for this cast; true when it is held back and will be cast by a timer.</summary>
    private bool TryHesitate(Spell spell, SpellLine line, bool checkLos)
    {
        // Songs and pulses are upkeep, not a reaction.
        if (spell.IsPulsing || spell.NeedInstrument)
            return false;
        long now = GameLoop.GameLoopTime;
        // Already rolled for this spell and it has not gone off (refused): no second roll every think.
        if (spell.ID == _hesitatedSpellId && now < _hesitationRolledUntil)
            return false;
        if (!BotHesitation.InPvpFight(this) &&
            !(spell.IsHarmful && BotHesitation.Enemy(this, TargetObject as GameLiving)))
            return false;
        int delay = BotHesitation.Delay(BotHesitation.Pressed(this), Util.RandomDouble(), Util.RandomDouble());
        if (delay <= 0)
            return false;
        _hesitation = new Hesitation(spell, line, TargetObject, checkLos, CurrentRegionID, now + delay);
        _ = new ECSGameTimer(this, _ =>
        {
            CastAfterHesitation();
            return 0;
        }, delay);
        return true;
    }

    private void CastAfterHesitation()
    {
        Hesitation h = _hesitation;
        _hesitation = null;
        if (h == null)
            return;
        _hesitatedSpellId = h.Spell.ID;
        _hesitationRolledUntil = GameLoop.GameLoopTime + HesitationStaleMilliseconds;
        if (!IsAlive || ObjectState != eObjectState.Active || CurrentRegionID != h.Region || IsStunned || IsMezzed || IsSilenced)
            return;
        GameObject previous = TargetObject;
        TargetObject = h.Target;
        if (!h.Spell.IsInstantCast)
        {
            StopAttack();
            StopMoving();
        }
        bool started = StartCast(h.Spell, h.Line, null, h.CheckLos);
        if (!started || h.Spell.IsInstantCast)
            TargetObject = previous;
        else
            _hesitationRolledUntil = 0;
    }

    /// <summary>
    /// The same roll for an ability that is not a spell (Purge, Concentration, Berserk). Ask each time the bot wants it:
    /// false while it hesitates, then true once.
    /// </summary>
    public bool ReadyToUse(string ability)
    {
        long now = GameLoop.GameLoopTime;
        _abilityHesitations ??= new();
        if (_abilityHesitations.TryGetValue(ability, out long due) && now < due + HesitationStaleMilliseconds)
        {
            if (now < due)
                return false;
            _abilityHesitations.Remove(ability);
            return true;
        }
        _abilityHesitations.Remove(ability);
        if (!BotHesitation.InPvpFight(this))
            return true;
        int delay = BotHesitation.Delay(BotHesitation.Pressed(this), Util.RandomDouble(), Util.RandomDouble());
        if (delay <= 0)
            return true;
        _abilityHesitations[ability] = now + delay;
        return false;
    }
}
