using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using DOL.Database;

namespace DOL.GS;

/// <summary>A delivered place, scoped to the asker and the actual group or tell partner. No chat text is kept.</summary>
public sealed class ChatPlaceMemory
{
    public sealed record Topic(AutonomousChatKnowledge.Spot Place, long Speaker, eRealm Realm, long At);

    private readonly ConditionalWeakTable<object, ConditionalWeakTable<object, Topic>> _players = new();

    public void Note(object player, object channel, AutonomousChatKnowledge.Spot place, long speaker, eRealm realm, long now)
    {
        if (player == null || channel == null)
            return;
        if (place == null)
        {
            if (_players.TryGetValue(player, out var old))
                old.Remove(channel);
            return;
        }
        _players.GetOrCreateValue(player).AddOrUpdate(channel, new Topic(place, speaker, realm, now));
    }

    public Topic Recent(object player, object channel, eRealm realm, long now) =>
        player != null && channel != null && _players.TryGetValue(player, out var channels) && channels.TryGetValue(channel, out Topic topic) &&
        realm == topic.Realm && now >= topic.At && now - topic.At < AutonomousChatThreads.FollowUpWindowMs ? topic : null;
}

public static partial class AutonomousChatKnowledge
{
    public sealed record Spot(string Name, string Zone, ushort RegionId, int X, int Y);
    public sealed record HorseRoute(Spot Seller, string Ticket, string EndZone, int EndX, int EndY);
    public enum DirectionQuestion { None, Where, Travel, Horse }

    internal static readonly ChatPlaceMemory Places = new();
    private static Spot[] _towns;

    internal static bool DirectQuestion(string text) =>
        LooksLikeTrainerQuestion(text) || LooksLikeStableQuestion(text) || AutonomousChatRespec.IsQuestion(text) ||
        LooksLikeLocationQuestion(text) || ContainsPhrase(text, "which way") || ContainsPhrase(text, "how far");

    // Keep ordinary questions ("where are you?", "where can I buy dyes there?") on their existing routes.
    public static DirectionQuestion FollowUp(string message)
    {
        string text = AutonomousChatQuestions.Normalize(message);
        if (text.Length == 0 || text.Length > 90)
            return DirectionQuestion.None;
        text = Regex.Replace(text, @"^(?:(?:ok|okay|and|so|oh|ah|wait|hmm|then|but|sorry|pls|please|lol) )+", "");
        text = Regex.Replace(text, @" (?:please|pls|plz|again|exactly|tho|lol)$", "");
        if (Regex.IsMatch(text, @"^(?:where(?:s| is| exactly is| do i find| can i find)?(?: exactly)?(?: (?:it|that|there|he|she|they|him|her|them))?(?: at| located)?|whereabouts|where abouts|how far(?: is (?:it|that)| away)?|which way)$"))
            return DirectionQuestion.Where;
        if (Regex.IsMatch(text, @"^(?:how (?:to|(?:do|can|would) (?:i|we|u|you)) (?:get|go|travel) (?:there|to (?:that|it|him|her|them))|which way (?:there|to (?:it|that)))$"))
            return DirectionQuestion.Travel;
        if (Regex.IsMatch(text, @"^(?:(?:can (?:i|we) (?:take|get)|is there) (?:a )?(?:horse|ticket)(?: to)? there|(?:a )?(?:horse|ticket)(?: to)? there|which stable ?master|where do i get (?:a |the )?ticket)$"))
            return DirectionQuestion.Horse;
        return DirectionQuestion.None;
    }

    public static bool IsTownArea(string description, string classType, int radius) =>
        !string.IsNullOrWhiteSpace(description) && description.Trim().Length >= 4 && char.IsUpper(description.Trim()[0]) &&
        (classType ?? "").EndsWith("Circle", StringComparison.Ordinal) && radius is >= 500 and <= 6_000 &&
        !description.Contains("bind", StringComparison.OrdinalIgnoreCase);

    // Use DR's own town circles and loaded Classic/SI zones. Do not infer a town from an NPC with a similar name.
    private static Spot[] Towns()
    {
        lock (IndexSync)
        {
            if (_towns != null)
                return _towns;
            if (GameServer.Instance == null || GameServer.Database == null)
                return [];
            var towns = new List<Spot>();
            foreach (DbArea area in DOLDB<DbArea>.SelectAllObjects())
            {
                if (area == null || !IsTownArea(area.Description, area.ClassType, area.Radius))
                    continue;
                Region region = WorldMgr.GetRegion(area.Region);
                if (region == null || !AutonomousCapnBryGoalCatalog.IsClassicOrShroudedIslesExpansion(region.Expansion))
                    continue;
                string zone = region.GetZone(area.X, area.Y)?.Description;
                if (!string.IsNullOrWhiteSpace(zone))
                    towns.Add(new Spot(area.Description.Trim(), zone.Trim(), area.Region, area.X, area.Y));
            }
            if (towns.Count == 0)
                return [];
            return _towns = towns.ToArray();
        }
    }

    private static readonly HashSet<string> WhereWords = new(StringComparer.Ordinal)
    {
        "where", "wheres", "is", "that", "the", "how", "do", "does", "i", "we", "get", "go", "to", "which", "way", "find",
        "located", "can", "could", "u", "you", "tell", "me", "far", "again", "ok", "so", "and", "exactly", "at", "it", "pls",
        "plz", "please", "anyone", "know", "ne1", "sorry", "sry",
    };

    public static Spot TownAsked(string query, eRealm realm, IEnumerable<Spot> towns)
    {
        string text = AutonomousChatQuestions.Normalize(query);
        foreach (Spot town in towns.Where(t => RegionIsAccessible(realm, t.RegionId) && ContainsPhrase(text, AutonomousChatQuestions.Normalize(t.Name)))
                     .OrderByDescending(t => t.Name.Length))
        {
            string rest = (" " + text + " ").Replace(" " + AutonomousChatQuestions.Normalize(town.Name) + " ", " ", StringComparison.Ordinal);
            string[] words = rest.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.All(WhereWords.Contains) && words.Any(word => word is "where" or "wheres" or "way" or "find" or "located" or "get" or "far"))
                return town;
        }
        return null;
    }

    internal static void NoteMeeting(GamePlayer player, Group group, GameBot leader, string place)
    {
        Spot spot = Towns().FirstOrDefault(t => RegionIsAccessible(player.Realm, t.RegionId) &&
            string.Equals(t.Name, place.Trim(), StringComparison.OrdinalIgnoreCase));
        // Out on the road the leader may have named its actual zone instead of a town.
        if (spot == null && string.Equals(leader.CurrentZone?.Description, place.Trim(), StringComparison.OrdinalIgnoreCase) &&
            RegionIsAccessible(player.Realm, leader.CurrentRegionID))
            spot = new Spot(leader.Name, place.Trim(), leader.CurrentRegionID, leader.X, leader.Y);
        Places.Note(player, group, spot, leader.DatabaseID, player.Realm, GameLoop.GameLoopTime);
    }

    public static string Compass(double dx, double dy)
    {
        if (dx * dx + dy * dy < 1_500 * 1_500)
            return null;
        int sector = ((int)Math.Round(Math.Atan2(-dy, dx) * 4 / Math.PI) + 8) % 8;
        return sector switch
        {
            0 => "east", 1 => "northeast", 2 => "north", 3 => "northwest", 4 => "west", 5 => "southwest", 6 => "south", _ => "southeast",
        };
    }

    public static string Directions(Spot target, ushort region, int x, int y)
    {
        string location = $"{target.Name} is in {target.Zone}";
        if (region != target.RegionId)
            return location;
        double dx = target.X - x, dy = target.Y - y;
        string way = Compass(dx, dy);
        if (way == null)
            return $"{location}, ur right by it";
        double distance = Math.Sqrt(dx * dx + dy * dy);
        string far = distance < 15_000 ? "a little " : distance >= 45_000 ? "a long way " : "";
        return $"{location}, {far}{way} of u";
    }

    public static string Clarify(DirectionQuestion question) => question switch
    {
        DirectionQuestion.Where => "which place do u mean?",
        DirectionQuestion.Travel => "where are u trying to get to?",
        DirectionQuestion.Horse => "a ticket to where?",
        _ => null,
    };

    // A zone may have several towns. A ticket to a different stop only helps if its actual endpoint is right by the target.
    public static HorseRoute RouteTo(Spot target, IEnumerable<HorseRoute> routes, ushort region, int x, int y) =>
        routes.Where(r => r.Seller.RegionId == region && r.Seller.RegionId == target.RegionId &&
                          !string.IsNullOrWhiteSpace(r.Ticket) && !string.IsNullOrWhiteSpace(r.EndZone) &&
                          string.Equals(r.EndZone, target.Zone, StringComparison.OrdinalIgnoreCase) &&
                          (string.Equals(r.Ticket, target.Name, StringComparison.OrdinalIgnoreCase) ||
                           Compass(r.EndX - target.X, r.EndY - target.Y) == null))
            .OrderByDescending(r => string.Equals(r.Ticket, target.Name, StringComparison.OrdinalIgnoreCase))
            .ThenBy(r => Math.Pow(r.Seller.X - x, 2) + Math.Pow(r.Seller.Y - y, 2)).FirstOrDefault();

    internal static string FollowUpAnswer(GamePlayer player, DirectionQuestion question, Spot target, out Spot next)
    {
        next = target;
        if (target == null || !RegionIsAccessible(player.Realm, target.RegionId))
            return null;
        if (question is DirectionQuestion.Travel or DirectionQuestion.Horse &&
            RouteTo(target, StableRoutes(player.Realm), player.CurrentRegionID, player.X, player.Y) is { } route)
        {
            next = route.Seller;
            return $"{route.Seller.Name} in {route.Seller.Zone} sells the ticket to {route.Ticket}";
        }
        // A request for a horse should never invent a connection.
        return question == DirectionQuestion.Horse ? null : Directions(target, player.CurrentRegionID, player.X, player.Y);
    }
}
