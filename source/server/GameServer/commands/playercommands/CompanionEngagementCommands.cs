using System.Linq;
using DOL.AI.Brain;

namespace DOL.GS.Commands
{
    [CmdAttribute("&defensive", ePrivLevel.Player, "Companions wait for enemies to approach you", "/defensive")]
    public class CompanionDefensiveCommand : AbstractCommandHandler, ICommandHandler
    {
        /// <summary>The group-wide commands apply to every companion: per-companion /bots stance orders are dropped.</summary>
        internal static void ClearOwnStances(GamePlayer player)
        {
            if (player?.Group == null)
                return;
            foreach (GameBot bot in player.Group.GetMembersInTheGroup().OfType<GameBot>())
                CompanionOrders.SetStance(player, bot.Name, null);
        }

        public void OnCommand(GameClient client, string[] args)
        {
            CompanionEngagementMode.Set(client.Player, true);
            ClearOwnStances(client.Player);
            if (client.Player.Group != null)
                foreach (GameBot bot in client.Player.Group.GetMembersInTheGroup().OfType<GameBot>())
                    if (CompanionEngagementMode.DefensiveLeader(bot) == client.Player && bot.Brain is BotBrain brain)
                        brain.EnforceCompanionEngagementRange();
            DisplayMessage(client, "Companions: DEFENSIVE. Pull enemies within 350 units of you; companions and their pets will engage nearby threats. Use /aggressive to restore normal assisting.");
        }
    }
    [CmdAttribute("&aggressive", ePrivLevel.Player, "Restore normal companion assisting (default)", "/aggressive")]
    public class CompanionAggressiveCommand : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            CompanionEngagementMode.Set(client.Player, false);
            CompanionDefensiveCommand.ClearOwnStances(client.Player);
            DisplayMessage(client, "Companions: AGGRESSIVE (default). They assist your attacks normally again.");
        }
    }
}
