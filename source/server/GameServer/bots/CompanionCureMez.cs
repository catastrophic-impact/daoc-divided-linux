namespace DOL.GS
{
    /// <summary>
    /// DR-572: a healer in a player's party cures that player's mez before it casts any emergency heal. BotBrain.CheckHeals
    /// otherwise cures mez only when no member is under 40% health, and in a hard fight someone nearly always is, so
    /// the player stayed mezzed for the whole mez while the healer kept healing bots. A mezzed player takes no damage
    /// (any hit breaks the mez), so curing them first costs the party one cast. Pure.
    /// </summary>
    public static class CompanionCureMez
    {
        public static bool LeaderComesFirst(bool playerLedGroup, bool leaderMezzed, bool leaderInGroupAndReach, bool canCastCure) =>
            playerLedGroup && leaderMezzed && leaderInGroupAndReach && canCastCure;
    }
}
