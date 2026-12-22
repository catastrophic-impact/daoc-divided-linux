using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;
using DOL.GS.ServerProperties;

namespace DOL.GS;

/// <summary>Living 1.2.3 coordinated openings and fallback on DR's own engagement and movement paths.</summary>
public static class RvrPartyTactics
{
    public static bool Enabled => Properties.RVR_BOT_PARTY_TACTICS;
    private static readonly ConditionalWeakTable<Group, Party> Parties = new();

    private sealed class Party
    {
        public long Started;
        public long NextReview;
        public long NextRun;
        public WeakReference<GameLiving> Focus;
        public WeakReference<GameLiving> Opener;
        public BotGroupRetreat.Order Run;
    }

    private static bool Free(GameBot bot) => bot.IsAutonomousWorldBot && !bot.IsTemporaryGroupHelper &&
        !bot.IsAccountCompanion && bot.Owner == null && !bot.IsPlayerLedGroup && !bot.IsOnStableMasterRoute &&
        !bot.IsReturningAfterRelease && !GameRelic.IsPlayerCarryingRelic(bot) &&
        AutonomousWorldBotController.MayAnswerRvrCall(bot);

    private static bool Available(GameBot bot, Group group)
    {
        if (group == null || bot.Group != group || group.MemberCount < 2 || !bot.IsAlive ||
            bot.ObjectState != GameObject.eObjectState.Active || !Free(bot)) return false;
        List<GameLiving> members = group.GetMembersInTheGroup();
        if (!members.Contains(bot)) return false;
        foreach (GameLiving living in members)
            if (living is not GameBot mate || mate.Realm != bot.Realm || mate.Group != group ||
                mate != bot && !Free(mate)) return false;
        return true;
    }

    public static bool HasSeen(GameBot bot, GameLiving target, long now) =>
        Enabled && RvrPartyContacts.HasSeen(bot, target, now);

    private static bool Fresh(Party party, long now) => party.Focus != null && now >= party.Started &&
        now - party.Started < RvrPartyChoice.OpenerWindowMilliseconds;

    // Only the observer's confirmed shortlist can establish or follow a focus. Emergency defenses
    // and DR's designated relic hunters take precedence over a call made by another member.
    public static GameLiving Choose(GameBot bot, GameLiving[] eligible, GameLiving actual, RvrPartyComparison.Result result, long now)
    {
        if (!Enabled || bot?.Group is not Group group || result.Focus is not GameLiving suggested ||
            eligible == null || Array.IndexOf(eligible, suggested) < 0 || !HasSeen(bot, suggested, now) ||
            PlayerGroupOrders.HeldNow(suggested) || !Available(bot, group))
            return actual;
        Party party = Parties.GetOrCreateValue(group);
        lock (party)
        {
            if (bot.Group != group || party.Run?.Until > now || now < party.Started) return actual;
            if (Fresh(party, now) && party.Focus.TryGetTarget(out GameLiving focus) &&
                focus.IsAlive && focus.ObjectState == GameObject.eObjectState.Active &&
                focus.CurrentRegionID == bot.CurrentRegionID && !focus.IsStealthed && !PlayerGroupOrders.HeldNow(focus))
            {
                if (focus != suggested)
                {
                    if (Array.IndexOf(eligible, focus) < 0 || !HasSeen(bot, focus, now) ||
                        (suggested.IsCasting || suggested.IsAttacking) && suggested.TargetObject == bot ||
                        bot.DatabaseID % 3 == 0 && GameRelic.IsPlayerCarryingRelic(suggested))
                        return suggested;
                    return focus;
                }
            }
            else
            {
                party.Started = now;
                party.Focus = new(suggested);
                party.Opener = null;
            }
            if (result.Opener is { } other && other != suggested && Array.IndexOf(eligible, other) >= 0 &&
                HasSeen(bot, other, now) && (party.Opener == null || !party.Opener.TryGetTarget(out GameLiving held) ||
                !held.IsAlive || held.IsStealthed))
                party.Opener = new(other);
            return suggested;
        }
    }

    public static bool TryPlan(GameBot bot, long now, out GameLiving focus, out GameLiving opener)
    {
        focus = opener = null;
        if (!Enabled || bot?.Group is not Group group || !Parties.TryGetValue(group, out Party party)) return false;
        GameLiving first, second = null;
        lock (party)
        {
            if (!Fresh(party, now) || party.Run?.Until > now || !party.Focus.TryGetTarget(out first)) return false;
            party.Opener?.TryGetTarget(out second);
        }
        if (!HasSeen(bot, first, now) || !Available(bot, group) || PlayerGroupOrders.HeldNow(first)) return false;
        focus = first;
        if (second != null && HasSeen(bot, second, now) && !PlayerGroupOrders.HeldNow(second)) opener = second;
        return true;
    }

    // Use the same party run machinery as DR's PvE retreat, with an independent timer. Consider a
    // fallback only after contact, while fighting and badly hurt. Never order a dungeon or keep retreat.
    public static BotGroupRetreat.Order Withdrawal(GameBot bot, long now)
    {
        if (!Enabled || !BotGroupRetreat.Enabled || bot?.Group is not Group group ||
            !Parties.TryGetValue(group, out Party party)) return null;
        BotGroupRetreat.Order active;
        lock (party)
        {
            active = party.Run;
            if (active == null || now >= active.Until)
            {
                if (now < party.NextRun || now < party.NextReview || !bot.InCombat && !bot.IsAttacking) return null;
                party.NextReview = now + BotGroupRetreat.CheckMilliseconds;
                active = null;
            }
        }
        if (!Available(bot, group) || !AutonomousWorldBotController.IsBattleground(bot) ||
            bot.CurrentZone is not Zone zone || !Outdoor(bot.CurrentRegionID, zone.IsDungeon, bot.CurrentRegion?.IsDungeon == true))
            return null;
        if (active != null)
            return active.Region == bot.CurrentRegionID && Vector3.DistanceSquared(new Vector3(bot.X, bot.Y, bot.Z), active.Point) <= 4500 * 4500
                ? active : null;

        int allies = 0, health = 0, enemies = 0;
        bool healer = false;
        foreach (GameLiving member in group.GetMembersInTheGroup())
        {
            if (member is not GameBot mate || mate.Group != group) return null;
            if (!mate.IsAlive || mate.ObjectState != GameObject.eObjectState.Active) continue;
            // Don't split a scattered party or send it across a zone boundary.
            if (mate.CurrentZone != zone || !bot.IsWithinRadius(mate, RvrPartyChoice.CallRadius)) return null;
            allies++;
            health += mate.HealthPercent;
            healer |= mate.CharacterClass is { } cls && BotPartyRoles.For((eCharacterClass)cls.ID) == BotPartyRole.Support &&
                !mate.IsIncapacitated && !mate.IsSilenced && mate.ManaPercent >= BotGroupRetreat.HealerEmptyPowerPercent;
        }
        if (allies < 2 || health > allies * 50) return null;

        Vector2 centre = Vector2.Zero;
        foreach (var contact in RvrPartyContacts.Candidates(bot, now))
        {
            GameLiving enemy = contact.Target;
            if (enemy is not IGamePlayer || !bot.IsWithinRadius(enemy, RvrPartyChoice.CallRadius) ||
                PlayerGroupOrders.HeldNow(enemy)) continue;
            centre += new Vector2(enemy.X, enemy.Y);
            enemies++;
        }
        if (!ShouldWithdraw(allies, enemies, health / allies, healer)) return null;

        Vector3 start = new(bot.X, bot.Y, bot.Z);
        IPathfindingMgr nav = PathfindingProvider.Instance;
        if (!nav.IsAvailable || !nav.HasNavmesh(zone)) return null;
        Vector3? destination = FindEscape(nav, zone, start, centre / enemies);
        if (!destination.HasValue || !Available(bot, group)) return null;
        lock (party)
        {
            if (now < party.NextRun || party.NextReview != now + BotGroupRetreat.CheckMilliseconds) return null;
            party.NextRun = now + BotGroupRetreat.CooldownMilliseconds;
            party.Focus = party.Opener = null;
            party.Run = new BotGroupRetreat.Order
            {
                Region = bot.CurrentRegionID, Point = destination.Value, Until = now + 12_000, Reason = "RvR regroup"
            };
            return party.Run;
        }
    }

    internal static bool Running(GameBot bot, long id, long now)
    {
        if (bot?.Group is not Group group || !Parties.TryGetValue(group, out Party party)) return false;
        lock (party) return party.Run is { } run && run.Id == id && now < run.Until;
    }

    // Region.IsDungeon infers dungeons from a single zone at offset 8192,8192. The four
    // outdoor battlegrounds use that same layout. Preserve explicit dungeon zones everywhere.
    public static bool Outdoor(ushort regionId, bool zoneIsDungeon, bool regionIsDungeon) =>
        !zoneIsDungeon && (!regionIsDungeon || BattlegroundBrackets.IsBattlegroundRegion(regionId));

    public static bool ShouldWithdraw(int allies, int enemies, int health, bool healer) =>
        allies >= 2 && health <= 50 && RvrPartyChoice.Disengage(allies, enemies, health, healer);

    public static Vector3? FindEscape(IPathfindingMgr nav, Zone zone, Vector3 start, Vector2 threat)
    {
        Vector2 here = new(start.X, start.Y);
        float distance = Vector2.Distance(here, threat);
        if (distance < 1) return null;
        // Limit to three short same-zone routes. A partial path or a route that begins toward
        // the opposing group cannot be used to abandon a live fight.
        Span<WrappedPathfindingNode> nodes = stackalloc WrappedPathfindingNode[128];
        foreach (Vector2 raw in AutonomousRouteThreatPolicy.RetreatCandidates(here, threat, distance + 1_500).AsSpan(0, 3))
        {
            if (Vector2.DistanceSquared(raw, here) > 2500 * 2500) continue;
            if (nav.GetClosestPoint(zone, new Vector3(raw, start.Z), 64, 64, 512, nav.DefaultFilters) is not { } floor ||
                Vector2.DistanceSquared(new(floor.X, floor.Y), raw) > 96 * 96) continue;
            PathfindingResult path = nav.GetPathStraight(zone, start, floor, nav.DefaultFilters, nodes);
            if (path.Status != PathfindingStatus.PathFound || path.NodeCount < 1 || path.NodeCount > nodes.Length ||
                Vector3.DistanceSquared(nodes[path.NodeCount - 1].Position, floor) > 48 * 48) continue;
            bool safe = true;
            Vector2 previous = here;
            for (int i = 0; i < path.NodeCount; i++)
            {
                Vector3 point = nodes[i].Position;
                Vector2 next = new(point.X, point.Y);
                if (Vector2.Dot(previous - threat, next - previous) < 0) { safe = false; break; }
                previous = next;
            }
            if (safe) return floor;
        }
        return null;
    }
}
