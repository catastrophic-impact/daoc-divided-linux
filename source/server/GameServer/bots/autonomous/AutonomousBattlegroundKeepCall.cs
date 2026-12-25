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

    public readonly record struct Call(bool Attack, long UntilMs);

    private static readonly ConcurrentDictionary<(ushort Region, eRealm Realm), Call> Calls = new();
    private static Logger _log;

    /// <summary>The next decision. An attempt that is still fighting at the keep goes on. Pure.</summary>
    public static Call Decide(Call current, long nowMs, bool fighting, int chancePercent, Random random)
    {
        if (nowMs < current.UntilMs)
            return current;
        bool attack = current.Attack && fighting || random.Next(100) < chancePercent;
        return new(attack, nowMs + random.Next(MinimumMinutes * 60_000, MaximumMinutes * 60_000 + 1));
    }

    public static bool Wants(ushort region, eRealm realm, bool fighting)
    {
        long now = GameLoop.GameLoopTime;
        var key = (region, realm);
        Calls.TryGetValue(key, out Call current);
        if (now < current.UntilMs)
            return current.Attack;
        lock (Calls)
        {
            Calls.TryGetValue(key, out current);
            Call next = Decide(current, now, fighting, BattlegroundKeepCallProperties.CHANCE_PERCENT, Random.Shared);
            if (next != current)
            {
                Calls[key] = next;
                (_log ??= LoggerManager.Create(typeof(AutonomousBattlegroundKeepCall)))
                    .Info($"BG_KEEP_CALL region={region} realm={realm} attack={next.Attack} minutes={(next.UntilMs - now) / 60_000}");
            }
            return next.Attack;
        }
    }
}
