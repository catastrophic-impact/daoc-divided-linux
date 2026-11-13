using System.Collections.Concurrent;
using System.Reflection;
using DOL.GS.ServerProperties;
using DOL.Logging;

namespace DOL.GS
{
    /// <summary>
    /// daoc-divided-linux addition, not part of DividedRealms. Bots reach a 1.130 client as player characters
    /// (BotPlayerPresentation), and the client drops such a "player" to its own ground. A bot stands on the navmesh floor,
    /// which sits 3 to 6 units above the ground the client draws (measured 2026-11-12 in 14 zones of all three realms:
    /// median 3.2 to 6.0, a few units more on steep slopes), so on a hill a standing bot fell and was snapped back every
    /// packet ("jumping") and a running one hovered. Only the Z written into the bot's player position packet is lowered;
    /// the server's own bot position (movement, combat, pathing) is untouched.
    ///
    /// Re-applying after an upstream sync: this file is ours and never conflicts. The one hook is in
    /// PacketLib168.SendBotPlayerPosition (marked "daoc-divided-linux:"); see UPSTREAM.md.
    /// </summary>
    public static class BotClientGround
    {
        [ServerProperty("bots", "bot_client_ground_offset", "How many units lower than the server's navmesh floor a bot is drawn for 1.130 clients, so it stands on the client's ground instead of hovering and jumping. 0 = off (the bot's real Z is sent).", 4)]
        public static int OFFSET;

        [ServerProperty("bots", "bot_client_ground_trace", "Testing only: log every change of the Z, moving state and speed sent to a client for a bot (BOT_GROUND_TRACE lines in the server log).", false)]
        public static bool TRACE;

        private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);
        private static readonly ConcurrentDictionary<int, (float Sent, float Server, bool Moving, float Speed)> LastSent = new();

        /// <summary>Testing only: logs a bot's position packet when its Z, moving state or speed differs from the last one sent.</summary>
        public static void Trace(GameBot bot, float serverZ, float botZ, float sentZ, bool moving, float speed)
        {
            if (!TRACE)
                return;
            var now = (sentZ, serverZ, moving, speed);
            if (LastSent.TryGetValue(bot.ObjectID, out var last) && last == now)
                return;
            LastSent[bot.ObjectID] = now;
            log.Info($"BOT_GROUND_TRACE {bot.Name} sentZ={sentZ:F1} packetZ={serverZ:F1} botZ={botZ:F1} moving={moving} speed={speed:F0} tick={GameLoop.GameLoopTime}");
        }

        public const int MaximumOffset = 16;

        /// <summary>The Z a client is told a bot stands at. Pure.</summary>
        public static float ZForClient(float serverZ, int offset)
        {
            if (offset <= 0)
                return serverZ;
            return serverZ - (offset > MaximumOffset ? MaximumOffset : offset);
        }

        public static float ZForClient(float serverZ) => ZForClient(serverZ, OFFSET);
    }
}
