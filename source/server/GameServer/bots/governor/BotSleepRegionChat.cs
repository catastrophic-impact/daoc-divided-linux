using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading;
using DOL.Events;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using DOL.Language;
using DOL.Logging;

namespace DOL.GS
{
    /// <summary>Settings for the region chat of sleeping bots.</summary>
    public static class BotSleepChatProperties
    {
        [ServerProperty("bots", "bot_sleep_region_chat_enabled", "Bots that are logged out by level-of-detail speak in /region chat now and then, for the players of the region they are in (needs bot_lod_enabled): a line that matches the saved bot (level, class, zone, task), such as a looking-for-group call. A player can then /invite or /send the bot.", true)]
        public static bool ENABLED;

        [ServerProperty("bots", "bot_sleep_region_chat_seconds", "Seconds between region chat lines of sleeping bots, for each region and realm that has a player in it.", 150)]
        public static int INTERVAL_SECONDS;
    }

    /// <summary>
    /// The server speaks in /region for sleeping bots (owner 2026-12-22): for each region and realm with a player in it, one sleeping bot of
    /// that realm saved in the region says a line from its record every few minutes. Nothing is placed or logged in.
    /// </summary>
    public static class BotSleepRegionChat
    {
        private static Logger _log;
        private static Logger Log => _log ??= LoggerManager.Create(typeof(BotSleepRegionChat));
        private static Timer _timer;
        private static readonly ConcurrentDictionary<(ushort Region, int Realm), long> Last = new();

        public static void EnsureStarted()
        {
            if (_timer == null)
                lock (Last)
                    _timer ??= new Timer(Tick, null, 20_000, 10_000);
        }

        [GameServerStoppedEvent]
        public static void OnServerStopped(DOLEvent e, object sender, EventArgs args)
        {
            _timer?.Dispose();
            _timer = null;
            Last.Clear();
        }

        /// <summary>A looking-for-group or frontier line that matches the saved bot. Pure: <paramref name="roll"/> in [0,1) picks the wording.</summary>
        public static string Line(string kind, int level, string className, string zone, double roll)
        {
            string cls = (className ?? string.Empty).ToLowerInvariant();
            string where = string.IsNullOrWhiteSpace(zone) ? string.Empty : " in " + zone;
            string[] options = kind is "RvR" or "Battleground"
                ? [$"{level} {cls} looking for rvr group", $"lf rvr, {level} {cls}", $"{cls} {level} heading to the frontier, anyone?"]
                : kind == "GroupPve"
                    ? [$"lfg {level} {cls}{where}", $"{level} {cls} looking for a group{where}", $"lf group, {cls} {level}"]
                    : [$"lfg {level} {cls}{where}", $"{cls} {level}{where}, lfg", $"any group for a {level} {cls}?"];
            return options[Math.Min(options.Length - 1, (int)(Math.Clamp(roll, 0, 0.9999) * options.Length))];
        }

        /// <summary>A sleeping bot of the player's region answers a greeting in /region, a few seconds later.</summary>
        public static void Greet(GamePlayer player)
        {
            if (!BotSleepChatProperties.ENABLED || !BotLod.Enabled || player?.CurrentRegion == null)
                return;
            OfflineWorldBotRecord speaker = BotLod.Sleeping((int)player.Realm)
                .Where(r => player.CurrentZone?.IsOF != true || BotSimFrontier.InOldFrontier(r.RegionId, r.X, r.Y))
                .Where(r => r.IsAlive && r.RegionId == player.CurrentRegionID && !(BotSim.TryGetState(r.BotId, out BotSim.State s) && s.Dead))
                .OrderBy(_ => Random.Shared.Next()).FirstOrDefault();
            if (speaker == null)
                return;
            string[] hellos = ["hey {0}", "hi {0}", "heya", "hello :)", "o/", "hey there"];
            string text = string.Format(hellos[Random.Shared.Next(hellos.Length)], player.Name);
            _ = new ECSGameTimer(player, _ =>
            {
                AutonomousBotChatCoordinator.SendRegion(player.CurrentRegion, player.Realm, speaker.Name, text);
                return 0;
            }, 3_000 + Random.Shared.Next(4_000));
        }

        private static void Tick(object unused)
        {
            try
            {
                if (!BotSleepChatProperties.ENABLED || !BotLod.Enabled)
                    return;
                long now = Environment.TickCount64;
                long gap = Math.Max(20, BotSleepChatProperties.INTERVAL_SECONDS) * 1000L;
                foreach (var group in ClientService.Instance.GetPlayers()
                    .Where(p => p.ObjectState == GameObject.eObjectState.Active && p.Client?.Account?.PrivLevel <= 1)
                    .GroupBy(p => (Region: p.CurrentRegionID, Realm: (int)p.Realm, Frontier: p.CurrentZone?.IsOF == true)))
                {
                    if (Last.TryGetValue((group.Key.Region, group.Key.Realm), out long last) && now - last < gap + Random.Shared.Next(0, (int)(gap / 2)))
                        continue;
                    OfflineWorldBotRecord speaker = BotLod.Sleeping(group.Key.Realm)
                        .Where(r => !group.Key.Frontier || BotSimFrontier.InOldFrontier(r.RegionId, r.X, r.Y)) // daoc-divided-linux: no levelling chat out there
                        .Where(r => r.IsAlive && r.RegionId == group.Key.Region && !(BotSim.TryGetState(r.BotId, out BotSim.State s) && s.Dead))
                        .OrderBy(_ => Random.Shared.Next()).FirstOrDefault();
                    Last[(group.Key.Region, group.Key.Realm)] = now;
                    if (speaker == null)
                        continue;
                    string text = Line(speaker.ObjectiveKind, speaker.Level, speaker.ClassName, speaker.ZoneName, Random.Shared.NextDouble());
                    foreach (GamePlayer player in group)
                        player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client?.Account?.Language ?? "EN", "Scripts.Players.Region.Message", speaker.Name, text),
                            eChatType.CT_Broadcast, eChatLoc.CL_ChatWindow);
                    Log.Info($"LOD_region_chat bot={speaker.BotId} region={group.Key.Region} \"{text}\"");
                }
            }
            catch (Exception exception)
            {
                Log.Warn("Sleeping bot region chat failed", exception);
            }
        }
    }
}
