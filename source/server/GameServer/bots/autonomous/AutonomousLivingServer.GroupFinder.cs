using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using DOL.GS.PacketHandler.Client.v168;

namespace DOL.GS;

/// <summary>
/// daoc-divided-linux: the search behind the /cgf Search button. Every ten seconds, while the group has room, one free bot
/// within five levels is brought over (BotSummons). Pressing Search is the yes: nobody is asked (owner 2026-12-28).
/// </summary>
public static partial class AutonomousLivingServer
{
    private const int FinderFirstMs = 2_000;
    private const int FinderEveryMs = 10_000;
    private const long FinderPendingMs = 60_000;

    private sealed class Finder
    {
        /// <summary>Bots on their way, counted as members until they arrive or time out.</summary>
        public readonly Dictionary<long, (eCharacterClass Class, BotGroupFinder.Need Need, long Until)> Coming = new();
    }

    public static void StartGroupFinder(GamePlayer player, object search) => FinderTick(player, search, new Finder(), FinderFirstMs);

    // Not AfterCall: that drops the step while the player is between zones, which would end the search.
    private static void FinderTick(GamePlayer player, object search, Finder finder, int delayMs)
    {
        Timer timer = null;
        timer = new Timer(_ =>
        {
            timer?.Dispose();
            ClientService.Instance.Post(static state =>
            {
                (GamePlayer player, object search, Finder finder) = state;
                // Stop, Stop then Search, or leaving the game ends this loop.
                if (!GroupFinderSearch.IsCurrent(player, search) || player.Client?.Player != player ||
                    player.ObjectState == GameObject.eObjectState.Deleted)
                    return;
                if (player.ObjectState == GameObject.eObjectState.Active)
                {
                    if (player.IsAlive)
                        FindOne(player, search, finder);
                    GroupFinderSearch.Send(player);
                }
                if (GroupFinderSearch.IsCurrent(player, search))
                    FinderTick(player, search, finder, FinderEveryMs);
            }, (player, search, finder));
        }, null, delayMs, Timeout.Infinite);
    }

    private static void FindOne(GamePlayer player, object search, Finder finder)
    {
        if (BotSummons.PlayerBlocks(player) != null)
            return;
        long now = GameLoop.GameLoopTime;
        List<GameLiving> members = player.Group?.GetMembersInTheGroup().ToList() ?? [player];
        foreach (long id in finder.Coming.Where(coming => now > coming.Value.Until ||
                     members.Any(m => m is GameBot b && b.DatabaseID == coming.Key)).Select(coming => coming.Key).ToList())
            finder.Coming.Remove(id);
        if (members.Count + finder.Coming.Count >= ServerProperties.Properties.GROUP_MAX_MEMBER)
            return;

        var covers = members.Select(member => member switch
        {
            _ when member == player => PlayerCovers(player),
            GameBot bot => BotGroupFinder.Covers((eCharacterClass)bot.CharacterClass.ID, bot.AskedRole),
            GamePlayer other => BotGroupFinder.Covers((eCharacterClass)other.CharacterClass.ID),
            _ => [],
        }).Concat(finder.Coming.Values.Select(coming => new HashSet<BotGroupFinder.Need> { coming.Need })).ToList();
        bool haveSpeed = members.Any(m => m is GameBot b ? BotCallRoles.IsSpeed((eCharacterClass)b.CharacterClass.ID)
                             : m is GamePlayer p && BotCallRoles.IsSpeed((eCharacterClass)p.CharacterClass.ID)) ||
                         finder.Coming.Values.Any(coming => BotCallRoles.IsSpeed(coming.Class));

        IEnumerable<OfflineWorldBotRecord> free = AutonomousPopulationController.CachedRoster
            .Where(r => r is { IsRetired: false, IsAlive: true } && r.Realm == (int)player.Realm &&
                        Math.Abs(r.Level - player.Level) <= CallLevelGap && !finder.Coming.ContainsKey(r.BotId) &&
                        members.All(m => m is not GameBot b || b.DatabaseID != r.BotId) && FreeForCall(player, r, now))
            .OrderBy(r => Math.Abs(r.Level - player.Level))
            .ThenBy(_ => Random.Shared.Next());
        if (BotGroupFinder.Choose(BotGroupFinder.Missing(covers), free, r => (eCharacterClass)r.ClassId, haveSpeed) is not { } found)
            return;

        long botId = found.Pick.BotId;
        string name = found.Pick.Name;
        var botClass = (eCharacterClass)found.Pick.ClassId;
        BotGroupFinder.Need need = found.Need;

        void Bring(GamePlayer to)
        {
            finder.Coming[botId] = (botClass, need, GameLoop.GameLoopTime + FinderPendingMs);
            BotSummons.Summon(to, botId, name, stillWanted: () => GroupFinderSearch.IsCurrent(to, search), joined: bot =>
            {
                if (BotGroupFinder.PlanFor(botClass, need) is { } plan && to.Group != null)
                    bot.TakeGroupJob(plan, to.Group);
                GroupFinderSearch.Send(to);
            });
        }

        Bring(player);
    }

    /// <summary>What the player is counted for: the roles ticked in the window, else what the class can do.</summary>
    private static HashSet<BotGroupFinder.Need> PlayerCovers(GamePlayer player)
    {
        var c = (eCharacterClass)player.CharacterClass.ID;
        byte[] settings = GroupFinderSettings.Load(player);
        byte roles = settings[2];
        if (roles == 0)
            return BotGroupFinder.Covers(c);
        var ticked = new HashSet<BotGroupFinder.Need>();
        if ((roles & GroupFinderSettings.Tank) != 0)
            ticked.Add(BotGroupFinder.Need.Tank);
        if ((roles & GroupFinderSettings.Healer) != 0)
            ticked.Add(BotGroupFinder.Need.Healer);
        if ((roles & GroupFinderSettings.Buffer) != 0)
            ticked.Add(BotGroupFinder.Need.Buffer);
        if ((roles & GroupFinderSettings.Speed) != 0)
            ticked.Add(BotGroupFinder.Need.Speed);
        if ((roles & GroupFinderSettings.CrowdControl) != 0)
            ticked.Add(BotGroupFinder.Need.CrowdControl);
        if ((roles & GroupFinderSettings.Damage) != 0 && BotGroupFinder.IsMain(c, BotGroupFinder.Need.RangedDps))
            ticked.Add(BotGroupFinder.Need.RangedDps);
        return ticked;
    }
}
