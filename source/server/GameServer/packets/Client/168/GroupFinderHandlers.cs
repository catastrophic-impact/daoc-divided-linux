using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using DOL.Logging;

namespace DOL.GS.PacketHandler.Client.v168
{
    /// <summary>
    /// The settings of the client's group finder window, kept per character as a custom param.
    /// Four bytes: 1 if a role is ticked (0/1), "queue for PvE group" (0/1), the ticked roles as a bit mask, and 0.
    /// daoc-divided-linux: the boxes and which of them a class may tick come from our client patch
    /// (tools/cgf-patch/cgf_patch.py).
    /// </summary>
    public static class GroupFinderSettings
    {
        public const int Length = 4;
        // Not the stock "GroupFinderSettings": that stored two role numbers where the mask is now.
        public const string KeyName = "GroupFinderRoles";

        public const byte Tank = 1, Healer = 2, Buffer = 4, Speed = 8, CrowdControl = 16, Damage = 32;
        private const byte AllRoles = Tank | Healer | Buffer | Speed | CrowdControl | Damage;

        public static bool IsValid(byte[] settings)
        {
            return settings != null && settings.Length == Length && settings[0] <= 1 && settings[1] <= 1 &&
                (settings[2] & ~AllRoles) == 0 && settings[3] == 0;
        }

        public static byte[] Load(GamePlayer player)
        {
            return WindowSettingsParam.Load(player, KeyName, Length, IsValid);
        }

        public static void Save(GamePlayer player, byte[] settings)
        {
            WindowSettingsParam.Save(player, KeyName, settings);
        }
    }

    // daoc-divided-linux: our client patch's Search and Stop buttons send the settings with the queue byte 1 and 0, and the
    // window shows whatever status text follows the settings in the reply.
    public static class GroupFinderSearch
    {
        private const byte StatusMarker = 0xC6;

        // Searching is not saved: a new login is a new GamePlayer and starts stopped.
        private static readonly ConditionalWeakTable<GamePlayer, object> Searching = new();

        public static bool IsSearching(GamePlayer player) => Searching.TryGetValue(player, out _);

        /// <summary>True while this is still the same search (no Stop since).</summary>
        public static bool IsCurrent(GamePlayer player, object search) =>
            Searching.TryGetValue(player, out object now) && ReferenceEquals(now, search);

        public static void Set(GamePlayer player, bool search)
        {
            if (!search || !CanSearch(player))
                Searching.Remove(player);
            else if (!IsSearching(player))
            {
                object started = new();
                Searching.AddOrUpdate(player, started);
                AutonomousLivingServer.StartGroupFinder(player, started);
            }
        }

        private static bool CanSearch(GamePlayer player) =>
            player.Group == null || (player.Group.Leader == player && player.Group.MemberCount < ServerProperties.Properties.GROUP_MAX_MEMBER);

        public static string Status(bool searching, bool inGroup, bool leader, int members, int max)
        {
            if (inGroup && !leader)
                return "Only the group leader can search";
            if (inGroup && members >= max)
                return "Your group is full";
            if (!searching)
                return "Not searching";
            return inGroup ? $"Searching for members ({members}/{max})" : "Searching for a group";
        }

        /// <summary>The settings, a marker, then the status and one line per bot row, each ended by a NUL.</summary>
        public static byte[] Reply(byte[] settings, string status, IReadOnlyList<string> rows)
        {
            var text = new StringBuilder(status).Append('\0');
            for (int row = 0; row < GroupFinderBots.Rows; row++)
                text.Append(row < rows.Count ? rows[row] : "").Append('\0');
            byte[] reply = new byte[settings.Length + 1 + text.Length];
            settings.CopyTo(reply, 0);
            reply[settings.Length] = StatusMarker;
            Encoding.ASCII.GetBytes(text.ToString(), 0, text.Length, reply, settings.Length + 1);
            return reply;
        }

        // Only for a player whose client has just asked for or saved the settings: its window exists.
        public static void Send(GamePlayer player)
        {
            byte[] settings = GroupFinderSettings.Load(player);
            if (!CanSearch(player))
                Searching.Remove(player); // full, or no longer the leader
            bool searching = IsSearching(player);
            settings[1] = searching ? (byte) 1 : (byte) 0;
            Group group = player.Group;
            string status = Status(searching, group != null, group?.Leader == player, group?.MemberCount ?? 1,
                ServerProperties.Properties.GROUP_MAX_MEMBER);
            player.Out.SendGroupFinderSettings(Reply(settings, status, GroupFinderBots.Lines(player)));
        }
    }

    // Sent when the player presses Search or Stop in the group finder window (the /cgf command).
    [PacketHandlerAttribute(PacketHandlerType.TCP, eClientPackets.GroupFinderSave, "Save group finder settings", eClientStatus.PlayerInGame)]
    public class GroupFinderSaveHandler : PacketHandler
    {
        private static readonly Logger Log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        protected override void HandlePacketInternal(GameClient client, GSPacketIn packet)
        {
            byte[] settings = new byte[GroupFinderSettings.Length];

            bool whole = packet.Read(settings, 0, settings.Length) == settings.Length;
            // daoc-divided-linux: a CHANGE button of the window's bot list
            if (whole && GroupFinderBots.RowOf(settings[1]) is { } row)
            {
                GroupFinderBots.Change(client.Player, row);
                GroupFinderSearch.Send(client.Player);
                return;
            }

            if (!whole || !GroupFinderSettings.IsValid(settings))
            {
                if (Log.IsWarnEnabled)
                    Log.Warn($"Invalid group finder settings (player={client.Player.Name}, settings={Convert.ToHexString(settings)})");

                return;
            }

            GroupFinderSettings.Save(client.Player, settings);
            GroupFinderSearch.Set(client.Player, settings[1] == 1);
            GroupFinderSearch.Send(client.Player);
        }
    }

    // Sent when the group finder window opens. The byte is not meaningful. The client shows the window only
    // after this reply.
    [PacketHandlerAttribute(PacketHandlerType.TCP, eClientPackets.GroupFinderRequest, "Request group finder settings", eClientStatus.PlayerInGame)]
    public class GroupFinderRequestHandler : PacketHandler
    {
        protected override void HandlePacketInternal(GameClient client, GSPacketIn packet)
        {
            GroupFinderSearch.Send(client.Player);
        }
    }
}
