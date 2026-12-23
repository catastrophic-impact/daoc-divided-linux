using System;
using System.Linq;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;

namespace DOL.GS
{
    /// <summary>Settings for the all-relics bonus (daoc-divided-linux addition).</summary>
    public static class AllRelicsBonusProperties
    {
        [ServerProperty("server", "all_relics_bonus_percent", "When one realm holds every relic, each of its players online then gets this percent of the realm points between their current realm level and the next. 0 = off. Bots do not get it.", 25)]
        public static int PERCENT;
    }

    /// <summary>Owner 2026-12-23: a realm that takes all the relics rewards its players. Once per holding (it fires when a realm goes from not holding all to holding all).</summary>
    public static class AllRelicsBonus
    {
        private static eRealm _holder = eRealm.None;

        /// <summary>The realm holding every relic, or None. Pure over the relics' realm and mounted state.</summary>
        public static eRealm Holder(System.Collections.Generic.IReadOnlyCollection<(eRealm Realm, bool Mounted)> relics)
        {
            if (relics == null || relics.Count == 0 || relics.Any(r => !r.Mounted))
                return eRealm.None;
            eRealm first = relics.First().Realm;
            return first != eRealm.None && relics.All(r => r.Realm == first) ? first : eRealm.None;
        }

        /// <summary>Realm points a player gets: the percent of the span from their realm level to the next. 0 at the top. Pure.</summary>
        public static long Award(int realmLevel, int percent)
        {
            long[] table = GamePlayer.REALMPOINTS_FOR_LEVEL;
            if (percent <= 0 || realmLevel < 0 || realmLevel + 1 >= table.Length)
                return 0;
            return (table[realmLevel + 1] - table[realmLevel]) * Math.Min(100, percent) / 100;
        }

        /// <summary>Called after a relic changed pads; looks a moment later, when the pad state has settled.</summary>
        public static void Check()
        {
            if (AllRelicsBonusProperties.PERCENT <= 0)
                return;
            _ = new ECSGameTimer(null, _ =>
            {
                try
                {
                    eRealm holder = Holder(RelicMgr.GetRelics().Select(r => (r.Realm, r.IsMounted)).ToArray());
                    if (holder == _holder)
                        return 0;
                    _holder = holder;
                    if (holder == eRealm.None)
                        return 0;
                    string name = GlobalConstants.RealmToName(holder);
                    foreach (GamePlayer player in ClientService.Instance.GetPlayers())
                    {
                        if (player.Realm != holder || player.Client?.Account?.PrivLevel > 1)
                            continue;
                        long points = Award(player.RealmLevel, AllRelicsBonusProperties.PERCENT);
                        player.Out.SendMessage($"{name} holds every relic! The realm's strength is yours.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                        if (points > 0)
                            player.GainRealmPoints(points, false);
                    }
                    Logging.LoggerManager.Create(typeof(AllRelicsBonus)).Info($"ALL_RELICS_BONUS realm={name}");
                }
                catch (Exception ex)
                {
                    Logging.LoggerManager.Create(typeof(AllRelicsBonus)).Error("ALL_RELICS_BONUS failed", ex);
                }
                return 0;
            }, 3000);
        }
    }
}
