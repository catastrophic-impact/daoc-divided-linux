using System;
using System.Collections.Generic;
using System.Linq;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;

namespace DOL.GS
{
    /// <summary>Settings for calling a realm raid from the King (daoc-divided-linux addition).</summary>
    public static class RealmRaidKingCallProperties
    {
        [ServerProperty("bots", "raid_call_cost_gold", "Gold a level-50 player pays the King to call a realm raid (refunded if the raid never forms). 0 = free.", 200)]
        public static int COST_GOLD;
    }

    /// <summary>
    /// A player asks their realm's King to call a raid (owner 2026-12-23): the choice list, the gold, and the existing forced call (the boss's tale,
    /// then the muster). The gold goes back if the raid never opens. Pure parts: <see cref="Cost"/>, <see cref="Refusal"/>.
    /// </summary>
    public static class RealmRaidKingCall
    {
        private sealed record Payment(string PlayerId, long Copper);
        private static readonly Dictionary<(eRealm Realm, string Id), Payment> Paid = new();
        private static readonly object Gate = new();
        private static bool _subscribed;

        public static long Cost => Money.GetMoney(0, 0, Math.Max(0, RealmRaidKingCallProperties.COST_GOLD), 0, 0);

        private static string GoldText(long copper) => $"{copper / 10_000} gold";

        /// <summary>Why this player cannot call a raid now, or null. Pure.</summary>
        public static string Refusal(int level, bool sameRealm, int callable, long money, long cost) =>
            !sameRealm ? "I answer to my own realm only."
            : level < 50 ? "Come back at your fiftieth season."
            : callable == 0 ? "The realm is already at war, or its enemies are not to be found. Ask again later."
            : money < cost ? $"A call to arms costs {GoldText(cost)}. You do not have it."
            : null;

        /// <summary>The King's raid offer, one [name] per raid.</summary>
        public static string Offer(GamePlayer player, eRealm realm, out string[] names)
        {
            var callable = AutonomousRealmRaid.Callable(realm);
            names = callable.Select(d => d.Name).Distinct().ToArray();
            string refusal = Refusal(player.Level, player.Realm == realm, callable.Length, player.GetCurrentMoney(), Cost);
            return refusal ?? $"The realm can be called against: {string.Join(", ", names.Select(n => "[" + n + "]"))}. It costs {GoldText(Cost)}, and I return it if the host never gathers.";
        }

        /// <summary>The player named a raid: pay, then call it. Returns the King's answer, or null when the text is not a raid.</summary>
        public static string TryCall(GamePlayer player, eRealm realm, string text)
        {
            var callable = AutonomousRealmRaid.Callable(realm);
            var chosen = callable.FirstOrDefault(d => string.Equals(d.Name, text?.Trim(), StringComparison.OrdinalIgnoreCase));
            if (chosen == null)
                return null;
            long cost = Cost;
            string refusal = Refusal(player.Level, player.Realm == realm, callable.Length, player.GetCurrentMoney(), cost);
            if (refusal != null)
                return refusal;
            if (!_subscribed)
                lock (Gate)
                    if (!_subscribed)
                    {
                        AutonomousRealmRaid.CallEnded += OnCallEnded;
                        _subscribed = true;
                    }
            if (cost > 0 && !player.RemoveMoney(cost, "You pay {0} to call the realm to arms."))
                return "You do not have the gold.";
            bool waitsForTale = AutonomousRealmRaid.BeginForcedCall(chosen.Id, realm, out string reason);
            bool accepted = waitsForTale || AutonomousRealmRaid.Start(chosen.Id, realm, out reason, forced: true);
            if (!accepted)
            {
                if (cost > 0)
                    player.AddMoney(cost, "Your {0} is returned.");
                return "It cannot be done now: " + reason;
            }
            if (cost > 0 && waitsForTale)
                lock (Gate)
                    Paid[(realm, chosen.Id)] = new Payment(player.InternalID, cost);
            return $"So it shall be. The host gathers against {chosen.Name}; watch your realm chat, and be at the muster when it forms.";
        }

        private static void OnCallEnded(eRealm realm, string id, bool opened)
        {
            Payment payment;
            lock (Gate)
            {
                if (!Paid.Remove((realm, id), out payment) || opened)
                    return;
            }
            // The raid never formed: the gold goes back to the caller if they are online (a log line says when not).
            GamePlayer caller = ClientService.Instance.GetPlayers().FirstOrDefault(p => p.InternalID == payment.PlayerId);
            if (caller != null)
                caller.AddMoney(payment.Copper, "The call came to nothing: your {0} is returned.");
            else
                Logging.LoggerManager.Create(typeof(RealmRaidKingCall)).Warn($"RAID_CALL_REFUND_LOST player={payment.PlayerId} copper={payment.Copper}");
        }
    }
}
