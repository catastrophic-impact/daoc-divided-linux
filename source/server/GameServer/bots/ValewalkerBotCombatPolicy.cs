namespace DOL.GS
{
    /// <summary>
    /// Valewalker bots fight with their scythe. Discord 2026-11-28 (BornToReignGamingYT): a Valewalker companion "isn't
    /// attacking, he's just casting spells". Reproduced on build 070439b53: a level 50 Valewalker (Scythe 50) stood 101
    /// units from its target casting its 2.6 s nuke over and over and never swung, because every cast with a cast time
    /// stops the swing and it had power for the whole fight. Like a played Valewalker it now opens with the nuke on a
    /// monster nobody has hurt yet and that is still out of reach, and swings from then on; its instant spells go on
    /// between swings as before (BotHybridMeleePolicy).
    /// </summary>
    public static class ValewalkerBotCombatPolicy
    {
        /// <summary>
        /// Whether a Valewalker keeps this cast-time attack spell back and swings instead. Without a melee weapon it can
        /// swing it casts as before. Pure.
        /// </summary>
        public static bool HoldsCast(eCharacterClass characterClass, bool castTimeSpell, bool hasMeleeWeapon,
            bool inMeleeReach, bool targetAlreadyHurt) =>
            characterClass == eCharacterClass.Valewalker && castTimeSpell && hasMeleeWeapon &&
            (inMeleeReach || targetAlreadyHurt);
    }
}
