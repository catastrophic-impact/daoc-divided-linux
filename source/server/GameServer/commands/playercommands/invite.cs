using System.Collections.Generic;
using System.Linq;
using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
    [CmdAttribute(
        "&invite",
        ePrivLevel.Player,
        "Invite a specified or targeted player to join your group", "/invite <player>")]
    public class InviteCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            if (client.Player.Group != null && client.Player.Group.Leader != client.Player)
            {
                // Bot-led groups: a gamebot leads; /lead takes over (docs/BOT-LED-GROUPS.md, B2).
                client.Out.SendMessage(BotLedGroups.BotLeadsMessageFor(client.Player) ?? "You are not the leader of your group.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            if (IsSpammingCommand(client.Player, "invite"))
                return;

            string targetName = string.Join(" ", args, 1, args.Length - 1);
            GamePlayer target;

            if (args.Length >= 2 && SearchRealms(client.Player).Select(realm => BotManager.GetActiveBotByName(targetName, realm))
                    .FirstOrDefault(bot => bot != null) is GameBot namedBot)
            {
                BotGroupInvite.TryInvite(client.Player, namedBot);
                return;
            }

            GameBot worldBot = null;
            if (args.Length >= 2 && ClientService.Instance.GetPlayerByPartialName(targetName, out _) == null &&
                SearchRealms(client.Player).Any(realm => AutonomousBotRegistry.TryGetOnline(targetName, realm, out worldBot)))
            {
                // Busy first: a bot riding a stable route moves out of range within seconds of /tele, and "too far away" hid
                // why (play test 2026-10-28).
                BotGroupInvite.Duty duty = BotGroupInvite.DutyOf(worldBot);
                string busy = BotGroupInvite.BusyMessage(worldBot.Name, duty);
                if (busy != null)
                {
                    client.Out.SendMessage(busy, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    // 1.1.3: the bot answers by tell too, as a player would ("sry, on the raid in Krondon atm").
                    AutonomousLivingServer.OnInviteDeclined(client.Player, worldBot, duty, false);
                    return;
                }
                if (!BotGroupInvite.CloseEnoughToInviteByName(client.Player, worldBot))
                {
                    client.Out.SendMessage($"{worldBot.Name} is too far away to join you. Meet up first.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    // RC6 on the owner's PC: the bot that offered to group answers too, with where it is.
                    AutonomousLivingServer.OnInviteTooFar(client.Player, worldBot);
                    return;
                }
                BotGroupInvite.TryInvite(client.Player, worldBot);
                return;
            }

            // daoc-divided-linux: a bot that level-of-detail keeps logged out wakes beside the player, then is invited.
            if (args.Length >= 2 && ClientService.Instance.GetPlayerByPartialName(targetName, out _) == null &&
                BotLod.TryWakeForInvite(client.Player, targetName, SearchRealms(client.Player)))
                return;

            if (args.Length < 2)
            {
                // Inviting by target
                if (client.Player.TargetObject == null || client.Player.TargetObject == client.Player)
                {
                    client.Out.SendMessage("You have not selected a valid player as your target.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                if (client.Player.TargetObject is GameBot targetedBot)
                {
                    BotGroupInvite.TryInvite(client.Player, targetedBot);
                    return;
                }

                if (client.Player.TargetObject is not GamePlayer targetPlayer)
                {
                    client.Out.SendMessage("You have not selected a valid player as your target.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                target = targetPlayer;

                if (!GameServer.ServerRules.IsAllowedToGroup(client.Player, target, false))
                    return;
            }
            else
            {
                // Inviting by name
                target = ClientService.Instance.GetPlayerByPartialName(targetName, out ClientService.PlayerGuessResult result);

                switch (result)
                {
                    case ClientService.PlayerGuessResult.NOT_FOUND:
                    {
                        client.Out.SendMessage("No players online with that name.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return;
                    }
                    case ClientService.PlayerGuessResult.FOUND_MULTIPLE:
                    {
                        client.Out.SendMessage("More than one online player matches that name.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return;
                    }
                    case ClientService.PlayerGuessResult.FOUND_EXACT:
                    case ClientService.PlayerGuessResult.FOUND_PARTIAL:
                    {
                        if (!GameServer.ServerRules.IsAllowedToGroup(client.Player, target, true))
                        {
                            client.Out.SendMessage("No players online with that name.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }

                        if (target == client.Player)
                        {
                            client.Out.SendMessage("You can't invite yourself.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }

                        break;
                    }
                }
            }

            if (target.Group != null)
            {
                client.Out.SendMessage("The player is still in a group.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            if (client.Account.PrivLevel > target.Client.Account.PrivLevel)
            {
                // you have no choice!
                if (client.Player.Group == null)
                {
                    Group group = new(client.Player);
                    GroupMgr.AddGroup(group);
                    group.AddMember(client.Player);
                    group.AddMember(target);
                }
                else
                    client.Player.Group.AddMember(target);

                client.Out.SendMessage($"(GM) You have added {target.Name} to your group.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                target.Out.SendMessage($"GM {client.Player.Name} has added you to {client.Player.GetPronoun(1, false)} group.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
            else
            {
                client.Out.SendMessage($"You have invited {target.Name} to join your group.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                target.Out.SendGroupInviteCommand(client.Player, $"{client.Player.Name} has invited you to join\n{client.Player.GetPronoun(1, false)} group. Do you wish to join?");
                target.Out.SendMessage($"{client.Player.Name} has invited you to join {client.Player.GetPronoun(1, false)} group.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }

        /// <summary>Gamebots are found by name in the inviter's realm, and in every realm when co-op is on.</summary>
        private static IEnumerable<eRealm> SearchRealms(GamePlayer player)
        {
            yield return player.Realm;
            if (!ServerRules.HybridCoopRules.Enabled)
                yield break;
            foreach (eRealm realm in new[] { eRealm.Albion, eRealm.Midgard, eRealm.Hibernia })
                if (realm != player.Realm)
                    yield return realm;
        }
    }
}
