using DOL.GS.PacketHandler;

namespace DOL.GS.Spells
{
    [SpellHandler(eSpellType.Lifedrain)]
    public class LifedrainSpellHandler : DirectDamageSpellHandler
    {
        public override string ShortDescription => $"Inflicts {Spell.Damage} {Spell.DamageTypeToString()} damage and heals for {Spell.LifeDrainReturn}% of the damage dealt.";
        protected override bool IsDualComponentSpell => true;

        public LifedrainSpellHandler(GameLiving caster, Spell spell, SpellLine line) : base(caster, spell, line) { }

        protected override void DealDamage(GameLiving target)
        {
            if (target == null || !target.IsAlive || target.ObjectState != GameLiving.eObjectState.Active) return;

            // calc damage and healing
            AttackData ad = CalculateDamageToTarget(target);
            // "Your life energy is stolen!"
            MessageToLiving(target, Spell.Message1, eChatType.CT_Spell);
            SendDamageMessages(ad);
            DamageTarget(ad, true);
            StealLife(ad);
            target.StartDamageInterruptTimer(target.SpellInterruptDuration, ad);
        }

        /// <summary>
        /// Uses percent of damage to heal the caster
        /// </summary>
        public virtual void StealLife(AttackData ad)
        {
            if (ad == null) return;
            if (!m_caster.IsAlive) return;

            int heal = (ad.Damage + ad.CriticalDamage) * LifetapRules.ReturnPercent(m_caster, ad.Target, m_spellLine, m_spell.LifeDrainReturn) / 100;

            /*
            if (m_caster.IsDiseased)
            {
                MessageToCaster("You are diseased!", eChatType.CT_SpellResisted);
                heal >>= 1;
            }*/

            if (heal <= 0) return;
            heal = m_caster.ChangeHealth(m_caster, eHealthChangeType.Spell, heal);

            if (heal > 0)
            {
                MessageToCaster(CasterSentence(m_caster, $"steal {Points(heal, "hit")}.", $"steals {Points(heal, "hit")}."), eChatType.CT_Spell);
            }
            else
            {
                MessageToCaster(CasterSentence(m_caster, "cannot absorb any more life.", "cannot absorb any more life."), eChatType.CT_SpellResisted);
            }
        }
    }
}
