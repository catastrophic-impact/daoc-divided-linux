using System;
using DOL.Events;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
	public class GuildPlayerEvent : GamePlayerEvent
	{
		/// <summary>
		/// Constructs a new GamePlayer Event
		/// </summary>
		/// <param name="name">the event name</param>
		protected GuildPlayerEvent(string name) : base(name) { }
	}

	public class GuildEventHandler
	{
		private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

		[ScriptLoadedEvent]
		public static void OnScriptCompiled(DOLEvent e, object sender, EventArgs args)
		{
			GameEventMgr.AddHandler(GamePlayerEvent.NextCraftingTierReached, new DOLEventHandler(OnNextCraftingTierReached));
			// GameEventMgr.AddHandler(GamePlayerEvent.GainedExperience, new DOLEventHandler(XPGain));
			GameEventMgr.AddHandler(GamePlayerEvent.GainedRealmPoints, new DOLEventHandler(RealmPointsGain));
			GameEventMgr.AddHandler(GamePlayerEvent.GainedBountyPoints, new DOLEventHandler(BountyPointsGain));
			GameEventMgr.AddHandler(GamePlayerEvent.RRLevelUp, new DOLEventHandler(RealmRankUp));
			GameEventMgr.AddHandler(GamePlayerEvent.LevelUp, new DOLEventHandler(LevelUp));
		}

		[ScriptUnloadedEvent]
		public static void OnScriptUnloaded(DOLEvent e, object sender, EventArgs args)
		{
			GameEventMgr.RemoveHandler(GamePlayerEvent.NextCraftingTierReached, new DOLEventHandler(OnNextCraftingTierReached));
			GameEventMgr.RemoveHandler(GamePlayerEvent.GainedRealmPoints, new DOLEventHandler(RealmPointsGain));
			GameEventMgr.RemoveHandler(GamePlayerEvent.GainedBountyPoints, new DOLEventHandler(BountyPointsGain));
			// GameEventMgr.RemoveHandler(GamePlayerEvent.GainedExperience, new DOLEventHandler(XPGain));
			GameEventMgr.RemoveHandler(GamePlayerEvent.RRLevelUp, new DOLEventHandler(RealmRankUp));
			GameEventMgr.RemoveHandler(GamePlayerEvent.LevelUp, new DOLEventHandler(LevelUp));
		}

		#region Crafting Tier

		public static void OnNextCraftingTierReached(DOLEvent e, object sender, EventArgs args)
		{
			NextCraftingTierReachedEventArgs cea = args as NextCraftingTierReachedEventArgs;
			GamePlayer player = sender as GamePlayer;

			if (player != null && player.IsEligibleToGiveMeritPoints)
			{

				// skill  700 - 100 merit points
				// skill  800 - 200 merit points
				// skill  900 - 300 merit points
				// skill 1000 - 400 merit points
				if (cea.Points <= 1000 && cea.Points >= 700)
				{
					int meritpoints = cea.Points - 600;
					player.Guild.GainMeritPoints(meritpoints);
					player.Out.SendMessage("You have earned " + meritpoints + " merit points for your guild!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
				}
			}
		}

		#endregion Crafting Tier

		#region NPC Kill

		public static void MeritForNPCKilled(GamePlayer player, GameNPC npc, int meritPoints)
		{
			if (player.IsEligibleToGiveMeritPoints)
			{
				player.Guild.GainMeritPoints(meritPoints);
				player.Out.SendMessage("You have earned " + meritPoints + " merit points for your guild!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
			}

		}

		#endregion NPC Kill

		#region LevelUp

        // Patch 1.76 gives only the endpoints. Fit the existing quadratic to 253 at 50,
        // retaining integer truncation (6 at 2, 100 at 25).
        internal static int MeritForLevel(int level) => level < 2 ? 0 : 3 * level + 103 * level * level / 2500;

        public static void LevelUp(DOLEvent e, object sender, EventArgs args)
        {
            if (sender is GamePlayer player)
                AwardProgressMerit(player, MeritForLevel(player.Level));
        }

        public static void MasterLevelUp(GamePlayer player) => AwardProgressMerit(player, 20 * player.MLLevel);

        private static void AwardProgressMerit(GamePlayer player, int points)
        {
            if (points <= 0 || player.Guild is not Guild guild || !player.IsEligibleToGiveMeritPoints)
                return;

            guild.GainMeritPoints(points);
            player.Out.SendMessage($"You have earned {points} merit points for your guild!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
        }

		#endregion LevelUp

		#region RealmRankUp

        // Realm level 10 is RR2L0, 20 is RR3L0 and so on. Only the first level of a rank earns merit.
        internal static int MeritForRealmLevel(int realmLevel)
        {
            if (realmLevel < 10 || realmLevel % 10 != 0)
                return 0;

            int rankAboveOne = realmLevel / 10;
            return 3 * rankAboveOne * rankAboveOne;
        }

        public static void RealmRankUp(DOLEvent e, object sender, EventArgs args)
        {
            if (sender is not GamePlayer player || player.Guild is not Guild guild || !player.IsEligibleToGiveMeritPoints)
                return;

            int merit = MeritForRealmLevel(player.RealmLevel);
            if (merit == 0)
                return;

            guild.GainMeritPoints(merit);
            player.Out.SendMessage($"Your guild is awarded {merit} merit points!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
        }

		#endregion

		#region RealmPointsGain

		public static void RealmPointsGain(DOLEvent e, object sender, EventArgs args)
		{
			GamePlayer player = sender as GamePlayer;

			if (player == null || player.Guild == null) return;

			GainedRealmPointsEventArgs rpsArgs = args as GainedRealmPointsEventArgs;

			if (player.Guild != null)
			{
				if (player.Guild.BonusType == Guild.eBonusType.RealmPoints)
				{
					long oldGuildRealmPoints = player.Guild.RealmPoints;
					long bonusRealmPoints = (long)Math.Ceiling((double)rpsArgs.RealmPoints * ServerProperties.Properties.GUILD_BUFF_RP / 100);

					player.GainRealmPoints(bonusRealmPoints, false, false, false);
					player.Out.SendMessage("You get an additional " + bonusRealmPoints + " realm points due to your guild's buff!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);

					if ((oldGuildRealmPoints < 100000000) && (player.Guild.RealmPoints > 100000000))
					{
						// Report to Newsmgr
						string message = player.Guild.Name + " [" + GlobalConstants.RealmToName((eRealm)player.Realm) + "] has reached 100,000,000 Realm Points!";
						NewsMgr.CreateNews(message, player.Realm, eNewsType.RvRGlobal, false);
					}

					// player.Guild.UpdateGuildWindow();
				}

			}
		}

		#endregion

		#region Bounty Points Gained

		public static void BountyPointsGain(DOLEvent e, object sender, EventArgs args)
		{
			GamePlayer player = sender as GamePlayer;

			if (player == null || player.Guild == null) return;

			GainedBountyPointsEventArgs bpsArgs = args as GainedBountyPointsEventArgs;

			if (player.Guild != null)
			{
				if (player.Guild.BonusType == Guild.eBonusType.BountyPoints)
				{
					long bonusBountyPoints = (long)Math.Ceiling((double)bpsArgs.BountyPoints * ServerProperties.Properties.GUILD_BUFF_BP / 100);
					player.GainBountyPoints(bonusBountyPoints, false, false, false);
					player.Guild.BountyPoints += bonusBountyPoints;
					player.Out.SendMessage("You get an additional " + bonusBountyPoints + " bounty points due to your guild's buff!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
				}
			}

			// if (player.Guild != null)
			// 	player.Guild.UpdateGuildWindow();
		}

		#endregion
	}
}
