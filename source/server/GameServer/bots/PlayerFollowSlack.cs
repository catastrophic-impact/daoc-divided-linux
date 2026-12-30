using System;
using System.Runtime.CompilerServices;

namespace DOL.GS;

/// <summary>
/// daoc-divided-linux: group bots follow loosely, like a pet (owner 2026-12-28): a bot stands until the player is
/// <see cref="Slack"/> away, takes its own short moment, then walks up to its spot. No moment when the player sprints or
/// is far ahead. Once walking it keeps on until the player stops. A standing bot turns to watch the player late and in
/// steps (<see cref="Watch"/>).
/// </summary>
public static class PlayerFollowSlack
{
    public const int Slack = 250;
    public const int CatchUp = 500;
    public const int MinReactionMs = 300;
    public const int MaxReactionMs = 1200;
    /// <summary>A stopped player this close leaves the bot nothing to walk to (formation spots are within 160).</summary>
    public const int Arrived = 200;

    public sealed class State
    {
        public bool Walking;
        public long StartAt;
        public bool Turning;
    }

    private static readonly ConditionalWeakTable<GameBot, State> States = new();

    public static bool Walks(GameBot bot, GamePlayer leader, long now) =>
        Walks(States.GetOrCreateValue(bot), bot.GetDistanceTo(leader), leader.IsMoving, leader.IsSprinting, now,
            Reaction(bot.Name));

    /// <summary>A standing bot notices the player walking more than 60 degrees off its heading, takes its own moment, then
    /// turns in steps (owner 2026-12-30). The turn still happens if the player stops during that moment.</summary>
    public static void Watch(GameBot bot, GamePlayer leader)
    {
        if (bot.IsMoving || bot.IsCasting || !leader.IsMoving || !LooksAway(bot.Heading, bot.GetHeading(leader)))
            return;
        State state = States.GetOrCreateValue(bot);
        if (state.Turning)
            return;
        state.Turning = true;
        _ = new ECSGameTimer(bot, _ =>
        {
            state.Turning = false;
            if (bot.ObjectState == GameObject.eObjectState.Active && bot.IsAlive && !bot.IsMoving && !bot.IsCasting &&
                !bot.IsAttacking && !bot.InCombat && bot.Group != null && bot.Group == leader.Group &&
                bot.CurrentRegion == leader.CurrentRegion && LooksAway(bot.Heading, bot.GetHeading(leader)))
                BotTurning.TurnGradually(bot, leader);
            return 0;
        }, Reaction(bot.Name));
    }

    public static bool LooksAway(ushort heading, ushort wanted) =>
        BotTurning.ShouldFace(heading, wanted, BotTurning.GradualAbove);

    public static int Reaction(string name) =>
        MinReactionMs + (name?.GetHashCode() & int.MaxValue ?? 0) % (MaxReactionMs - MinReactionMs + 1);

    public static bool Walks(State state, int distance, bool leaderMoving, bool sprinting, long now, int reactionMs)
    {
        // One more turn after the leader stops, so the bot is sent to its final spot.
        if (state.Walking && (leaderMoving || distance > Arrived))
            return true;
        if (state.Walking)
        {
            state.Walking = false;
            state.StartAt = 0;
            return true;
        }
        bool hurry = distance > CatchUp || sprinting && leaderMoving;
        if (!hurry && distance <= Slack)
        {
            state.StartAt = 0;
            return false;
        }
        if (!hurry && state.StartAt == 0)
            state.StartAt = now + reactionMs;
        state.Walking = hurry || now >= state.StartAt;
        return state.Walking;
    }
}
