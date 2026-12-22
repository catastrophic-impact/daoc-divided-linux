using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace DOL.GS;

/// <summary>
/// Living Server #529 (8a604af39a, ea01dace82), limited to the current autonomous party.
/// Only record a target after the reporting bot's existing perception and reaction checks.
/// A report is a nomination for the caller to evaluate, never permission to attack.
/// </summary>
public static class RvrPartyContacts
{
    public readonly record struct Contact(GameLiving Target, int Reports, long FirstSeen);

    public const int MaxTargets = 64;
    private const int MaxObservers = 8;
    private const int Lifetime = AutonomousRvrPerception.ForgetAfterMilliseconds;

    private static readonly ConditionalWeakTable<Group, Party> Parties = new();

    private sealed class Party
    {
        internal readonly Dictionary<(ushort Region, ushort Id), Entry> Targets = new();
    }

    private sealed class Entry(GameLiving target, eRealm partyRealm)
    {
        internal readonly WeakReference<GameLiving> Target = new(target);
        internal readonly eRealm Realm = target.Realm;
        internal readonly eRealm PartyRealm = partyRealm;
        internal readonly long DatabaseId = (target as GameBot)?.DatabaseID ?? 0;
        internal readonly Dictionary<long, Report> Reports = new();
        internal long LastSeen;

        internal bool Matches(GameLiving actor, eRealm party) =>
            Realm == actor.Realm && PartyRealm == party && DatabaseId == ((actor as GameBot)?.DatabaseID ?? 0) &&
            Target.TryGetTarget(out GameLiving original) && original == actor;
    }

    private sealed class Report(GameBot observer, long now)
    {
        internal readonly WeakReference<GameBot> Observer = new(observer);
        internal readonly ushort ObjectId = observer.ObjectID;
        internal readonly long FirstSeen = now;
        internal long LastSeen = now;
    }

    // GetObject checks a single region slot. A recycled object id must never locate a replacement actor for us.
    private static bool Active(GameLiving actor) =>
        actor.ObjectState == GameObject.eObjectState.Active && actor.IsAlive && actor.ObjectID > 0 &&
        (actor.CurrentRegion is not { } region || region.GetObject(actor.ObjectID) == actor);

    private static bool Enemy(GameLiving target, eRealm realm, ushort region) =>
        target != null && target.CurrentRegionID == region && target.Realm != eRealm.None && target.Realm != realm &&
        Active(target) && !target.IsStealthed && BotPvpCrowdControl.PlayerLike(target);

    private static bool Autonomous(GameBot bot) =>
        bot.IsAutonomousWorldBot && bot.DatabaseID > 0 && !bot.IsTemporaryGroupHelper && !bot.IsPlayerLedGroup &&
        bot.Owner == null && !bot.IsAccountCompanion;

    // Capture a roster before taking our own lock. This also excludes bot-led groups hosting a human.
    private static List<GameLiving> Roster(GameBot bot, Group group)
    {
        if (group == null || group.Leader != null || bot.Realm == eRealm.None || !Active(bot)) return null;
        List<GameLiving> members = group.GetMembersInTheGroup();
        if (!members.Contains(bot)) return null;
        foreach (GameLiving member in members)
            if (member is not GameBot mate || !Autonomous(mate) || mate.Realm != bot.Realm)
                return null;
        return members;
    }

    /// <summary>Refresh one observer's confirmed sighting. Repeated scans by the same bot count once.</summary>
    public static bool Note(GameBot observer, GameLiving target, long now) => Note(observer, [target], now) == 1;

    /// <summary>Record the already eligible enemies from one scan with a single roster snapshot and lock.</summary>
    public static int Note(GameBot observer, GameLiving[] eligible, long now)
    {
        Group group = observer?.Group;
        if (now < 0 || group == null || eligible == null || eligible.Length == 0) return 0;
        List<GameLiving> members = Roster(observer, group);
        if (members == null) return 0;
        Party party = Parties.GetOrCreateValue(group);
        int accepted = 0;
        lock (party)
        {
            if (observer.Group != group) return 0;
            foreach (GameLiving target in eligible)
                if (Enemy(target, observer.Realm, observer.CurrentRegionID) &&
                    Record(party, group, members, observer, target, now))
                    accepted++;
        }
        return accepted;
    }

    private static bool Record(Party party, Group group, List<GameLiving> members, GameBot observer, GameLiving target, long now)
    {
        var key = (Region: target.CurrentRegionID, Id: target.ObjectID);
        if (party.Targets.TryGetValue(key, out Entry entry))
        {
            if (now < entry.LastSeen) return false;
            if (!entry.Matches(target, observer.Realm) || now - entry.LastSeen > Lifetime)
            {
                if (now == entry.LastSeen) return false;
                party.Targets[key] = entry = new Entry(target, observer.Realm);
            }
        }
        else
        {
            if (party.Targets.Count >= MaxTargets && !EvictOldest(party, now)) return false;
            party.Targets.Add(key, entry = new Entry(target, observer.Realm));
        }

        if (entry.Reports.TryGetValue(observer.DatabaseID, out Report report) &&
            report.Observer.TryGetTarget(out GameBot original) && original == observer &&
            report.ObjectId == observer.ObjectID && now - report.LastSeen <= Lifetime)
            report.LastSeen = now;
        else
        {
            if (entry.Reports.Count >= MaxObservers && report == null)
            {
                Prune(entry, group, members, key.Region, now);
                if (entry.Reports.Count >= MaxObservers) return false;
            }
            entry.Reports[observer.DatabaseID] = new Report(observer, now);
        }
        entry.LastSeen = now;
        return true;
    }

    // A party report never grants a caster personal awareness.
    public static bool HasSeen(GameBot bot, GameLiving target, long now)
    {
        if (bot?.Group is not Group group || !Parties.TryGetValue(group, out Party party) ||
            !Autonomous(bot) || !Active(bot) || !Enemy(target, bot.Realm, bot.CurrentRegionID)) return false;
        lock (party)
        {
            return bot.Group == group && party.Targets.TryGetValue((target.CurrentRegionID, target.ObjectID), out Entry entry) &&
                entry.Matches(target, bot.Realm) && entry.Reports.TryGetValue(bot.DatabaseID, out Report report) &&
                report.ObjectId == bot.ObjectID && report.Observer.TryGetTarget(out GameBot observer) && observer == bot &&
                now >= report.LastSeen && now - report.LastSeen < RvrPartyChoice.OpenerWindowMilliseconds;
        }
    }

    private static bool EvictOldest(Party party, long now)
    {
        long oldest = long.MaxValue;
        (ushort, ushort) victim = default;
        foreach (var pair in party.Targets)
        {
            if (pair.Value.LastSeen >= oldest) continue;
            victim = pair.Key;
            oldest = pair.Value.LastSeen;
        }
        return oldest <= now && party.Targets.Remove(victim);
    }

    /// <summary>Discard reports that no longer belong to a live member of this party in this region.</summary>
    private static void Prune(Entry entry, Group group, List<GameLiving> members, ushort region, long now)
    {
        foreach (var pair in entry.Reports)
        {
            Report report = pair.Value;
            if (now - report.LastSeen > Lifetime || !report.Observer.TryGetTarget(out GameBot bot) ||
                bot.DatabaseID != pair.Key || bot.ObjectID != report.ObjectId || bot.Group != group ||
                bot.CurrentRegionID != region || !members.Contains(bot) || !Active(bot))
                entry.Reports.Remove(pair.Key);
        }
    }

    /// <summary>Read without refreshing. FirstSeen is the start of the oldest still-current observer's sighting.</summary>
    public static Contact[] Candidates(GameBot asker, long now)
    {
        Group group = asker?.Group;
        if (now < 0 || group == null || !Parties.TryGetValue(group, out Party party)) return [];
        List<GameLiving> members = Roster(asker, group);
        if (members == null) return [];
        List<Contact> results = null;
        lock (party)
        {
            if (asker.Group != group) return [];
            foreach (var (key, entry) in party.Targets)
            {
                if (now < entry.LastSeen) continue;
                if (now - entry.LastSeen > Lifetime || !entry.Target.TryGetTarget(out GameLiving target) ||
                    target.ObjectID != key.Id || !entry.Matches(target, asker.Realm) || !Enemy(target, asker.Realm, key.Region))
                {
                    party.Targets.Remove(key);
                    continue;
                }
                Prune(entry, group, members, key.Region, now);
                if (entry.Reports.Count == 0)
                {
                    party.Targets.Remove(key);
                    continue;
                }
                if (key.Region != asker.CurrentRegionID) continue;
                // A scout outside calling distance can still remember this target for itself.
                long first = long.MaxValue;
                int reports = 0;
                foreach (Report report in entry.Reports.Values)
                {
                    if (!report.Observer.TryGetTarget(out GameBot mate) ||
                        !asker.IsWithinRadius(mate, RvrPartyChoice.CallRadius)) continue;
                    first = Math.Min(first, report.FirstSeen);
                    reports++;
                }
                if (reports > 0) (results ??= new()).Add(new Contact(target, reports, first));
            }
        }
        return results?.ToArray() ?? [];
    }
}
