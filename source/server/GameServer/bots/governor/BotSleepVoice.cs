using System;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
    /// <summary>
    /// A tell to a bot that is logged out by level-of-detail gets an answer from the server, built from its saved record and its
    /// simulated state (owner 2026-12-22: the server speaks for sleeping bots, no login). Short lower-case lines like the voiced bots
    /// use; what is said always matches the record (zone, level, class, dead or alive).
    /// </summary>
    public static class BotSleepVoice
    {
        /// <summary>The line a sleeping bot answers with. Pure: <paramref name="roll"/> picks between wordings, in [0,1).</summary>
        public static string Reply(string message, string zone, int level, string className, bool dead, bool onRvr, double roll)
        {
            string m = (message ?? string.Empty).ToLowerInvariant();
            string where = string.IsNullOrWhiteSpace(zone) ? "out in the world" : "in " + zone;
            string Pick(params string[] options) => options[Math.Min(options.Length - 1, (int)(Math.Clamp(roll, 0, 0.9999) * options.Length))];
            if (dead && (m.Contains("rez") || m.Contains("res ") || m.Contains("help") || m.Contains("where") || m.Contains("?")))
                return Pick("dead atm, waiting to release", "died, rel soon");
            if (m.Contains("where") || m.Contains("wya") || m.Contains("location"))
                return Pick($"{where}", $"im {where}");
            if (m.Contains("level") || m.Contains("lvl") || m.Contains("class") || m.Contains("what are you") || m.Contains("what r u"))
                return Pick($"{level} {className}", $"lvl {level} {className}");
            if (m.Contains("group") || m.Contains("grp") || m.Contains("lfg") || m.Contains("join") || m.Contains("party") || m.Contains("inv"))
                return Pick("sure, inv me", "ok inv me and ill come", "yep send an inv");
            if (m.Contains("rvr") || m.Contains("frontier") || m.Contains("keep"))
                return onRvr ? Pick("yeah im out in the frontier", "in rvr now") : Pick("maybe later, im on pve", "not rn");
            if (m.Contains("thanks") || m.Contains("thx") || m.Contains("ty"))
                return Pick("np", "no worries");
            if (m.Contains("hi") || m.Contains("hello") || m.Contains("hey") || m.Contains("sup"))
                return Pick("hey", "hi", "hey there");
            return Pick("hm?", "busy right now", "what's up?");
        }

        /// <summary>Called by /send when no player or world bot has the name: if a sleeping bot of the player's realm does, answers for it.
        /// True when the tell was taken (the sender sees "You send ..." and, a few seconds later, the answer).</summary>
        public static bool TryTell(GamePlayer player, string name, string message)
        {
            if (!BotLod.Enabled || player == null)
                return false;
            OfflineWorldBotRecord record = BotLod.FindSleepingByName(BotLod.Sleeping((int)player.Realm), name);
            if (record == null || record.IsRetired)
                return false;
            bool dead = BotSim.TryGetState(record.BotId, out BotSim.State state) && state.Dead;
            string text = Reply(message, record.ZoneName, record.Level, record.ClassName, dead, record.ObjectiveKind is "RvR" or "Battleground", Random.Shared.NextDouble());
            string botName = record.Name;
            ChatUtil.SendSendMessage(player.Client, "Social.SendMessage.Private.YouSendTo", message, botName);
            _ = new ECSGameTimer(player, _ =>
            {
                if (player.ObjectState == GameObject.eObjectState.Active && player.Client != null)
                    ChatUtil.SendSendMessage(player.Client, "Social.ReceiveMessage.Private.Sends", botName, text);
                return 0;
            }, 2_000 + Random.Shared.Next(3_000));
            return true;
        }
    }
}
