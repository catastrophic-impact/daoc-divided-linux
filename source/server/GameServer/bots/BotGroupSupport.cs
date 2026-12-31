using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace DOL.GS
{
    // Group-local, short-lived claims. No database work or additional timers.
    public static class BotGroupSupport
    {
        public static bool CanFinishResurrectionBeforeRelease(long castStarted, long deadline, long now, int castTime) =>
            castStarted > 0 && castStarted <= deadline && now >= castStarted &&
            now < castStarted + Math.Clamp((long)castTime + 2000, 2000, 60000);

        public static bool HasCorpseLineOfSight(GameBot caster, GameLiving corpse) =>
            caster.CurrentZone?.IsDungeon != true ||
            !PathfindingProvider.Instance.IsAvailable || !PathfindingProvider.Instance.HasNavmesh(caster.CurrentZone) ||
            PathfindingProvider.Instance.HasLineOfSight(caster.CurrentZone,
                new(caster.X, caster.Y, caster.Z), new(corpse.X, corpse.Y, corpse.Z),
                PathfindingProvider.Instance.DefaultFilters);
        private sealed class State
        {
            public readonly object Sync = new();
            public readonly CompanionRaidResurrectionReservations<GameLiving> Resurrection = new();
            public readonly Dictionary<GameBot, HealClaim> Heals = new();
            public GameLiving[] Guests = [];
            public long GuestsUntil;
        }

        /// <summary>How far round the asking healer a realm raid looks for real players fighting beside it.</summary>
        public const int RaidGuestRadius = 2_000;
        /// <summary>... at most this often per raid; every healer of the raid shares the list in between.</summary>
        public const long RaidGuestRefreshMilliseconds = 1_000;

        /// <summary>Pure (dragon-fight M1): a real player of the raid's realm, alive and in a fight, is healed with the raid.</summary>
        public static bool IsRaidGuest(bool alive, bool sameRealm, bool inCombat) => alive && sameRealm && inCombat;

        /// <summary>
        /// dragon-fight M1: real players of the realm fighting beside a realm raid without being in one of its parties
        /// (a player who came along without joining a party). The raid's shared heal claims covered only its roster, so its healers let
        /// that player die to the dragon's glare and breaths. Built at most once a second per raid by whichever healer asks
        /// first (one player-only search round that healer) and shared by all of them; empty outside a realm raid.
        /// </summary>
        public static GameLiving[] RaidGuests(GameBot bot)
        {
            if (bot == null || AutonomousRealmRaid.GetView(bot.Group) == null)
                return [];
            object scope = AutonomousRealmRaid.SupportScope(bot);
            if (scope == null || scope is Group)
                return [];
            State state = States.GetOrCreateValue(scope);
            long now = GameLoop.GameLoopTime;
            lock (state.Sync)
            {
                if (now < state.GuestsUntil)
                    return state.Guests;
                state.GuestsUntil = now + RaidGuestRefreshMilliseconds;
            }
            List<GameLiving> found = null;
            foreach (GamePlayer player in bot.GetPlayersInRadius(RaidGuestRadius))
                if (player != null && IsRaidGuest(player.IsAlive, player.Realm == bot.Realm, player.InCombat))
                    (found ??= new List<GameLiving>(2)).Add(player);
            GameLiving[] guests = found?.ToArray() ?? [];
            lock (state.Sync)
                state.Guests = guests;
            return guests;
        }
        private sealed record HealClaim(GameLiving Target, Spell Spell, long Started, long Expires);
        private static readonly ConditionalWeakTable<object, State> States = new();

        public static int CombatResurrectionBudget(int healers, int criticalMembers) =>
            Math.Max(0, Math.Min(healers / 2, healers - Math.Max(1, criticalMembers)));

        public static double ProjectedHealthPercent(int health, int maxHealth, double incoming) =>
            100.0 * (health + Math.Max(0, incoming)) / Math.Max(1, maxHealth);

        internal static bool UnderAttack(GameBot bot) => bot.IsBeingInterruptedByOther ||
            GameLoop.GameLoopTime - bot.LastAttackedByEnemyTick < 3000 ||
            bot.attackComponent.AttackerTracker.Attackers.Any(a => a.IsAlive && a.TargetObject == bot);

        public static bool ContinueResurrection(GameBot bot)
        {
            if (bot.Group != null && bot.IsAlive && !bot.IsCrowdControlled && !bot.IsSilenced && !UnderAttack(bot))
                return true;
            bot.StopCurrentSpellcast();
            CancelResurrection(bot);
            return false;
        }

        public static bool AnotherHealerIsRaising(GameBot bot, GameLiving corpse) =>
            AutonomousRealmRaid.SupportScope(bot) is { } scope && States.TryGetValue(scope, out State state) &&
            state.Resurrection.HeldByOther(bot, corpse, GameLoop.GameLoopTime);

        // An explicit order can override the usual healer budget, but the group still needs a single caster
        // per casualty. Reserve only when ready to cast so travel cannot consume the spell's reservation.
        public static bool TryReserveOrderedResurrection(GameBot bot, GameLiving corpse)
        {
            if (bot?.Group is not Group group || bot.ResurrectionSpell is not Spell spell ||
                !bot.IsAlive || corpse == null || corpse.IsAlive || corpse.Group != group ||
                corpse.ObjectState != GameObject.eObjectState.Active || corpse.CurrentRegionID != bot.CurrentRegionID ||
                corpse.TempProperties.GetProperty<GameLiving>("RESURRECT_CASTER") != null ||
                RecentlyDeclined(corpse.TempProperties.GetProperty<long>(
                    DOL.GS.Spells.ResurrectSpellHandler.RESURRECT_DECLINED_AT_PROPERTY), GameLoop.GameLoopTime) ||
                AutonomousRealmRaid.SupportScope(bot) is not { } scope)
                return false;

            return States.GetOrCreateValue(scope).Resurrection.TryReserve(bot, corpse, GameLoop.GameLoopTime, spell.CastTime,
                eligible: true, battleOngoing: false, availableHealers: int.MaxValue, urgentHealingNeeded: false,
                usesHealer: bot.CanCastHealSpells);
        }

        public static void CancelResurrection(GameBot bot)
        {
            // The scope is null when the group was disbanded since the check above (the brain runs on a worker thread).
            if (bot.Group != null && AutonomousRealmRaid.SupportScope(bot) is { } scope && States.TryGetValue(scope, out State state))
                state.Resurrection.ReleaseCaster(bot);
        }

        /// <summary>How far from the resurrector a hostile counts as a danger to a raised player: they stand where the caster is.</summary>
        public const int RaiseDangerRadius = 1_200;

        /// <summary>A hostile this far above or below a raise spot is on another floor.</summary>
        public const int RaiseFloorGap = 400;

        /// <summary>
        /// How long a rezzer that is left alone waits for an idle aggressive monster to move off before it raises a player
        /// anyway. The player stands up where the caster has stood unharmed all that time. A monster that is fighting
        /// still holds the raise.
        /// </summary>
        public const long RaiseWaitGiveUpMs = 20_000;

        /// <summary>Whether a rezzer kept from raising a player by an idle monster raises them anyway. Pure.</summary>
        public static bool RaiseWaitGivesUp(long waitingSince, long now, bool threatFighting, bool casterAttacked) =>
            waitingSince > 0 && now - waitingSince >= RaiseWaitGiveUpMs && !threatFighting && !casterAttacked;

        /// <summary>
        /// Whether a real player may be raised now. Play test 2026-10-28: a level 50 cleric raised a level 1 player in a
        /// level 25 camp; a leech hit the raised player before the rez damage immunity could heal it back (that effect heals
        /// after the hit, so a killing blow still kills) and he died again in two seconds, twice. Gamebot corpses keep the
        /// combat rez budget; a human player is raised once nothing near the caster is fighting or would aggro. Pure.
        /// </summary>
        public static bool SafeToRaisePlayer(int hostilesFightingNear, int aggressiveHostilesNear) =>
            hostilesFightingNear == 0 && aggressiveHostilesNear == 0;

        /// <summary>A hostile near a raise: where it is, whether it is fighting, and how close it aggroes (0: never).</summary>
        public readonly record struct RaiseHostile(Vector3 Position, bool Fighting, int AggroReach);

        /// <summary>Whether a player raised at <paramref name="point"/> would be safe from these hostiles. Pure.</summary>
        public static bool PointIsSafeToRaise(Vector3 point, IEnumerable<RaiseHostile> hostiles)
        {
            int fighting = 0, aggressive = 0;
            foreach (RaiseHostile hostile in hostiles)
            {
                // Discord report 2026-11-04 (Stonehenge Barrows): monsters on the floor above or below counted, so no spot in
                // a stacked dungeon was ever clear and companions stood buffing over the dead player.
                if (Math.Abs(point.Z - hostile.Position.Z) > RaiseFloorGap)
                    continue;
                float distance = Vector2.Distance(new(point.X, point.Y), new(hostile.Position.X, hostile.Position.Y));
                if (hostile.Fighting && distance <= RaiseDangerRadius) fighting++;
                else if (hostile.AggroReach > 0 && distance <= hostile.AggroReach) aggressive++;
            }
            return SafeToRaisePlayer(fighting, aggressive);
        }

        private static List<(GameNPC Npc, RaiseHostile Hostile)> RaiseHostiles(GameBot bot, int radius)
        {
            var list = new List<(GameNPC, RaiseHostile)>();
            // In a dungeon a monster behind a wall can't reach the raised player either.
            bool checkSight = bot.CurrentZone?.IsDungeon == true && PathfindingProvider.Instance.IsAvailable &&
                PathfindingProvider.Instance.HasNavmesh(bot.CurrentZone);
            Vector3 eye = new(bot.X, bot.Y, bot.Z + 50);
            foreach (GameNPC npc in bot.GetNPCsInRadius((ushort)Math.Min(ushort.MaxValue, radius)))
            {
                if (npc == null || npc == bot || npc is GameBot || !npc.IsAlive || npc.ObjectState != GameObject.eObjectState.Active ||
                    (npc.Flags & (GameNPC.eFlags.PEACE | GameNPC.eFlags.CANTTARGET)) != 0 || npc.Realm != eRealm.None ||
                    !GameServer.ServerRules.IsAllowedToAttack(bot, npc, true))
                    continue;
                int reach = npc.Brain is DOL.AI.Brain.StandardMobBrain brain && brain.AggroLevel > 0 && brain.AggroRange > 0
                    ? brain.AggroRange + 300 : 0;
                if (!npc.InCombat && reach == 0) continue;
                if (checkSight && Math.Abs(npc.Z - bot.Z) <= RaiseFloorGap &&
                    !PathfindingProvider.Instance.HasLineOfSight(bot.CurrentZone, eye, new(npc.X, npc.Y, npc.Z + 50),
                        PathfindingProvider.Instance.DefaultFilters))
                    continue;
                list.Add((npc, new RaiseHostile(new(npc.X, npc.Y, npc.Z), npc.InCombat, reach)));
            }
            return list;
        }

        /// <summary>How near a fighting red or purple monster a gamebot corpse lies when raising it only feeds the monster.</summary>
        public const int HardFoeCorpseRadius = 600;

        /// <summary>
        /// A gamebot is raised where its corpse lies. On the 2026-11-02 overnight run a raid raised a Mauler under Prince
        /// Ba'alorien (level 78) 78 times in an hour; it died again within 5-10 seconds each time. A corpse within
        /// <see cref="HardFoeCorpseRadius"/> of a fighting monster that cons red or purple to it waits instead (the raid
        /// releases it after its corpse wait, and it rejoins from its bind point). Pure.
        /// </summary>
        public static bool CorpseUnderHardFoe(Vector3 corpse, Vector3 foe, bool foeFighting, ConColor conToCorpse) =>
            foeFighting && conToCorpse >= ConColor.RED &&
            Vector2.Distance(new(corpse.X, corpse.Y), new(foe.X, foe.Y)) <= HardFoeCorpseRadius;

        /// <summary>
        /// DR-396: in a player's party the rule above gives way while a living member holds the monster. A companion that
        /// died on a trial boss lay "under" it for the whole fight (ML 2.10: two dead for the last 12 minutes), though the
        /// tank still had the boss and the healers were free. With nobody holding it the corpse still waits. Pure.
        /// </summary>
        public static bool HardFoeStopsRaise(bool corpseUnderHardFoe, bool playerLedParty, bool foeHeldByLivingMember) =>
            corpseUnderHardFoe && !(playerLedParty && foeHeldByLivingMember);

        private static bool HeldByLivingMember(GameNPC foe, Group group)
        {
            if (group == null || foe?.TargetObject is not GameLiving { IsAlive: true } held)
                return false;
            GameLiving owner = held is GameNPC { Brain: DOL.AI.Brain.IControlledBrain pet } and not GameBot ? pet.GetLivingOwner() : held;
            return owner != null && group.IsInTheGroup(owner);
        }

        /// <summary>The hard monster that keeps this bot from raising <paramref name="corpse"/> in a fight, or null.</summary>
        private static GameNPC HardFoeHoldingCorpse(GameBot bot, GameLiving corpse) =>
            corpse is GameBot && HardFoeOverCorpse(corpse) is GameNPC foe &&
            HardFoeStopsRaise(true, bot.IsPlayerLedGroup, HeldByLivingMember(foe, bot.Group)) ? foe : null;

        /// <summary>
        /// DR-396: a resurrection costs about half a healer's power, and companion healers heal without pause, so in a long
        /// fight none of them ever had it ("not enough power to cast" was 38 of 80 block reports on ML 2.10). While a party
        /// member lies dead in range and no resurrector can pay, the one closest to the cost stops its ordinary heals (not
        /// the emergency ones) until it can, as long as another healer keeps healing. Pure.
        /// </summary>
        public static bool SavesPowerForResurrection(int shortfall, int smallestShortfallOfOthers, int otherHealers) =>
            shortfall > 0 && otherHealers > 0 && smallestShortfallOfOthers > 0 && shortfall <= smallestShortfallOfOthers;

        /// <summary>Whether this player-led healer holds its ordinary heals to afford a resurrection (see the pure overload).</summary>
        public static bool SavesPowerForResurrection(GameBot bot)
        {
            Spell spell = bot?.ResurrectionSpell;
            Group group = bot?.Group;
            if (spell == null || group == null || !bot.IsPlayerLedGroup || !bot.IsAlive)
                return false;
            int range = bot.castingComponent.CalculateSpellRange(spell);
            GameLiving corpse = null;
            foreach (GameLiving member in group.GetMembersInTheGroup())
            {
                if (member != bot && !member.IsAlive && member.ObjectState == GameObject.eObjectState.Active &&
                    member.CurrentRegionID == bot.CurrentRegionID && bot.IsWithinRadius(member, range) &&
                    member.TempProperties.GetProperty<GameLiving>("RESURRECT_CASTER") == null)
                {
                    corpse = member;
                    break;
                }
            }
            if (corpse == null)
                return false;
            int shortfall = BotSpellPower.ResurrectCost(bot, corpse) - bot.Mana;
            if (shortfall <= 0)
                return false;
            int others = int.MaxValue, healers = 0;
            foreach (GameLiving member in group.GetMembersInTheGroup())
            {
                if (member is not GameBot other || other == bot || !other.IsAlive || other.CurrentRegionID != bot.CurrentRegionID)
                    continue;
                if (other.CanCastHealSpells)
                    healers++;
                if (other.ResurrectionSpell == null ||
                    !other.IsWithinRadius(corpse, other.castingComponent.CalculateSpellRange(other.ResurrectionSpell)))
                    continue;
                int theirs = BotSpellPower.ResurrectCost(other, corpse) - other.Mana;
                // Equal shortfalls: the lower object id saves, so exactly one of them does.
                if (theirs == shortfall && other.ObjectID < bot.ObjectID)
                    theirs--;
                others = Math.Min(others, theirs);
            }
            return SavesPowerForResurrection(shortfall, others, healers);
        }

        private static GameNPC HardFoeOverCorpse(GameLiving corpse)
        {
            Vector3 body = new(corpse.X, corpse.Y, corpse.Z);
            foreach (GameNPC npc in corpse.GetNPCsInRadius(HardFoeCorpseRadius))
            {
                if (npc == null || npc is GameBot || !npc.IsAlive || npc.Realm != eRealm.None)
                    continue;
                if (CorpseUnderHardFoe(body, new(npc.X, npc.Y, npc.Z), npc.InCombat, ConLevels.GetConColor(corpse.GetConLevel(npc))))
                    return npc;
            }
            return null;
        }

        /// <summary>The nearest hostile beside the caster that would hit a player raised there (null when it is clear).</summary>
        public static GameNPC ThreatToRaisedPlayer(GameBot bot)
        {
            var hostiles = RaiseHostiles(bot, RaiseDangerRadius + 1_000);
            Vector3 here = new(bot.X, bot.Y, bot.Z);
            if (PointIsSafeToRaise(here, hostiles.Select(h => h.Hostile)))
                return null;
            return hostiles.OrderBy(h => bot.GetDistanceTo(h.Npc)).Select(h => h.Npc).FirstOrDefault();
        }

        /// <summary>
        /// A spot within rez range of <paramref name="corpse"/> where a raised player would be safe, nearest the caster first
        /// (null when there is none). Players rez from the edge of a camp; the raised player stands where the caster is.
        /// </summary>
        public static Vector3? SafeRaiseSpot(GameBot bot, GameLiving corpse, int range)
        {
            if (bot?.CurrentZone == null || corpse == null || range < 300)
                return null;
            var hostiles = RaiseHostiles(bot, range + RaiseDangerRadius + 1_500).Select(h => h.Hostile).ToList();
            Vector3 body = new(corpse.X, corpse.Y, corpse.Z);
            Vector3 here = new(bot.X, bot.Y, bot.Z);
            Vector3? best = null;
            float bestDistance = float.MaxValue;
            for (int ring = 400; ring <= range - 100; ring += 250)
            {
                for (int step = 0; step < 16; step++)
                {
                    double angle = step * Math.PI / 8;
                    Vector3 raw = new(body.X + (float)Math.Cos(angle) * ring, body.Y + (float)Math.Sin(angle) * ring, body.Z);
                    Vector3? ground = AutonomousNavigationSurface.MoveAlongGround(PathfindingProvider.Instance, bot.CurrentZone, body, raw);
                    if (ground is not Vector3 spot || Vector3.Distance(spot, body) > range - 50 || !PointIsSafeToRaise(spot, hostiles))
                        continue;
                    if (bot.CurrentZone.IsDungeon && PathfindingProvider.Instance.IsAvailable &&
                        !PathfindingProvider.Instance.HasLineOfSight(bot.CurrentZone, spot, body, PathfindingProvider.Instance.DefaultFilters))
                        continue;
                    float distance = Vector3.Distance(spot, here);
                    if (distance < bestDistance) { best = spot; bestDistance = distance; }
                }
                if (best != null) break;   // the nearest ring with a safe spot keeps the walk short
            }
            return best;
        }

        public const int DeclinedRezPauseMs = 60_000;

        /// <summary>Whether a resurrection was declined within the last minute (0: never). Pure.</summary>
        public static bool RecentlyDeclined(long declinedAt, long now) => declinedAt > 0 && now - declinedAt < DeclinedRezPauseMs;

        public static GameLiving ReserveResurrection(GameBot bot, Spell spell)
        {
            if (bot.Group == null || !bot.IsAlive || bot.IsCasting || bot.IsCrowdControlled || bot.IsSilenced || UnderAttack(bot))
                return null;
            int range = bot.castingComponent.CalculateSpellRange(spell);
            // A wounded party elsewhere in the dungeon cannot consume this
            // room's healer budget. The shared reservation still prevents two
            // parties assigning a resurrector to the same corpse.
            var members = AutonomousRealmRaid.SupportMembers(bot)
                .Where(m => m.ObjectState == GameObject.eObjectState.Active &&
                    m.CurrentRegionID == bot.CurrentRegionID && bot.IsWithinRadius(m, range)).ToArray();
            bool combat = members.Any(m => m.IsAlive && m.InCombat);
            int healers = members.OfType<GameBot>().Count(b => b.IsAlive && b.CanCastHealSpells &&
                b.CurrentRegionID == bot.CurrentRegionID && !b.IsCrowdControlled && !b.IsSilenced && !UnderAttack(b) && b.ManaPercent >= 20);
            // Keep at least half the available healers healing during combat.
            int critical = members.Count(m => m.IsAlive && m.CurrentRegionID == bot.CurrentRegionID && m.HealthPercent < 35);
            int budget = combat ? CombatResurrectionBudget(healers, critical) : healers;
            // The group can be disbanded by another worker mid-check (overnight run 2026-10-20: a null scope key).
            object scope = AutonomousRealmRaid.SupportScope(bot);
            if (scope == null) return null;
            State state = States.GetOrCreateValue(scope);
            foreach (GameLiving corpse in members.Where(m => !m.IsAlive && m.ObjectState == GameObject.eObjectState.Active &&
                m.CurrentRegionID == bot.CurrentRegionID && bot.IsWithinRadius(m, range)).OrderBy(m => m is GamePlayer ? 0 : 1).ThenBy(bot.GetDistanceTo))
            {
                if (!HasCorpseLineOfSight(bot, corpse)) continue;
                if (corpse.TempProperties.GetProperty<GameLiving>("RESURRECT_CASTER") != null) continue;
                // A player who just said no (to release, or to wait for someone else) isn't asked again for a minute.
                if (RecentlyDeclined(corpse.TempProperties.GetProperty<long>(DOL.GS.Spells.ResurrectSpellHandler.RESURRECT_DECLINED_AT_PROPERTY),
                        GameLoop.GameLoopTime)) continue;
                if (bot.Mana < BotSpellPower.ResurrectCost(bot, corpse)) continue;
                if (combat && HardFoeHoldingCorpse(bot, corpse) != null) continue;
                if (state.Resurrection.TryReserve(bot, corpse, GameLoop.GameLoopTime, spell.CastTime,
                    true, combat, combat ? budget + 1 : healers, false, bot.CanCastHealSpells)) return corpse;
            }
            return null;
        }

        /// <summary>
        /// Diagnostic only: the first check that stops this bot reserving a resurrection of
        /// <paramref name="corpse"/>. Mirrors ReserveResurrection without reserving anything.
        /// </summary>
        /// <summary>A resurrector with power and a waiting corpse in range pauses chant and song upkeep.</summary>
        public static bool ResurrectionOutranksUpkeep(bool hasResurrection, bool grouped, bool enoughPower, bool corpseWaitingInRange) =>
            hasResurrection && grouped && enoughPower && corpseWaitingInRange;

        public static string DescribeResurrectionBlock(GameBot bot, Spell spell, GameLiving corpse)
        {
            if (bot.IsCasting) return "casting another spell";
            if (bot.IsCrowdControlled || bot.IsSilenced) return "crowd controlled or silenced";
            if (UnderAttack(bot)) return "under attack";
            if (!HasCorpseLineOfSight(bot, corpse)) return "no line of sight to the corpse";
            if (corpse.TempProperties.GetProperty<GameLiving>("RESURRECT_CASTER") != null) return "another resurrection is already pending on the corpse";
            int cost = BotSpellPower.ResurrectCost(bot, corpse);
            if (bot.Mana < cost) return $"not enough power for the reservation ({bot.Mana}/{cost} of {bot.MaxMana})";
            if (HardFoeHoldingCorpse(bot, corpse) is GameNPC foe) return $"the corpse lies under {foe.Name}, still fighting";
            return "the shared reservation refused (another resurrector holds it, or healers are needed for combat)";
        }

        public static void CancelHeal(GameBot bot)
        {
            if (bot.Group != null && AutonomousRealmRaid.SupportScope(bot) is { } scope && States.TryGetValue(scope, out State state))
                lock (state.Sync) state.Heals.Remove(bot);
        }

        public static GameLiving ReserveHeal(GameBot bot, Spell spell, GameLiving preferred)
        {
            // Cures target an ailment. Health-based reassignment could pick an injured ally without it.
            if (spell.SpellType is eSpellType.CureMezz or eSpellType.CureDisease or eSpellType.CurePoison)
                return preferred;

            if ((!CompanionRaid.IsMember(bot) && !AutonomousRealmRaid.HasSharedSupport(bot)) || !spell.IsHealing || spell.Target != eSpellTarget.REALM || spell.IsInstantCast || spell.Duration > 0)
                return preferred;
            object scope = AutonomousRealmRaid.SupportScope(bot);
            if (scope == null) return preferred; // the group was disbanded since the check above
            State state = States.GetOrCreateValue(scope);
            int range = bot.castingComponent.CalculateSpellRange(spell);
            var candidates = AutonomousRealmRaid.SupportMembers(bot).Concat(AutonomousRealmRaid.SupportPets(bot, range)).Concat(
                TemporaryCompanionPetHealing.TriageTargets(bot, range).Cast<GameLiving>()).Concat(RaidGuests(bot))   // M1
                .Distinct().ToArray();
            lock (state.Sync)
            {
                long now = GameLoop.GameLoopTime;
                foreach (var entry in state.Heals.ToArray())
                    if (entry.Value.Expires <= now || !entry.Key.IsAlive || !ReferenceEquals(AutonomousRealmRaid.SupportScope(entry.Key), scope) ||
                        now - entry.Value.Started > 500 && entry.Key.castingComponent.SpellHandler?.Spell != entry.Value.Spell &&
                        entry.Key.HesitatingCast != entry.Value.Spell)
                        state.Heals.Remove(entry.Key);
                state.Heals.Remove(bot);
                GameLiving best = null;
                double bestScore = double.MaxValue;
                foreach (GameLiving target in candidates)
                {
                    if (!target.IsAlive || target.CurrentRegionID != bot.CurrentRegionID || !bot.IsWithinRadius(target, range) || target.HealthPercent >= 80) continue;
                    double incoming = state.Heals.Where(p => p.Value.Target == target).Sum(p => Math.Max(0, GameBot.HealAmount(p.Value.Spell, target)));
                    double score = ProjectedHealthPercent(target.Health, target.MaxHealth, incoming);
                    if (score >= 100) continue;
                    if (score < bestScore || score == bestScore && target == preferred) { best = target; bestScore = score; }
                }
                if (best != null)
                    state.Heals[bot] = new(best, spell, now, now + Math.Clamp(spell.CastTime + 500, 1000, 15000));
                return best;
            }
        }
    }
}
