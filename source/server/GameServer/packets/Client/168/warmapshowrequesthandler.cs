using System.Collections.Generic;
using DOL.GS.Keeps;

namespace DOL.GS.PacketHandler.Client.v168
{
	[PacketHandlerAttribute(PacketHandlerType.TCP, eClientPackets.ShowWarmapRequest, "Show Warmap", eClientStatus.PlayerInGame)]
	public class WarmapShowRequestHandler : PacketHandler
	{
		protected override void HandlePacketInternal(GameClient client, GSPacketIn packet)
		{
			int code = packet.ReadByte();
			int RealmMap = packet.ReadByte();
			int selection = packet.ReadByte();

			if (client == null || client.Player == null)
				return;

			switch (code)
			{
				//warmap open
				//warmap update
				case 0:
				{
					client.Player.WarMapPage = (byte)RealmMap;
					break;
				}
				case 1:
				{
					client.Out.SendWarmapUpdate(GameServer.KeepManager.GetKeepsByRealmMap(client.Player.WarMapPage));
					WarMapMgr.SendFightInfo(client);
					break;
				}
				//teleport
				case 2:
					{
						client.Out.SendWarmapUpdate(GameServer.KeepManager.GetKeepsByRealmMap(client.Player.WarMapPage));
						WarMapMgr.SendFightInfo(client);

						Teleport(client.Player, selection, client.Player.GetItemsInRadius(WorldMgr.INTERACT_DISTANCE));
						break;
					}
			}
		}

		private static int ServerKeepId(GameClient.eClientVersion version, int selection)
		{
			// Windows 1.130 sends a map ID even when the teleport request's page is zero.
			// Translate only the seven keeps per realm. Border keeps already use IDs 1–6.
			if (version == GameClient.eClientVersion.Version1130)
			{
				return selection switch
				{
					>= 62 and <= 68 => selection - 12,   // Albion 50–56
					>= 82 and <= 88 => selection - 7,    // Midgard 75–81
					>= 107 and <= 113 => selection - 7,  // Hibernia 100–106
					_ => selection
				};
			}

			// Preserve the older numbering and clients that send server IDs directly.
			if (version is >= GameClient.eClientVersion.Version190 and < GameClient.eClientVersion.Version1115)
			{
				if (selection >= 82)
					return selection - 7;
				if (selection >= 62)
					return selection - 12;
			}

			return selection;
		}

		private static void Teleport(GamePlayer player, int selection, IEnumerable<GameStaticItem> nearby)
		{
			void Refuse(string message) => player.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);

			int keepId = ServerKeepId(player.Client.Version, selection);
			var keep = keepId > 6 ? GameServer.KeepManager.GetKeepByID(keepId) as GameKeep : null;
			if (player.Client.Account.PrivLevel == (int)ePrivLevel.Player)
			{
				string refusal = TravelRefusal(player, keep, nearby);
				if (refusal != null)
				{
					Refuse(refusal);
					return;
				}
			}

			int x, y, z;
			ushort heading;
			if (keepId is >= 1 and <= 6)
			{
				GameServer.KeepManager.GetBorderKeepLocation(keepId, out x, out y, out z, out heading);
			}
			else if (keep?.TeleportStone is FrontiersPortalStone stone)
			{
				heading = stone.Heading;
				z = stone.Z;
				stone.GetTeleportLocation(out x, out y);
			}
			else if (keep != null)
			{
				x = keep.X;
				y = keep.Y;
				z = keep.Z + 150;
				heading = keep.Heading;
			}
			else
			{
				Refuse("That destination is unavailable on the New Frontiers map.");
				return;
			}

			if (x == 0 || !player.MoveTo(DefaultKeepManager.DEFAULT_FRONTIERS_REGION, x, y, z, heading))
				Refuse("You couldn't teleport to that destination.");
		}

		private static string TravelRefusal(GamePlayer player, GameKeep destination, IEnumerable<GameStaticItem> nearby)
		{
			if (player.CurrentRegionID != DefaultKeepManager.DEFAULT_FRONTIERS_REGION)
				return "You must be in New Frontiers to teleport to a keep.";
			if (player.InCombat)
				return "You can't teleport while in combat.";
			if (GameRelic.IsPlayerCarryingRelic(player))
				return GameRelic.CarrierPortRefusal;
			if (destination != null && FrontiersPortalStone.KeepRefusal(destination, player.Realm) is string reason)
				return reason;

			// The player may have moved or lost control of the departure keep since opening the map.
			string refusal = "You must be near a portal stone to teleport.";
			foreach (GameStaticItem item in nearby)
			{
				if (item is FrontiersPortalStone stone)
				{
					refusal = stone.SourceRefusal(player.Realm);
					if (refusal == null)
						return null;
				}
			}
			return refusal;
		}
	}
}
