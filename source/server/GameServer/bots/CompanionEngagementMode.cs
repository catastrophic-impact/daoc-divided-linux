using System.Runtime.CompilerServices;
using DOL.AI.Brain;

namespace DOL.GS
{
    public static class CompanionEngagementMode
    {
        public const int DefensiveRadius = 350;
        private sealed class Mode { public bool Defensive; public GameLiving Pull; }
        private static readonly ConditionalWeakTable<GamePlayer, Mode> Modes = new();
        public static void Set(GamePlayer player, bool defensive)
        {
            PlayerGroupOrders.Cancel(player);
            Mode mode = Modes.GetOrCreateValue(player);
            mode.Defensive = defensive;
            mode.Pull = null;
            CompanionPvpEngagement.Reset(player);
        }
        /// <summary>Whether the player's group-wide setting is /defensive.</summary>
        public static bool LeaderDefensive(GamePlayer leader) =>
            leader != null && Modes.TryGetValue(leader, out Mode mode) && mode.Defensive;

        /// <summary>
        /// The stance a companion (or its pet) acts on, with its leader; Aggressive and a null leader for anything that is
        /// not a player's companion (human pets, autonomous bots).
        /// </summary>
        public static CompanionStance StanceOf(GameLiving actor, out GamePlayer leader)
        {
            GameBot bot = CompanionOrders.CompanionOf(actor, out leader);
            if (bot == null)
                return CompanionStance.Aggressive;
            return CompanionOrders.Effective(CompanionOrders.OwnStance(leader, bot.Name), LeaderDefensive(leader));
        }

        /// <summary>The leader of a companion (or its pet) that is held back by a defensive or passive stance, else null.</summary>
        public static GamePlayer DefensiveLeader(GameLiving actor)
        {
            CompanionStance stance = StanceOf(actor, out GamePlayer leader);
            return stance == CompanionStance.Aggressive ? null : leader;
        }

        public static bool Allows(GameLiving actor, GameLiving target)
        {
            if (PlayerRunOrder.Running(actor, out _) != null || PlayerLedPullCoordinator.Holds(actor, target)) return false;
            CompanionStance stance = StanceOf(actor, out GamePlayer leader);
            if (leader != null)
            {
                if (!PlayerGroupOrders.MayFight(actor, target) || !PartyCamp.MayFight(actor, target)) return false;
                if (stance != CompanionStance.Passive && PlayerGroupOrders.LetsThrough(actor, target)) return true;
            }
            return Allows(stance, leader, actor, target);
        }

        private static bool Allows(CompanionStance stance, GamePlayer leader, GameLiving actor, GameLiving target) =>
            stance switch
            {
                CompanionStance.Passive => false,
                CompanionStance.Defensive => target != null && target.CurrentRegionID == leader.CurrentRegionID &&
                    (leader.IsWithinRadius(target, DefensiveRadius) || CompanionPvpEngagement.Defending(actor, target) ||
                     CompanionPvpEngagement.FrontierRoamerInRange(leader, target, true)),
                _ => true,
            };
        public static void RememberPull(GamePlayer player, GameLiving target)
        {
            if (player != null && Modes.TryGetValue(player, out Mode mode) && mode.Defensive) mode.Pull = target;
        }
        public static GameLiving NearbyPull(GameBot bot)
        {
            GamePlayer player = DefensiveLeader(bot);
            if (player == null || !Modes.TryGetValue(player, out Mode mode)) return null;
            GameLiving target = mode.Pull;
            if (target?.IsAlive != true || target.ObjectState != GameObject.eObjectState.Active ||
                target.CurrentRegionID != player.CurrentRegionID)
            {
                mode.Pull = null;
                return null;
            }
            return Allows(bot, target) ? target : null;
        }
    }
}
