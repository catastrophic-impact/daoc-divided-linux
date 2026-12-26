using System;
using System.Runtime.CompilerServices;
using System.Threading;

namespace DOL.GS
{
    /// <summary>
    /// daoc-divided-linux: "run" in group chat. The player's bots stop fighting, sprint to the player and stay with them,
    /// even while being hit, until the player attacks, pulls or gives another order, or nothing has hit the group for
    /// <see cref="QuietMilliseconds"/>. A bot that cannot move (rooted, mezzed, stunned) fights as usual until it can.
    /// </summary>
    public static class PlayerRunOrder
    {
        public const long QuietMilliseconds = 10_000;
        /// <summary>A swing already on its way when "run" is typed is not the player going back in.</summary>
        public const long SwingGraceMilliseconds = 2_000;

        public sealed class Run
        {
            private static long _nextId;
            /// <summary>Negative, so it never collides with a retreat order's id.</summary>
            public long Id { get; } = -Interlocked.Increment(ref _nextId);
            public Group Group { get; init; }
            public ushort Region { get; init; }
            public long GivenAt { get; init; }
        }

        private static readonly ConditionalWeakTable<GamePlayer, Run> Runs = new();

        public static bool IsRunCall(string line) => PlayerGroupOrders.Normalize(line) is
            "run" or "run run" or "run away" or "everyone run" or "run guys";

        /// <summary>Pure: whether the run is over because the group has been left alone long enough.</summary>
        public static bool Quiet(long now, long givenAt, long lastHit) => now - Math.Max(givenAt, lastHit) >= QuietMilliseconds;

        public static string Give(GamePlayer player)
        {
            Group group = player?.Group;
            if (group == null || !player.IsAlive)
                return "Nobody to run with.";
            PlayerGroupOrders.Cancel(player, "run");
            PlayerLedPullCoordinator.CancelPendingFor(player);
            PartyCamp.OrderPull(player, null);
            PartyCamp.End(player, "run", "chat");
            Runs.AddOrUpdate(player, new Run { Group = group, Region = player.CurrentRegionID, GivenAt = GameLoop.GameLoopTime });
            foreach (GameLiving member in group.GetMembersInTheGroup())
                if (member is GameBot { Brain: DOL.AI.Brain.BotBrain brain })
                    brain.NextThinkTick = GameLoop.GameLoopTime;
            return "Running: your group breaks off and stays with you.";
        }

        public static void Cancel(GamePlayer player)
        {
            if (player != null)
                Runs.Remove(player);
        }

        /// <summary>The player attacked or cast something harmful.</summary>
        public static void OnPlayerEngaged(GamePlayer player)
        {
            if (player != null && Runs.TryGetValue(player, out Run run) && GameLoop.GameLoopTime - run.GivenAt >= SwingGraceMilliseconds)
                Runs.Remove(player);
        }

        /// <summary>The player this bot (or a bot's pet) is running with right now, or null.</summary>
        public static Run Running(GameLiving actor, out GamePlayer player)
        {
            player = null;
            if (CompanionPvpEngagement.Character(actor) is not GameBot { Group: { } group } bot)
                return null;
            foreach (GameLiving member in group.GetMembersInTheGroup())
            {
                if (member is not GamePlayer human || !Runs.TryGetValue(human, out Run run) ||
                    !BotHumanBinding.Commands(human, bot, group))
                    continue;
                if (Over(human, run))
                {
                    Runs.Remove(human);
                    continue;
                }
                if (!bot.IsAlive || bot.CurrentRegionID != run.Region || bot.IsOnStableMasterRoute ||
                    bot.IsReturningAfterRelease || PlayerBotStay.IsHeld(bot) || bot.IsCrowdControlled || bot.MaxSpeed <= 0)
                    return null;
                player = human;
                return run;
            }
            return null;
        }

        private static bool Over(GamePlayer player, Run run)
        {
            if (!player.IsAlive || player.ObjectState != GameObject.eObjectState.Active || player.Group != run.Group ||
                player.CurrentRegionID != run.Region)
                return true;
            long lastHit = 0;
            foreach (GameLiving member in run.Group.GetMembersInTheGroup())
                if (member.CurrentRegionID == run.Region)
                    lastHit = Math.Max(lastHit, member.LastAttackedByEnemyTick);
            return Quiet(GameLoop.GameLoopTime, run.GivenAt, lastHit);
        }
    }
}
