using System;
using DOL.GS.ServerProperties;

namespace DOL.GS
{
    /// <summary>Settings for bots recruited into player guilds (daoc-divided-linux addition).</summary>
    public static class BotRecruitProperties
    {
        [ServerProperty("bots", "player_guild_bot_cap", "Most gamebots a player guild may hold. A bot in a player guild is persistent: it is never recycled or renamed. Out of the guild it is disposable again.", 25)]
        public static int GUILD_CAP;
    }

    /// <summary>A bot a player recruited is persistent while it stays in that guild (owner 2026-12-23); no extra state, the guild record is the flag.</summary>
    public static class BotRecruits
    {
        /// <summary>Whether a bot is in a player guild: never recycled. </summary>
        public static bool IsPersistent(long botId) => AutonomousBotGuilds.IsRecruited(botId);

        /// <summary>Whether the guild already holds as many bots as it may. Pure.</summary>
        public static bool GuildFull(int botsInGuild, int cap) => cap > 0 && botsInGuild >= cap;
    }
}
