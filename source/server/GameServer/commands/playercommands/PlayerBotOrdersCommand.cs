using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using DOL.AI.Brain;
using DOL.Events;

namespace DOL.GS.Commands
{
    /// <summary>
    /// /bots hunt: the bots in the player's group find their own fights around the player (owner 2026-10-30: "the tanks and
    /// dps would go and attack stuff while the healer healed"). Unlike /grind it takes any bot in the group, gamebots too, and
    /// the player is free to move, heal and stand back. It only picks the next monster: each pull goes through the /pull
    /// dispatch, so tanks lead, attackers follow and healers stay with the player.
    /// </summary>
    public static class PlayerBotHunt
    {
        public const int HuntRadius = 1500;
        public const int ContactTimeout = 35_000;
        public const int MinHealthPercent = 70;
        public const int MinPowerPercent = 30;
        private static readonly ConcurrentDictionary<GamePlayer, Session> Sessions = new();
        private static System.Threading.Timer _timer;

        private sealed class Session
        {
            public GamePlayer Player;
            public Group Group;
            public int Queued;
            public GameNPC Target;
            public long ContactDeadline;
            public long NextSearch;
            public string Detail = "Looking for a fight";
            public readonly Dictionary<GameNPC, long> FailedTargets = new();
        }

        [GameServerStartedEvent]
        public static void OnServerStarted(DOLEvent e, object sender, EventArgs args)
        {
            _timer?.Dispose();
            _timer = new System.Threading.Timer(_ =>
            {
                foreach (Session session in Sessions.Values)
                    if (Interlocked.Exchange(ref session.Queued, 1) == 0)
                        NpcService.Instance.Post(Tick, session);
            }, null, 1000, 1000);
        }

        [GameServerStoppedEvent]
        public static void OnServerStopped(DOLEvent e, object sender, EventArgs args)
        {
            _timer?.Dispose(); _timer = null; Sessions.Clear();
        }

        public static bool IsActive(GamePlayer player) => player != null && Sessions.ContainsKey(player);

        public static string Status(GamePlayer player) =>
            Sessions.TryGetValue(player, out Session session) ? session.Detail : null;

        /// <summary>The bots that take this player's orders: those in the group that follow the player.</summary>
        public static GameBot[] BotsOf(GamePlayer player) =>
            player?.Group?.GetMembersInTheGroup().OfType<GameBot>().Where(bot => bot.PlayerGroupLeader == player).ToArray() ?? [];

        /// <summary>Grey gives nothing; one bot stops at yellow, a pair at orange and a bigger party at red. Pure.</summary>
        public static bool IsHuntTarget(int conLevel, int hunters) => conLevel > -3 && conLevel <= (hunters >= 3 ? 2 : hunters == 2 ? 1 : 0);

        /// <summary>Whether a member can go into the next fight (a song class never fills its power, so it doesn't count that). Pure.</summary>
        public static bool ReadyForPull(bool alive, int healthPercent, int maxPower, int powerPercent, bool songClass) =>
            alive && healthPercent >= MinHealthPercent && (maxPower <= 0 || songClass || powerPercent >= MinPowerPercent);

        private static bool Ready(GameLiving member) => ReadyForPull(member.IsAlive, member.HealthPercent, member.MaxMana, member.ManaPercent,
            member is GameBot { CharacterClass: not null } bot && PlayerCompanionGrind.IsSongUpkeepClass((eCharacterClass)bot.CharacterClass.ID));

        public static bool TryStart(GamePlayer player, out string message)
        {
            if (BotsOf(player).Length == 0)
            { message = "You have no bots following you. Invite some to your group first."; return false; }
            if (PlayerCompanionGrind.IsActive(player))
            { message = "Use /grind stop before /bots hunt."; return false; }
            if (!Sessions.TryAdd(player, new Session { Player = player, Group = player.Group }))
            { message = "Your bots are already hunting."; return false; }
            PartyCamp.End(player, "hunt");
            PlayerGroupOrders.Cancel(player, "hunt");
            PlayerBotStay.Release(BotsOf(player));      // hunting means roaming with you: a stay order ends
            message = $"Your bots are hunting within {HuntRadius} units of you: tanks pull, attackers join, healers stay with you. " +
                "They start the next fight when everyone is ready. /bots follow calls them back.";
            return true;
        }

        public static bool Stop(GamePlayer player) => player != null && Sessions.TryRemove(player, out _);

        /// <summary>Stop hunting and drop any fight: every bot comes back to the player.</summary>
        public static void CallBack(GamePlayer player)
        {
            Stop(player);
            PartyCamp.End(player, "follow");
            PlayerGroupOrders.Cancel(player, "follow");
            PlayerBotStay.Release(BotsOf(player));
            PlayerLedPullCoordinator.OnGroupThreat(player);
            foreach (GameBot bot in BotsOf(player))
            {
                if (bot.Brain is BotBrain brain)
                    brain.PrepareForTankPull();
                bot.EnterPlayerLedGroup(player);
                PlayerLedStragglers.RegroupNow(bot, player);
            }
        }

        /// <summary>Only these bots drop their fight and come back; the rest (and any hunt) carry on.</summary>
        public static void CallBackOnly(GamePlayer player, IEnumerable<GameBot> bots)
        {
            GameBot[] chosen = bots.ToArray();
            PlayerBotStay.Release(chosen);
            foreach (GameBot bot in chosen)
            {
                PartyCamp.Release(player, bot);
                if (bot.Brain is BotBrain brain)
                    brain.PrepareForTankPull();
                bot.EnterPlayerLedGroup(player);
                PlayerLedStragglers.RegroupNow(bot, player);
            }
        }

        private static void Tick(Session session)
        {
            GamePlayer player = session.Player;
            try
            {
                if (!Sessions.TryGetValue(player, out Session current) || current != session)
                    return;
                if (player.Client?.ClientState != GameClient.eClientState.Playing || player.ObjectState != GameObject.eObjectState.Active)
                { Stop(player); return; }
                GameBot[] bots = BotsOf(player);
                if (!player.IsAlive || player.Group != session.Group || bots.Length == 0)
                {
                    Stop(player);
                    ChatUtil.SendSystemMessage(player, !player.IsAlive ? "You died: your bots stop hunting." : "Your group changed: your bots stop hunting.");
                    return;
                }
                if (PlayerGroupOrders.Current(player) != GroupOrder.None)
                {
                    session.Target = null;
                    session.Detail = "Waiting for your group order to end";
                    return;
                }
                long now = GameLoop.GameLoopTime;
                GameLiving[] members = session.Group.GetMembersInTheGroup().ToArray();
                bool fighting = members.Any(PlayerCompanionGrind.Fighting);
                if (session.Target != null)
                {
                    if (!session.Target.IsAlive || session.Target.ObjectState != GameObject.eObjectState.Active)
                        session.Target = null;
                    else if (fighting)
                        session.ContactDeadline = now + ContactTimeout;
                    else if (now >= session.ContactDeadline)
                    {
                        session.FailedTargets[session.Target] = now + 120_000;
                        session.Target = null;
                    }
                }
                if (fighting || session.Target != null || members.Any(PlayerCompanionGrind.CombatIntent))
                { session.Detail = session.Target == null ? "Fighting" : $"Fighting {session.Target.Name} ({session.Target.Level})"; return; }
                if (player.Steed != null || player.IsOnHorse)
                { session.Detail = "Waiting: you are riding"; return; }
                GameLiving notReady = members.FirstOrDefault(member => !Ready(member));
                if (notReady != null)
                { session.Detail = $"Waiting for {notReady.Name} to recover"; return; }
                GameBot[] hunters = bots.Where(bot => PlayerLedPullCoordinator.Available(bot, player) && !BotPartyRoles.IsSupport(bot) &&
                    CompanionEngagementMode.StanceOf(bot, out _) != CompanionStance.Passive).ToArray();
                GameBot puller = PlayerCompanionGrind.SelectPuller(hunters);
                if (puller == null)
                { session.Detail = "Waiting: no tank or attacker is near you"; return; }
                if (now < session.NextSearch)
                    return;
                session.NextSearch = now + 3000;
                GameNPC target = PlayerCompanionGrind.FindNearbyPull(player, puller, HuntRadius, session.FailedTargets, now,
                    npc => IsHuntTarget(player.GetConLevel(npc), hunters.Length));
                if (target == null)
                { session.Detail = "No suitable monsters near you. Move on and they will follow."; return; }
                session.Target = target;
                session.ContactDeadline = now + ContactTimeout;
                session.Detail = PlayerLedPullCoordinator.Begin(player, target);
            }
            catch (Exception exception)
            {
                Stop(player);
                ChatUtil.SendSystemMessage(player, $"Your bots stop hunting ({exception.GetType().Name}).");
            }
            finally
            {
                Volatile.Write(ref session.Queued, 0);
            }
        }
    }

    [CmdAttribute("&bots", ePrivLevel.Player, "Orders for the bots in your group",
        "/bots hunt - tanks and attackers find their own fights near you, healers stay with you",
        "/bots attack - they attack your target now",
        "/bots camp [off] - gather your companions here, or end camp without changing individual stay orders",
        "/bots order attack|assist|hold|regroup|cc|rez|cancel - temporary orders for your companions",
        "/bots follow [name] - stop hunting, drop the fight and come back to you (or only the named bot)",
        "/bots stay [name] - hold the spot they stand on (they still defend themselves); /bots follow brings them back",
        "/bots stance aggressive|defensive|passive [name] - how readily your companions fight (all, or the named one)",
        "/bots assist <member|me> [name] - your companions (or the named one) take their target from that group member",
        "/bots role heal|fight|auto [name] - a healing companion heals first, or fights and heals only when someone drops below half",
        "/bots adds on|off|auto [name] - clear adds: damage companions kill monsters attacking the group and the boss's copies or adds before your target (auto, the default: in ML trials only)",
        "/bots report [name|reset] - what each bot in your group did over the last fight: swings, heals, cures, spells",
        "/bots orders - each companion's stance, who it assists, its role, its adds habit and whether it holds a spot",
        "/bots status - who is following you and what they are doing",
        "/bots why [name] - what each bot in your group is doing right now and why (or target a bot, or give its name)",
        "/bots invites on|off - whether bots invite you to groups")]
    public sealed class PlayerBotOrdersCommand : AbstractCommandHandler, ICommandHandler
    {
        private static string BotsStatus(GamePlayer player, GameBot[] bots)
        {
            var groups = bots.ToLookup(bot => PartyCamp.Holds(bot) ? "camp" : PlayerBotStay.IsHeld(bot) ? "stay" :
                PlayerLedStragglers.IsWith(bot, player) ? "with" : "away");
            return (groups.Contains("camp") ? $"At camp: {Names(groups["camp"])}. " : "") +
                   (groups.Contains("with") ? $"Following you: {Names(groups["with"])}. " : "") +
                   (groups.Contains("away") ? $"On the way to you: {Names(groups["away"])}. " : "") +
                   (groups.Contains("stay") ? $"Staying put: {Names(groups["stay"])}. " : "") +
                   (PlayerBotHunt.Status(player) is string status ? $"Hunting: {status}." : "Not hunting.");
        }

        /// <summary>
        /// /bots why: one line per bot in the player's group, or only the named bot (a name prefix), or only the
        /// targeted bot when no name is given and the player targets one of their group's bots.
        /// </summary>
        private static IEnumerable<string> WhyLines(GamePlayer player, string name)
        {
            GameBot[] bots = player?.Group?.GetMembersInTheGroup().OfType<GameBot>().ToArray() ?? [];
            if (bots.Length == 0)
            {
                yield return "There are no bots in your group.";
                yield break;
            }

            GameBot[] chosen = !string.IsNullOrWhiteSpace(name)
                ? bots.Where(bot => bot.Name.StartsWith(name.Trim(), StringComparison.OrdinalIgnoreCase)).ToArray()
                : player.TargetObject is GameBot targeted && bots.Contains(targeted) ? [targeted] : bots;
            if (chosen.Length == 0)
            {
                yield return $"No bot in your group is called '{name}'.";
                yield break;
            }

            foreach (GameBot bot in chosen)
                yield return bot.Brain is BotBrain brain
                    ? CompanionWhy.Describe(brain.WhyFacts())
                    : $"{bot.Name} has no bot brain right now.";
        }

        private static string Rest(string[] args, int from) =>
            args.Length > from ? string.Join(" ", args, from, args.Length - from) : null;

        private static string Names(IEnumerable<GameBot> bots) => string.Join(", ", bots.Select(bot => bot.Name));

        /// <summary>The bots following this player whose name starts with the given name.</summary>
        private static GameBot[] Named(GamePlayer player, string name) =>
            CompanionOrders.Pick(PlayerBotHunt.BotsOf(player), bot => bot.Name, name);

        /// <summary>The player's companions in their group (the bots that take standing orders), optionally by name.</summary>
        private static GameBot[] Companions(GamePlayer player, string name) =>
            CompanionOrders.Pick(PlayerBotHunt.BotsOf(player).Where(bot =>
                CompanionOrders.CompanionOf(bot, out GamePlayer leader) == bot && leader == player), bot => bot.Name, name);

        private static string StanceOrder(GamePlayer player, string word, string name)
        {
            if (!CompanionOrders.TryParseStance(word, out CompanionStance stance))
                return "Type /bots stance aggressive, defensive or passive, and a companion's name to order only that one.";
            GameBot[] bots = Companions(player, name);
            if (bots.Length == 0)
                return name == null ? "You have no companions in your group." : $"None of your companions is called '{name}'.";

            PlayerGroupOrders.Cancel(player);
            if (name == null)
            {
                // Everyone: the group-wide setting carries aggressive/defensive, and per-companion stances are dropped.
                CompanionEngagementMode.Set(player, stance == CompanionStance.Defensive);
                foreach (GameBot bot in bots)
                    CompanionOrders.SetStance(player, bot.Name, stance == CompanionStance.Passive ? CompanionStance.Passive : null);
            }
            else
            {
                foreach (GameBot bot in bots)
                    CompanionOrders.SetStance(player, bot.Name, stance);
            }

            foreach (GameBot bot in bots)
            {
                CompanionOrders.Save(player, bot);
                if (bot.Brain is BotBrain brain)
                    brain.EnforceCompanionEngagementRange();
            }

            string who = name == null ? "Your companions are" : $"{Names(bots)} {(bots.Length == 1 ? "is" : "are")}";
            return stance switch
            {
                CompanionStance.Passive => $"{who} now PASSIVE: they follow you and heal or buff, but never attack, not even what attacks them.",
                CompanionStance.Defensive => $"{who} now DEFENSIVE: they fight only what comes within {CompanionEngagementMode.DefensiveRadius} " +
                                             "units of you, or attacks your group.",
                _ => $"{who} now AGGRESSIVE: they assist your attacks (the default).",
            };
        }

        private static string AssistOrder(GamePlayer player, string whom, string name)
        {
            GameBot[] bots = Companions(player, name);
            if (bots.Length == 0)
                return name == null ? "You have no companions in your group." : $"None of your companions is called '{name}'.";

            bool backToLeader = whom.Equals("me", StringComparison.OrdinalIgnoreCase) || whom.Equals("off", StringComparison.OrdinalIgnoreCase) ||
                                whom.Equals(player.Name, StringComparison.OrdinalIgnoreCase);
            GameLiving member = backToLeader
                ? null
                : player.Group.GetMembersInTheGroup().FirstOrDefault(m => m != player && m.Name.StartsWith(whom, StringComparison.OrdinalIgnoreCase));
            if (!backToLeader && member == null)
                return $"Nobody in your group is called '{whom}'. Type /bots assist me to have them assist you again.";

            foreach (GameBot bot in bots)
            {
                CompanionOrders.SetAssist(player, bot.Name, bot == member ? null : member?.Name);
                CompanionOrders.Save(player, bot);
            }
            string who = name == null ? "Your companions" : Names(bots);
            return member == null
                ? $"{who}: assisting you again."
                : $"{who}: taking their target from {member.Name} while {member.Name} fights, and assisting you when {member.Name} is idle." +
                  (bots.Contains(member) ? $" ({member.Name} itself keeps assisting you.)" : "");
        }

        private static string RoleOrder(GamePlayer player, string word, string name)
        {
            if (!CompanionOrders.TryParseRole(word, out CompanionRole role))
                return "Type /bots role heal, fight or auto, and a companion's name to order only that one.";
            GameBot[] bots = Companions(player, name).Where(bot => bot.CharacterClass != null &&
                BotPartyRoles.IsHealingClass((eCharacterClass)bot.CharacterClass.ID)).ToArray();
            if (bots.Length == 0)
                return name == null ? "None of your companions can heal." : $"None of your healing companions is called '{name}'.";
            foreach (GameBot bot in bots)
            {
                CompanionOrders.SetRole(player, bot.Name, role);
                CompanionOrders.Save(player, bot);
            }
            string who = Names(bots);
            return role switch
            {
                CompanionRole.Heal => $"{who}: healing first, and fighting only when nobody needs a heal.",
                CompanionRole.Fight => $"{who}: fighting first, and healing only when someone drops below {BotPartyRoles.HybridTankHealPercent}%.",
                _ => $"{who}: back to the class's usual habit.",
            };
        }

        private static string ClearAddsOrder(GamePlayer player, string word, string name)
        {
            if (!CompanionOrders.TryParseClearAdds(word, out CompanionClearAdds habit))
                return "Type /bots adds on, off or auto, and a companion's name to order only that one. " +
                       "On: your damage companions kill monsters attacking the group and the boss's copies or adds before your target. " +
                       "Auto (the default): only in Master Level trials. Tanks keep your target and healers keep healing either way.";
            GameBot[] bots = Companions(player, name);
            if (bots.Length == 0)
                return name == null ? "You have no companions in your group." : $"None of your companions is called '{name}'.";
            foreach (GameBot bot in bots)
            {
                CompanionOrders.SetClearAdds(player, bot.Name, habit);
                CompanionOrders.Save(player, bot);
            }
            string who = Names(bots);
            string jobs = " Tanks keep your target, healers keep healing, and nobody wakes a mezzed or rooted monster.";
            return habit switch
            {
                CompanionClearAdds.On => $"{who}: clearing adds first - monsters attacking the group and the boss's copies or adds, then your target." + jobs,
                CompanionClearAdds.Off => $"{who}: always on your target; they leave adds to you.",
                _ => $"{who}: clearing adds in Master Level trials only (the default)." + jobs,
            };
        }

        private static IEnumerable<string> OrdersLines(GamePlayer player)
        {
            GameBot[] bots = Companions(player, null);
            if (bots.Length == 0)
            {
                yield return "You have no companions in your group.";
                yield break;
            }
            bool groupDefensive = CompanionEngagementMode.LeaderDefensive(player);
            foreach (GameBot bot in bots)
            {
                CompanionStance? own = CompanionOrders.OwnStance(player, bot.Name);
                yield return CompanionOrders.Summary(bot.Name, CompanionOrders.Effective(own, groupDefensive), own != null,
                    CompanionOrders.AssistName(player, bot.Name), PlayerBotStay.IsHeld(bot), CompanionOrders.Role(player, bot.Name),
                    CompanionOrders.ClearAdds(player, bot.Name));
            }
            yield return "Companions with no adds habit of their own clear adds in Master Level trials only (/bots adds on|off|auto).";
        }

        /// <summary>/bots report: each bot's last fight record, or "reset" to start the records afresh.</summary>
        private static IEnumerable<string> ReportLines(GamePlayer player, string name)
        {
            GameBot[] bots = player?.Group?.GetMembersInTheGroup().OfType<GameBot>().ToArray() ?? [];
            if (bots.Length == 0)
            {
                yield return "There are no bots in your group.";
                yield break;
            }
            if (string.Equals(name?.Trim(), "reset", StringComparison.OrdinalIgnoreCase))
            {
                foreach (GameBot bot in bots)
                    bot.FightRecord?.Reset();
                yield return "Fight records cleared.";
                yield break;
            }
            GameBot[] chosen = CompanionOrders.Pick(bots, bot => bot.Name, name);
            if (chosen.Length == 0)
            {
                yield return $"No bot in your group is called '{name}'.";
                yield break;
            }
            foreach (GameBot bot in chosen)
                yield return CompanionFightRecord.Describe(bot.Name, bot.FightRecord?.Latest, GameLoop.GameLoopTime);
        }

        public void OnCommand(GameClient client, string[] args)
        {
            GamePlayer player = client.Player;
            switch (args.Length < 2 ? "" : args[1].ToLowerInvariant())
            {
                case "camp":
                    GroupOrderCommand.Run(player, Rest(args, 1), line => DisplayMessage(client, line));
                    break;
                case "order":
                    GroupOrderCommand.Run(player, Rest(args, 2), line => DisplayMessage(client, line));
                    break;
                case "hunt":
                    PlayerBotHunt.TryStart(player, out string message);
                    DisplayMessage(client, message);
                    break;
                case "assist" when args.Length > 2:
                    DisplayMessage(client, AssistOrder(player, args[2], Rest(args, 3)));
                    break;
                case "attack":
                case "assist":
                    if (player.TargetObject is not GameLiving { IsAlive: true } target)
                        DisplayMessage(client, "Select a living enemy first, then type /bots attack.");
                    else if (GameServer.ServerRules.IsAllowedToAttack(player, target, false))
                        DisplayMessage(client, PlayerLedPullCoordinator.Begin(player, target));
                    break;
                case "follow" when args.Length > 2:
                case "stop" when args.Length > 2:
                {
                    GameBot[] named = Named(player, Rest(args, 2));
                    if (named.Length == 0)
                        DisplayMessage(client, $"No bot following you is called '{Rest(args, 2)}'.");
                    else
                    {
                        PlayerBotHunt.CallBackOnly(player, named);
                        DisplayMessage(client, $"{Names(named)} {(named.Length == 1 ? "comes" : "come")} back to you.");
                    }
                    break;
                }
                case "follow":
                case "stop":
                    PlayerBotHunt.CallBack(player);
                    DisplayMessage(client, "Your bots stop what they are doing and come back to you.");
                    break;
                case "stay" when args.Length > 2:
                case "hold" when args.Length > 2:
                {
                    GameBot[] named = Named(player, Rest(args, 2));
                    int count = PlayerBotStay.Hold(player, named);
                    foreach (GameBot bot in named)
                        PartyCamp.Release(player, bot);
                    DisplayMessage(client, count == 0
                        ? $"No bot following you is called '{Rest(args, 2)}'."
                        : $"{Names(named)} {(count == 1 ? "holds its" : "hold their")} spot. /bots follow {named[0].Name} brings it back.");
                    break;
                }
                case "stance":
                    DisplayMessage(client, StanceOrder(player, args.Length > 2 ? args[2] : null, Rest(args, 3)));
                    break;
                case "adds":
                case "clearadds":
                    DisplayMessage(client, ClearAddsOrder(player, args.Length > 2 ? args[2] : null, Rest(args, 3)));
                    break;
                case "clear" when args.Length > 2 && args[2].Equals("adds", StringComparison.OrdinalIgnoreCase):
                    DisplayMessage(client, ClearAddsOrder(player, args.Length > 3 ? args[3] : null, Rest(args, 4)));
                    break;
                case "role":
                    DisplayMessage(client, RoleOrder(player, args.Length > 2 ? args[2] : null, Rest(args, 3)));
                    break;
                case "orders":
                    DisplayMessage(client, GroupOrderCommand.Status(player));
                    foreach (string line in OrdersLines(player))
                        DisplayMessage(client, line);
                    break;
                case "stay":
                case "hold":
                    PartyCamp.End(player, "stay");
                    PlayerGroupOrders.Cancel(player, "stay");
                    PlayerBotHunt.Stop(player);
                    int held = PlayerBotStay.Hold(player, PlayerBotHunt.BotsOf(player));
                    DisplayMessage(client, held == 0
                        ? "You have no bots following you. Invite some to your group first."
                        : $"Your {(held == 1 ? "bot holds its" : $"{held} bots hold their")} spot. They still fight anything that attacks them " +
                          "and still take /bots attack. /bots follow brings them back; leaving the region ends it.");
                    break;
                case "status":
                    GameBot[] bots = PlayerBotHunt.BotsOf(player);
                    DisplayMessage(client, bots.Length == 0 ? "No bots are following you." : BotsStatus(player, bots));
                    break;
                case "report":
                    foreach (string line in ReportLines(player, Rest(args, 2)))
                        DisplayMessage(client, line);
                    break;
                case "why":
                    foreach (string line in WhyLines(player, args.Length > 2 ? string.Join(" ", args, 2, args.Length - 2) : null))
                        DisplayMessage(client, line);
                    break;
                case "invites":
                    bool off = args.Length > 2 && args[2].Equals("off", StringComparison.OrdinalIgnoreCase);
                    AutonomousLivingServer.SetBotInvitesMuted(player, off);
                    DisplayMessage(client, off ? "Bots won't invite you to groups." : "Bots may invite you to groups.");
                    break;
                default:
                    DisplaySyntax(client);
                    break;
            }
        }
    }
}
