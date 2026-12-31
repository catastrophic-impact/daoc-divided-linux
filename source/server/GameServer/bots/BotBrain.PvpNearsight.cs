using System.Linq;
using DOL.GS;

namespace DOL.AI.Brain
{
    public partial class BotBrain
    {
        private long _nextPvpNearsight;

        /// <summary>Nearsight matters against those who fight from range: casters and archers.</summary>
        public static bool WorthNearsighting(eCharacterClass characterClass) =>
            BotIncomingFireReaction.IsPureCaster(characterClass) ||
            characterClass is eCharacterClass.Scout or eCharacterClass.Hunter or eCharacterClass.Ranger;

        /// <summary>
        /// daoc-divided-linux: a bot that knows Nearsight puts it on an enemy player's or bot's caster or archer (owner
        /// 2026-12-31). The nearest one in range not already nearsighted or remembered immune (BotCcMemory).
        /// </summary>
        private bool TryPvpNearsight()
        {
            if (Body.IsCasting || Body.IsIncapacitated || Body.HasCastWaiting() || GameLoop.GameLoopTime < _nextPvpNearsight)
                return false;
            _nextPvpNearsight = GameLoop.GameLoopTime + 3000;
            Spell spell = (Body.HarmfulSpells ?? Enumerable.Empty<Spell>()).Concat(Body.InstantHarmfulSpells ?? Enumerable.Empty<Spell>())
                .Where(s => s?.SpellType == eSpellType.Nearsight && s.Level <= Body.Level &&
                    Body.GetSkillDisabledDuration(s) <= 0 && Body.Mana >= BotBody.PowerCost(s) &&
                    (s.CastTime <= 0 || s.Uninterruptible || !Body.IsBeingInterrupted))
                .OrderByDescending(s => s.Level).FirstOrDefault();
            if (spell == null || !BotHesitation.InPvpFight(BotBody))
                return false;
            int range = spell.CalculateEffectiveRange(Body);
            ushort scan = (ushort)System.Math.Clamp(range, 0, ushort.MaxValue);
            GameLiving target = Body.GetNPCsInRadius(scan).Cast<GameLiving>().Concat(Body.GetPlayersInRadius(scan))
                .Where(t => t is IGamePlayer { CharacterClass: { } c } && WorthNearsighting((eCharacterClass)c.ID) &&
                    !t.IsStealthed && !t.IsMezzed && BotSiegeRuntime.LegalEnemy(Body, t) &&
                    CompanionEngagementMode.Allows(Body, t) && !BotPvpCrowdControl.Protected(Body, t) &&
                    NeedsOffensiveSpellApplication(t, spell))
                .OrderBy(Body.GetDistanceTo).FirstOrDefault(t => BotSiegeRuntime.Visible(Body, t));
            if (target == null)
                return false;
            GameObject previous = Body.TargetObject;
            Body.TargetObject = target;
            if (spell.CastTime > 0)
            {
                Body.StopMovingOnPath();
                Body.StopMoving();
            }
            if (CheckOffensiveSpells(spell))
                return true;
            Body.TargetObject = previous;
            return false;
        }
    }
}
