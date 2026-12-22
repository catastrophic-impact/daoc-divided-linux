namespace DOL.GS.PropertyCalc
{
    /// <summary>
    /// The Concentration point calculator
    /// 
    /// BuffBonusCategory1 unused
    /// BuffBonusCategory2 unused
    /// BuffBonusCategory3 unused
    /// BuffBonusCategory4 unused
    /// BuffBonusMultCategory1 unused
    /// </summary>
    [PropertyCalculator(eProperty.MaxConcentration)]
    public class MaxConcentrationCalculator : PropertyCalculator
    {
        public MaxConcentrationCalculator() { }

        public override int CalcValue(GameLiving living, eProperty property) 
        {
            if (living is GamePlayer player)
            {
                if (player.CharacterClass.ManaStat is eStat.UNDEFINED)
                    return 1000000;

                int concBase = (int) (player.Level * 4 * 2.2);
                int stat = player.GetModified((eProperty) player.CharacterClass.ManaStat);
                var statConc = (stat - 50) * 2.8;
                int conc = (concBase + (int) statConc) / 2;
                conc = (int) (player.Effectiveness * conc);

                if (conc < 0)
                    conc = 0;

                if (MasterLevelRules.HasPassive(player, "Perfecter", 4))
                    conc = MasterLevelRules.WithGreatness(conc);

                return conc;
            }
            else if (living is GameBot bot)
            {
                if (bot.CharacterClass?.ManaStat is null or eStat.UNDEFINED)
                    return 1000000;
                int concBase = (int)(bot.Level * 4 * 2.2);
                int stat = bot.GetModified((eProperty)bot.CharacterClass.ManaStat);
                int conc = (concBase + (int)((stat - 50) * 2.8)) / 2;
                conc = System.Math.Max(0, (int)(bot.Effectiveness * conc));
                // DR-640: an account companion on its character's Perfecter path, as its player (CompanionMLLevel holds
                // its Master Level; GameBot.MLLevel is never set).
                if (MasterLevelRules.CompanionHasPassive(bot, "Perfecter", 4) ||
                    bot.MLLevel >= 4 && bot.GetSpellLine("Perfecter") != null)
                    conc = MasterLevelRules.WithGreatness(conc);
                return conc;
            }
            else
                return 1000000;
        }
    }
}
