using System.Collections.Generic;
using DOL.AI.Brain;

namespace DOL.GS
{
    // Living Server #667 (0678898e45), using DR's trained control spells and immunities.
    public static partial class PlayerGroupOrders
    {
        /// <summary>The answer when nobody of the group can hold the target.</summary>
        public const string NoControlLine = "None of us can hold that one.";

        /// <summary>The answer when the target is already held.</summary>
        public const string AlreadyHeldLine = "That one is already held.";

        /// <summary>The caster tries at most this many casts (a resist, an interrupt) before the order gives up. A design value.</summary>
        public const int ControlTries = 2;

        /// <summary>A cast that hasn't held the target after this long counts as missed, and the caster may try again. A design value.</summary>
        public const long ControlRetryMilliseconds = 5_000;

        /// <summary>The order of control kinds (the planning comment's step 3b: mez, else stun, else root); -1: not a hold. Pure.</summary>
        public static int ControlRank(BotCasterSurvival.ControlKind kind) => kind switch
        {
            BotCasterSurvival.ControlKind.Mez => 0,
            BotCasterSurvival.ControlKind.Stun => 1,
            BotCasterSurvival.ControlKind.Root => 2,
            _ => -1,
        };

        /// <summary>The caster among the offers (each bot's best hold: its rank, its distance to the target): the best rank,
        /// then the nearest. -1: nobody can. Pure.</summary>
        public static int PickController(IReadOnlyList<(int Rank, int Distance)> offers)
        {
            int best = -1;
            for (int i = 0; i < offers.Count; i++)
                if (offers[i].Rank >= 0 && (best < 0 || offers[i].Rank < offers[best].Rank ||
                    offers[i].Rank == offers[best].Rank && offers[i].Distance < offers[best].Distance))
                    best = i;
            return best;
        }

        /// <summary>The target is held: mezzed, stunned or rooted. Pure.</summary>
        public static bool Held(bool mezzed, bool stunned, bool rooted) => mezzed || stunned || rooted;

        /// <summary>The caster casts now: the target is not held, it has tries left, and no cast of its own is still landing
        /// (<see cref="ControlRetryMilliseconds"/> after the last). Pure.</summary>
        public static bool CastsNow(bool held, int tries, long sinceLastCast) =>
            !held && tries < ControlTries && (tries == 0 || sinceLastCast >= ControlRetryMilliseconds);

        /// <summary>The order gave up: every try is spent, the last long enough ago, and the target still isn't held. Pure.</summary>
        public static bool ControlFailed(bool held, int tries, long sinceLastCast) =>
            !held && tries >= ControlTries && sinceLastCast >= ControlRetryMilliseconds;

        /// <summary>A caster that can still cast but hasn't for this long (no way to a clear spot, the target reserved) is stuck.
        /// Long enough to walk into range. A design value.</summary>
        public const long ControlStuckMilliseconds = 15_000;

        /// <summary>DR-762: the caster can't go on, so the order gives up instead of sparing the target for good. Without a hold it
        /// can cast (power, timers, immunity) it waits only for the last cast to land. Pure.</summary>
        public static bool ControlStalled(bool held, bool casting, bool canCast, long sinceProgress) =>
            !held && !casting && sinceProgress >= (canCast ? ControlStuckMilliseconds : ControlRetryMilliseconds);

        /// <summary>Normal damage is held back while the controller prepares the spell, too.</summary>
        public static bool Spares(GroupOrder order, bool orderedTarget) => order == GroupOrder.Control && orderedTarget;

        // ---- the world side -------------------------------------------------------------------------------------------

        /// <summary>The living is held now (mezzed, stunned, or rooted by a root damage breaks).</summary>
        public static bool HeldNow(GameLiving living) =>
            living != null && Held(living.IsMezzed, living.IsStunned, !living.IsMezzed && BotBrain.IsBreakablyControlled(living));

        /// <summary>The control order spares <paramref name="target"/> for this bot or pet: it is the held target.</summary>
        public static bool ControlSpares(GameLiving actor, GameLiving target)
        {
            if (target == null) return false;
            GamePlayer leader = Commander(actor, out GroupOrder order, out GameLiving ordered);
            return leader != null && Spares(order, ordered == target);
        }

        /// <summary>The control order governs this bot or pet now (its brain drops what the order spares).</summary>
        public static bool Controls(GameLiving actor) =>
            Commander(actor, out GroupOrder order, out _) != null && order == GroupOrder.Control;

        /// <summary>The player whose control order names <paramref name="bot"/> its caster, with the target; or null.</summary>
        public static GamePlayer ControlLeader(GameBot bot, out GameLiving target)
        {
            GamePlayer leader = Commander(bot, out GroupOrder order, out target);
            if (order != GroupOrder.Control || leader == null || !States.TryGetValue(leader, out State state))
            {
                target = null;
                return null;
            }
            lock (state)
                if (state.Order != GroupOrder.Control || state.Controller != bot || state.Target != target)
                {
                    target = null;
                    return null;
                }
            return leader;
        }

        /// <summary>The caster of the player's control order now, or null.</summary>
        public static GameBot Controller(GamePlayer player)
        {
            if (Current(player) != GroupOrder.Control || !States.TryGetValue(player, out State state)) return null;
            lock (state) return state.Controller;
        }

        /// <summary>The caster began a cast on the order's target.</summary>
        internal static void ControlCast(GamePlayer player)
        {
            if (player == null || !States.TryGetValue(player, out State state)) return;
            lock (state)
            {
                if (state.Order != GroupOrder.Control) return;
                state.ControlTries++;
                state.ControlCastAt = GameLoop.GameLoopTime;
            }
        }

        /// <summary>The caster's tries so far and how long since the last.</summary>
        internal static (int Tries, long Since) ControlProgress(GamePlayer player)
        {
            if (player == null || !States.TryGetValue(player, out State state)) return (0, 0);
            lock (state) return (state.ControlTries, GameLoop.GameLoopTime - state.ControlCastAt);
        }

        /// <summary>Picks the caster for <paramref name="target"/> among <paramref name="obeying"/> (null: nobody can).</summary>
        private static GameBot PickController(List<GameBot> obeying, GameLiving target)
        {
            var bots = new List<GameBot>();
            var offers = new List<(int, int)>();
            foreach (GameBot bot in obeying)
                if (!bot.IsIncapacitated && !bot.IsSilenced && bot.Brain is BotBrain brain &&
                    GameServer.ServerRules.IsAllowedToAttack(bot, target, true) && brain.BestOrderedHold(target) is { } spell)
                {
                    bots.Add(bot);
                    offers.Add((ControlRank(BotCasterSurvival.KindOf(spell)), bot.GetDistanceTo(target)));
                }
            int chosen = PickController(offers);
            return chosen < 0 ? null : bots[chosen];
        }
    }
}
