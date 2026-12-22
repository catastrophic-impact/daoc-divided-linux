using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using DOL.AI.Brain;

namespace DOL.GS
{
    /// <summary>How readily a companion fights. Aggressive is the default (it assists its leader's attacks).</summary>
    public enum CompanionStance
    {
        Aggressive,
        Defensive,
        Passive,
    }

    /// <summary>Whether a healing companion heals first or fights first. Auto is the class's usual habit.</summary>
    public enum CompanionRole
    {
        Auto,
        Heal,
        Fight,
    }

    /// <summary>
    /// The "clear adds" habit (/bots adds): a damage companion kills monsters attacking the group, and copies or adds of the
    /// boss, before it helps on the leader's target. Auto (the default) does it in Master Level trials only.
    /// </summary>
    public enum CompanionClearAdds
    {
        Auto,
        On,
        Off,
    }

    /// <summary>
    /// Standing orders a player gives each companion by name (/bots stance, /bots assist, /bots role). Orders are kept per player
    /// character and companion name, not per spawned object, so they survive zoning, dismiss and re-summon, and logging
    /// out. An account companion's orders are also saved on its row (account_companions.Orders) and come back when it
    /// is summoned again, after a restart too; a /spawn helper's last until the server restarts. A companion with no stance of its own takes the player's group-wide /defensive or
    /// /aggressive setting (<see cref="CompanionEngagementMode"/>). Only companions take orders here; autonomous gamebots
    /// in the player's group keep their own judgement.
    /// </summary>
    public static class CompanionOrders
    {
        private sealed class Orders
        {
            public CompanionStance? Stance;
            public string Assist;
            public CompanionRole Role;
            public CompanionClearAdds ClearAdds;
        }

        private static readonly ConcurrentDictionary<string, Orders> Store = new(StringComparer.OrdinalIgnoreCase);

        private static string Key(GamePlayer leader, string botName) => $"{leader?.InternalID}|{botName}";

        private static Orders Find(GamePlayer leader, string botName) =>
            leader != null && botName != null && !Store.IsEmpty && Store.TryGetValue(Key(leader, botName), out Orders orders) ? orders : null;

        private static void Update(GamePlayer leader, string botName, Action<Orders> change)
        {
            if (leader == null || string.IsNullOrEmpty(botName))
                return;
            string key = Key(leader, botName);
            Orders orders = Store.GetOrAdd(key, _ => new Orders());
            lock (orders)
            {
                change(orders);
                if (orders.Stance == null && orders.Assist == null && orders.Role == CompanionRole.Auto && orders.ClearAdds == CompanionClearAdds.Auto)
                    Store.TryRemove(key, out _);
            }
        }

        /// <summary>The bot's own stance order, or null when it follows the group-wide setting.</summary>
        public static CompanionStance? OwnStance(GamePlayer leader, string botName) => Find(leader, botName)?.Stance;

        public static void SetStance(GamePlayer leader, string botName, CompanionStance? stance) =>
            Update(leader, botName, orders => orders.Stance = stance);

        /// <summary>The group member's name this bot takes its target from, or null for its leader.</summary>
        public static string AssistName(GamePlayer leader, string botName) => Find(leader, botName)?.Assist;

        public static void SetAssist(GamePlayer leader, string botName, string memberName) =>
            Update(leader, botName, orders => orders.Assist = string.IsNullOrWhiteSpace(memberName) ? null : memberName.Trim());

        /// <summary>The bot's heal-or-fight order (Auto when none).</summary>
        public static CompanionRole Role(GamePlayer leader, string botName) => Find(leader, botName)?.Role ?? CompanionRole.Auto;

        public static void SetRole(GamePlayer leader, string botName, CompanionRole role) =>
            Update(leader, botName, orders => orders.Role = role);

        /// <summary>The role order of a companion (Auto for anything that is not a player's companion).</summary>
        public static CompanionRole RoleOf(GameBot bot) =>
            CompanionOf(bot, out GamePlayer leader) is GameBot companion ? Role(leader, companion.Name) : CompanionRole.Auto;

        /// <summary>
        /// Whether a healer heals before it fights this turn. Heal: always. Fight: only when a member is below
        /// <see cref="BotPartyRoles.HybridTankHealPercent"/> (the Paladin's tank-first rule, DR-122). Auto: the class's
        /// usual answer. Pure.
        /// </summary>
        public static bool HealsFirst(CompanionRole role, bool usualAnswer, int lowestMemberHealthPercent) => role switch
        {
            CompanionRole.Heal => true,
            CompanionRole.Fight => lowestMemberHealthPercent < BotPartyRoles.HybridTankHealPercent,
            _ => usualAnswer,
        };

        /// <summary>The bot's clear-adds habit (Auto when none).</summary>
        public static CompanionClearAdds ClearAdds(GamePlayer leader, string botName) => Find(leader, botName)?.ClearAdds ?? CompanionClearAdds.Auto;

        public static void SetClearAdds(GamePlayer leader, string botName, CompanionClearAdds habit) =>
            Update(leader, botName, orders => orders.ClearAdds = habit);

        /// <summary>The clear-adds habit of a companion (Off for anything that is not a player's companion).</summary>
        public static CompanionClearAdds ClearAddsOf(GameBot bot) =>
            CompanionOf(bot, out GamePlayer leader) is GameBot companion ? ClearAdds(leader, companion.Name) : CompanionClearAdds.Off;

        /// <summary>
        /// Whether the habit picks up this monster: On takes any add, Auto only trial monsters (Master Level trials, where
        /// copies and adds must die first: 4.6 Ghillan, 5.3 Hapy), Off none. Pure.
        /// </summary>
        public static bool ClearsAdd(CompanionClearAdds habit, bool trialMonster) => habit switch
        {
            CompanionClearAdds.On => true,
            CompanionClearAdds.Auto => trialMonster,
            _ => false,
        };

        public static bool TryParseClearAdds(string word, out CompanionClearAdds habit)
        {
            switch (word?.Trim().ToLowerInvariant())
            {
                case "on": case "yes": case "always": case "clear":
                    habit = CompanionClearAdds.On; return true;
                case "off": case "no": case "never":
                    habit = CompanionClearAdds.Off; return true;
                case "auto": case "default": case "trials": case "trial":
                    habit = CompanionClearAdds.Auto; return true;
                default:
                    habit = CompanionClearAdds.Auto; return false;
            }
        }

        /// <summary>The habit in words, for /bots orders and /companion list. Pure.</summary>
        public static string ClearAddsWords(CompanionClearAdds habit) => habit switch
        {
            CompanionClearAdds.On => "clears adds first",
            CompanionClearAdds.Off => "never clears adds",
            _ => "clears adds in ML trials",
        };

        public static bool TryParseRole(string word, out CompanionRole role)
        {
            switch (word?.Trim().ToLowerInvariant())
            {
                case "heal": case "healer": case "heals": case "heal-first":
                    role = CompanionRole.Heal; return true;
                case "fight": case "fighter": case "damage": case "dps": case "fight-first":
                    role = CompanionRole.Fight; return true;
                case "auto": case "default": case "normal":
                    role = CompanionRole.Auto; return true;
                default:
                    role = CompanionRole.Auto; return false;
            }
        }

        /// <summary>"stance=passive;assist=Gwarp;role=heal" for the account_companions row ("" when there is none). Pure.</summary>
        public static string Encode(CompanionStance? stance, string assist, CompanionRole role) =>
            Encode(stance, assist, role, CompanionClearAdds.Auto);

        /// <summary>As above, with the clear-adds habit ("adds=on|off"; Auto is not written). Pure.</summary>
        public static string Encode(CompanionStance? stance, string assist, CompanionRole role, CompanionClearAdds clearAdds)
        {
            var parts = new List<string>();
            if (stance != null)
                parts.Add($"stance={Word(stance.Value)}");
            if (!string.IsNullOrWhiteSpace(assist))
                parts.Add($"assist={assist.Trim()}");
            if (role != CompanionRole.Auto)
                parts.Add($"role={role.ToString().ToLowerInvariant()}");
            if (clearAdds != CompanionClearAdds.Auto)
                parts.Add($"adds={clearAdds.ToString().ToLowerInvariant()}");
            return string.Join(";", parts);
        }

        /// <summary>The clear-adds habit in <see cref="Encode(CompanionStance?, string, CompanionRole, CompanionClearAdds)"/>'s text. Pure.</summary>
        public static CompanionClearAdds DecodeClearAdds(string text)
        {
            foreach (string part in (text ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                int eq = part.IndexOf('=');
                if (eq > 0 && part[..eq].Trim().Equals("adds", StringComparison.OrdinalIgnoreCase) &&
                    TryParseClearAdds(part[(eq + 1)..], out CompanionClearAdds habit))
                    return habit;
            }
            return CompanionClearAdds.Auto;
        }

        /// <summary>Reads <see cref="Encode"/>'s text; unknown or broken parts are skipped. Pure.</summary>
        public static (CompanionStance? Stance, string Assist, CompanionRole Role) Decode(string text)
        {
            CompanionStance? stance = null;
            string assist = null;
            CompanionRole role = CompanionRole.Auto;
            foreach (string part in (text ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                int eq = part.IndexOf('=');
                if (eq <= 0)
                    continue;
                string key = part[..eq].Trim().ToLowerInvariant(), value = part[(eq + 1)..].Trim();
                if (key == "stance" && TryParseStance(value, out CompanionStance s))
                    stance = s;
                else if (key == "assist" && value.Length > 0)
                    assist = value;
                else if (key == "role" && TryParseRole(value, out CompanionRole r))
                    role = r;
            }
            return (stance, assist, role);
        }

        /// <summary>An account companion's saved orders, put back when it is summoned.</summary>
        public static void Restore(GamePlayer leader, GameBot bot)
        {
            if (bot?.CompanionRecord is not AccountCompanionRecord record || leader == null)
                return;
            (CompanionStance? stance, string assist, CompanionRole role) = Decode(record.Orders);
            CompanionClearAdds clearAdds = DecodeClearAdds(record.Orders);
            Update(leader, bot.Name, orders =>
            {
                orders.Stance = stance;
                orders.Assist = assist;
                orders.Role = role;
                orders.ClearAdds = clearAdds;
            });
        }

        /// <summary>Saves an account companion's orders on its row; /spawn helpers have no row and keep them in memory.</summary>
        public static void Save(GamePlayer leader, GameBot bot)
        {
            if (bot?.CompanionRecord is not AccountCompanionRecord record || leader == null)
                return;
            string text = Encode(OwnStance(leader, bot.Name), AssistName(leader, bot.Name), Role(leader, bot.Name), ClearAdds(leader, bot.Name));
            if (text == (record.Orders ?? ""))
                return;
            record.Orders = text;
            record.Dirty = true;
            try
            {
                if (record.IsPersisted)
                    GameServer.Database.SaveObject(record);
                else
                    GameServer.Database.AddObject(record);
            }
            catch (Exception)
            {
                // Orders still hold for this session; only the restart copy is lost.
            }
        }

        /// <summary>The stance a bot acts on: its own order, else the group-wide one. Pure.</summary>
        public static CompanionStance Effective(CompanionStance? own, bool leaderDefensive) =>
            own ?? (leaderDefensive ? CompanionStance.Defensive : CompanionStance.Aggressive);

        /// <summary>Reads a stance word (full or short). Pure.</summary>
        public static bool TryParseStance(string word, out CompanionStance stance)
        {
            switch (word?.Trim().ToLowerInvariant())
            {
                case "aggressive": case "agg": case "aggro": case "attack":
                    stance = CompanionStance.Aggressive; return true;
                case "defensive": case "def": case "defend": case "guard":
                    stance = CompanionStance.Defensive; return true;
                case "passive": case "pass": case "peace": case "none":
                    stance = CompanionStance.Passive; return true;
                default:
                    stance = CompanionStance.Aggressive; return false;
            }
        }

        public static string Word(CompanionStance stance) => stance.ToString().ToLowerInvariant();

        /// <summary>The bots whose name starts with <paramref name="name"/>, or all of them when no name is given. Pure.</summary>
        public static T[] Pick<T>(IEnumerable<T> bots, Func<T, string> nameOf, string name) =>
            string.IsNullOrWhiteSpace(name)
                ? bots.ToArray()
                : bots.Where(bot => nameOf(bot)?.StartsWith(name.Trim(), StringComparison.OrdinalIgnoreCase) == true).ToArray();

        /// <summary>
        /// The companion bot behind an actor: the bot itself, or the bot that owns this pet (through pets of pets).
        /// Null for players, their pets, autonomous gamebots and anything else.
        /// </summary>
        public static GameBot CompanionOf(GameLiving actor, out GamePlayer leader)
        {
            leader = null;
            for (int depth = 0; depth < 8 && actor != null; depth++)
            {
                if (actor is GameBot bot)
                {
                    GamePlayer owner = bot.PlayerGroupLeader ?? bot.Owner;
                    if (bot.IsTemporaryGroupHelper && !bot.IsAutonomousWorldBot &&
                        owner != null && bot.Group != null && bot.Group == owner.Group)
                    {
                        leader = owner;
                        return bot;
                    }
                    return null;
                }
                actor = (actor as GameNPC)?.Brain is IControlledBrain controlled ? controlled.Owner : null;
            }
            return null;
        }

        /// <summary>
        /// The group member this bot was told to assist, while they are alive and in the same group, or null (the
        /// leader then, as always).
        /// </summary>
        public static GameLiving AssistedMember(GameBot bot, GamePlayer leader)
        {
            string name = AssistName(leader, bot?.Name);
            if (name == null || bot?.Group == null)
                return null;
            return bot.Group.GetMembersInTheGroup().FirstOrDefault(member =>
                member != bot && member != leader && member.IsAlive &&
                member.Name.StartsWith(name, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>A short summary of one bot's orders for /bots orders. Pure.</summary>
        public static string Summary(string botName, CompanionStance stance, bool ownStance, string assist, bool staying,
            CompanionRole role = CompanionRole.Auto, CompanionClearAdds clearAdds = CompanionClearAdds.Auto) =>
            $"{botName}: {Word(stance)}{(ownStance ? "" : " (group setting)")}, " +
            $"assists {(assist == null ? "you" : assist)}, {(staying ? "staying put" : "following you")}" +
            (role == CompanionRole.Heal ? ", heals first" : role == CompanionRole.Fight ? ", fights first" : "") +
            (clearAdds == CompanionClearAdds.Auto ? "" : $", {ClearAddsWords(clearAdds)}");
    }
}
