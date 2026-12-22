using System;
using System.Collections.Generic;
using System.Numerics;

namespace DOL.GS
{
    /// <summary>
    /// DR-637: a solo gamebot that gives a camp up stops where it stands and waits up to 30 s (AbandonCamp's route
    /// recovery window) before it plans again. Sandbox run 2026-12-04 (dfsolo, build 0765e3ef7): 9 of 14 solo Darkness
    /// Falls deaths had before="Choosing a new live goal" - the bot stood beside the room it had just refused. On the test
    /// world (11-28..11-30 logs) 250 solo deaths had that status and 133 more "Searching for a valid XP camp", in
    /// dungeons (Trollheim, Tepok's Mine, Spraggon Den), the frontiers (Emain Macha, Breifine, Pennine, Hadrian's Wall)
    /// and outdoor zones alike; most followed a turn-back, a pack retreat that found no way out, or a break-off.
    /// The rule while a solo bot has no camp: an aggressive monster whose aggro range (plus a margin) reaches the bot is a
    /// threat; the bot walks out of reach (the pack retreat first, else back along the way it came), and defends as usual
    /// when something reaches it anyway. Pure.
    /// </summary>
    public static class AutonomousReplanGuardPolicy
    {
        /// <summary>How far outside a monster's aggro range a waiting bot keeps (outdoors: the route scan's ranged margin).</summary>
        public const int OutdoorMargin = AutonomousRouteThreatPolicy.RangedMargin;
        /// <summary>Dungeons are cramped and their wanderers turn corners onto the bot: a wider margin.</summary>
        public const int DungeonMargin = AutonomousRouteThreatPolicy.RangedMargin + AutonomousRouteThreatPolicy.RetreatClearance;
        /// <summary>How far past the reach a trail point must be to count as clear.</summary>
        public const int TrailClearance = AutonomousRouteThreatPolicy.RetreatClearance;
        public const int ScanMilliseconds = 1_000;
        public const int BlockedRetryMilliseconds = 5_000;

        // DR-647: at high populations the normal planning interval can outlast the guard's next scan.
        // A moving monster just outside the safety margin can cross it before that next decision.
        public static int WaitInterval(int normalInterval, int scanDelay, float nearestMovingSlack)
        {
            return nearestMovingSlack < TrailClearance ? Math.Min(normalInterval, scanDelay) : normalInterval;
        }

        /// <summary>A new trail point every this many units walked, the newest kept.</summary>
        public const float TrailSpacing = 200f;
        public const int TrailLength = 24;
        /// <summary>
        /// A jump longer than this between two samples (a teleport, a port, a release) starts a new trail. A bot far from
        /// players thinks only every few seconds (up to ~10 s, AutonomousFidelityPolicy), so a walking or riding bot moves
        /// a few thousand units between samples: the first sandbox run with 1,500 here kept 1-2 points per trail.
        /// </summary>
        public const float TrailBreak = 8_000f;
        /// <summary>Trail points closer than this to the bot are not worth walking to.</summary>
        public const float TrailMinimumStep = 150f;

        // DR-679: PathTo queues a request. CurrentSpeed stays zero until the movement service takes it.
        public static bool MoveInProgress(GameBot bot) =>
            bot.IsMoving || bot.movementComponent.HasPendingMoveRequest;

        public static int Margin(bool dungeon) => dungeon ? DungeonMargin : OutdoorMargin;

        /// <summary>How far the bot is outside a monster's reach (negative: inside it).</summary>
        public static float Slack(Vector3 at, AutonomousSoloPackPolicy.Monster monster, int margin) =>
            Vector2.Distance(new(at.X, at.Y), new(monster.Position.X, monster.Position.Y)) - (monster.AggroRange + margin);

        /// <summary>The smallest slack to any of the monsters (float.MaxValue when there are none).</summary>
        public static float WorstSlack(Vector3 at, IReadOnlyList<AutonomousSoloPackPolicy.Monster> monsters, int margin)
        {
            float worst = float.MaxValue;
            for (int i = 0; i < monsters.Count; i++)
                worst = Math.Min(worst, Slack(at, monsters[i], margin));
            return worst;
        }

        /// <summary>True when any monster's reach (aggro + margin) covers the bot.</summary>
        public static bool InReach(Vector3 at, IReadOnlyList<AutonomousSoloPackPolicy.Monster> monsters, int margin) =>
            WorstSlack(at, monsters, margin) < 0;

        /// <summary>
        /// Adds a trail point when the bot has walked <see cref="TrailSpacing"/> from the newest one. A long jump (a teleport,
        /// a port, a release) or a new region clears the trail first. The newest point is last.
        /// </summary>
        public static void Record(List<Vector3> trail, ref ushort trailRegion, ushort region, Vector3 at)
        {
            if (trailRegion != region)
            {
                trail.Clear();
                trailRegion = region;
            }
            if (trail.Count > 0)
            {
                float step = Vector2.Distance(new(trail[^1].X, trail[^1].Y), new(at.X, at.Y));
                if (step > TrailBreak)
                    trail.Clear();
                else if (step < TrailSpacing)
                    return;
            }
            trail.Add(at);
            if (trail.Count > TrailLength)
                trail.RemoveAt(0);
        }

        /// <summary>
        /// The trail point to step back to (index into <paramref name="trail"/>, newest last), or -1. The newest point that
        /// is clear of every monster's reach by <see cref="TrailClearance"/> wins; with none clear, the point with the most
        /// slack if it has more than where the bot stands. The bot walked here from those points without a fight.
        /// </summary>
        public static int PickTrailPoint(IReadOnlyList<Vector3> trail, Vector3 here,
            IReadOnlyList<AutonomousSoloPackPolicy.Monster> monsters, int margin)
        {
            float hereSlack = WorstSlack(here, monsters, margin);
            int best = -1;
            float bestSlack = hereSlack;
            for (int i = trail.Count - 1; i >= 0; i--)
            {
                if (Vector2.Distance(new(trail[i].X, trail[i].Y), new(here.X, here.Y)) < TrailMinimumStep)
                    continue;
                float slack = WorstSlack(trail[i], monsters, margin);
                if (slack >= TrailClearance)
                    return i;
                if (slack > bestSlack)
                {
                    best = i;
                    bestSlack = slack;
                }
            }
            return best;
        }
    }
}
