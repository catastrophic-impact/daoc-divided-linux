using System;
using System.Collections.Generic;
using System.Linq;
using DOL.Database;
using DOL.Events;
using DOL.GS.ServerProperties;
using Engagement = DOL.GS.AutonomousChatEngagement;

namespace DOL.GS;

/// <summary>
/// 1.1.3, bots that take notice of you and the regulars' running bits (the live part of
/// AutonomousChatEngagement and AutonomousChatRegulars). A friend tells you hello when you log in and
/// grats when you ding; a bot by your body says "ouch, u ok?", and a healer that has really set out to rez you says so; a
/// friend in the zone you just reached waves by tell; a bot nearby notices the good item you just put on; a solo bot of your
/// level now and then sends a real group invitation; a bot that turns your invite down says why, like a player; a friend
/// answers your small talk from what it is really doing. Every unprompted line aimed at you goes through one pacer (a few an
/// hour solo, more grouped or among friends), only a bot that isn't cool towards you speaks, and every part is behind its
/// existing switch (grats, death, memory, tells, voices).
/// </summary>
public static partial class AutonomousLivingServer
{
    private sealed class Watch
    {
        public Dictionary<int, string> Gear;
    }

    private static readonly Dictionary<string, Watch> Watched = new(StringComparer.OrdinalIgnoreCase);
    private static long _nextEngageScan;
    private static long _nextRealmScan;
    private static readonly Dictionary<long, (long NextAt, int Turn)> NextBit = new();
    private static readonly Dictionary<eRealm, long> NextBitInRealm = new();

    /// <summary>A realm hears a regular's running bit at most once in 8-14 minutes.</summary>
    public const long BitRealmRestMinMs = 8 * 60_000;

    /// <summary>Takes one of the player's turns for an unprompted line (AutonomousChatEngagement.Pacer).</summary>
    private static bool EngageTurn(GamePlayer player, long now, bool witnessed = false) =>
        Engagement.Live.TryTake(player.Name, now, player.Group != null, witnessed);

    #region Death and rez

    /// <summary>
    /// A solo player died: a bot standing by and not fighting says so in /say. The
    /// rez itself is offered by the healer that sets out to give it (<see cref="OnRezClaimed"/>).
    /// </summary>
    internal static void EngagePlayerDeath(GamePlayer player)
    {
        if (!DeathOn || player?.CurrentRegion == null || player.Group != null)
            return;
        long now = GameLoop.GameLoopTime;
        GameBot witness = player.GetNPCsInRadius(WorldMgr.SAY_DISTANCE).OfType<GameBot>()
            .Where(bot => bot.Realm == player.Realm && CanTalk(bot) && !bot.IsTemporaryGroupHelper)
            .OrderBy(_ => Random.Shared.Next()).FirstOrDefault();
        if (witness == null || Random.Shared.NextDouble() >= 0.6 || !EngageTurn(player, now, witnessed: true))
            return;
        Later(witness, 2_500 + Random.Shared.Next(3_000), () => CanTalk(witness) && !player.IsAlive && witness.IsWithinRadius(player, WorldMgr.SAY_DISTANCE), () =>
        {
            using (AutonomousChatExchange.Tag("player", AutonomousChatExchange.NewId(), 0, "death", witness))
                Speak(witness, Channel.Say, AutonomousBotVoices.StyleFor(witness, Engagement.DeathSympathy(Random.Shared)));
        });
    }

    private static readonly Dictionary<string, long> RezOfferedFor = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// BotBrain: a healer has set out to rez a player who isn't in its group (it claimed the body). It says so once per death,
    /// in /say when close, else by tell, unless it is already standing over the body (its "rezzing" line comes with the cast).
    /// </summary>
    public static void OnRezClaimed(GameBot bot, GamePlayer corpse)
    {
        if (!DeathOn || !IsSpeaker(bot) || corpse?.Client == null || corpse.IsAlive)
            return;
        long now = GameLoop.GameLoopTime;
        lock (RezOfferedFor)
        {
            if (RezOfferedFor.TryGetValue(corpse.Name, out long at) && now - at < 90_000)
                return;
            RezOfferedFor[corpse.Name] = now;
        }
        if (bot.IsWithinRadius(corpse, 250))
            return;
        string line = AutonomousBotVoices.StyleFor(bot, Engagement.RezOffer(Random.Shared));
        if (bot.IsWithinRadius(corpse, WorldMgr.SAY_DISTANCE))
        {
            using (AutonomousChatExchange.Tag("player", AutonomousChatExchange.NewId(), 0, "rez_offer", bot))
                Speak(bot, Channel.Say, line);
        }
        else if (TellsOn)
            using (AutonomousChatExchange.Tag("player", AutonomousChatExchange.NewId(), 0, "rez_offer", bot))
                Tell(bot, corpse, line);
    }

    #endregion

    #region Invites

    /// <summary>
    /// The player's invite was turned down (a duty, or the bot follows another player): besides the system line, the bot
    /// answers by tell as a player would ("sry, on the raid in Krondon atm"). Once a minute per bot and player.
    /// </summary>
    public static void OnInviteDeclined(GamePlayer player, GameBot bot, BotGroupInvite.Duty duty, bool inAnotherPlayersGroup)
    {
        if (player?.Client == null || !IsSpeaker(bot))
            return;
        Log.Info($"BOT_INVITE_RESULT bot=\"{bot.Name}\" player=\"{player.Name}\" from=player result=declined duty={duty} other_group={inAnotherPlayersGroup} " +
                 $"zone=\"{PlaceOf(bot)}\"");
        if (!TellsOn)
            return;
        long now = GameLoop.GameLoopTime;
        var key = (bot.DatabaseID, player.Name + "|decline");
        lock (LastTellPair)
        {
            if (LastTellPair.TryGetValue(key, out long at) && now - at < 60_000)
                return;
            LastTellPair[key] = now;
        }
        string line = Engagement.DeclineReply(duty, inAnotherPlayersGroup, PlaceOf(bot), Random.Shared);
        if (line == null)
            return;
        // A dead bot can type; a busy one answers between pulls.
        Later(bot, 2_000 + Random.Shared.Next(3_000), () => IsSpeaker(bot) && player.Client != null, () =>
        {
            using (AutonomousChatExchange.Tag("player", AutonomousChatExchange.NewId(), 0, "decline", bot))
                Tell(bot, player, AutonomousBotVoices.StyleFor(bot, line));
        });
    }

    /// <summary>What became of the player's invite of an autonomous gamebot (grouped, or failed and why), for the PC's log.</summary>
    public static void LogInviteResult(GamePlayer player, GameBot bot, string result) =>
        Log.Info($"BOT_INVITE_RESULT bot=\"{bot?.Name}\" player=\"{player?.Name}\" from=player result={result}");

    #endregion

    #region The pulse: gear, follow-ups, running bits

    /// <summary>Every five seconds on the game loop (AutonomousLivingServer.Pulse).</summary>
    internal static void EngagePulse(long now)
    {
        if (now < _nextEngageScan)
            return;
        _nextEngageScan = now + 5_000;
        foreach (GamePlayer player in ClientService.Instance.GetPlayers())
        {
                if (player?.Client == null || player.ObjectState != GameObject.eObjectState.Active || player.CurrentRegion == null)
                    continue;
                Watch watch;
                lock (Watched)
                    if (!Watched.TryGetValue(player.Name, out watch))
                        Watched[player.Name] = watch = new Watch();
                WatchGear(player, watch, now);
            }
        if (!AutonomousBotVoices.Enabled || now < _nextRealmScan)
            return;
        _nextRealmScan = now + 15_000;
        foreach (eRealm realm in new[] { eRealm.Albion, eRealm.Midgard, eRealm.Hibernia })
        {
            if (!RealmHasPlayer(realm) || AutonomousBotDebates.IsRunning(realm))
                continue;
            try
            {
                TryBit(realm, now);
            }
            catch (Exception exception)
            {
                Log.Warn("Living Server: running bit failed", exception);
            }
        }
    }

    private static void WatchGear(GamePlayer player, Watch watch, long now)
    {
        var gear = new Dictionary<int, string>();
        DbInventoryItem fresh = null;
        try
        {
            foreach (DbInventoryItem item in (IEnumerable<DbInventoryItem>)player.Inventory?.EquippedItems ?? Array.Empty<DbInventoryItem>())
            {
                if (item == null)
                    continue;
                gear[item.SlotPosition] = item.Id_nb;
                if (watch.Gear != null && (!watch.Gear.TryGetValue(item.SlotPosition, out string before) || before != item.Id_nb) &&
                    Engagement.NotableGear(item.Quality, item.Level, player.Level, true) && !string.IsNullOrWhiteSpace(item.Name))
                    fresh = item;
            }
        }
        catch (InvalidOperationException)
        {
            return;
        }
        bool first = watch.Gear == null;
        watch.Gear = gear;
        if (first || fresh == null || !player.IsAlive || player.InCombat)
            return;
        GameBot noticer = player.GetNPCsInRadius(WorldMgr.SAY_DISTANCE).OfType<GameBot>()
            .Where(bot => bot.Realm == player.Realm && CanTalk(bot) && !bot.IsTemporaryGroupHelper)
            .OrderBy(_ => Random.Shared.Next()).FirstOrDefault();
        if (noticer == null || Random.Shared.NextDouble() >= 0.5 || !EngageTurn(player, now))
            return;
        string itemName = fresh.Name;
        bool grouped = noticer.Group != null && noticer.Group == player.Group;
        Later(noticer, 3_000 + Random.Shared.Next(5_000), () => CanTalk(noticer) && noticer.IsWithinRadius(player, WorldMgr.SAY_DISTANCE), () =>
        {
            string line = AutonomousBotVoices.StyleFor(noticer, Engagement.GearLine(itemName, Random.Shared));
            using (AutonomousChatExchange.Tag("player", AutonomousChatExchange.NewId(), 0, "gear", noticer))
                Speak(noticer, grouped ? Channel.Group : Channel.Say, line);
        });
    }

    private static bool FactionFree(GameBot bot) => CanTalk(bot) && !bot.IsOnStableMasterRoute && !bot.IsTemporaryGroupHelper;

    /// <summary>Under the realm's /faction target (not just its ceiling): a bit never crowds the channel.</summary>
    private static bool UnderTarget(eRealm realm)
    {
        var band = AutonomousChatBudget.LiveBand(AutonomousChatBudget.Channel.Faction, AutonomousBotChatCoordinator.RealmBots(realm));
        return AutonomousChatBudget.Meter.PerMinute(AutonomousChatBudget.Channel.Faction, (long)realm, GameLoop.GameLoopTime) < band.Target &&
               AutonomousBotChatCoordinator.FactionRoom(realm) && AutonomousChatExchange.RoomFor(AutonomousChatExchange.FactionKey(realm), GameLoop.GameLoopTime);
    }

    /// <summary>A regular's running bit, now and then, under the realm's target.</summary>
    private static void TryBit(eRealm realm, long now)
    {
        lock (NextBitInRealm)
        {
            if (NextBitInRealm.TryGetValue(realm, out long next) && now < next)
                return;
        }
        if (!UnderTarget(realm))
            return;
        int realmBots = AutonomousBotChatCoordinator.RealmBots(realm);
        foreach (GameBot bot in AutonomousBotRegistry.Snapshot().Where(b => b.Realm == realm && FactionFree(b)).OrderBy(_ => Random.Shared.Next()))
        {
            if (!AutonomousChatRegulars.IsRegular(bot.DatabaseID, now, realmBots))
                continue;
            int turn;
            lock (NextBit)
            {
                if (NextBit.TryGetValue(bot.DatabaseID, out var state) && now < state.NextAt)
                    continue;
                turn = state.Turn;
            }
            bool officer = bot.Guild != null && AutonomousBotRealmGuilds.IsBotGuild(bot.Guild);
            string bit = AutonomousChatRegulars.BitOf(bot.DatabaseID, AutonomousChatRegulars.ArchetypeOf(bot.DatabaseID, officer), bot.Guild?.Name, turn);
            if (bit == null)
                continue;
            string text = AutonomousBotVoices.StyleFor(bot, bit);
            bool said;
            using (AutonomousChatExchange.Tag("bit", AutonomousChatExchange.NewId(), 0, "opener", bot))
                said = AutonomousBotChatCoordinator.BroadcastFaction(bot.Name, realm, text);
            if (!said)
                return;
            AutonomousBotChatCoordinator.Note(AutonomousChatThreads.Faction(realm), bot, text, null);
            lock (NextBit)
            {
                NextBit[bot.DatabaseID] = (now + AutonomousChatRegulars.BitRestMs(bot.DatabaseID), turn + 1);
                if (NextBit.Count > 4_096)
                    NextBit.Clear();
            }
            lock (NextBitInRealm)
                NextBitInRealm[realm] = now + BitRealmRestMinMs + Random.Shared.Next(6 * 60_000);
            return;
        }
    }

    #endregion
}
