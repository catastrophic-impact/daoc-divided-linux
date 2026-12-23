using System;
using System.Linq;
using System.Threading;
using DOL.Events;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using DOL.Logging;

namespace DOL.GS
{
    /// <summary>Settings for the group invites of sleeping bots.</summary>
    public static class BotSleepInviteProperties
    {
        [ServerProperty("bots", "bot_sleep_invite_enabled", "A bot that is logged out by level-of-detail can invite a player to a group (needs bot_lod_enabled and bot_group_invite_player): the player gets a tell and a yes/no box; on yes the bot logs in beside them and joins. Uses the same pacing and noes as the invites of bot-led groups.", true)]
        public static bool ENABLED;

        [ServerProperty("bots", "bot_sleep_invite_range", "How far (units, same region) a sleeping bot may be from the player to send the invite.", 8000)]
        public static int RANGE;
    }

    /// <summary>
    /// Sleeping bots start interactions (owner NEXT 1, 2026-12-22): the server picks a sleeping bot from its saved record that fits the player and
    /// sends the player's invite box in its name. Nothing is logged in until the player says yes.
    /// </summary>
    public static class BotSleepInvite
    {
        private static Logger _log;
        private static Logger Log => _log ??= LoggerManager.Create(typeof(BotSleepInvite));
        private static Timer _timer;

        public static void EnsureStarted()
        {
            if (_timer == null)
                lock (Log)
                    _timer ??= new Timer(Tick, null, 25_000, 5_000);
        }

        [GameServerStoppedEvent]
        public static void OnServerStopped(DOLEvent e, object sender, EventArgs args)
        {
            _timer?.Dispose();
            _timer = null;
        }

        /// <summary>Whether a saved bot fits an invite to this player: level close, near, and the same kind of place (frontier bots for a player in a frontier, the rest for a player outside). Pure.</summary>
        public static bool Fits(string kind, int botLevel, int playerLevel, double distance, int range, bool playerInFrontier)
        {
            bool rvr = kind is "RvR" or "Battleground";
            if (rvr != playerInFrontier || distance > range)
                return false;
            return botLevel >= playerLevel - 4 && botLevel <= playerLevel + 6;
        }

        /// <summary>The tell that comes before the box. Pure: <paramref name="roll"/> in [0,1) picks the wording.</summary>
        public static string Tell(string kind, int level, string className, double roll)
        {
            string cls = (className ?? string.Empty).ToLowerInvariant();
            string[] options = kind is "RvR" or "Battleground"
                ? [$"{level} {cls} here, want to run with me?", $"lf 1 more for rvr, {cls}, want in?", $"{cls} {level}, group up?"]
                : [$"{level} {cls} here, want to group?", $"lf 1 more, {cls} {level}, want in?", $"{cls} {level} looking for a group, want to join?"];
            return options[Math.Min(options.Length - 1, (int)(Math.Clamp(roll, 0, 0.9999) * options.Length))];
        }

        private static void Tick(object unused)
        {
            try
            {
                if (!BotSleepInviteProperties.ENABLED || !BotLod.Enabled || !BotLedGroups.InvitesOn)
                    return;
                long now = GameLoop.GameLoopTime;
                foreach (GamePlayer player in ClientService.Instance.GetPlayers())
                {
                    if (player?.Client == null || player.ObjectState != GameObject.eObjectState.Active || player.CurrentRegion == null || player.Client.Account?.PrivLevel > 1)
                        continue;
                    BotLedGroups.InviteMemory memory = BotLedGroups.MemoryOf(player, now);
                    if (BotLedGroups.StateBlocks(BotLedGroups.StateOf(player)) != null ||
                        BotLedGroups.CadenceBlocks(memory, now, BotLedGroups.InvitesOn, AutonomousLivingServer.SinceLastBotTell(player, now)) != null)
                        continue;
                    bool frontier = player.CurrentZone?.IsRvR == true || player.CurrentRegion?.IsRvR == true;
                    OfflineWorldBotRecord record = BotLod.Sleeping((int)player.Realm)
                        .Where(r => r.IsAlive && r.RegionId == player.CurrentRegionID && !memory.LeaderDeclined(r.BotId, now) &&
                                    !(BotSim.TryGetState(r.BotId, out BotSim.State s) && s.Dead) &&
                                    Fits(r.ObjectiveKind, r.Level, player.Level, Distance(player, r), BotSleepInviteProperties.RANGE, frontier))
                        .OrderBy(_ => Random.Shared.Next()).FirstOrDefault();
                    if (record == null)
                        continue;
                    memory.Pending = true;
                    memory.PendingLeaderId = record.BotId;
                    memory.LastUnaskedAt = now;
                    AutonomousLivingServer.CountInviteAsTell(player, now);
                    string tell = Tell(record.ObjectiveKind, record.Level, record.ClassName, Random.Shared.NextDouble());
                    Log.Info($"LOD_sleep_invite sent bot={record.BotId} player=\"{player.Name}\" \"{tell}\"");
                    Send(player, record, tell);
                }
            }
            catch (Exception exception)
            {
                Log.Warn("Sleeping bot invite failed", exception);
            }
        }

        private static double Distance(GamePlayer player, OfflineWorldBotRecord record)
        {
            double dx = player.X - record.X, dy = player.Y - record.Y;
            return Math.Sqrt(dx * dx + dy * dy);
        }

        private static void Send(GamePlayer player, OfflineWorldBotRecord record, string tell)
        {
            long botId = record.BotId;
            string name = record.Name;
            string description = $"{name}, a level {record.Level} {record.ClassName},";
            var tellTimer = new Timer(_ => ClientService.Instance.Post(static state =>
            {
                if (state.Player.Client != null)
                    ChatUtil.SendSendMessage(state.Player.Client, "Social.ReceiveMessage.Private.Sends", state.Name, state.Tell);
            }, (Player: player, Name: name, Tell: tell)), null, 1_500 + Random.Shared.Next(2_500), Timeout.Infinite);
            var boxTimer = new Timer(_ => ClientService.Instance.Post(static state => ShowBox(state.Player, state.BotId, state.Description), (Player: player, BotId: botId, Description: description)),
                null, 4_000 + Random.Shared.Next(2_500), Timeout.Infinite);
            GC.KeepAlive(tellTimer); GC.KeepAlive(boxTimer);
        }

        private static void ShowBox(GamePlayer player, long botId, string description)
        {
            long now = GameLoop.GameLoopTime;
            BotLedGroups.InviteMemory memory = BotLedGroups.MemoryOf(player, now);
            string blocked = player?.Out == null ? "offline" : BotLedGroups.StateBlocks(BotLedGroups.StateOf(player));
            OfflineWorldBotRecord record = BotLod.Sleeping((int)player.Realm).FirstOrDefault(r => r.BotId == botId);
            if (blocked == null && (record == null || !record.IsAlive))
                blocked = "bot_gone";
            if (blocked != null)
            {
                memory.Pending = false;
                Log.Info($"LOD_sleep_invite not_sent bot={botId} reason={blocked}");
                return;
            }
            player.Out.SendCustomDialog($"{description} has invited you to join a group. Do you wish to join?", (answering, response) =>
            {
                long at = GameLoop.GameLoopTime;
                BotLedGroups.InviteMemory answer = BotLedGroups.MemoryOf(answering, at);
                answer.Pending = false;
                if (response != 0x01)
                {
                    answer.Declined(botId, at);
                    Log.Info($"LOD_sleep_invite declined bot={botId} player=\"{answering.Name}\"");
                    return;
                }
                OfflineWorldBotRecord still = BotLod.Sleeping((int)answering.Realm).FirstOrDefault(r => r.BotId == botId);
                string why = BotLedGroups.StateBlocks(BotLedGroups.StateOf(answering) with { DialogOpen = false });
                if (why == null && still != null && still.IsAlive && BotLod.WakeBeside(answering, still))
                {
                    Log.Info($"LOD_sleep_invite accepted bot={botId} player=\"{answering.Name}\"");
                    return;
                }
                Log.Info($"LOD_sleep_invite not_joined bot={botId} reason={why ?? (still == null ? "awake_or_gone" : "wake_failed")}");
                ChatUtil.SendSystemMessage(answering, "They are no longer available.");
            });
        }
    }
}
