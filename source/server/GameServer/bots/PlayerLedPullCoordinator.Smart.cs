using System;
using System.Linq;
using System.Threading;
using DOL.AI.Brain;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
    /// <summary>
    /// daoc-divided-linux smart pull (PvE, ordinary groups; raids and RvR keep the tank-contact pull). With ranged damage
    /// in the group they all shoot the monster and the melee wait until it is within <see cref="ArrivedRange"/> of one of
    /// them. With none, one melee runs in, then back to the player. A player who opens with ranged damage is the puller.
    /// </summary>
    public static partial class PlayerLedPullCoordinator
    {
        public const int ArrivedRange = 300;
        /// <summary>A monster this close to any member has arrived, whoever it came for.</summary>
        public const int ReachRange = 150;
        /// <summary>The body puller is back once this close to the player.</summary>
        public const int BackRange = 200;

        private sealed partial class Order
        {
            public bool Smart, BodyPull, Returning, Back, HadAggro, HasShooters;
            public long BackAt;
            /// <summary>Monsters pulled before this one, still coming: all one pull.</summary>
            public GameLiving[] Earlier = [];
        }

        /// <summary>Ranged damage: the archers and the casters. Healers and hybrids are not.</summary>
        public static bool IsShooter(ICharacterClass characterClass) => characterClass != null &&
            (BotRangedCombat.IsDedicatedArcher((eCharacterClass)characterClass.ID) ||
             characterClass.ClassType == eClassType.ListCaster &&
             characterClass.ID is not ((int)eCharacterClass.Valewalker or (int)eCharacterClass.Vampiir) &&
             BotPartyRoles.For((eCharacterClass)characterClass.ID) != BotPartyRole.Support);

        private static ICharacterClass ClassOf(GameLiving member) => member switch
        {
            GameBot bot => bot.CharacterClass,
            GamePlayer player => player.CharacterClass,
            _ => null,
        };

        private static bool IsMelee(GameLiving member) => ClassOf(member) is { } characterClass && !IsShooter(characterClass) &&
            BotPartyRoles.For((eCharacterClass)characterClass.ID) != BotPartyRole.Support;

        private static bool CanShoot(GameBot bot) => bot.IsAlive && !bot.IsMezzed && !bot.IsStunned &&
            bot.Brain is BotBrain brain && brain.CanStillShoot;

        /// <summary>A monster, in an ordinary group. Enemy players, their pets and raids keep the older pull.</summary>
        private static bool SmartPull(Group group, GameLiving target) =>
            target is GameNPC npc && target is not GameBot && npc.Brain is not IControlledBrain && !group.IsCompanionRaid &&
            !group.GetMembersInTheGroup().OfType<GameBot>().Any(CompanionRaid.IsMember);

        /// <summary>A bow or a spell, not a melee swing.</summary>
        private static bool Shooting(GamePlayer player) =>
            player.ActiveWeaponSlot == eActiveWeaponSlot.Distance || player.attackComponent?.AttackState != true;

        /// <summary>The monsters of a smart pull this player still waits on, without <paramref name="next"/>.</summary>
        private static GameLiving[] StillPulled(Order pending, GamePlayer player, GameLiving next) =>
            pending is { Smart: true } && Volatile.Read(ref pending.Finished) == 0 && pending.Leader == player
                ? pending.Earlier.Append(pending.Target).Where(mob => mob != next && mob.IsAlive).Distinct().ToArray()
                : [];

        /// <summary>The pulled monster that has arrived, or null.</summary>
        private static GameLiving Arrived(Order order) =>
            order.Earlier.Prepend(order.Target).FirstOrDefault(mob => ValidEnemy(order.Leader, mob) && Near(order, mob));

        private static bool Near(Order order, GameLiving mob)
        {
            var members = order.Group.GetMembersInTheGroup()
                .Where(member => member.IsAlive && member.CurrentRegionID == mob.CurrentRegionID &&
                    !(order.BodyPull && !order.Back && member == order.Tank)).ToArray();
            bool melee = members.Any(IsMelee);
            return members.Any(member => member.IsWithinRadius(mob,
                !melee || IsMelee(member) ? ArrivedRange : ReachRange));
        }

        private static string BeginSmart(GamePlayer player, GameLiving target, GameBot[] helpers, GroupState state, bool playerShot,
            GameLiving[] earlier)
        {
            Group group = player.Group;
            GameBot[] shooters = helpers.Where(bot => IsShooter(bot.CharacterClass) && CanShoot(bot)).ToArray();
            var order = new Order { Group = group, Leader = player, Target = target, Smart = true, Earlier = earlier,
                HasShooters = shooters.Length > 0, Deadline = GameLoop.GameLoopTime + ContactTimeoutMilliseconds };
            if (!order.HasShooters && !playerShot)
            {
                order.BodyPull = true;
                order.Tank = helpers.Where(bot => IsMelee(bot) && !bot.IsCrowdControlled)
                    .OrderByDescending(BotPartyRoles.IsTank).ThenBy(bot => bot.GetDistanceTo(target))
                    .ThenBy(bot => bot.ObjectID).FirstOrDefault();
                if (order.Tank == null)
                {
                    Engage(player, target, true);
                    return "Nobody here can pull: the group engages.";
                }
            }
            Volatile.Write(ref state.Pending, order);
            state.Released = null;
            foreach (GameBot bot in helpers)
                ((BotBrain)bot.Brain).PrepareForTankPull();
            if (order.BodyPull)
            {
                if (!((BotBrain)order.Tank.Brain).OrderPull(target))
                {
                    Cancel(order, false);
                    return $"Pull cancelled: {order.Tank.Name} could not engage that target.";
                }
                return $"{order.Tank.Name} body pulls and brings it back. The rest wait.";
            }
            foreach (GameBot bot in shooters)
                ((BotBrain)bot.Brain).AssistPlayerAttack(target);
            return shooters.Length == 0 ? "You are pulling. The group waits until it is close."
                : $"{string.Join(", ", shooters.Select(bot => bot.Name))} shoot it in. The rest wait until it is close.";
        }

        /// <summary>Moves a smart pull on. False once it is over, released or cancelled.</summary>
        private static bool Advance(Order order)
        {
            if (order.Leader.Group != order.Group || !order.Group.IsInTheGroup(order.Leader) ||
                !ValidEnemy(order.Leader, order.Target))
            {
                Cancel(order, false);
                return false;
            }
            long now = GameLoop.GameLoopTime;
            GameNPC target = (GameNPC)order.Target;
            bool aggro = target.Brain is StandardMobBrain { HasAggro: true };
            if (aggro) order.HadAggro = true;
            // It gave up and is walking home, or nothing ever reached it.
            if (order.HadAggro ? !aggro : now >= order.Deadline)
            {
                Cancel(order, true);
                return false;
            }
            if (Arrived(order) is { } arrived)
                return Release(order, arrived);
            if (!order.BodyPull)
            {
                // Nobody left who can shoot: the melee go to it.
                if (order.HasShooters && !order.Group.GetMembersInTheGroup().OfType<GameBot>().Any(bot =>
                        IsShooter(bot.CharacterClass) && BotHumanBinding.Commands(order.Leader, bot, order.Group) && CanShoot(bot)))
                    return Release(order, order.Target);
                return true;
            }
            GameBot puller = order.Tank;
            if (!Available(puller, order.Leader))
                return Release(order, order.Target);
            if (!order.Returning && aggro)
            {
                order.Returning = true;
                ((BotBrain)puller.Brain).PrepareForTankPull();
            }
            if (order.Returning && !order.Back && puller.IsWithinRadius(order.Leader, BackRange))
            {
                order.Back = true;
                order.BackAt = now;
            }
            // It stays back and hurts the group anyway.
            if (order.Back && !target.IsMoving && order.Group.GetMembersInTheGroup()
                    .Any(member => member.LastAttackedByEnemyTick > order.BackAt + 1_000))
                return Release(order, order.Target);
            return true;
        }

        /// <summary>The wait is over: the whole group engages. Always false, for <see cref="Advance"/>.</summary>
        private static bool Release(Order order, GameLiving target)
        {
            if (Interlocked.CompareExchange(ref order.Finished, 1, 0) != 0) return false;
            if (States.TryGetValue(order.Group, out GroupState state)) state.Released = target;
            Engage(order.Leader, target, true);
            return false;
        }

        private static Order PendingSmart(Group group) =>
            group != null && States.TryGetValue(group, out GroupState state) &&
            Volatile.Read(ref state.Pending) is { Smart: true } order && Volatile.Read(ref order.Finished) == 0 ? order : null;

        /// <summary>The monster a smart pull is bringing in: crowd control never goes on it.</summary>
        public static bool IsPullTarget(Group group, GameLiving target) => PendingSmart(group)?.Target == target;

        /// <summary>
        /// Whether a smart pull keeps this bot (or pet) off the target: pets stay home, the shooters and the outbound
        /// body puller are free, and everyone else only takes what has come within <see cref="ArrivedRange"/>.
        /// </summary>
        public static bool Holds(GameLiving actor, GameLiving target)
        {
            if (CompanionPvpEngagement.Character(actor) is not GameBot bot || PendingSmart(bot.Group) is not { } order ||
                !BotHumanBinding.Commands(order.Leader, bot, order.Group) || target == null)
                return false;
            if (actor != bot) return true;
            if (order.BodyPull && bot == order.Tank) return order.Returning && !order.Back;
            if (!order.BodyPull && IsShooter(bot.CharacterClass)) return false;
            return !bot.IsWithinRadius(target, ArrivedRange);
        }

        /// <summary>The player a body puller is running back to, or null.</summary>
        public static GamePlayer ReturningTo(GameBot bot) =>
            PendingSmart(bot?.Group) is { BodyPull: true, Returning: true, Back: false } order && order.Tank == bot &&
            Advance(order) && !order.Back ? order.Leader : null;

        /// <summary>In a fight now. InCombat lasts seconds past one, which would send the melee in on the next pull.</summary>
        private static bool Fighting(GameBot bot) => bot.IsAttacking || InOwnFight(bot);

        /// <summary>
        /// Before anything lands (owner 2026-12-28: melee ran in while the player cast or the pet was on its way): the
        /// pull starts as soon as the player or the player's pet goes for a monster. Called at the start of a bot's turn.
        /// </summary>
        public static void LeaderAims(GamePlayer player)
        {
            if (player?.Group is not Group group || !group.IsInTheGroup(player) || FindLeaderTarget(player) is not { } target ||
                CompanionPvpEngagement.Enemy(player, target)) return;
            GroupState state = States.GetOrCreateValue(group);
            lock (state) // bots take their turns in parallel: one pull, not one each
                PlayerOpens(player, target, state);
        }

        /// <summary>The player attacked during or ahead of a smart pull. True when the pull handles it.</summary>
        private static bool PlayerOpens(GamePlayer player, GameLiving target, GroupState state)
        {
            Order pending = Volatile.Read(ref state.Pending);
            bool waiting = pending is { Smart: true } && Volatile.Read(ref pending.Finished) == 0;
            if (waiting && pending.Leader != player) return false;
            if (!Shooting(player))
            {
                if (waiting) Cancel(pending, false);
                return false;
            }
            if (waiting && pending.Target == target) return true;
            GameLiving[] earlier = StillPulled(pending, player, target);
            if (waiting) Cancel(pending, false);
            else if (pending != null && Volatile.Read(ref pending.Finished) == 0) return false;
            if (state.Released == target || !SmartPull(player.Group, target) ||
                BotLedGroups.HostedPlayerOf(player.Group) == player)
                return false;
            GameBot[] helpers = Helpers(player, target);
            // In combat only because of what is still being pulled is not a fight yet.
            if (helpers.Length == 0 || !waiting && helpers.Any(Fighting) ||
                player.Group.GetMembersInTheGroup().Any(member => member.IsAlive && member.IsWithinRadius(target, ArrivedRange)))
                return false;
            foreach (GameBot bot in helpers) bot.EnterPlayerLedGroup(player);
            player.Out.SendMessage(BeginSmart(player, target, helpers, state, true, earlier), eChatType.CT_System, eChatLoc.CL_SystemWindow);
            return true;
        }
    }
}
