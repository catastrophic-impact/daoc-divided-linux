using System;
using System.Collections.Generic;
using System.Linq;
using DOL.Database;
using DOL.GS.Spells;

namespace DOL.GS.RealmAbilities
{
    /// <summary>
    /// Savage RR5 Blissful Ignorance (daoc.gg ra 301): instantly starts every trained Savagery self ability with no
    /// health cost. 1.122b raised the reuse to 10 minutes.
    /// </summary>
    public class BlissfulIgnoranceAbility : RR5RealmAbility
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public const int DURATION = 30 * 1000;
        public const string SpellLineKey = "Savagery";

        public BlissfulIgnoranceAbility(DbAbility dba, int level) : base(dba, level) { }

        public override void Execute(GameLiving living)
        {
            if (CheckPreconditions(living, DEAD | SITTING | MEZZED | STUNNED)) return;

            SpellLine line = SkillBase.GetSpellLine(SpellLineKey);
            int spec = living is GamePlayer player ? player.GetSpellLine(SpellLineKey)?.Level ?? 0 : living.GetBaseSpecLevel(SpellLineKey);
            foreach (Spell spell in TrainedSelfSpells(SkillBase.GetSpellList(SpellLineKey), spec))
            {
                try
                {
                    (ScriptMgr.CreateSpellHandler(living, FreeCopy(spell), line) as SpellHandler)?.StartSpell(living);
                }
                catch (Exception e)
                {
                    if (log.IsErrorEnabled)
                        log.Error("Blissful Ignorance could not start " + spell.Name, e);
                }
            }
            DisableSkill(living);
        }

        /// <summary>The highest trained self spell of each Savagery spell group.</summary>
        public static List<Spell> TrainedSelfSpells(IEnumerable<Spell> lineSpells, int specLevel) => lineSpells
            .Where(s => s != null && s.Group != 0 && s.Target == eSpellTarget.SELF && s.Level <= specLevel)
            .GroupBy(s => s.Group)
            .Select(g => g.OrderByDescending(s => s.Level).First())
            .ToList();

        /// <summary>
        /// The same spell with no health cost. It keeps its spell ID and groups, so it refreshes the real buff instead of
        /// stacking with it; copies that all had ID 0 replaced each other and left only the last buff running.
        /// </summary>
        public static Spell FreeCopy(Spell spell) => new(new DbSpell
        {
            SpellID = spell.ID,
            Name = spell.Name,
            Description = spell.Description,
            Icon = spell.Icon,
            ClientEffect = spell.ClientEffect,
            TooltipId = (ushort)spell.InternalID,
            Type = spell.SpellType.ToString(),
            Target = eSpellTarget.SELF.ToString(),
            Value = spell.Value,
            Damage = spell.Damage,
            DamageType = (int)spell.DamageType,
            Duration = spell.Duration / 1000,
            SpellGroup = spell.Group,
            EffectGroup = spell.EffectGroup,
            Power = 0,
            MoveCast = true,
            Uninterruptible = true,
        }, spell.Level);

        public override int GetReUseDelay(int level) => 600;

        public override void AddEffectsInfo(IList<string> list)
        {
            list.Add("Instantly activates all of your trained Savagery abilities without their health cost.");
            list.Add("");
            list.Add("Target: Self");
            list.Add("Casting time: Instant");
        }
    }
}
