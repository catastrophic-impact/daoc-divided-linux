using System;
using System.Numerics;
using DOL.GS;

namespace DOL.AI.Brain
{
    /// <summary>
    /// daoc-divided-linux: a caster or healer makes a short move away from the players and bots attacking it, mostly once
    /// they are stunned, mesmerized, rooted or snared (owner 2026-12-31). It stays in group range; from an enemy caster
    /// near the edge of its range the same move sometimes takes it out of reach.
    /// </summary>
    public partial class BotBrain
    {
        private const int StepThreatMemoryMilliseconds = 8_000;
        /// <summary>After a move the bot does not walk straight back into formation.</summary>
        private const int StepHoldMilliseconds = 6_000;

        private GameLiving _stepThreat;
        private long _stepThreatSeen;
        private long _nextPvpStepLook;
        private long _pvpStepUntil;
        private long _pvpStepHoldUntil;

        private bool HoldsAfterPvpStep => GameLoop.GameLoopTime < _pvpStepHoldUntil &&
            AssistedPlayer is { } leader && leader.CurrentRegionID == Body.CurrentRegionID &&
            Body.IsWithinRadius(leader, BotPvpSupport.GroupRange);

        /// <summary>True while the move owns the bot's turn.</summary>
        private bool TryPvpStepAway()
        {
            GameBot bot = BotBody;
            if (bot?.CharacterClass == null || !BotPvpSupport.KeepsDistance((eCharacterClass)bot.CharacterClass.ID))
                return false;
            long now = GameLoop.GameLoopTime;
            if (now < _pvpStepUntil)
            {
                if (bot.IsMoving && !bot.IsCrowdControlled)
                    return true;
                _pvpStepUntil = 0;
            }
            NoteStepThreat(now);
            if (now < _nextPvpStepLook || _stepThreat is not { IsAlive: true } threat || now - _stepThreatSeen > StepThreatMemoryMilliseconds ||
                threat.CurrentRegionID != bot.CurrentRegionID)
                return false;
            // Never during a cast, and not a bot that is fighting in melee.
            if (bot.IsCasting || bot.HasCastWaiting() || bot.IsIncapacitated || bot.MaxSpeed <= 0 || bot.IsStealthed ||
                bot.IsUnderwater || bot.IsOnHorse || bot.IsAttacking && !PrefersCurrentSpellRange() && !HoldsExclusiveSupportRole())
                return false;
            _nextPvpStepLook = now + Util.Random(3_000, 5_000);
            if (IsHealer && GroupInEmergency())
                return false;
            bool held = threat.IsStunned || threat.IsMezzed ||
                threat.effectListComponent.ContainsEffectForEffectType(eEffect.MovementSpeedDebuff);
            if (!BotPvpSupport.StepsAway(held, Util.RandomDouble()) || PathfindingProvider.Instance is not { IsAvailable: true })
                return false;

            Vector2 self = new(bot.X, bot.Y), away = self - new Vector2(threat.X, threat.Y);
            if (away.LengthSquared() < 1)
                return false;
            away = Vector2.Normalize(away);
            Vector2? group = GroupCentre();
            Vector3 from = new(bot.X, bot.Y, bot.Z);
            // Straight away first, a little to one side or the other, then wider.
            float side = Util.Chance(50) ? 1 : -1;
            foreach (float turn in new[] { 0.3f * side, -0.3f * side, 1.0f * side, -1.0f * side })
            {
                Vector2 spot = self + Vector2.Transform(away, Matrix3x2.CreateRotation(turn)) * BotPvpSupport.StepDistance;
                if (group is Vector2 centre && !BotPvpSupport.StaysWithGroup(Vector2.Distance(spot, centre), Vector2.Distance(self, centre)) ||
                    ReachableLeg(bot, from, new(spot.X, spot.Y, from.Z)) is not Vector3 end)
                    continue;
                bot.StopAttack();
                bot.StopFollowing();
                bot.PathTo(end, bot.MaxSpeed);
                int travel = (int)(Vector2.Distance(self, spot) * 1000 / bot.MaxSpeed) + 40;
                _pvpStepUntil = now + travel;
                _pvpStepHoldUntil = now + travel + StepHoldMilliseconds;
                AutonomousLivingServer.Later(bot, travel, () => bot.Brain == this && bot.IsAlive,
                    () => NextThinkTick = GameLoop.GameLoopTime);
                return true;
            }
            return false;
        }

        private void NoteStepThreat(long now)
        {
            GameLiving nearest = null;
            foreach (GameLiving attacker in Body.attackComponent.AttackerTracker.Attackers)
                if (BotHesitation.Enemy(Body, attacker) && attacker.CurrentRegionID == Body.CurrentRegionID &&
                    (nearest == null || Body.GetDistanceTo(attacker) < Body.GetDistanceTo(nearest)))
                    nearest = attacker;
            if (nearest == null)
                return;
            _stepThreat = nearest;
            _stepThreatSeen = now;
        }

        private bool GroupInEmergency()
        {
            if (Body.Group is not Group group)
                return false;
            foreach (GameLiving member in group.GetMembersInTheGroup())
                if (member != Body && member is { IsAlive: true } && member.HealthPercent < BotPvpSupport.EmergencyBelow &&
                    InSupportReach(member))
                    return true;
            return false;
        }

        /// <summary>The player a bot group follows, else the middle of the other group members here; null alone.</summary>
        private Vector2? GroupCentre()
        {
            if (AssistedPlayer is { IsAlive: true } leader && leader.CurrentRegionID == Body.CurrentRegionID)
                return new Vector2(leader.X, leader.Y);
            if (Body.Group is not Group group)
                return null;
            Vector2 sum = default;
            int count = 0;
            foreach (GameLiving member in group.GetMembersInTheGroup())
                if (member != Body && member is { IsAlive: true } && member.CurrentRegionID == Body.CurrentRegionID)
                {
                    sum += new Vector2(member.X, member.Y);
                    count++;
                }
            return count > 0 ? sum / count : null;
        }
    }
}
