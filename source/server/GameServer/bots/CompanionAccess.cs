using DOL.GS.ServerProperties;

namespace DOL.GS
{
    /// <summary>Settings for who may bring companions (daoc-divided-linux addition).</summary>
    public static class CompanionAccessProperties
    {
        [ServerProperty("bots", "companion_gm_only", "Only GM and Admin accounts may summon companions (/spawn, /companion, /bot create|spawn). Players get temporary helpers from an NPC in towns instead. Companions are never allowed in battlegrounds or the frontier for players, whatever this says.", true)]
        public static bool GM_ONLY;
    }

    /// <summary>Who may summon a companion and where. Pure rules first, then the player check.</summary>
    public static class CompanionAccess
    {
        public static string Refusal(bool isGm, bool gmOnly, bool inRvrOrBattleground)
        {
            if (isGm)
                return null;
            if (inRvrOrBattleground)
                return "Companions cannot follow you into the frontier or a battleground.";
            if (gmOnly)
                return "Companions are not available to players. Hire a temporary helper in town instead.";
            return null;
        }

        /// <summary>Null when the player may summon a companion here, else what to tell them.</summary>
        public static string Refusal(GamePlayer player)
        {
            if (player == null)
                return "No player.";
            bool isGm = (player.Client?.Account?.PrivLevel ?? 1) >= (uint)ePrivLevel.GM;
            bool restricted = player.CurrentZone != null && (player.CurrentZone.IsRvR || player.CurrentZone.IsBG);
            return Refusal(isGm, CompanionAccessProperties.GM_ONLY, restricted);
        }
    }
}
