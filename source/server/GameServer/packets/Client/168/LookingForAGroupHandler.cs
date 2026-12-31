using System.Collections.Generic;

namespace DOL.GS.PacketHandler.Client.v168
{
	[PacketHandlerAttribute(PacketHandlerType.TCP, eClientPackets.LookingForGroup, "handle Looking for a group", eClientStatus.PlayerInGame)]
	public class LookingForAGroupHandler : PacketHandler
	{
		//rewritten by Corillian so if it doesn't work you know who to yell at ;)
		protected override void HandlePacketInternal(GameClient client, GSPacketIn packet)
		{
			byte grouped = (byte)packet.ReadByte();
			var list = new List<GroupSearchRow>();
			if (grouped != 0x00)
			{
				var groups = GroupMgr.ListGroupByStatus(0x00);
				if (groups != null)
				{
					foreach (Group group in groups)
						if (GameServer.ServerRules.IsAllowedToGroup(group.Leader, client.Player, true))
						{
							list.Add(GroupSearchList.Row(group.Leader));
						}
				}
			}

			// daoc-divided-linux: every ungrouped player and gamebot of the realm near the player's level.
			list.AddRange(GroupSearchList.SoloRows(client.Player));
			if (list.Count > GroupSearchList.MaximumRows)
				list.RemoveRange(GroupSearchList.MaximumRows, list.Count - GroupSearchList.MaximumRows);

			client.Out.SendFindGroupWindowUpdate(list);
		}
	}
}