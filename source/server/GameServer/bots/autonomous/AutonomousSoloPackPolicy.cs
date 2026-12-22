using System;
using System.Numerics;

namespace DOL.GS
{
    /// <summary>
    /// DR-626: how a solo gamebot in a dungeon pulls one monster instead of its whole room. Sandbox run 2026-12-04 (botai,
    /// 22 minutes, Darkness Falls open again): 25 of 36 DF deaths were solo bots killed by 2-8 attackers while still on
    /// "Approaching &lt;camp monster&gt;": the certified route ends on the spawn's approach point inside the room, so the walk
    /// in woke every aggressive monster whose aggro range covered it. Bring-a-friend does not apply to gamebots (BotBrain is
    /// not a ControlledMobBrain and a gamebot is not a player), so every add was proximity aggro on the bot's own path. The
    /// rule: a solo bot counts the other aggressive monsters whose aggro reach (plus a margin) covers the way to where it
    /// would fight. A ranged class fights from where it stands (the target comes to it); a melee class fights at the
    /// target. It takes the target with the fewest such adds, never one with more than it can handle, and leaves a room it
    /// cannot pull at all. Parties are not touched (their puller has its own rules). Pure.
    /// </summary>
    public static class AutonomousSoloPackPolicy
    {
        /// <summary>How far outside a monster's aggro range the room approach stops (the route threat scan's ranged margin).</summary>
        public const int Margin = AutonomousRouteThreatPolicy.RangedMargin;
        /// <summary>Extra reach added to each other monster's aggro range when adds are counted (the melee margin): with the
        /// wider stop margin nearly every target in a busy dungeon counted an add (sandbox dfsolo, 2026-12-04: gemclicker
        /// camps 31-35 dense targets, thrawn ogre ceorls 68).</summary>
        public const int CountMargin = AutonomousRouteThreatPolicy.MeleeMargin;
        /// <summary>How far a ranged class opens from (well inside nuke and bow range; line of sight is checked separately).</summary>
        public const int RangedPullDistance = 1_000;
        /// <summary>Route look-ahead in the DF room approach scan.</summary>
        public const float ApproachLookAhead = 1_100f;
        public const long ScanMilliseconds = 1_000;
        /// <summary>A camp whose every target brings too many adds is skipped for this long.</summary>
        public const long DenseCampRejectMilliseconds = 30 * 60_000;
        /// <summary>How long a solo bot looks for a pullable target before it calls the camp too dense.</summary>
        public const long DenseCampGiveUpMilliseconds = 12_000;
        /// <summary>A fighting retreat lasts this long; then the bot fights whatever followed it.</summary>
        public const long FightingRetreatMilliseconds = 6_000;
        public const int FightingRetreatMinimumHealth = 45;

        public readonly record struct Monster(Vector3 Position, int AggroRange);

        /// <summary>Where the bot will stand when the fight starts: its own spot for a ranged class within reach, else the
        /// point on the line to the target at <paramref name="pullDistance"/> from it (the target itself for melee).</summary>
        public static Vector3 EngagePoint(Vector3 bot, Vector3 target, int pullDistance)
        {
            if (pullDistance <= 0)
                return target;
            float distance = Vector3.Distance(bot, target);
            if (distance <= pullDistance)
                return bot;
            return bot + (target - bot) * ((distance - pullDistance) / distance);
        }

        /// <summary>How many of <paramref name="others"/> (aggressive monsters, not the target) reach the walk from
        /// <paramref name="bot"/> to <paramref name="engage"/> with their aggro range plus <see cref="CountMargin"/>.</summary>
        public static int AddsOnApproach(Vector3 bot, Vector3 engage, ReadOnlySpan<Monster> others)
        {
            int adds = 0;
            foreach (Monster other in others)
            {
                if (other.AggroRange <= 0)
                    continue;
                // Another floor of the dungeon does not join (same rule as the corridor scan).
                Vector3 nearest = NearestOnSegment(bot, engage, other.Position);
                if (Math.Abs(nearest.Z - other.Position.Z) > 160)
                    continue;
                float reach = other.AggroRange + CountMargin;
                if (Vector3.DistanceSquared(nearest, other.Position) <= reach * reach)
                    adds++;
            }
            return adds;
        }

        public static Vector3 NearestOnSegment(Vector3 start, Vector3 end, Vector3 point)
        {
            Vector3 delta = end - start;
            float lengthSquared = delta.LengthSquared();
            if (lengthSquared < 0.0001f)
                return start;
            float t = Math.Clamp(Vector3.Dot(point - start, delta) / lengthSquared, 0, 1);
            return start + delta * t;
        }

        /// <summary>
        /// How many adds a solo bot accepts on top of its target: one for a pet class (the pet holds one) or a class that heals
        /// itself from level 30, none for everyone else. The DF deaths were to 2-8 attackers; one extra is what the solo
        /// break-off (AutonomousSoloFightReadiness) already handles.
        /// </summary>
        public static int AllowedAdds(int level, bool petClass, bool selfHealer) =>
            petClass || selfHealer && level >= 30 ? 1 : 0;

        /// <summary>The rule applies to a solo bot (no party directive, no group) in a dungeon.</summary>
        public static bool Applies(bool solo, bool dungeon) => solo && dungeon;

        /// <summary>A camp is too dense when the bot has been at it this long and every live target it saw brought too many
        /// adds (and none was pullable).</summary>
        public static bool CampTooDense(int denseTargets, int pullableTargets, long denseSince, long now) =>
            denseTargets > 0 && pullableTargets == 0 && denseSince > 0 && now - denseSince >= DenseCampGiveUpMilliseconds;

        /// <summary>
        /// A solo bot with two or more on it and another aggressive monster about to join (idle, its aggro reach on the bot)
        /// steps back out of that monster's reach and fights there, while it still has the health to (below that the
        /// ordinary break-off runs instead).
        /// </summary>
        public static bool ShouldFightingRetreat(int attackers, int idleNearby, int health) =>
            attackers >= 2 && idleNearby >= 1 && health >= FightingRetreatMinimumHealth;

        /// <summary>What a solo bot does about the first monster whose aggro reaches its approach to the room.</summary>
        public static SoloApproachAction DecideApproach(ConColor threatCon, ConColor maximumCon, int adds, int allowedAdds,
            bool readyToFight)
        {
            if (threatCon > maximumCon && threatCon >= ConColor.ORANGE || adds > allowedAdds)
                return SoloApproachAction.SkipCamp;
            return readyToFight ? SoloApproachAction.Pull : SoloApproachAction.Rest;
        }

        /// <summary>
        /// On the way out of Darkness Falls the bot cannot give a camp up: a monster in reach of the exit route that it can
        /// take (orange or easier, at most one more add than it accepts at a camp) is pulled on its own terms, after a rest
        /// when hurt; anything worse is walked on past as before. Sandbox dfsolo 2026-12-04: 8 of 12 solo DF deaths were
        /// level 47-50 bots on "Returning to own Darkness Falls exit", walking into cambions and naburite drinkers hurt.
        /// </summary>
        public static SoloApproachAction DecideExit(ConColor threatCon, int adds, int allowedAdds, bool readyToFight)
        {
            if (threatCon > ConColor.ORANGE || adds > allowedAdds + 1)
                return SoloApproachAction.WalkOn;
            return readyToFight ? SoloApproachAction.Pull : SoloApproachAction.Rest;
        }
    }

    public enum SoloApproachAction { Pull, Rest, SkipCamp, WalkOn }
}
