namespace DOL.GS.Spells
{
	[SpellHandler(eSpellType.DirectDamage)]
	public class DirectDamageSpellHandler : SpellHandler
	{
		public override string ShortDescription => $"Inflicts {Spell.Damage} {Spell.DamageTypeToString()} damage to the target.";

		public DirectDamageSpellHandler(GameLiving caster, Spell spell, SpellLine line) : base(caster, spell, line) { }

		/// <summary>
		/// Execute direct damage spell
		/// </summary>
		/// <param name="target"></param>
		public override void FinishSpellCast(GameLiving target)
		{
			m_caster.Mana -= PowerCost(target);
			base.FinishSpellCast(target);
		}

		/// <summary>
		/// DR-619: live's ground-target "storm" nukes (Wizard Earth Eddies line, Eldritch Spheres, Runemaster Marks) blow
		/// shortly after the cast ends (550 ms, the daoc.gg storm pulse; owner pick 2026-12-05); ours hit at once. A
		/// ground-target damage spell with the custom value "ImpactDelayMs" now hits that many milliseconds after the cast,
		/// on the spot the ground target had when the cast ended. A spell without the value, or not a ranged ground-target
		/// spell, is unchanged.
		/// </summary>
		public const string ImpactDelayParam = "ImpactDelayMs";

		public static int ImpactDelayMs(Spell spell) =>
			spell is { Target: eSpellTarget.AREA, Range: > 0 } &&
			spell.TryGetParamSingle(ImpactDelayParam, out int ms) is CustomParamsExtensions.RetrievalResult.Success
				or CustomParamsExtensions.RetrievalResult.SuccessFromConversion && ms > 0
				? ms
				: 0;

		/// <summary>
		/// Whether a delayed blast still goes off. It does not when the caster has died meanwhile (owner rule 2026-12-05),
		/// has left the world (logged out, linkdead and removed) or has gone to another region.
		/// Pure.
		/// </summary>
		public static bool ImpactLands(bool casterInWorld, bool casterAlive, ushort regionAtCast, ushort regionNow) =>
			casterInWorld && casterAlive && regionAtCast == regionNow;

		/// <summary>The pending blast of a delayed ground spell, or null.</summary>
		public ECSGameTimer PendingImpact { get; private set; }
		private ushort _impactRegion;
		private bool _impactNow;

		public override bool StartSpell(GameLiving target)
		{
			int delay = _impactNow ? 0 : ImpactDelayMs(Spell);

			if (delay <= 0 || !Caster.GroundTarget.IsValid)
				return base.StartSpell(target);

			Target ??= target;
			PinAreaCenter(new Point3D(Caster.GroundTarget.X, Caster.GroundTarget.Y, Caster.GroundTarget.Z));
			_impactRegion = Caster.CurrentRegionID;
			PendingImpact = new ECSGameTimer(Caster, Impact, delay);
			return true;
		}

		/// <summary>The delayed blast. Public so tests can set it off without waiting for the game loop.</summary>
		public int Impact(ECSGameTimer timer)
		{
			PendingImpact = null;

			if (!ImpactLands(Caster.ObjectState is GameObject.eObjectState.Active, Caster.IsAlive, _impactRegion, Caster.CurrentRegionID))
				return 0;

			_impactNow = true;

			try
			{
				StartSpell(Target);
			}
			finally
			{
				_impactNow = false;
			}

			return 0;
		}

		/// <summary>
		/// Calculates the base 100% spell damage which is then modified by damage variance factors
		/// </summary>
		/// <returns></returns>
		public override double CalculateDamageBase(GameLiving target)
		{
			GamePlayer player = Caster as GamePlayer;

			// % damage procs
			if (Spell.Damage < 0)
			{
				double spellDamage = 0;

				if (player != null)
				{
					// This equation is used to simulate live values - Tolakram
					spellDamage = (target.MaxHealth * -Spell.Damage * .01) / 2.5;
				}

				if (spellDamage < 0)
					spellDamage = 0;

				return spellDamage;
			}

			return base.CalculateDamageBase(target);
		}

		public override double DamageCap(double effectiveness)
		{
			if (Spell.Damage < 0)
			{
				return (Target.MaxHealth * -Spell.Damage * .01) * 3.0 * effectiveness;
			}

			return base.DamageCap(effectiveness);
		}

		public override void OnDirectEffect(GameLiving target)
		{
			if (target == null)
				return;

			// 1.65 compliance. No LoS check on PBAoE or AoE spells.
			if (Spell.Target is eSpellTarget.CONE)
			{
				if (!Caster.castingComponent.StartEndOfCastLosCheck(target, this))
					DealDamage(target);
			}
			else
				DealDamage(target);
		}

		public override void OnEndOfCastLosCheck(GameLiving target, LosCheckResponse response)
		{
			if (response is LosCheckResponse.True)
				DealDamage(target);
		}

		protected virtual void DealDamage(GameLiving target)
		{
			if (!target.IsAlive || target.ObjectState is not GameObject.eObjectState.Active)
				return;

			AttackData ad = CalculateDamageToTarget(target);
			SendDamageMessages(ad);
			DamageTarget(ad, true);
			target.StartDamageInterruptTimer(target.SpellInterruptDuration, ad);
		}
	}
}
