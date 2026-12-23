using System;
using System.Reflection;
using DOL.GS.ServerProperties;

namespace DOL.GS
{
    /// <summary>Settings for personal horses of bots (daoc-divided-linux addition, not part of DividedRealms).</summary>
    public static class BotHorseProperties
    {
        [ServerProperty("bots", "bot_horse_enabled", "Autonomous (world) bots ride a personal horse while travelling out of combat: it gives them the horse speed (mount_* speeds in RvR, horse_pve_speed_percent elsewhere). The bot does not show a horse model yet.", false)]
        public static bool ENABLED;

        [ServerProperty("bots", "bot_horse_min_level", "The lowest level at which a bot rides.", 20)]
        public static int MIN_LEVEL;

        [ServerProperty("rates", "horse_pve_speed_percent", "Speed of a personal horse (players and bots) outside the frontiers, in percent of run speed. The main speed classes' songs stay faster, spell speed buffs below this are replaced by the horse. 0 = use the mount_* speeds everywhere.", 189)]
        public static int PVE_SPEED_PERCENT;
    }

    /// <summary>
    /// Personal horses. Owner rules (2026-12-22): in PvE the horse is the second best speed (just under what the Minstrel, Skald and Bard give);
    /// in the frontiers it keeps the mount_* speeds and a stronger speed buff, such as a caster's, still wins over it (the larger of the two applies).
    /// Bots only get the speed for now; showing the horse to clients is a later step.
    /// </summary>
    public static class BotHorse
    {
        /// <summary>Speed factor of a horse (1.45 = 145 percent). Pure. baseSpeed is the mount_* speed of that horse.</summary>
        public static double HorseFactor(int baseSpeed, bool inRvr, int pveSpeedPercent) =>
            (inRvr || pveSpeedPercent <= 0 ? baseSpeed : Math.Max(baseSpeed, pveSpeedPercent)) * 0.01;

        /// <summary>The mount_* speed for a horse of this level (what ControlledHorse.Speed gives a player). Pure.</summary>
        public static int BaseSpeed(int level, bool anyLevelFullSpeed, int underLevel35Speed, int overLevel35Speed) =>
            level <= 35 && !anyLevelFullSpeed ? underLevel35Speed : overLevel35Speed;

        /// <summary>May a bot of this level ride in the frontiers? Same rule as a player's horse (level 36 and up, or any level when mounts are set to full speed). Pure.</summary>
        public static bool MayRideInRvr(int level, bool anyLevelFullSpeed) => level > 35 || anyLevelFullSpeed;

        /// <summary>Should the bot be on its horse now. Pure.</summary>
        public static bool WantsToRide(bool enabled, int level, int minLevel, bool alive, bool inCombat, bool moving, bool inRvr, bool anyLevelFullSpeed,
            bool carryingRelic, bool onStableRoute)
        {
            if (!enabled || !alive || inCombat || !moving || carryingRelic || onStableRoute || level < minLevel)
                return false;
            return !inRvr || MayRideInRvr(level, anyLevelFullSpeed);
        }

        /// <summary>The speed factor of a bot's horse, or 1 when it is not riding.</summary>
        public static double FactorFor(GameBot bot)
        {
            if (bot == null || !bot.IsRidingPersonalHorse)
                return 1.0;
            bool inRvr = bot.CurrentRegion != null && (bot.CurrentRegion.IsRvR || bot.CurrentZone != null && bot.CurrentZone.IsRvR);
            return HorseFactor(BaseSpeed(bot.Level, Properties.MOUNT_ANY_LEVEL_FULL_SPEED, Properties.MOUNT_UNDER_LEVEL_35_SPEED, Properties.MOUNT_OVER_LEVEL_35_SPEED),
                inRvr, BotHorseProperties.PVE_SPEED_PERCENT);
        }

        /// <summary>Called from the bot's brain every think: mounts a travelling bot, dismounts it in a fight or after it has stood still for a few seconds.</summary>
        public static void Update(GameBot bot)
        {
            if (!BotHorseProperties.ENABLED)
            {
                if (bot.IsRidingPersonalHorse)
                    bot.IsRidingPersonalHorse = false;
                return;
            }
            if (!bot.IsAutonomousWorldBot || bot.Owner != null)
                return;
            bool inRvr = bot.CurrentRegion != null && (bot.CurrentRegion.IsRvR || bot.CurrentZone != null && bot.CurrentZone.IsRvR);
            bool moving = bot.IsMoving;
            long now = GameLoop.GameLoopTime;
            if (moving)
                bot.HorseLastMovingTick = now;
            bool recentlyMoving = moving || now - bot.HorseLastMovingTick < 4_000;
            bool want = WantsToRide(true, bot.Level, BotHorseProperties.MIN_LEVEL, bot.IsAlive, bot.InCombat || bot.IsAttacking, recentlyMoving, inRvr,
                Properties.MOUNT_ANY_LEVEL_FULL_SPEED, GameRelic.IsPlayerCarryingRelic(bot), bot.IsOnStableMasterRoute);
            if (want == bot.IsRidingPersonalHorse)
                return;
            bot.IsRidingPersonalHorse = want;
            bot.OnMaxSpeedChange();
        }
    }
}
