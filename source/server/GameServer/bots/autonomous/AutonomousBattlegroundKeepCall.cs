using System;
using System.Collections.Concurrent;
using DOL.Logging;
using DOL.GS.ServerProperties;

namespace DOL.GS;

/// <summary>Settings for the battleground keep call (daoc-divided-linux addition, not part of DividedRealms).</summary>
public static class BattlegroundKeepCallProperties
{
    [ServerProperty("bots", "bot_battleground_keep_chance_percent", "Every 5 to 15 minutes each realm's battleground bots decide together whether to try for the central keep; this is the chance in percent that they do. Otherwise they roam and hunt enemies. 100 = always (as DividedRealms).", 18)]
    public static int CHANCE_PERCENT;
}

/// <summary>daoc-divided-linux: one shared decision per battleground and realm, so the bots go for the keep together or not at all.</summary>
public static class AutonomousBattlegroundKeepCall
{
    public const int MinimumMinutes = 5, MaximumMinutes = 15;

    public readonly record struct Call(bool Attack, long UntilMs, int Share = 0);

    public enum Order { Roam, Attack, Defend, Backstab }

    /// <summary>What a realm does about the keep right now: the order, the percent of its parties that follow it, and
    /// (for a backstab) the attacking realm.</summary>
    public readonly record struct Stance(Order Order, int Share, long UntilMs, eRealm Against = eRealm.None);

    public const int MinimumAttackShare = 40, ThirdRealmChancePercent = 35, MinimumThirdShare = 20;

    private static readonly ConcurrentDictionary<(ushort Region, eRealm Realm), Call> Calls = new();
    private static Logger _log;

    /// <summary>The next decision. An attempt that is still fighting at the keep goes on. Pure.</summary>
    public static Call Decide(Call current, long nowMs, bool fighting, int chancePercent, Random random)
    {
        if (nowMs < current.UntilMs)
            return current;
        bool attack = current.Attack && fighting || random.Next(100) < chancePercent;
        long until = nowMs + random.Next(MinimumMinutes * 60_000, MaximumMinutes * 60_000 + 1);
        return new(attack, until, attack ? random.Next(MinimumAttackShare, 101) : 0);
    }

    private static Call CallFor(ushort region, eRealm realm, bool fighting)
    {
        long now = GameLoop.GameLoopTime;
        var key = (region, realm);
        Calls.TryGetValue(key, out Call current);
        if (now < current.UntilMs)
            return current;
        lock (Calls)
        {
            Calls.TryGetValue(key, out current);
            Call next = Decide(current, now, fighting, BattlegroundKeepCallProperties.CHANCE_PERCENT, Random.Shared);
            if (next != current)
            {
                Calls[key] = next;
                (_log ??= LoggerManager.Create(typeof(AutonomousBattlegroundKeepCall)))
                    .Info($"BG_KEEP_CALL region={region} realm={realm} attack={next.Attack} share={next.Share} minutes={(next.UntilMs - now) / 60_000}");
            }
            return next;
        }
    }

    /// <summary>A third realm's answer to another realm's attempt: nothing, join the grab for the keep, or hit the
    /// attackers in the back. Pure.</summary>
    public static Stance React(long untilMs, eRealm attacker, Random random)
    {
        if (random.Next(100) >= ThirdRealmChancePercent)
            return new(Order.Roam, 0, untilMs);
        Order order = random.Next(2) == 0 ? Order.Attack : Order.Backstab;
        return new(order, random.Next(MinimumThirdShare, 101), untilMs, attacker);
    }

    private static readonly ConcurrentDictionary<(ushort Region, eRealm Realm), Stance> Stances = new();

    /// <summary>The realm's stance in this battleground. The holder defends with a random share when attacked; the others
    /// make their own call, and may react to another realm's attempt.</summary>
    public static Stance StanceFor(ushort region, eRealm realm, eRealm holder, bool keepFighting)
    {
        long now = GameLoop.GameLoopTime;
        var key = (region, realm);
        Call own = default, other = default;
        eRealm attacker = eRealm.None;
        if (realm != holder)
            own = CallFor(region, realm, keepFighting);
        foreach (eRealm enemy in new[] { eRealm.Albion, eRealm.Midgard, eRealm.Hibernia })
            if (enemy != realm && enemy != holder && Calls.TryGetValue((region, enemy), out Call call) && call.Attack && now < call.UntilMs)
            {
                (other, attacker) = (call, enemy);
                break;
            }

        lock (Stances)
        {
            Stances.TryGetValue(key, out Stance current);
            Stance next;
            if (realm == holder)
                next = !keepFighting && attacker == eRealm.None ? default
                    : current.Order == Order.Defend ? current
                    : new(Order.Defend, Random.Shared.Next(101), long.MaxValue);
            else if (own.Attack)
                next = new(Order.Attack, own.Share, own.UntilMs);
            else if (attacker == eRealm.None)
                next = default;
            else
                next = current.UntilMs == other.UntilMs ? current : React(other.UntilMs, attacker, Random.Shared);
            if (next != current)
            {
                Stances[key] = next;
                if (next.Order != Order.Roam)
                    (_log ??= LoggerManager.Create(typeof(AutonomousBattlegroundKeepCall)))
                        .Info($"BG_STANCE region={region} realm={realm} order={next.Order} share={next.Share} against={next.Against}");
            }
            return next;
        }
    }

    /// <summary>Whether this party is one of the share that follows the order (the same answer for the whole party). Pure.</summary>
    public static bool Follows(long partyKey, int share) =>
        (int)(unchecked((ulong)partyKey * 11400714819323198485UL) >> 32) is var mixed && (int)((uint)mixed % 100) < share;

    /// <summary>A bot of a party that is out to take the keep: only these are counted for the realm's wave.</summary>
    public static bool Attacks(GameBot bot) =>
        Stances.TryGetValue((bot.CurrentRegionID, bot.Realm), out Stance stance) && stance.Order == Order.Attack &&
        Follows(AutonomousBattlegroundParties.KeyOf(bot), stance.Share);
}
