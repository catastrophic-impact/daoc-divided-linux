namespace DOL.GS
{
    /// <summary>
    /// Crowd control kinds and immunity checks used by the bots' PvP crowd control.
    /// Only this part of DetShaft/OfflineDAoC-LivingServer's BotCasterSurvival (574fc6e756, GPL-3.0) is taken:
    /// the caster kiting it also holds is not ported.
    /// </summary>
    public static class BotCasterSurvival
    {
        public const int MinSnareValue = 30;

        public enum ControlKind { None, Stun, Mez, Root, Snare }

        /// <summary>Spells that stop or slow a melee attacker, best first (stun, mez, root, snare).</summary>
        public static ControlKind KindOf(Spell spell)
        {
            if (spell == null || !spell.IsHarmful)
                return ControlKind.None;
            return spell.SpellType switch
            {
                eSpellType.Stun or eSpellType.UnresistableStun or eSpellType.UnrresistableNonImunityStun => ControlKind.Stun,
                eSpellType.Mesmerize => ControlKind.Mez,
                eSpellType.SpeedDecrease or eSpellType.UnbreakableSpeedDecrease or eSpellType.DamageSpeedDecrease =>
                    spell.Value >= 99 ? ControlKind.Root : spell.Value >= MinSnareValue ? ControlKind.Snare : ControlKind.None,
                _ => ControlKind.None,
            };
        }
        public static bool Immune(GameLiving observer, GameLiving target, ControlKind kind)
        {
            // daoc-divided-linux: a bot remembers a player's or bot's immunity instead of reading it (BotCcMemory).
            if (observer is GameBot bot && BotPvpCrowdControl.PlayerLike(target) && target.Realm != bot.Realm)
                return kind switch
                {
                    ControlKind.Stun => BotCcMemory.Remembers(bot, target, eEffect.StunImmunity),
                    ControlKind.Mez => BotCcMemory.Remembers(bot, target, eEffect.MezImmunity),
                    ControlKind.Root or ControlKind.Snare => BotCcMemory.Remembers(bot, target, eEffect.SnareImmunity),
                    _ => true,
                };

            EffectListComponent effects = target?.effectListComponent;
            if (effects == null)
                return false;
            bool npc = target is GameNPC and not GameBot;
            return kind switch
            {
                ControlKind.Stun => effects.ContainsEffectForEffectType(npc ? eEffect.NPCStunImmunity : eEffect.StunImmunity),
                ControlKind.Mez => effects.ContainsEffectForEffectType(npc ? eEffect.NPCMezImmunity : eEffect.MezImmunity),
                ControlKind.Root or ControlKind.Snare => effects.ContainsEffectForEffectType(eEffect.SnareImmunity),
                _ => true,
            };
        }

    }
}
