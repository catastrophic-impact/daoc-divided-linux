using System;
using DOL.GS.ServerProperties;

namespace DOL.GS
{
    /// <summary>Settings for the realm rank given to level-50 bots (daoc-divided-linux addition).</summary>
    public static class BotRealmRankProperties
    {
        [ServerProperty("bots", "bot_realm_rank_enabled", "A level-50 world bot that has no realm points (new or recycled) gets a random realm rank when it logs in: from 1L4 up to 14L0 on a curve, high ranks rare. Its realm abilities follow from the rank. Bots keep nothing: a recycled bot rolls again.", true)]
        public static bool ENABLED;

        [ServerProperty("bots", "bot_gear_tier_enabled", "A level-50 world bot that gets its starting gear may wear real top-end items (level 50, quality 99, droppable, usable by its class) instead of merchant gear, more often with a high realm rank and by chance (high tiers rare). Copies are untradable.", true)]
        public static bool GEAR_TIER_ENABLED;

        [ServerProperty("bots", "bot_realm_rank_curve_x10", "Shape of the realm rank curve times 10 (30 = 3.0): higher makes high ranks rarer. At 3.0 the median is about 3L1, 1 in 9 reaches 10L0 and 1 in 40 reaches 13L0.", 30)]
        public static int CURVE_X10;
    }

    /// <summary>The random realm rank of a disposable bot (owner 2026-12-23).</summary>
    public static class BotRealmRank
    {
        public const int MinLevel = 4, MaxLevel = 140;

        /// <summary>Realm level (rank*10 + level - 10, so 1L4 = 4, 14L0 = 140) for a roll in 0..1: low ranks common, the top rare. Pure.</summary>
        public static int RollLevel(double roll, double curve)
        {
            double u = Math.Clamp(roll, 0, 1);
            return MinLevel + (int)Math.Round((MaxLevel - MinLevel) * Math.Pow(u, Math.Max(1.0, curve)));
        }

        /// <summary>The realm points a bot of this realm level holds. Pure.</summary>
        public static long PointsFor(int realmLevel) =>
            GamePlayer.REALMPOINTS_FOR_LEVEL[Math.Clamp(realmLevel, 0, GamePlayer.REALMPOINTS_FOR_LEVEL.Length - 1)];

        /// <summary>Realm points to give a bot that logs in with none, or 0 to leave it alone.</summary>
        public static long RollPoints(int botLevel, long currentPoints, Random random)
        {
            if (!BotRealmRankProperties.ENABLED || botLevel < 50 || currentPoints > 0)
                return 0;
            return PointsFor(RollLevel(random.NextDouble(), BotRealmRankProperties.CURVE_X10 / 10.0));
        }
    }
}
