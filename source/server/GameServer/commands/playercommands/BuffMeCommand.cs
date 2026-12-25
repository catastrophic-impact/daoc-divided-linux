using System;

namespace DOL.GS.Commands
{
    /// <summary>DR-577: free full buffs from the realm's own buff lines (BuffMe).</summary>
    [CmdAttribute("&buffme", ePrivLevel.Player, "Gives you a full set of your realm's buffs (group: your companions and pets too)",
        "/buffme", "/buffme group")]
    public sealed class BuffMeCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            GamePlayer player = client?.Player;
            if (player == null || IsSpammingCommand(player, "buffme"))
                return;
            if (!BuffMe.BUFFME_ENABLED) // daoc-divided-linux
            {
                DisplayMessage(client, "/buffme is turned off on this server.");
                return;
            }
            bool group = args.Length > 1 && args[1].Equals("group", StringComparison.OrdinalIgnoreCase);
            if (args.Length > 1 && !group)
            {
                DisplaySyntax(client);
                return;
            }
            if (!player.IsAlive)
            {
                DisplayMessage(client, "You cannot be buffed while dead.");
                return;
            }
            int landed = BuffMe.Apply(player, group, out var names);
            if (names.Count == 0)
            {
                DisplayMessage(client, "No buffs were found for your realm.");
                return;
            }
            DisplayMessage(client, $"You are buffed for {BuffMe.DurationMinutes} minutes: {string.Join(", ", names)}." +
                (group ? $" ({landed} buffs landed on you, your pets and your companions.)" : string.Empty));
        }
    }
}
