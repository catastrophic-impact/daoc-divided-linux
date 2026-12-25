using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading;
using DOL.Events;
using DOL.GS.ServerProperties;
using DOL.Logging;

namespace DOL.GS
{
    /// <summary>Settings for the guild chat of sleeping bots.</summary>
    public static class BotSleepGuildChatProperties
    {
        [ServerProperty("bots", "bot_sleep_guild_chat_enabled", "A guild whose bot members are all logged out by level-of-detail still talks now and then in guild chat while a real member is listening: one sleeping member says a short line that matches its saved record (needs bot_lod_enabled). A sleeping member also answers a player who types in guild chat. No recruiting; that needs the bot in the world.", true)]
        public static bool ENABLED;

        [ServerProperty("bots", "bot_sleep_guild_chat_seconds", "Seconds between guild chat lines of sleeping bots, for each guild.", 300)]
        public static int INTERVAL_SECONDS;
    }

    /// <summary>
    /// Guild chat for sleeping bots: the server speaks from a sleeping member's saved record when the guild has a listener and no bot of it is in the world
    /// (a guild with an awake bot already talks through AutonomousBotGuildSocial). Nothing is logged in.
    /// </summary>
    public static class BotSleepGuildChat
    {
        private static Logger _log;
        private static Logger Log => _log ??= LoggerManager.Create(typeof(BotSleepGuildChat));
        private static Timer _timer;
        private static readonly ConcurrentDictionary<string, long> Last = new();

        public static void EnsureStarted()
        {
            if (_timer == null)
                lock (Last)
                    _timer ??= new Timer(Tick, null, 30_000, 10_000);
        }

        [GameServerStoppedEvent]
        public static void OnServerStopped(DOLEvent e, object sender, EventArgs args)
        {
            _timer?.Dispose();
            _timer = null;
            Last.Clear();
        }

        /// <summary>A short guild line that matches the saved bot. Pure: <paramref name="roll"/> in [0,1) picks the wording.</summary>
        public static string Line(string kind, int level, string className, string zone, double roll)
        {
            string cls = (className ?? string.Empty).ToLowerInvariant();
            string where = string.IsNullOrWhiteSpace(zone) ? string.Empty : " in " + zone;
            string[] options = kind is "RvR" or "Battleground"
                ? ["anyone up for rvr?", $"{level} {cls} heading to the frontier, join me?", "rvr tonight?"]
                : kind == "GroupPve"
                    ? [$"{level} {cls} looking for a group{where}", "anyone up for a group?", $"lf group, {cls} {level}"]
                    : [$"just grinding{where}", $"{level} {cls}{where}, anyone around?", "hey guild, anyone around?"];
            return options[Math.Min(options.Length - 1, (int)(Math.Clamp(roll, 0, 0.9999) * options.Length))];
        }

        /// <summary>A sleeping member's answer to a player's guild line. Pure: <paramref name="roll"/> in [0,1) picks the wording.</summary>
        public static string Reply(string message, int level, string className, string zone, double roll)
        {
            string cls = (className ?? string.Empty).ToLowerInvariant();
            string where = string.IsNullOrWhiteSpace(zone) ? "out in the field" : "in " + zone;
            string[] words = AutonomousChatIntentModel.Words(message ?? string.Empty);
            eAutonomousChatIntent intent = AutonomousChatIntentModel.Predict(message);
            string[] options = intent switch
            {
                eAutonomousChatIntent.Greeting => ["hey", "hi there", "hey, hows it going", "o/"],
                eAutonomousChatIntent.Thanks => ["np", "anytime", "sure thing"],
                eAutonomousChatIntent.Farewell => ["cya", "night", "take care"],
                _ when words.Contains("where") => [where, $"im {where}"],
                _ when words.Contains("level") || words.Contains("lvl") => [$"{level} {cls}", $"{level} here"],
                _ => ["yeah", "not sure tbh", "could be", "heh", "sounds good", $"busy {where}, ask me in a bit"],
            };
            return options[Math.Min(options.Length - 1, (int)(Math.Clamp(roll, 0, 0.9999) * options.Length))];
        }

        private static readonly ConcurrentDictionary<string, long> LastAnswer = new();

        /// <summary>A player spoke in guild chat and no bot of the guild is in the world: a sleeping member answers, the named one if any.</summary>
        public static void OnPlayerGuildChat(GamePlayer player, string message)
        {
            Guild guild = player?.Guild;
            if (!BotSleepGuildChatProperties.ENABLED || !BotLod.Enabled || guild == null || string.IsNullOrWhiteSpace(message) ||
                guild.GetOnlineBotMembers().Length > 0 || AutonomousChatScreen.IsSpam(message))
                return;
            long now = Environment.TickCount64;
            if (LastAnswer.TryGetValue(guild.GuildID, out long last) && now - last < 10_000)
                return;
            var members = AutonomousBotGuilds.MembersOf(guild).ToHashSet();
            var sleeping = BotLod.Sleeping(0)
                .Where(r => members.Contains(r.BotId) && r.IsAlive && !(BotSim.TryGetState(r.BotId, out BotSim.State s) && s.Dead))
                .OrderBy(_ => Random.Shared.Next()).ToList();
            OfflineWorldBotRecord speaker = sleeping.FirstOrDefault(r => AutonomousBotChatCoordinator.ContainsMention(message, r.Name)) ??
                                            sleeping.FirstOrDefault();
            if (speaker == null)
                return;
            LastAnswer[guild.GuildID] = now;
            string text = Reply(message, speaker.Level, speaker.ClassName, speaker.ZoneName,
                Random.Shared.NextDouble());
            _ = System.Threading.Tasks.Task.Delay(Random.Shared.Next(2_000, 5_000)).ContinueWith(_ =>
            {
                try
                {
                    AutonomousBotGuildSocial.SendGuildLine(guild, speaker.Name, text);
                    Log.Info($"LOD_guild_reply bot={speaker.BotId} guild=\"{guild.Name}\" \"{text}\"");
                }
                catch (Exception exception)
                {
                    Log.Warn("Sleeping bot guild answer failed", exception);
                }
            });
        }

        private static void Tick(object unused)
        {
            try
            {
                if (!BotSleepGuildChatProperties.ENABLED || !BotLod.Enabled)
                    return;
                long now = Environment.TickCount64;
                long gap = Math.Max(30, BotSleepGuildChatProperties.INTERVAL_SECONDS) * 1000L;
                foreach (Guild guild in ClientService.Instance.GetPlayers()
                    .Where(p => p.ObjectState == GameObject.eObjectState.Active && p.Guild != null && !p.Guild.IsStartingGuild)
                    .Select(p => p.Guild).Distinct())
                {
                    if (!AutonomousBotGuildSocial.HasListener(guild) || guild.GetOnlineBotMembers().Length > 0)
                        continue;
                    if (Last.TryGetValue(guild.GuildID, out long last) && now - last < gap + Random.Shared.Next(0, (int)(gap / 2)))
                        continue;
                    Last[guild.GuildID] = now;
                    var members = AutonomousBotGuilds.MembersOf(guild).ToHashSet();
                    if (members.Count == 0)
                        continue;
                    OfflineWorldBotRecord speaker = BotLod.Sleeping(0)
                        .Where(r => members.Contains(r.BotId) && r.IsAlive && !(BotSim.TryGetState(r.BotId, out BotSim.State s) && s.Dead))
                        .OrderBy(_ => Random.Shared.Next()).FirstOrDefault();
                    if (speaker == null)
                        continue;
                    string text = Line(speaker.ObjectiveKind, speaker.Level, speaker.ClassName, speaker.ZoneName, Random.Shared.NextDouble());
                    AutonomousBotGuildSocial.SendGuildLine(guild, speaker.Name, text);
                    Log.Info($"LOD_guild_chat bot={speaker.BotId} guild=\"{guild.Name}\" \"{text}\"");
                }
            }
            catch (Exception exception)
            {
                Log.Warn("Sleeping bot guild chat failed", exception);
            }
        }
    }
}
