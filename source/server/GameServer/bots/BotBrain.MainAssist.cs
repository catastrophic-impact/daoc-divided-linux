using System.Runtime.CompilerServices;
using DOL.GS;
using DOL.GS.ServerProperties;

namespace DOL.AI.Brain
{
    public partial class BotBrain
    {
        private static readonly ConditionalWeakTable<Group, BotPartyMainAssist> PartyKillTargets = new();

        // The same safety rules apply to the tank calling a target and the damage dealer following it.
        private bool CanAssistPartyAgainst(GameNPC target) =>
            BotPartyMainAssist.IsMonster(target) && !IsUntargetableForMe(target) && CanDefendAgainst(target) &&
            Body.IsWithinRadius(target, GROUP_DEFENSE_ASSIST_RADIUS) && !ShouldBeIgnoredFromAggroList(target) &&
            _autonomousWorldController?.IgnoresTarget(target) != true && !EpicEncounterTactics.MustNotHit(BotBody, target);

        private GameLiving PartyMainAssistTarget(GameLiving directAttacker)
        {
            if (!Properties.BOT_PARTY_MAIN_ASSIST || BotBody?.Group is not { } group ||
                !PartyKillTargets.TryGetValue(group, out BotPartyMainAssist assist) || IsTankClass ||
                BotPartyMainAssist.DefendsSelf(Body.HealthPercent, directAttacker) ||
                BotPvpCrowdControl.PlayerLike(Body.TargetObject as GameLiving) || !BotPartyMainAssist.Applies(BotBody, group))
                return null;

            GameNPC target = assist.Read(group, GameLoop.GameLoopTime);
            if (target == null || !CanAssistPartyAgainst(target))
                return null;

            if (!AggroList.ContainsKey(target))
                AddToAggroList(target, 1);
            return AggroList.ContainsKey(target) ? target : null;
        }

        private void OfferPartyKillTarget(GameLiving target, bool peel)
        {
            if (!Properties.BOT_PARTY_MAIN_ASSIST || BotBody?.Group is not { } group || !IsTankClass ||
                target is not GameNPC npc || !(Body.IsAttacking || Body.InCombat) ||
                !BotPartyMainAssist.Applies(BotBody, group) || !CanAssistPartyAgainst(npc))
                return;

            BotPartyMainAssist assist = PartyKillTargets.GetValue(group, static _ => new BotPartyMainAssist());
            if (assist.Offer(group, BotBody, npc, peel, GameLoop.GameLoopTime) && BotDiagnostics.Enabled)
                log.Info($"AUTONOMOUS_PARTY_KILL_TARGET id={BotBody.DatabaseID} targetId={npc.ObjectID} " +
                         $"targetLevel={npc.Level} peel={peel} members={group.MemberCount} region={Body.CurrentRegionID}");
        }
    }
}
