using System;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Threading;
using DOL.AI.Brain;
using DOL.Logging;

namespace DOL.GS
{
    /// <summary>
    /// Living Server #846 (b3d3a6ea9f). The owner's current companions defend a fixed
    /// formation. A camp does not change stances, individual stay orders or group ownership.
    /// </summary>
    public static class PartyCamp
    {
        public const int CampRadius = 700;
        public const int AtCampRadius = 350;
        public const int ArrivalTolerance = 35;

        private static readonly ConditionalWeakTable<GamePlayer, Spot> Camps = new();
        private static readonly Logger Log = LoggerManager.Create(typeof(PartyCamp));

        public sealed class Spot
        {
            public ushort Region { get; internal init; }
            public Vector3 Position { get; internal init; }
            public ushort Heading { get; internal init; }
            public long Since { get; internal init; }
            internal Group Group { get; init; }

            // Late arrivals do not inherit an order. A dismissed helper is not kept alive by the camp.
            internal readonly ConditionalWeakTable<GameBot, Spot> Members = new();

            private sealed record Pull(GameLiving Target, long GivenAt);
            private Pull _pull;

            internal void OrderPull(GameLiving target) =>
                Volatile.Write(ref _pull, target == null ? null : new Pull(target, GameLoop.GameLoopTime));

            internal GameLiving PullTarget()
            {
                Pull pull = Volatile.Read(ref _pull);
                if (pull == null) return null;
                GameLiving target = pull.Target;
                if (PullActive(target.IsAlive && target.ObjectState == GameObject.eObjectState.Active &&
                    target.CurrentRegionID == Region, GameLoop.GameLoopTime - pull.GivenAt))
                    return target;
                Interlocked.CompareExchange(ref _pull, null, pull);
                return null;
            }
        }

        public static bool MayFight(bool camped, bool friend, int fromSpot, bool hitsMe, bool hitsCamp, bool ordered) =>
            !camped || friend || fromSpot <= CampRadius || hitsMe || hitsCamp || ordered;

        public static string Ends(bool playerActive, bool inGroup, bool sameRegion, bool riding) =>
            !playerActive ? "left" : !inGroup ? "group" : !sameRegion ? "region" : riding ? "ride" : null;

        public static bool LeavesCamp(bool camped, int targetFromSpot) => camped && targetFromSpot > CampRadius;

        public static bool PullActive(bool valid, long elapsed) =>
            valid && elapsed >= 0 && elapsed < PlayerLedPullCoordinator.ContactTimeoutMilliseconds;

        public static Spot Of(GamePlayer player)
        {
            if (player == null || !Camps.TryGetValue(player, out Spot spot)) return null;
            string why = Ends(PlayerGroupOrders.On && player.IsAlive && player.ObjectState == GameObject.eObjectState.Active,
                player.Group == spot.Group && spot.Group.IsInTheGroup(player), player.CurrentRegionID == spot.Region,
                player.IsOnHorse || player.IsRiding);
            if (why == null)
            {
                // Forget an invalid pull even on a quiet turn, before the target can respawn.
                spot.PullTarget();
                return spot;
            }
            Remove(player, spot, why, null);
            return null;
        }

        public static bool Camped(GamePlayer player) => Of(player) != null;

        public static string Make(GamePlayer player, string via, out bool set)
        {
            set = false;
            if (player == null) return null;
            bool moved = Of(player) != null;
            if (!PlayerGroupOrders.On) return "Group orders are disabled on this server.";
            Group group = player.Group;
            if (group == null || !group.IsInTheGroup(player)) return "Join a group before making camp.";
            if (BotLedGroups.HostedPlayerOf(group) == player) return BotLedGroups.BotLeadsMessage(group.LivingLeader?.Name);
            if (!player.IsAlive || player.ObjectState != GameObject.eObjectState.Active) return "You must be alive to make camp.";
            if (player.IsOnHorse || player.IsRiding) return "Dismount before making camp.";
            var obeying = PlayerGroupOrders.Obeying(player);
            if (obeying.Count == 0 || player.Group != group)
                return "You have no companions available to camp. Passive companions and those on stay keep their orders.";

            var spot = new Spot
            {
                Group = group, Region = player.CurrentRegionID, Position = new Vector3(player.X, player.Y, player.Z),
                Heading = player.Heading, Since = GameLoop.GameLoopTime
            };
            foreach (GameBot bot in obeying) spot.Members.Add(bot, spot);
            lock (Camps) Camps.AddOrUpdate(player, spot);
            if (PlayerGroupOrders.Current(player) == GroupOrder.Regroup)
                PlayerGroupOrders.Cancel(player, "camp");
            foreach (GameBot bot in obeying)
            {
                if (bot.Brain is not BotBrain brain) continue;
                brain.EnforceCompanionEngagementRange();
                brain.NextThinkTick = GameLoop.GameLoopTime;
            }
            set = true;
            if (Log.IsInfoEnabled)
                Log.Info($"GROUP_CAMP call={(moved ? "moved" : "set")} via={via} bots={obeying.Count} region={spot.Region}");
            return "Your companions hold this spot and defend the camp. Use /order follow to break camp.";
        }

        public static string Follow(GamePlayer player, string via) =>
            End(player, "follow", via) ? "Your companions break camp and follow you again." : "You have no active camp.";

        public static bool End(GamePlayer player, string why, string via = null) =>
            player != null && Camps.TryGetValue(player, out Spot spot) && Remove(player, spot, why, via);

        private static bool Remove(GamePlayer player, Spot expected, string why, string via)
        {
            lock (Camps)
            {
                if (!Camps.TryGetValue(player, out Spot current) || current != expected) return false;
                Camps.Remove(player);
            }
            if (Log.IsInfoEnabled) Log.Info($"GROUP_CAMP call=ended via={via} why={why}");
            return true;
        }

        /// <summary>Named /bots follow releases just this companion until the next camp order.</summary>
        public static bool Release(GamePlayer player, GameBot bot) =>
            bot != null && bot.Owner == player && Of(player)?.Members.Remove(bot) == true;

        /// <summary>Only a validated manual /pull grants this exception. A normal leader attack cannot grant it.</summary>
        public static void OrderPull(GamePlayer player, GameLiving target) => Of(player)?.OrderPull(target);

        public static Spot For(GameBot bot)
        {
            GamePlayer owner = bot?.Owner;
            Spot spot = Of(owner);
            if (spot == null || !spot.Members.TryGetValue(bot, out _)) return null;
            if (bot.Group != spot.Group || bot.CurrentRegionID != spot.Region || !spot.Group.IsInTheGroup(bot))
            {
                spot.Members.Remove(bot);
                return null;
            }
            return PlayerGroupOrders.Obeys(bot, owner) ? spot : null;
        }

        public static bool Holds(GameBot bot) => For(bot) != null;

        public static bool AtCamp(GameBot bot) => For(bot) is { } spot && Distance(bot, spot.Position) <= AtCampRadius;

        public static bool LeavesCamp(GameBot bot, GameLiving target) =>
            target != null && For(bot) is { } spot &&
            LeavesCamp(true, target.CurrentRegionID == spot.Region ? Distance(target, spot.Position) : int.MaxValue);

        public static bool Restricts(GameLiving actor) => For(CompanionOrders.CompanionOf(actor, out _)) != null;

        public static bool MayFight(GameLiving actor, GameLiving target)
        {
            if (target == null) return true;
            GameBot bot = CompanionOrders.CompanionOf(actor, out _);
            Spot spot = For(bot);
            if (spot == null) return true;
            if (target.CurrentRegionID != spot.Region) return false;
            if (target.Realm != eRealm.None && target.Realm == bot.Realm) return true;
            int fromSpot = Distance(target, spot.Position);
            if (fromSpot <= CampRadius) return true;
            bool ordered = spot.PullTarget() == target || PlayerGroupOrders.LetsThrough(actor, target);
            bool hitsMe = Hits(target, bot) || actor != bot && Hits(target, actor) || Hits(target, bot.ControlledBrain?.Body);
            return MayFight(true, false, fromSpot, hitsMe, !ordered && !hitsMe && HitsCamp(bot, spot, target), ordered);
        }

        private static bool Hits(GameLiving enemy, GameLiving victim) =>
            victim != null && enemy.IsAlive && (victim.attackComponent?.AttackerTracker?.ContainsAttacker(enemy) == true ||
                enemy.TargetObject == victim && (enemy.IsAttacking || enemy.IsCasting));

        private static bool HitsCamp(GameBot bot, Spot spot, GameLiving target)
        {
            foreach (GameLiving member in spot.Group.GetMembersInTheGroup())
            {
                if (member == null || member == bot || member.CurrentRegionID != spot.Region ||
                    Distance(member, spot.Position) > CampRadius) continue;
                if (Hits(target, member) || member.ControlledBrain?.Body is GameLiving pet &&
                    pet.CurrentRegionID == spot.Region && Distance(pet, spot.Position) <= CampRadius && Hits(target, pet))
                    return true;
            }
            return false;
        }

        /// <summary>Use each companion's normal formation slot, projected onto the surface around the saved point.</summary>
        public static Vector3 Slot(GameBot bot, Spot spot)
        {
            double angle, radius;
            bool dungeon = bot.CurrentRegion?.IsDungeon == true;
            if (CompanionRaid.IsMember(bot))
                (angle, radius) = CompanionRaidFormation.Slot(Math.Max(0, bot.GroupIndex - 1), dungeon);
            else
            {
                AutonomousFormation.Offset formation = AutonomousFormation.For(bot.Name, dungeon);
                angle = formation.AngleDegrees * Math.PI / 180d;
                radius = formation.Distance;
            }
            Vector3 desired = new(spot.Position.X + (float)(Math.Cos(angle) * radius),
                spot.Position.Y + (float)(Math.Sin(angle) * radius), spot.Position.Z);
            Zone zone = bot.CurrentRegion?.GetZone((int)spot.Position.X, (int)spot.Position.Y);
            if (zone == null) return desired;
            return PathfindingProvider.Instance.GetMoveAlongSurface(zone, spot.Position, desired,
                PathfindingProvider.Instance.DefaultFilters) ?? spot.Position;
        }

        private static int Distance(GameObject living, Vector3 point)
        {
            double dx = living.X - point.X, dy = living.Y - point.Y, dz = living.Z - point.Z;
            return (int)Math.Ceiling(Math.Sqrt(dx * dx + dy * dy + dz * dz));
        }
    }
}
