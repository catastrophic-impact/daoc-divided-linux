using System;
using System.Linq;
using System.Runtime.CompilerServices;
using DOL.Events;
using DOL.GS.Keeps;
using DOL.Logging;

namespace DOL.GS
{
    /// <summary>
    /// DR-032 (playtest 2026-11-07 #21, again 2026-11-29): when a realm takes a keep, the rams its bots set up for that
    /// siege stayed in the world. A ram only hits doors, and the doors are now its own realm's, so it could do nothing;
    /// but the next realm to attack the keep fought those rams (Hibernia's bots spent minutes on two Albion "heavy siege
    /// ram"s at Dun Scathaig while the lord stood untouched). On a capture, the new owner's bot-made rams near the keep
    /// are removed. Rams a player made, rams a player controls, other realms' rams and catapults, trebuchets and
    /// ballistas are left alone.
    /// </summary>
    public static class AutonomousSiegeCleanup
    {
        private static readonly Logger Log = LoggerManager.Create(typeof(AutonomousSiegeCleanup));
        private static readonly ConditionalWeakTable<GameSiegeWeapon, object> BotMade = new();
        private static readonly object HandlerSync = new();
        private static bool _handlerRegistered;

        /// <summary>How far from the keep's centre a ram of the siege can stand (gates sit up to ~1,500 out, a ram
        /// up to its reach in front of them).</summary>
        public const int CaptureRadius = 2500;

        /// <summary>Marks an engine an autonomous bot made for a siege (synthetic or from a bought kit).</summary>
        public static void MarkBotMade(GameSiegeWeapon weapon)
        {
            if (weapon != null) BotMade.AddOrUpdate(weapon, null);
        }

        public static bool IsBotMade(GameSiegeWeapon weapon) => weapon != null && BotMade.TryGetValue(weapon, out _);

        /// <summary>The rule, without the world: a bot-made ram of the realm that now owns the keep, not in a
        /// player's hands, within the capture radius of the keep, in the keep's region.</summary>
        public static bool ShouldRemoveAfterCapture(bool botMade, bool isRam, eRealm weaponRealm, eRealm newOwner,
            bool playerControlled, bool sameRegion, long distanceSquared) =>
            botMade && isRam && !playerControlled && sameRegion && newOwner != eRealm.None && weaponRealm == newOwner &&
            distanceSquared <= (long)CaptureRadius * CaptureRadius;

        [GameServerStartedEvent]
        public static void Start(DOLEvent e, object sender, EventArgs args)
        {
            lock (HandlerSync)
            {
                if (_handlerRegistered) return;
                GameEventMgr.AddHandlerUnique(KeepEvent.KeepTaken, OnKeepTaken);
                _handlerRegistered = true;
            }
        }

        [GameServerStoppedEvent]
        public static void Stop(DOLEvent e, object sender, EventArgs args)
        {
            lock (HandlerSync)
            {
                if (!_handlerRegistered) return;
                GameEventMgr.RemoveHandler(KeepEvent.KeepTaken, OnKeepTaken);
                _handlerRegistered = false;
            }
        }

        private static void OnKeepTaken(DOLEvent e, object sender, EventArgs args)
        {
            if (args is not KeepEventArgs { Keep: { } keep }) return;
            try { RemoveUselessRams(keep); }
            catch (Exception ex) { Log.Error($"RVR_SIEGE_CLEANUP failed keep=\"{keep.Name}\"", ex); }
        }

        public static int RemoveUselessRams(AbstractGameKeep keep)
        {
            GameSiegeWeapon[] candidates = BotMade.Select(pair => pair.Key).Where(w => w != null &&
                w.ObjectState == GameObject.eObjectState.Active &&
                ShouldRemoveAfterCapture(true, w is GameSiegeRam, w.Realm, keep.Realm, w.Owner is GamePlayer,
                    w.CurrentRegionID == keep.Region,
                    (long)(w.X - keep.X) * (w.X - keep.X) + (long)(w.Y - keep.Y) * (w.Y - keep.Y))).ToArray();
            foreach (GameSiegeWeapon ram in candidates)
            {
                ram.ReleaseControl();
                ram.Delete();
                BotMade.Remove(ram);
            }
            if (candidates.Length > 0 && Log.IsInfoEnabled)
                Log.Info($"RVR_SIEGE_CLEANUP keep=\"{keep.Name}\" realm={keep.Realm} removed={candidates.Length} engines={string.Join(",", candidates.Select(w => w.ObjectID))}");
            return candidates.Length;
        }
    }
}
