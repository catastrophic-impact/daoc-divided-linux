using System;

namespace DOL.GS.Commands
{
    // /bots order is the full command. /order is a short form for action bar macros.
    [CmdAttribute("&order", ePrivLevel.Player, "Temporary orders for your companions",
        "/order attack|assist|hold|regroup|cc|rez|cancel|camp|follow")]
    public sealed class GroupOrderCommand : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            if (client?.Player is not GamePlayer player) return;
            Run(player, args.Length > 1 ? string.Join(" ", args, 1, args.Length - 1) : null,
                line => DisplayMessage(client, line));
        }

        internal static string Status(GamePlayer player) =>
            $"Temporary companion order: {PlayerGroupOrders.Word(PlayerGroupOrders.Current(player))}." +
            (PartyCamp.Camped(player) ? " Camp is active. Use /bots camp off to end it." : "");

        internal static void Run(GamePlayer player, string words, Action<string> reply)
        {
            if (string.IsNullOrWhiteSpace(words) || words.Equals("help", StringComparison.OrdinalIgnoreCase))
            {
                reply(Status(player));
                reply("Use /bots order or /order. Your passive companions and those told to stay keep their orders.");
                foreach (var (word, description) in PlayerGroupOrders.Help)
                    reply($"/order {word} - {description}");
                reply("/order camp - gather around this spot. /order follow ends camp and keeps individual stays.");
                reply("/order cancel - clear the fight order. /bots follow calls all your bots back.");
                return;
            }

            string call = PlayerGroupOrders.Normalize(words);
            if (call is "camp off" or "follow")
            {
                reply(PartyCamp.Follow(player, "command"));
                return;
            }
            if (call == "camp")
            {
                if (IsSpammingCommand(player, "order", 250)) return;
                string result = PartyCamp.Make(player, "command", out bool set);
                if (set)
                {
                    PlayerLedPullCoordinator.CancelPendingFor(player);
                    if (PlayerBotHunt.Stop(player)) result += " Hunting stopped.";
                    if (PlayerCompanionGrind.IsActive(player))
                    {
                        PlayerCompanionGrind.Stop(player, "made camp", false);
                        result += " Grinding stopped.";
                    }
                }
                reply(result);
                return;
            }
            if (words.Equals("cancel", StringComparison.OrdinalIgnoreCase))
            {
                PlayerGroupOrders.Cancel(player, "command");
                reply("Temporary order cleared. Your companions use their saved preferences.");
                return;
            }

            GroupOrder order = PlayerGroupOrders.Parse(words);
            if (order == GroupOrder.None)
            {
                reply("Unknown companion order. Type /bots order for the list.");
                return;
            }
            if (!IsSpammingCommand(player, "order", 250))
                reply(PlayerGroupOrders.Give(player, order, "command", out _));
        }
    }
}
