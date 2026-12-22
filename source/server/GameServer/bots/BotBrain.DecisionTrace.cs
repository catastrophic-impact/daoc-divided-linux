using DOL.GS;

namespace DOL.AI.Brain
{
    /// <summary>
    /// Which part of <see cref="Think"/> took the bot's last turn. Think is a chain of early returns, and the first one
    /// that acts owns the whole turn, so "my companion stands there doing nothing" used to be unanswerable without a
    /// debugger. Every early return now names itself (a short gate key), and <c>/bots why</c> turns the last gate plus
    /// the bot's live state into one plain sentence (<see cref="CompanionWhy"/>). Never changes a decision.
    /// </summary>
    public partial class BotBrain
    {
        private string _lastGate;
        private long _lastGateAt;

        /// <summary>The gate key that took the last Think turn ("fsm" = the ordinary combat/follow state machine).</summary>
        public string LastGate => _lastGate;

        /// <summary>GameLoop time of <see cref="LastGate"/>.</summary>
        public long LastGateAt => _lastGateAt;

        private void Gate(string gate)
        {
            _lastGate = gate;
            _lastGateAt = GameLoop.GameLoopTime;
            BotBody?.RecordFightTurn(gate);
        }

        /// <summary>The live facts <c>/bots why</c> explains.</summary>
        public CompanionWhy.Facts WhyFacts()
        {
            GameBot bot = BotBody;
            GameLiving target = Body.TargetObject as GameLiving;
            GameLiving leaderTarget = AssistedPlayer?.TargetObject as GameLiving;
            return new CompanionWhy.Facts(
                Name: Body.Name,
                Alive: Body.IsAlive,
                Mezzed: Body.IsMezzed,
                Stunned: Body.IsStunned,
                Silenced: Body.IsSilenced,
                Gate: _lastGate,
                GateAgeMs: _lastGate == null ? long.MaxValue : GameLoop.GameLoopTime - _lastGateAt,
                State: FSM?.GetCurrentState()?.StateType.ToString(),
                CastingSpell: Body.IsCasting ? Body.castingComponent?.SpellHandler?.Spell?.Name : null,
                CastingAt: Body.IsCasting ? Body.castingComponent?.SpellHandler?.Target?.Name : null,
                Attacking: Body.attackComponent?.AttackState == true,
                TargetName: target is { IsAlive: true } ? target.Name : null,
                TargetMezzed: target is { IsAlive: true, IsMezzed: true },
                TargetDistance: target is { IsAlive: true } ? Body.GetDistanceTo(target) : -1,
                LeaderTargetName: leaderTarget is { IsAlive: true } && leaderTarget != Body ? leaderTarget.Name : null,
                LeaderTargetMezzed: leaderTarget is { IsAlive: true, IsMezzed: true },
                Resting: bot?.IsRecoveryResting == true,
                HealthPercent: Body.HealthPercent,
                ManaPercent: Body.ManaPercent,
                EndurancePercent: Body.EndurancePercent,
                Weapon: Body.ActiveWeapon?.Name,
                Stance: CompanionEngagementMode.StanceOf(Body, out GamePlayer leader),
                OwnStance: CompanionOrders.OwnStance(leader, Body.Name) != null,
                AssistName: CompanionOrders.AssistName(leader, Body.Name),
                Role: CompanionOrders.Role(leader, Body.Name));
        }
    }
}
