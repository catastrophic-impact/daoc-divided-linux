using System.Collections.Generic;
using DOL.GS.Spells;

namespace DOL.GS
{
    // Living Server #667 (44e83e64a9). Retain DR's one-minute pause after a declined resurrection.
    public static partial class PlayerGroupOrders
    {
        public const long RezMilliseconds = 60_000;
        public const string NobodyDeadLine = "Nobody in your group is waiting for a resurrection.";
        public const string NoRezzerLine = "None of your available companions can resurrect.";

        public static string RezEnds(bool noneLeft, long sinceGiven) =>
            noneLeft ? "done" : sinceGiven >= RezMilliseconds ? "timeout" : null;

        public readonly record struct RezCorpse(bool Healer, int Distance, bool HeldByOther, bool Offered);

        public static bool RezBefore(in RezCorpse a, in RezCorpse b) => a.Healer != b.Healer ? a.Healer : a.Distance < b.Distance;

        public static int RezPick(IReadOnlyList<RezCorpse> corpses)
        {
            int best = -1;
            for (int i = 0; i < corpses.Count; i++)
                if (!corpses[i].HeldByOther && !corpses[i].Offered && (best < 0 || RezBefore(corpses[i], corpses[best])))
                    best = i;
            return best;
        }

        private static bool CanRez(GameBot bot) => bot.ResurrectionSpell is { } spell && spell.Level <= bot.Level;

        public static bool HealerCorpse(GameLiving corpse) => corpse switch
        {
            GameBot { CharacterClass: not null } bot => BotPartyRoles.IsHealingClass((eCharacterClass)bot.CharacterClass.ID),
            GamePlayer { CharacterClass: not null } player => BotPartyRoles.IsHealingClass((eCharacterClass)player.CharacterClass.ID),
            _ => false,
        };

        public static List<GameLiving> DeadOf(GamePlayer player)
        {
            var dead = new List<GameLiving>();
            Group group = player?.Group;
            if (group == null) return dead;
            foreach (GameLiving member in group.GetMembersInTheGroup())
            {
                if (member == null || member.IsAlive || member.Group != group ||
                    member.ObjectState != GameObject.eObjectState.Active || member.CurrentRegionID != player.CurrentRegionID ||
                    member.Realm != player.Realm || !player.IsWithinRadius(member, DOL.AI.Brain.BotBrain.GROUP_DEFENSE_ASSIST_RADIUS))
                    continue;
                if (member.TempProperties.GetProperty<GameLiving>("RESURRECT_CASTER") != null ||
                    BotGroupSupport.RecentlyDeclined(member.TempProperties.GetProperty<long>(
                        ResurrectSpellHandler.RESURRECT_DECLINED_AT_PROPERTY), GameLoop.GameLoopTime))
                    continue;
                dead.Add(member);
            }
            return dead;
        }

        public static GamePlayer RezLeader(GameBot bot)
        {
            GamePlayer leader = Commander(bot, out GroupOrder order, out _);
            return order == GroupOrder.Rez ? leader : null;
        }

        public static GameLiving RezClaim(GamePlayer player, GameBot rezzer)
        {
            if (player == null || RezLeader(rezzer) != player || !CanRez(rezzer) || !States.TryGetValue(player, out State state))
                return null;
            List<GameLiving> dead = DeadOf(player);
            dead.RemoveAll(corpse => BotGroupSupport.AnotherHealerIsRaising(rezzer, corpse));
            lock (state)
            {
                if (state.Order != GroupOrder.Rez || state.Group != player.Group) return null;
                state.RezClaims ??= new Dictionary<GameLiving, GameBot>();
                foreach (GameLiving corpse in new List<GameLiving>(state.RezClaims.Keys))
                {
                    GameBot assigned = state.RezClaims[corpse];
                    if (corpse.IsAlive || corpse.Group != state.Group || !Obeys(assigned, player) || !CanRez(assigned) ||
                        assigned == rezzer && !dead.Contains(corpse))
                        state.RezClaims.Remove(corpse);
                }
                foreach (var claim in state.RezClaims)
                    if (claim.Value == rezzer)
                        return claim.Key;
                var choices = new List<RezCorpse>(dead.Count);
                foreach (GameLiving corpse in dead)
                    choices.Add(new RezCorpse(HealerCorpse(corpse), rezzer.GetDistanceTo(corpse),
                        state.RezClaims.ContainsKey(corpse), corpse.TempProperties.GetProperty<GameLiving>("RESURRECT_CASTER") != null));
                int chosen = RezPick(choices);
                if (chosen < 0) return null;
                state.RezClaims[dead[chosen]] = rezzer;
                return dead[chosen];
            }
        }

        public static void RezRelease(GamePlayer player, GameBot rezzer)
        {
            if (player == null || !States.TryGetValue(player, out State state)) return;
            lock (state)
            {
                if (state.RezClaims == null) return;
                foreach (var claim in state.RezClaims)
                    if (claim.Value == rezzer)
                    {
                        state.RezClaims.Remove(claim.Key);
                        return;
                    }
            }
        }
    }
}
