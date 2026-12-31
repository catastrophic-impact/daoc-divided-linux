// daoc-divided-linux: what is true in the player's group right now, so a group line is only said when it fits (owner 2026-12-30:
// no cheering the xp before anyone has fought). Each moment is a flag a corpus line asks for with @needs grp_*.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

namespace DOL.GS;

public static class GroupMoments
{
    public const string Fresh = "grp_fresh";           // grouped, and no fight together yet
    public const string AfterFight = "grp_after_fight"; // a shared kill in the last 90 seconds
    public const string Hunted = "grp_hunted";         // a shared kill in the last ten minutes
    public const string Idle = "grp_idle";             // no fight for four minutes
    public const string Long = "grp_long";             // half an hour and fifteen fights together, still hunting
    public const string Afk = "grp_afk";               // the player has not moved, cast or typed for three minutes
    public const string Healed = "grp_healed";         // said only by a bot a groupmate healed in the fight just ended

    public const long AfterFightMs = 90_000;
    public const long IdleMs = 4 * 60_000;
    public const long LongMs = 30 * 60_000;
    public const long AfkMs = 3 * 60_000;
    public const int LongKills = 15;
    public const int HealedPercent = 25;
    public const double ThankChance = 0.5;
    private const long HealWindowMs = 45_000;
    private const int StillRadius = 100;

    /// <summary>The facts the flags come from. Times are game loop milliseconds.</summary>
    public readonly record struct Facts(long Now, long FormedAt, long LastSharedKill, long LastFightEnded, int Kills,
        long PlayerStillSince, bool AfkSaid);

    /// <summary>The moments true now, the most particular first. Pure.</summary>
    public static List<string> Of(Facts facts)
    {
        var moments = new List<string>();
        if (facts.Now - facts.PlayerStillSince >= AfkMs && !facts.AfkSaid)
            moments.Add(Afk);
        bool hunted = facts.Kills > 0 && facts.Now - facts.LastSharedKill <= AutonomousBotCombatCalls.HuntTalkWindowMs;
        if (hunted && facts.Now - facts.LastSharedKill <= AfterFightMs)
            moments.Add(AfterFight);
        if (hunted && facts.Kills >= LongKills && facts.Now - facts.FormedAt >= LongMs)
            moments.Add(Long);
        if (facts.Now - Math.Max(facts.FormedAt, facts.LastFightEnded) >= IdleMs)
            moments.Add(Idle);
        if (hunted)
            moments.Add(Hunted);
        if (facts.Kills == 0)
            moments.Add(Fresh);
        return moments;
    }

    private sealed class State
    {
        public long FormedAt;
        public int X, Y, Z;
        public long StillSince;
        public bool AfkSaid;
    }

    private sealed class Heal
    {
        public long At;
        public int Amount;
        public string Healer;
    }

    private static readonly ConditionalWeakTable<Group, State> Groups = new();
    private static readonly ConditionalWeakTable<GameBot, Heal> Heals = new();

    private static State Get(Group group, long now) => Groups.GetValue(group, _ => new State { FormedAt = now, StillSince = now });

    /// <summary>The player typed in the group, moved or cast: not away.</summary>
    public static void Active(Group group)
    {
        if (group == null)
            return;
        State state = Get(group, GameLoop.GameLoopTime);
        state.StillSince = GameLoop.GameLoopTime;
        state.AfkSaid = false;
    }

    /// <summary>Looks at the player and returns the group's moments now.</summary>
    public static List<string> Now(Group group, GamePlayer player)
    {
        long now = GameLoop.GameLoopTime;
        State state = Get(group, now);
        if (player != null && (player.IsCasting || player.InCombat || Math.Abs(player.X - state.X) > StillRadius ||
                               Math.Abs(player.Y - state.Y) > StillRadius || Math.Abs(player.Z - state.Z) > StillRadius))
        {
            (state.X, state.Y, state.Z) = (player.X, player.Y, player.Z);
            state.StillSince = now;
            state.AfkSaid = false;
        }
        AutonomousBotCombatCalls.GroupState fight = AutonomousBotCombatCalls.StateOf(group);
        return Of(new Facts(now, state.FormedAt, fight?.LastSharedKill ?? long.MinValue / 2, fight?.LastFightEnded ?? 0,
            fight?.SharedKills ?? 0, state.StillSince, state.AfkSaid));
    }

    /// <summary>"you afk?" was said: not again until the player does something.</summary>
    public static void SaidAfk(Group group) => Get(group, GameLoop.GameLoopTime).AfkSaid = true;

    /// <summary>A spell healed a gamebot (GameLiving.ChangeHealth).</summary>
    public static void NoteHeal(GameBot bot, GameObject healer, int amount)
    {
        if (healer is not GameLiving living || living == bot || bot.Group == null || living.Group != bot.Group)
            return;
        Heal heal = Heals.GetValue(bot, _ => new Heal());
        lock (heal)
        {
            long now = GameLoop.GameLoopTime;
            if (now - heal.At > HealWindowMs)
                heal.Amount = 0;
            (heal.At, heal.Amount, heal.Healer) = (now, heal.Amount + amount, living.Name);
        }
    }

    /// <summary>The fight is over: a bot that was really healed in it may thank its healer. True when one will.</summary>
    public static bool TryThankHealer(GameLiving[] members)
    {
        long now = GameLoop.GameLoopTime;
        GameBot bot = members.OfType<GameBot>()
            .Where(b => b.IsAlive && b.IsAutonomousWorldBot && !b.IsTemporaryGroupHelper && b.MaxHealth > 0 &&
                        Heals.TryGetValue(b, out Heal h) && now - h.At <= HealWindowMs && h.Amount * 100 >= b.MaxHealth * HealedPercent)
            .OrderBy(_ => Random.Shared.Next()).FirstOrDefault();
        if (bot == null || Random.Shared.NextDouble() >= ThankChance || !Heals.TryGetValue(bot, out Heal heal))
            return false;
        Group group = bot.Group;
        var slots = new Dictionary<string, string>(StringComparer.Ordinal) { ["healer"] = heal.Healer };
        heal.Amount = 0;
        if (!AutonomousBotVoices.TryLine(bot, "group", out AutonomousBotVoiceCorpus.Picked picked, slots: slots, flags: [Healed],
                filter: line => line.Needs.Contains(Healed)))
            return false;
        AutonomousLivingServer.Later(bot, 1_200 + Random.Shared.Next(1_800), () => bot.Group == group && bot.IsAlive && !bot.InCombat,
            () => AutonomousBotGroupChatter.Send(bot, picked.Text, "none"));
        return true;
    }

    /// <summary>"ready?", "everyone set?", "rdy". Pure.</summary>
    public static bool AsksIfReady(string message)
    {
        if (string.IsNullOrWhiteSpace(message))
            return false;
        string[] words = new string(message.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : ' ').ToArray())
            .Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool ready = words.Any(w => w is "ready" or "rdy");
        return ready && (message.TrimEnd().EndsWith('?') || words.Length <= 2 || words.Any(w => w is "you" or "u" or "guys" or "all" or "everyone"));
    }
}
