using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DOL.GS.Keeps;
using DOL.Logging;

namespace DOL.GS;

/// <summary>
/// Which autonomous gamebots are online (daoc-divided-linux): none while no player is in the world (<see cref="BotPresence"/>),
/// and with level-of-detail only those near a player (<see cref="BotLod"/>). Only ungrouped, alive bots out of combat that
/// aren't carrying a relic or working a siege log out; the population controller doesn't log unwanted bots back in.
/// Companion bots and players are never affected.
/// </summary>
public static class BotOnline
{
    private static readonly Logger Log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

    public static bool Active => BotPresence.Enabled || BotLod.Enabled;

    private static DateTime _startedUtc = DateTime.UtcNow;

    public static void NoteServerStarted(DateTime nowUtc) => _startedUtc = nowUtc;

    /// <summary>Whether the population controller should have this bot online now (thread-safe).</summary>
    public static bool WantsOnline(OfflineWorldBotRecord record) =>
        record != null && !BotPresence.NoPlayers && BotLod.WantsOnline(record);

    /// <summary>
    /// How many bots the population controller may queue for login now while presence or level-of-detail is on (pure). <paramref name="desired"/>
    /// is the wanted number (through the startup ramp), <paramref name="wantedOnline"/> those of them online,
    /// <paramref name="totalOnline"/> every gamebot online (unwanted bots still finishing something included). For their
    /// first 15 minutes those overstaying bots count, so logins wait for them (10% slack); after that they no longer hold the
    /// logins back; and the total never runs more than a quarter over the wanted number.
    /// </summary>
    public static int LoginsWanted(int desired, int wantedOnline, int totalOnline, int recentOverstays, int pending)
    {
        int missing = desired - wantedOnline - pending;
        missing = Math.Min(missing, desired + desired / 10 - wantedOnline - recentOverstays - pending);
        return Math.Min(missing, desired + desired / 4 - totalOnline - pending);
    }

    private static long _nextLogoutScan;
    private static readonly ConcurrentDictionary<long, byte> LeavingNow = new();
    public const int MaxLogoutsPerScan = 3;
    private static int LogoutsPerScan => BotLod.Enabled ? 8 : MaxLogoutsPerScan; // daoc-divided-linux: level-of-detail clears the world faster

    /// <summary>
    /// A gamebot that is wanted offline now but that is still online, finishing something. It joins no
    /// new group or automatic raid and isn't counted in a raid's crowd, so it can finish and log off (1.1.3).
    /// </summary>
    public static bool LeavingSoon(GameBot bot) => Active && bot?.IsAutonomousWorldBot == true && !bot.IsTemporaryGroupHelper &&
                                                   bot.PersistentRecord != null && !WantsOnline(bot.PersistentRecord);

    /// <summary>Only bots that can leave without breaking anything: ungrouped, alive, idle, not carrying or sieging.</summary>
    public static bool CanLogOut(GameBot bot) =>
        bot != null && CanLogOut(bot.IsAutonomousWorldBot, bot.IsTemporaryGroupHelper, bot.ObjectState == GameObject.eObjectState.Active,
            bot.IsAlive, bot.Group != null && !BotLod.GroupMaySleep(bot) /* daoc-divided-linux */, bot.InCombat || bot.IsCasting, bot.IsOnStableMasterRoute || bot.IsReturningAfterRelease,
            BotSiegeRuntime.Assigned(bot), bot.TempProperties.GetProperty<GameRelic>(GameRelic.PLAYER_CARRY_RELIC_WEAK) != null,
            InRealmEvent(bot));

    /// <summary>
    /// The logout rule, pure: an autonomous gamebot (not a helper) in the world, alive, ungrouped, not fighting or casting,
    /// not travelling or running back after a death, not at a siege, carrying no relic and not committed to a realm event.
    /// </summary>
    public static bool CanLogOut(bool autonomous, bool temporaryHelper, bool inWorld, bool alive, bool grouped, bool busyFighting,
        bool travelling, bool atSiege, bool carryingRelic, bool inRealmEvent) =>
        autonomous && !temporaryHelper && inWorld && alive && !grouped && !busyFighting && !travelling && !atSiege && !carryingRelic && !inRealmEvent;

    /// <summary>
    /// Committed to a realm event (a siege muster, march or battle, a defense, a relic run). Every RvR gamebot carries its
    /// force id ("rvr-&lt;id&gt;") once it has run its RvR goal, and it is never cleared; 1.1.2 read "has a force id" as
    /// "in an event", so an RvR bot could never log out on a schedule or take a break (1.1.3). The id's event is asked instead.
    /// </summary>
    public static bool InRealmEvent(GameBot bot)
    {
        string force = bot?.TempProperties.GetProperty<string>("RvrEventForce");
        return !string.IsNullOrEmpty(force) && AutonomousRvrEventLayer.IsForceCommitted(force, GameLoop.GameLoopTime);
    }

    internal static void Pulse(long now)
    {
        if (!Active)
        {
            if (!OverstaySince.IsEmpty)
                OverstaySince.Clear();
            RecentOverstays = 0;
            return;
        }
        DateTime nowUtc = DateTime.UtcNow;
        if (now < _nextLogoutScan)
            return;
        _nextLogoutScan = now + 5_000;
        int leaving = 0;
        int recentOverstays = 0;
        var overstaying = new HashSet<long>();
        foreach (GameBot bot in AutonomousBotRegistry.Snapshot())
        {
            if (WantsOnline(bot.PersistentRecord))
                continue;
            overstaying.Add(bot.DatabaseID);
            DateTime since = OverstaySince.GetOrAdd(bot.DatabaseID, nowUtc);
            if (nowUtc - since < OverstayGrace)
                recentOverstays++;
            if (leaving >= LogoutsPerScan || LeavingNow.ContainsKey(bot.DatabaseID) || !CanLogOut(bot))
                continue;
            leaving++;
            LogOut(bot);
        }
        foreach (long gone in OverstaySince.Keys.Where(id => !overstaying.Contains(id)).ToArray())
            OverstaySince.TryRemove(gone, out _);
        RecentOverstays = recentOverstays;
    }

    // Unwanted bots still online because they're busy (often in a bot group). For 15 minutes they
    // count against the wanted number, so the total doesn't run far past it; after that they no longer
    // hold back the bots that are wanted (review 2026-10-16).
    private static readonly ConcurrentDictionary<long, DateTime> OverstaySince = new();
    public static readonly TimeSpan OverstayGrace = TimeSpan.FromMinutes(15);
    public static volatile int RecentOverstays;

    private static void LogOut(GameBot bot)
    {
        LeavingNow[bot.DatabaseID] = 0;
        _ = new ECSGameTimer(bot, timer =>
        {
            try
            {
                if (CanLogOut(bot) && !WantsOnline(bot.PersistentRecord))
                {
                    Log.Info($"LIVING_SERVER_LOGOUT bot=\"{bot.Name}\" id={bot.DatabaseID} reason=logoff");
                    bot.Delete();
                }
            }
            catch (Exception exception)
            {
                Log.Warn($"Living Server: {bot.Name} could not log out", exception);
            }
            finally
            {
                LeavingNow.TryRemove(bot.DatabaseID, out _);
            }
            return 0;
        }, 2_500 + Random.Shared.Next(2_000));
    }

    /// <summary>A bot logged in (called by the population controller): now and then it says hello.</summary>
    public static void OnLoggedIn(GameBot bot)
    {
        // No greetings during the first logins after server start.
        if (!Active || bot == null || DateTime.UtcNow - _startedUtc < TimeSpan.FromMinutes(10) || Random.Shared.NextDouble() >= 0.5)
            return;
        AutonomousLivingServer.Later(bot, 5_000 + Random.Shared.Next(8_000), () => AutonomousLivingServer.CanTalk(bot), () =>
        {
            if (!AutonomousBotVoices.TryEventLine(bot, "session", out string line, "logon"))
                return;
            if (bot.Guild != null && AutonomousBotGuildSocial.HasListener(bot.Guild))
                AutonomousLivingServer.Speak(bot, AutonomousLivingServer.Channel.Guild, line);
            else
                AutonomousLivingServer.Speak(bot, AutonomousLivingServer.Channel.Say, line);
        });
    }
}
