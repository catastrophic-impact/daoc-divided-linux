using DOL.AI.Brain;
using DOL.GS.ServerProperties;

namespace DOL.GS
{
    /// <summary>
    /// Shared PvE focus for one autonomous party. Adapted from Living Server 65ab03f6b6,
    /// 0913c49b27 and 74d6547f35 (True165 897ddfa and f745061).
    /// </summary>
    public sealed class BotPartyMainAssist
    {
        public const long StaleMilliseconds = 10_000;
        public const int SelfDefensePercent = 50;

        // A group can have several tanks thinking on different workers. Read and change the caller,
        // monster and timestamp together. No pathfinding, combat decisions or group locks inside this lock.
        private readonly object _sync = new();
        private GameBot _tank;
        private GameNPC _target;
        private long _confirmedAt;

        private static bool OrdinaryBot(GameBot bot) =>
            bot is { IsAutonomousWorldBot: true, IsTemporaryGroupHelper: false, IsAccountCompanion: false,
                IsPlayerLedGroup: false, Owner: null, IsEpicSpecialForce: false } &&
            !PlayerEventArmy.IsEventBotId(bot.DatabaseID);

        public static bool Applies(GameBot bot, Group group)
        {
            if (!Properties.BOT_PARTY_MAIN_ASSIST || group == null || bot?.Group != group || !OrdinaryBot(bot) ||
                !AutonomousObjectiveAssignments.Is(bot, eAutonomousObjectiveKind.GroupPve) ||
                BotDutyLeases.KindOf(bot) is not (eDutyLeaseKind.None or eDutyLeaseKind.BotGroupSession) ||
                bot.CurrentRegionID == AutonomousNewFrontiersPolicy.RegionId ||
                ServerRules.HybridCoopRules.IsBattlegroundRegion(bot.CurrentRegionID) ||
                ServerRules.HybridCoopRules.IsWarLocation(bot.CurrentRegionID, bot.CurrentZone?.ID ?? ushort.MaxValue) ||
                AutonomousWorldBotController.IsBattleground(bot) || AutonomousRealmRaid.GetView(group) != null)
                return false;

            // A player can join a bot-led party without becoming its leader.
            var members = group.GetMembersInTheGroup();
            if (members.Count < 2)
                return false;
            foreach (GameLiving member in members)
            {
                if (member is not GameBot other || !OrdinaryBot(other))
                    return false;
            }
            return true;
        }

        public static bool DefendsSelf(int healthPercent, GameLiving directAttacker) =>
            directAttacker != null && (healthPercent < SelfDefensePercent || BotPvpCrowdControl.PlayerLike(directAttacker));

        public static bool IsMonster(GameLiving target) =>
            target is GameNPC npc && npc is not GameBot and not GameSiegeWeapon &&
            npc.Brain is not IControlledBrain && npc.Realm == eRealm.None;

        private bool Current(Group group, long now) =>
            _tank is { IsAlive: true, ObjectState: GameObject.eObjectState.Active } && _tank.Group == group &&
            _target is { IsAlive: true, ObjectState: GameObject.eObjectState.Active } &&
            _tank.CurrentRegion == _target.CurrentRegion && now >= _confirmedAt && now - _confirmedAt <= StaleMilliseconds;

        public GameNPC Read(Group group, long now)
        {
            GameNPC target;
            lock (_sync)
            {
                if (!Current(group, now))
                    return null;
                target = _target;
            }

            // Crowd control can land after the tank's turn, before the next party member acts.
            return BotBrain.IsBreakablyControlled(target) ? null : target;
        }

        /// <summary>Returns true only for a changed target, so refreshing the same call produces no log traffic.</summary>
        public bool Offer(Group group, GameBot tank, GameNPC target, bool peel, long now)
        {
            if (group == null || tank?.Group != group || !IsMonster(target) || BotBrain.IsBreakablyControlled(target))
                return false;

            lock (_sync)
            {
                if (now < _confirmedAt)
                    return false;
                bool live = Current(group, now);
                if (live && ((peel && target != _target) || (_tank != tank && _tank.TargetObject == _target)))
                    return false;

                bool changed = !live || _target != target;
                _tank = tank;
                _target = target;
                _confirmedAt = now;
                return changed;
            }
        }
    }
}
