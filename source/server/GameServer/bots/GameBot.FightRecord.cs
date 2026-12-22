using System;
using DOL.Events;

namespace DOL.GS
{
    /// <summary>
    /// The fight record (<see cref="CompanionFightRecord"/>) of a bot in a player's group: companions, /spawn helpers and
    /// gamebots the player leads. Created on the first fight; bots no player leads never get one.
    /// </summary>
    public partial class GameBot
    {
        private CompanionFightRecord _fightRecord;

        internal CompanionFightRecord FightRecord => _fightRecord;

        private bool FightingForRecord => InCombat || PlayerGroupLeader?.InCombat == true;

        /// <summary>One brain turn (BotBrain.Gate).</summary>
        internal void RecordFightTurn(string gate)
        {
            if (!IsPlayerLedGroup)
                return;
            bool fighting = FightingForRecord;
            if (!fighting)
                return;
            (_fightRecord ??= new CompanionFightRecord()).Turn(GameLoop.GameLoopTime, true, gate, IsMezzed);
        }

        private void RecordFightCast(Spell spell)
        {
            if (spell == null || !IsPlayerLedGroup || !FightingForRecord)
                return;
            bool cure = spell.SpellType.ToString().StartsWith("Cure", StringComparison.Ordinal);
            (_fightRecord ??= new CompanionFightRecord()).Cast(GameLoop.GameLoopTime, true,
                CompanionFightRecord.Classify(spell.IsHarmful, spell.IsHealing, cure), spell.Name);
        }

        public override void Notify(DOLEvent e, object sender, EventArgs args)
        {
            if (e == GameLivingEvent.AttackFinished && sender == this && IsPlayerLedGroup &&
                args is AttackFinishedEventArgs { AttackData: AttackData attack } && attack.Attacker == this && attack.IsHit && FightingForRecord)
            {
                bool hit = attack.AttackResult is eAttackResult.HitUnstyled or eAttackResult.HitStyle;
                (_fightRecord ??= new CompanionFightRecord()).Swing(GameLoop.GameLoopTime, true, hit);
            }
            base.Notify(e, sender, args);
        }
    }
}
