using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using DOL.AI.Brain;

namespace DOL.GS
{
    // Living Server #667, adapted to DR's companion-only binding and standing orders.
    public static partial class PlayerGroupOrders
    {
        private sealed class State
        {
            public Group Group;
            public ushort Region;
            public GroupOrder Order;
            public GameLiving Target;
            public long GivenAt, LastFight, NextCheck;
            public bool SawFight, WasHeld;
            public GameBot Controller;
            public int ControlTries;
            public long ControlCastAt;
            public Dictionary<GameLiving, GameBot> RezClaims;
        }

        private static readonly ConditionalWeakTable<GamePlayer, State> States = new();

        /// <summary>Both the saved owner and the current group must allow this command.</summary>
        public static bool Obeys(GameBot bot, GamePlayer player)
        {
            Group group = player?.Group;
            if (group == null || bot == null || bot.Owner != player || bot.Group != group || bot.Realm != player.Realm ||
                !bot.IsAlive || bot.ObjectState != GameObject.eObjectState.Active ||
                bot.CurrentRegionID != player.CurrentRegionID || bot.IsOnStableMasterRoute || bot.IsReturningAfterRelease ||
                CompanionOrders.CompanionOf(bot, out GamePlayer leader) != bot || leader != player ||
                !group.IsInTheGroup(bot) || !group.IsInTheGroup(player))
                return false;

            return Obeys(true, BotHumanBinding.Commands(player, bot, group),
                bot.Stance == eBotStance.Passive || CompanionOrders.OwnStance(player, bot.Name) == CompanionStance.Passive,
                bot.Brain is not BotBrain brain || brain.FSM?.GetCurrentState()?.StateType == eFSMStateType.PASSIVE,
                PlayerBotStay.IsHeld(bot));
        }

        public static List<GameBot> Obeying(GamePlayer player) =>
            player?.Group?.GetMembersInTheGroup().OfType<GameBot>().Where(bot => Obeys(bot, player)).ToList() ?? [];

        private static bool ValidEnemy(GamePlayer player, GameLiving target) =>
            target?.IsAlive == true && target.ObjectState == GameObject.eObjectState.Active &&
            target.CurrentRegionID == player.CurrentRegionID && player.IsWithinRadius(target, BotBrain.GROUP_DEFENSE_ASSIST_RADIUS) &&
            GameServer.ServerRules.IsAllowedToAttack(player, target, true);

        public static string Give(GamePlayer player, GroupOrder order, string via, out bool given)
        {
            given = false;
            if (Word(order) == "none") return "Choose attack, assist, hold, regroup, cc or rez.";
            if (!On) return "Group orders are disabled on this server.";
            Group group = player?.Group;
            if (group == null || !group.IsInTheGroup(player)) return "Join a group before giving orders.";
            if (!player.IsAlive || player.ObjectState != GameObject.eObjectState.Active) return "You must be alive to give orders.";
            if (BotLedGroups.HostedPlayerOf(group) == player)
                return BotLedGroups.BotLeadsMessage(group.LivingLeader?.Name);
            List<GameBot> bots = Obeying(player);
            if (bots.Count == 0) return "No available companions. Passive companions and those told to stay keep their orders.";

            GameLiving target = null;
            GameBot controller = null;
            if (order is GroupOrder.Attack or GroupOrder.Control)
            {
                target = player.TargetObject as GameLiving;
                if (!ValidEnemy(player, target)) return "Select a nearby enemy first.";
                if (order == GroupOrder.Attack && BotBrain.IsBreakablyControlled(target))
                    return "Select an enemy that is not mesmerized or rooted.";
                if (order == GroupOrder.Control)
                {
                    if (HeldNow(target)) return AlreadyHeldLine;
                    controller = PickController(bots, target);
                    if (controller == null) return NoControlLine;
                }
            }
            if (order == GroupOrder.Rez)
            {
                if (DeadOf(player).Count == 0) return NobodyDeadLine;
                if (!bots.Any(CanRez)) return NoRezzerLine;
            }

            // All refusals above leave both the current order and the player's tank pull intact.
            if (player.Group != group) return "Your group changed. Give the order again.";
            PlayerRunOrder.Cancel(player);
            PlayerLedPullCoordinator.CancelPendingFor(player);
            PartyCamp.OrderPull(player, null);
            if (order == GroupOrder.Regroup)
                PartyCamp.End(player, "regroup", via);
            State state = States.GetOrCreateValue(player);
            long now = GameLoop.GameLoopTime;
            lock (state)
            {
                state.Group = group;
                state.Region = player.CurrentRegionID;
                state.Order = order;
                state.GivenAt = state.LastFight = now;
                state.NextCheck = now + CheckIntervalMilliseconds;
                state.SawFight = GroupInCombat(group, player);
                state.Target = target;
                state.Controller = controller;
                state.WasHeld = false;
                state.ControlTries = 0;
                state.ControlCastAt = 0;
                state.RezClaims = null;
            }

            given = true;
            foreach (GameBot bot in bots)
            {
                if (bot.Brain is not BotBrain brain || !Obeys(bot, player)) continue;
                if (bot.IsTemporaryCompanionRestLocked) bot.WakeTemporaryCompanionRest();
                switch (order)
                {
                    case GroupOrder.Attack:
                        if (bot.IsWithinRadius(target, BotBrain.GROUP_DEFENSE_ASSIST_RADIUS))
                            brain.AssistPlayerAttack(target);
                        break;
                    case GroupOrder.Assist:
                    case GroupOrder.Control:
                    case GroupOrder.Hold:
                        brain.EnforceCompanionEngagementRange();
                        break;
                    case GroupOrder.Regroup:
                        brain.PrepareForTankPull();
                        brain.FSM?.SetCurrentState(eFSMStateType.FOLLOW);
                        break;
                }
                brain.NextThinkTick = now;
            }
            return $"Companion order given to {bots.Count}: {Word(order)}.";
        }

        public static GroupOrder Current(GamePlayer player) => Check(player, out _);

        public static GameLiving AttackTarget(GamePlayer player) =>
            Check(player, out GameLiving target) == GroupOrder.Attack ? target : null;

        public static bool SuppressesOwnPick(GamePlayer player) => SuppressesOwnPick(Current(player));

        public static void Cancel(GamePlayer player, string why = "stance")
        {
            if (player != null && States.TryGetValue(player, out State state))
                lock (state) Clear(state);
        }

        private static void Clear(State state)
        {
            state.Order = GroupOrder.None;
            state.Group = null;
            state.Target = null;
            state.Controller = null;
            state.RezClaims = null;
        }

        private static GamePlayer Commander(GameLiving actor, out GroupOrder order, out GameLiving target)
        {
            order = GroupOrder.None;
            target = null;
            GameBot bot = CompanionOrders.CompanionOf(actor, out GamePlayer leader);
            if (bot == null || leader == null || !States.TryGetValue(leader, out _)) return null;
            order = Check(leader, out target);
            return order != GroupOrder.None && Obeys(bot, leader) ? leader : null;
        }

        public static GameLiving FocusFor(GameBot bot, out bool applies)
        {
            GamePlayer leader = Commander(bot, out GroupOrder order, out GameLiving target);
            applies = leader != null && Focuses(order, BotPartyRoles.IsSupport(bot));
            if (!applies) return null;
            return order == GroupOrder.Attack ? target : PlayerLedPullCoordinator.FindLeaderTarget(leader);
        }

        public static bool Restricts(GameLiving actor) =>
            Commander(actor, out GroupOrder order, out _) != null &&
            order is GroupOrder.Assist or GroupOrder.Hold or GroupOrder.Regroup or GroupOrder.Control;

        public static bool LetsThrough(GameLiving actor, GameLiving target)
        {
            if (target == null) return false;
            GamePlayer leader = Commander(actor, out GroupOrder order, out GameLiving ordered);
            return leader != null && LetsThrough(order, target == ordered,
                order == GroupOrder.Assist && PlayerLedPullCoordinator.FindLeaderTarget(leader) == target);
        }

        public static bool MayFight(GameLiving actor, GameLiving target)
        {
            if (target == null) return true;
            GamePlayer leader = Commander(actor, out GroupOrder order, out GameLiving ordered);
            if (leader == null || target.Realm != eRealm.None && target.Realm == leader.Realm) return true;
            // The selected controller casts via its dedicated spell path. Everyone's normal damage
            // stays off the target while the hold is preparing, in flight and in effect.
            if (Spares(order, target == ordered)) return false;
            if (order == GroupOrder.Attack && target == ordered) return !BotBrain.IsBreakablyControlled(target);
            if (order == GroupOrder.Assist) return PlayerLedPullCoordinator.FindLeaderTarget(leader) == target;
            if (order is not (GroupOrder.Hold or GroupOrder.Regroup)) return true;

            GameBot bot = CompanionOrders.CompanionOf(actor, out _);
            if (bot == null) return true;
            GameLiving victim = target.TargetObject as GameLiving;
            bool attacking = target.IsAttacking || target.InCombat;
            bool hitsMe = actor.attackComponent?.AttackerTracker?.ContainsAttacker(target) == true ||
                bot.attackComponent?.AttackerTracker?.ContainsAttacker(target) == true ||
                attacking && (victim == bot || victim == actor || CompanionPvpEngagement.Character(victim) == bot);
            if (order == GroupOrder.Hold) return hitsMe;
            bool back = bot.IsWithinRadius(leader, RegroupRadius);
            bool hitsGroup = back && attacking && victim != null &&
                (victim == leader || victim.Group == leader.Group && victim.Group != null);
            return MayFight(order, back, hitsMe, hitsGroup, actor.MaxSpeed <= 0, actor.HealthPercent);
        }

        private static GroupOrder Check(GamePlayer player, out GameLiving target)
        {
            target = null;
            if (player == null || !States.TryGetValue(player, out State state)) return GroupOrder.None;
            lock (state)
            {
                GroupOrder order = state.Order;
                if (order == GroupOrder.None) return order;
                long now = GameLoop.GameLoopTime;
                if (!On || !player.IsAlive || player.ObjectState != GameObject.eObjectState.Active ||
                    player.Group != state.Group || player.CurrentRegionID != state.Region ||
                    state.Target != null && (!state.Target.IsAlive || state.Target.ObjectState != GameObject.eObjectState.Active ||
                        state.Target.CurrentRegionID != state.Region))
                {
                    Clear(state);
                    return GroupOrder.None;
                }

                if (now >= state.NextCheck)
                {
                    state.NextCheck = now + CheckIntervalMilliseconds;
                    bool targetGone = state.Target != null && (!ValidEnemy(player, state.Target) ||
                        order == GroupOrder.Attack && BotBrain.IsBreakablyControlled(state.Target));
                    bool fighting = GroupInCombat(state.Group, player);
                    if (fighting)
                    {
                        state.SawFight = true;
                        state.LastFight = now;
                    }
                    bool released = false, failed = false;
                    if (order == GroupOrder.Control && !targetGone)
                    {
                        bool held = HeldNow(state.Target);
                        released = state.WasHeld && !held;
                        state.WasHeld |= held;
                        failed = !Obeys(state.Controller, player) || ControlFailed(held, state.ControlTries, now - state.ControlCastAt) ||
                            ControlStalled(held, state.Controller.IsCasting || state.Controller.castingComponent?.HasPendingSkillRequests == true,
                                (state.Controller.Brain as BotBrain)?.BestOrderedHold(state.Target) != null,
                                now - System.Math.Max(state.GivenAt, state.ControlCastAt));
                    }
                    var facts = new GroupOrderFacts(state.SawFight, fighting, now - state.LastFight, now - state.GivenAt,
                        targetGone, order == GroupOrder.Regroup && Obeying(player).TrueForAll(bot => bot.IsWithinRadius(player, RegroupRadius)),
                        released, failed, order == GroupOrder.Rez && DeadOf(player).Count == 0);
                    if (Ends(order, facts) != null || !state.Group.IsInTheGroup(player) || BotLedGroups.HostedPlayerOf(state.Group) == player)
                    {
                        Clear(state);
                        return GroupOrder.None;
                    }
                }
                target = state.Target;
                return order;
            }
        }

        private static bool GroupInCombat(Group group, GamePlayer player)
        {
            foreach (GameLiving member in group.GetMembersInTheGroup())
                if (member is { IsAlive: true, InCombat: true } && member.CurrentRegionID == player.CurrentRegionID &&
                    player.IsWithinRadius(member, BotBrain.GROUP_DEFENSE_ASSIST_RADIUS))
                    return true;
            return false;
        }
    }
}
