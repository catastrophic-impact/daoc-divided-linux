using System;
using System.IO;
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

        // Testing only: while the file logs/bot-ground-trace.on exists, every position packet sent for a bot is appended to
        // logs/bot-ground-trace.csv with the numbers behind it (a file switch: no setting, no restart, no log level to get wrong).
        private const string SwitchFile = "logs/bot-ground-trace.on", OutFile = "logs/bot-ground-trace.csv";
        private static long _checkedAt;
        private static bool _on;
        private static readonly object FileLock = new();

        public static void Trace(GameBot bot, float packetZ, float sentZ, bool moving, float speed, ushort session)
        {
            long now = Environment.TickCount64;
            if (now - _checkedAt > 1000)
            {
                _checkedAt = now;
                _on = File.Exists(SwitchFile);
            }
            if (!_on)
                return;
            var m = bot.movementComponent;
            string line = string.Join(",", DateTime.UtcNow.ToString("HH:mm:ss.fff"), session, bot.Name, bot.GetType().Name,
                packetZ.ToString("F1"), sentZ.ToString("F1"), bot.Z, bot.X, bot.Y,
                moving ? 1 : 0, speed.ToString("F0"), bot.IsMoving ? 1 : 0, m.IsAtDestination ? 1 : 0,
                m.Destination.Z.ToString("F1"), bot.FollowTarget?.Name ?? "", bot.Brain?.GetType().Name ?? "", bot.IsAttacking ? 1 : 0,
                bot.InCombat ? 1 : 0, bot.IsStealthed ? 1 : 0);
            lock (FileLock)
                File.AppendAllText(OutFile, line + Environment.NewLine);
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

        /// <summary>
        /// The position a bot's player packet carries. A moving bot's packet position is the server's "slightly ahead" estimate
        /// (NpcMovementComponent.PrepareValuesForClient), extrapolated in 3D from the destination. A bot with a destination at
        /// almost the same X/Y but another height (a follower whose leader stands lower or higher on a hill) has no horizontal
        /// speed, yet the estimate throws its Z far past the real one, and the bot alternates between standing and "moving"
        /// every tick: the client sees it jump (measured 2026-11-13: 2201 and 2229, 28 units apart, on a hill; flat ground
        /// has no height difference to extrapolate). A bot that reports no horizontal speed is standing: use its real position.
        /// </summary>
        public static (float X, float Y, float Z) PositionForPacket((float X, float Y, float Z) estimate, (float X, float Y, float Z) real, float horizontalSpeed)
            => horizontalSpeed > 0.5f ? estimate : real;
    }
}
