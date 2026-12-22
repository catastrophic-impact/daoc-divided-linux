using System;
using System.Collections;
using DOL.GS;
using DOL.GS.Spells;
using DOL.Events;
using DOL.GS.PacketHandler;

namespace DOL.GS.RealmAbilities.Statics
{
	public abstract class GenericBase : GameStaticItem 
    {
		protected abstract string GetStaticName();
		protected abstract ushort GetStaticModel();
		protected abstract ushort GetStaticEffect();
		protected GamePlayer m_caster;
		protected uint m_lifeTime;
		protected ushort m_radius;
		protected uint m_pulseFrequency;
		int currentTick = 0;
		int currentPulse = 0;
		protected int getCurrentPulse ()
		{return currentPulse;}
		
		public void CreateStatic(GamePlayer caster, Point3D gt, uint lifeTime, uint pulseFrequency, ushort radius) 
        {
			m_lifeTime = lifeTime;
			m_caster = caster;
			m_radius = radius;
			m_pulseFrequency = pulseFrequency;
			this.Name = GetStaticName();
			this.Model = GetStaticModel();
			this.X = gt.X;
			this.Y = gt.Y;
			this.Z = gt.Z;
			this.CurrentRegionID = m_caster.CurrentRegionID;
			this.Level = caster.Level;
            this.Realm = caster.Realm;
            this.AddToWorld();
		}
		private ECSGameTimer m_pulseTimer;
		private GamePlayer m_registeredCaster;

		public override bool AddToWorld()
		{
			if (!base.AddToWorld())
				return false;

			try
			{
				if (m_caster != null)
				{
					GameEventMgr.AddHandler(m_caster, GamePlayerEvent.RemoveFromWorld, PlayerLeftWorld);
					m_registeredCaster = m_caster;
				}
				m_pulseTimer = new ECSGameTimer(this, PulseTimer);
				m_pulseTimer.Start(1000);
				return true;
			}
			catch
			{
				RemoveFromWorld(0);
				throw;
			}
		}

		// Both RemoveFromWorld() and GameStaticItem.Delete() dispatch to this overload.
		public override bool RemoveFromWorld(int respawnSeconds)
		{
			try
			{
				return base.RemoveFromWorld(respawnSeconds);
			}
			finally
			{
				if (ObjectState != eObjectState.Active || CurrentRegion == null)
				{
					ECSGameTimer timer = m_pulseTimer;
					m_pulseTimer = null;
					timer?.Stop();
					if (m_registeredCaster != null)
					{
						GameEventMgr.RemoveHandler(m_registeredCaster, GamePlayerEvent.RemoveFromWorld, PlayerLeftWorld);
						m_registeredCaster = null;
					}
				}
			}
		}

		protected virtual int PulseTimer(ECSGameTimer timer)
		{
			// A stopped timer may already have been selected for this service tick.
			if (timer != m_pulseTimer)
				return 0;

			if (currentTick >= m_lifeTime || m_caster == null || ObjectState != eObjectState.Active)
			{
				RemoveFromWorld();
				return 0;
			}
			if (currentTick%m_pulseFrequency==0){
				currentPulse++;
				foreach(GamePlayer target in this.GetPlayersInRadius(m_radius)) 
                {
					CastSpell(target);
				}
				foreach (GameNPC npc in this.GetNPCsInRadius(m_radius))	
                {
					CastSpell(npc);
				}
			}
			
			currentTick++;
			return 1000;
		}
		protected virtual void PlayerLeftWorld(DOLEvent e, object sender, EventArgs args)
		{
			GamePlayer player = (GamePlayer)sender;
			if (this.m_caster == player)
            {
				currentTick = (int)m_lifeTime;
			}
		}
		protected abstract void CastSpell (GameLiving target);		
	}
}

