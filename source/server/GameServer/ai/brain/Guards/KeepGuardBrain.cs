using DOL.GS;
using DOL.GS.Keeps;

namespace DOL.AI.Brain
{
    public class KeepGuardBrain : StandardMobBrain
    {
        protected GameKeepGuard _keepGuardBody;

        public override GameNPC Body
        {
            get => _keepGuardBody ?? base.Body;
            set
            {
                _keepGuardBody = value as GameKeepGuard;
                base.Body = value;
            }
        }

        public override int ThinkInterval => 500;

        public KeepGuardBrain() : base()
        {
            FSM.Add(new GuardState_RETURN_TO_SPAWN(this));
        }

        public void SetAggression(int aggroLevel, int aggroRange)
        {
            AggroLevel = aggroLevel;
            AggroRange = aggroRange;
        }

        protected override void CheckPlayerAggro()
        {
            foreach (GamePlayer player in Body.GetPlayersInRadius((ushort) AggroRange))
            {
                if (!CanAggroTarget(player))
                    continue;

                // Enemy keep guards leave an angler alone too. KeepGuardBrain overrides CanAggroTarget without calling
                // StandardMobBrain's, so the check is repeated here; an angler who attacks the keep is in combat and fair game.
                if (DOL.GS.Fishing.FishingAggro.IsPeacefulAngler(player))
                {
                    continue;
                }

                if (Body is not GuardStealther && player.IsStealthed)
                    continue;

                if (player.effectListComponent.ContainsEffectForEffectType(eEffect.Shade))
                    continue;

                CheckSightFromPlayer(player, player);
            }
        }

        protected override void CheckNpcAggro()
        {
            foreach (GameNPC npc in Body.GetNPCsInRadius((ushort)AggroRange))
            {
                GameBot autonomous = npc as GameBot ?? (npc.Brain as IControlledBrain)?.GetLivingOwner() as GameBot;
                if (autonomous?.IsAutonomousWorldBot == true)
                {
                    if (!npc.IsAlive || npc.IsStealthed || !CanAggroTarget(npc) ||
                        !PathfindingProvider.Instance.HasLineOfSight(Body.CurrentZone, new(Body.X, Body.Y, Body.Z),
                            new(npc.X, npc.Y, npc.Z), PathfindingProvider.Instance.DefaultFilters)) continue;
                    AddToAggroList(npc);
                    continue;
                }
                // Non-pet NPCs are ignored.
                if (npc is GameKeepGuard || npc.Brain == null || npc.Brain is not IControlledBrain npcBrain)
                    continue;

                GamePlayer player = npcBrain.GetPlayerOwner();

                if (player == null)
                    continue;

                if (!CanAggroTarget(npc))
                    continue;

                CheckSightFromPlayer(player, npc);
            }
        }

        private void CheckSightFromPlayer(GamePlayer player, GameLiving target)
        {
            // A proximity snapshot can outlive a zone change. Skip just this sight request
            // until the player (or pet owner) can see the guard in the same region again.
            Region region = Body.CurrentRegion;
            if (region == null || player.CurrentRegion != region || target.CurrentRegion != region)
                return;

            int x = player.X;
            int y = player.Y;
            Zone zone = region.GetZone(x, y);
            if (zone == null)
                return;

            WarMapMgr.AddGroup((byte)zone.ID, x, y, player.Name, (byte)player.Realm);
            SendAggroLosCheck(player, target);
        }

        public override bool CanAggroTarget(GameLiving target)
        {
            if (AggroLevel <= 0 || !GameServer.ServerRules.IsAllowedToAttack(Body, target, true))
                return false;

            GameBot autonomous = target as GameBot ?? ((target as GameNPC)?.Brain as IControlledBrain)?.GetLivingOwner() as GameBot;
            if (autonomous?.IsAutonomousWorldBot == true)
                return DOL.GS.ServerRules.HybridCoopRules.Enabled
                    ? DOL.GS.ServerRules.HybridCoopRules.KeepEnemy(_keepGuardBody.Component.Keep, autonomous)
                    : autonomous.Realm != eRealm.None && autonomous.Realm != Body.Realm;

            GamePlayer checkPlayer = null;

            if (target is GameNPC targetNpc && targetNpc.Brain is IControlledBrain targetBrain)
                checkPlayer = targetBrain.GetPlayerOwner();
            else if (target is GamePlayer targetPlayer)
                checkPlayer = targetPlayer;

            if (checkPlayer == null || !GameServer.KeepManager.IsEnemy(_keepGuardBody, checkPlayer, true))
                return false;

            return true;
        }
    }
}
