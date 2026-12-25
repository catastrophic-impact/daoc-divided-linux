using DOL.GS.PacketHandler;

namespace DOL.GS
{
    public class ProcECSGameEffect : ECSGameSpellEffect
    {
        public ProcECSGameEffect(in ECSGameEffectInitParams initParams)
            : base(initParams) { }

        // daoc-divided-linux: a proc buff's Spell.Value is the ID of the spell it triggers, so the base comparison ranked
        // procs by ID number (an 11% haste proc beat a 25% one). Compare the triggered spells (same fix as OpenDAoC).
        public override bool IsBetterThan(ECSGameEffect effect)
        {
            if (effect is ProcECSGameEffect { SpellHandler: Spells.BaseProcSpellHandler { ProcSpell: { } other } } &&
                SpellHandler is Spells.BaseProcSpellHandler { ProcSpell: { } own })
                return Stronger(own, Effectiveness, other, effect.Effectiveness);

            return base.IsBetterThan(effect);
        }

        /// <summary>By the triggered spells' strength, or by their damage when either has none. Pure.</summary>
        public static bool Stronger(Spell own, double ownEffectiveness, Spell other, double otherEffectiveness) =>
            own.Value > 0 && other.Value > 0
                ? own.Value * ownEffectiveness >= other.Value * otherEffectiveness
                : own.Damage * ownEffectiveness >= other.Damage * otherEffectiveness;

        public override void OnStartEffect()
        {
            eChatType chatType = eChatType.CT_SpellPulse;
            if (SpellHandler.Spell.Pulse == 0)
            {
                chatType = eChatType.CT_Spell;
            }
            
            // "A crystal shield covers you."
            // "A crystal shield covers {0}'s skin."
            OnEffectStartsMsg(true, false, true);

            //GameEventMgr.AddHandler(effect.Owner, EventType, new DOLEventHandler(EventHandler));
        }

        public override void OnStopEffect()
        {
            // "Your crystal shield fades."
            // "{0}'s crystal shield fades."
            OnEffectExpiresMsg(true, false, true);

        }
    }
}
