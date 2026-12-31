namespace DOL.GS;

/// <summary>
/// daoc-divided-linux: in a fight against players or bots, a gamebot sometimes takes a moment before it casts or uses an
/// ability (owner 2026-12-31). One roll per action; no lasting skill score. The numbers are the owner's, to be tuned.
/// </summary>
public static class BotHesitation
{
    public const int CalmChancePercent = 20, PressedChancePercent = 40;
    public const int CalmMinMilliseconds = 100, CalmMaxMilliseconds = 1_000;
    public const int PressedMinMilliseconds = 500, PressedMaxMilliseconds = 1_500;

    /// <summary>The delay before an action, 0 for none. Rolls are in [0,1). "Pressed": a player or bot is attacking it.</summary>
    public static int Delay(bool pressed, double chanceRoll, double lengthRoll)
    {
        if (chanceRoll * 100 >= (pressed ? PressedChancePercent : CalmChancePercent))
            return 0;
        int min = pressed ? PressedMinMilliseconds : CalmMinMilliseconds;
        int max = pressed ? PressedMaxMilliseconds : CalmMaxMilliseconds;
        return min + (int)(lengthRoll * (max - min));
    }

    /// <summary>A player, bot or their pet of another realm.</summary>
    public static bool Enemy(GameLiving self, GameLiving other) =>
        other != null && other.IsAlive && other.Realm != eRealm.None && other.Realm != self.Realm &&
        BotPvpCrowdControl.PlayerLike(other);

    public static bool Pressed(GameLiving living)
    {
        if (living.attackComponent?.AttackerTracker is not { } tracker)
            return false;
        foreach (GameLiving attacker in tracker.Attackers)
            if (Enemy(living, attacker))
                return true;
        return false;
    }

    /// <summary>The bot or its group is fighting players or bots.</summary>
    public static bool InPvpFight(GameBot bot)
    {
        if (Pressed(bot) || bot.attackComponent != null && bot.IsAttacking && Enemy(bot, bot.TargetObject as GameLiving))
            return true;
        if (bot.Group is not Group group)
            return false;
        foreach (GameLiving mate in group.GetMembersInTheGroup())
            if (mate != null && mate != bot && mate.IsAlive && mate.CurrentRegionID == bot.CurrentRegionID &&
                bot.IsWithinRadius(mate, 2_000) &&
                (Pressed(mate) || mate.attackComponent != null && mate.IsAttacking && Enemy(bot, mate.TargetObject as GameLiving)))
                return true;
        return false;
    }

    /// <summary>A cast is queued, or waits out a hesitation.</summary>
    public static bool HasCastWaiting(this GameLiving living) =>
        living?.castingComponent?.HasPendingSkillRequests == true || living is GameBot { HesitatingCast: not null };
}
