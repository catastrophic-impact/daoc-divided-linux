using DOL.GS.ServerProperties;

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
