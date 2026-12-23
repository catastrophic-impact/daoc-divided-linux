using DOL.Database;
using DOL.GS.PacketHandler;

namespace DOL.GS.Keeps
{
	public class FrontiersPortalStone : GameStaticItem, IKeepItem
	{
		private string m_templateID = string.Empty;
		public string TemplateID
		{
			get { return m_templateID; }
		}

		private GameKeepComponent m_component;
		public GameKeepComponent Component
		{
			get { return m_component; }
			set { m_component = value; }
		}

		private DbKeepPosition m_position;
		public DbKeepPosition Position
		{
			get { return m_position; }
			set { m_position = value; }
		}

		public void LoadFromPosition(DbKeepPosition pos, GameKeepComponent component)
		{
			if (component.Keep.DBKeep.BaseLevel < 50)
				return;
			m_component = component;
			PositionMgr.LoadKeepItemPosition(pos, this);
			this.m_component.Keep.TeleportStone = this;
			this.AddToWorld();
		}

		public void MoveToPosition(DbKeepPosition position)
		{ }

		// A few NF stones are standalone WorldObjects inside capturable keeps. Resolve
		// the live keep just like a component stone, including after a change of owner.
		private AbstractGameKeep ControllingKeep
		{
			get
			{
				if (Component != null)
					return Component.Keep;
				if (CurrentRegionID == DefaultKeepManager.DEFAULT_FRONTIERS_REGION && CurrentZone is Zone zone)
				{
					foreach (IArea area in zone.GetAreasOfSpot(this))
						if (area is KeepArea { Keep: GameKeep keep })
							return keep;
				}
				return null;
			}
		}

		private eRealm BorderRealm
		{
			get
			{
				if (CurrentRegionID != DefaultKeepManager.DEFAULT_FRONTIERS_REGION || CurrentZone is not Zone zone)
					return base.Realm;
				if (zone.Realm != eRealm.None)
					return zone.Realm;
				if (base.Realm != eRealm.None)
					return base.Realm;

				// The six NF border zones and their portal stones are neutral in the shipped world.
				return zone.ID switch
				{
					169 or 170 => eRealm.Midgard,  // Yggdra Forest, Uppland
					173 or 174 => eRealm.Hibernia, // Cruachan Gorge, Mount Collory
					175 or 176 => eRealm.Albion,   // Snowdonia, Forest Sauvage
					_ => eRealm.None
				};
			}
		}

		public override eRealm Realm => ControllingKeep?.Realm ?? BorderRealm;

		internal static string KeepRefusal(AbstractGameKeep keep, eRealm realm)
		{
			if (keep.Realm != realm)
				return "Your realm must control " + keep.Name + " to teleport.";
			if (keep is GameKeep fort)
			{
				if (fort.InCombat)
					return "You can't teleport while " + fort.Name + " is under attack.";
				if (!fort.OwnsAllTowers)
					return "Your realm must control all the towers of " + fort.Name + " to teleport.";
			}
			return null;
		}

		internal string SourceRefusal(eRealm realm)
		{
			if (ControllingKeep is AbstractGameKeep keep)
				return KeepRefusal(keep, realm);
			return BorderRealm == realm ? null : "This portal stone does not belong to your realm.";
		}

		public override string Name
		{
			get { return "Frontiers Portal Stone"; }
		}

		public override ushort Model
		{
			get { return 2603; }
		}

		public override bool Interact(GamePlayer player)
		{
			if (!base.Interact(player))
				return false;

			//For players in frontiers only
			if (GameServer.KeepManager.FrontierRegionsList.Contains(player.CurrentRegionID))
			{
				if (player.Client.Account.PrivLevel == (int)ePrivLevel.Player)
				{
					string refusal = GameRelic.IsPlayerCarryingRelic(player) ? GameRelic.CarrierPortRefusal : SourceRefusal(player.Realm);
					if (refusal != null)
					{
						player.Out.SendMessage(refusal, eChatType.CT_System, eChatLoc.CL_SystemWindow);
						return false;
					}
				}

				// open up the warmap window

				if (player.Client.Version >= GameClient.eClientVersion.Version1127)
				{
					// 1.127+ clients open a war map only for dialog code 0x26, with the map in data1.
					// Other codes are shown as an ordinary (here empty) dialog.
					ushort map = player.Realm switch
					{
						eRealm.Midgard => 2,
						eRealm.Hibernia => 3,
						_ => 1
					};

					player.Out.SendDialogBox(eDialogCode.WarmapWindow, map, 0, 0, 0, eDialogType.Warmap, false, "");
				}
				else
				{
					eDialogCode code = eDialogCode.WarmapWindowAlbion;
					switch (player.Realm)
					{
						case eRealm.Albion: code = eDialogCode.WarmapWindowAlbion; break;
						case eRealm.Midgard: code = eDialogCode.WarmapWindowMidgard; break;
						case eRealm.Hibernia: code = eDialogCode.WarmapWindowHibernia; break;
					}

					player.Out.SendDialogBox(code, 0, 0, 0, 0, eDialogType.Warmap, false, "");
				}
			}

			//if no component assigned, teleport to the border keep
			if (Component == null && GameServer.KeepManager.FrontierRegionsList.Contains(player.CurrentRegionID) == false)
			{
				GameServer.KeepManager.ExitBattleground(player);
			}

			return true;
		}

		public void GetTeleportLocation(out int x, out int y)
		{
			ushort originalHeading = Heading;
			Heading = (ushort)Util.Random((Heading - 500), (Heading + 500));
			int distance = Util.Random(50, 150);
            Point2D portloc = this.GetPointFromHeading( this.Heading, distance );
            x = portloc.X;
            y = portloc.Y;
			Heading = originalHeading;
		}

		public class TeleporterEffect : GameNPC
		{
			public TeleporterEffect()
				: base()
			{
				m_name = "teleport spell effect";
				m_flags = eFlags.PEACE | eFlags.DONTSHOWNAME;
				m_size = 255;
				m_model = 0x783;
				MaxSpeedBase = 0;
			}
		}

		#region Teleporter Effect

		protected TeleporterEffect sfx;

		public override bool AddToWorld()
		{
			if (!base.AddToWorld()) return false;
			TeleporterEffect mob = new TeleporterEffect();
			mob.CurrentRegion = this.CurrentRegion;
			mob.X = this.X;
			mob.Y = this.Y;
			mob.Z = this.Z;
			mob.Heading = this.Heading;
			mob.Health = mob.MaxHealth;
			mob.MaxSpeedBase = 0;
			if (mob.AddToWorld())
				sfx = mob;
			return true;
		}

		public override bool RemoveFromWorld()
		{
			if (!base.RemoveFromWorld()) return false;
			if (sfx != null)
				sfx.Delete();
			return true;
		}
		#endregion
	}
}
