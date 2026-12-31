using DOL.GS.ServerProperties;

namespace DOL.GS.Spells
{
    /// <summary>
    /// How much health a lifetap spell returns (owner 2026-12-31). Cast speed at high level made lifetaps too strong in
    /// PvP, so between players, gamebots and their pets the return is capped (pvp_lifetap_return_cap). Not capped: fights
    /// with monsters, Necromancers (their pet casts and can still be interrupted), a caster under Mastery of
    /// Concentration, and item, combat style and poison effects. A sovereign's Siphon from spells and damage over time is
    /// capped too; its melee Siphon is not.
    /// </summary>
    public static class LifetapRules
    {
        public static int ReturnPercent(GameLiving caster, GameLiving target, SpellLine line, int percent)
        {
            GameLiving attacker = BotIncomingFireReaction.Fighter(caster), victim = BotIncomingFireReaction.Fighter(target);
            return Capped(percent, Properties.PVP_LIFETAP_RETURN_CAP,
                IsCastSpell(line?.KeyName),
                attacker != null && victim != null && attacker != victim,
                ClassOf(attacker) == eCharacterClass.Necromancer,
                attacker?.effectListComponent?.ContainsEffectForEffectType(eEffect.MasteryOfConcentration) == true);
        }

        public static bool IsCastSpell(string line) => line is not (GlobalSpellsLines.Item_Effects or
            GlobalSpellsLines.Combat_Styles_Effect or GlobalSpellsLines.Potions_Effects or GlobalSpellsLines.Mundane_Poisons);

        /// <summary>Pure rule.</summary>
        public static int Capped(int percent, int cap, bool castSpell, bool betweenPlayers, bool necromancer, bool concentrating) =>
            castSpell && betweenPlayers && !necromancer && !concentrating && percent > cap ? cap : percent;

        private static eCharacterClass ClassOf(GameLiving living) => living switch
        {
            GamePlayer { CharacterClass: not null } player => (eCharacterClass)player.CharacterClass.ID,
            GameBot { CharacterClass: not null } bot => (eCharacterClass)bot.CharacterClass.ID,
            _ => eCharacterClass.Unknown,
        };
    }
}
