using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using DOL.Database;
using DOL.GS.Keeps;
using DOL.GS.ServerRules;

namespace DOL.GS.Scripts
{
    /// <summary>
    /// The travel catalogue every realm teleporter offers under its headings (owner 2026-11-15, after Gaheris's
    /// "one teleporter, the whole world on it"). The places are teleport rows, one per realm:
    /// <list type="bullet">
    /// <item><c>Travel</c> rows: places in the player's own lands, neutral places, and that realm's own side of a
    /// realm-war area (its New Frontiers border keeps and town, its Darkness Falls, Passage of Conflict and
    /// Labyrinth entrances). An Albion player never has a row into a Midgard or Hibernia side.</item>
    /// <item><c>TravelCoop</c> rows: another realm's lands. Offered only while the co-op world is on.</item>
    /// </list>
    /// New Frontiers keeps are added live: every keep the player's realm holds that has not been attacked in the
    /// last five minutes. Battlegrounds stay on the existing [Battlegrounds] choice (level brackets).
    /// </summary>
    public static class TravelCatalogue
    {
        public const string OwnType = "Travel";
        public const string CoopType = "TravelCoop";
        public const string NewFrontiersWord = "New Frontiers";
        public const int NewFrontiersRegion = 163;
        public const string DarknessFallsWord = "Darkness Falls";

        private static readonly HashSet<ushort> ShroudedIsles = [50, 51, 150, 151, 180, 181];
        private static readonly HashSet<ushort> Atlantis = [30, 45, 46, 47, 70, 71, 72, 73, 88, 89, 90, 130, 145, 146, 147];
        private static readonly HashSet<ushort> Catacombs =
        [
            58, 59, 63, 65, 66, 67, 68, 69, 92, 93, 94, 95, 96, 97, 98, 99, 109, 148, 149, 162, 188, 189, 195, 196, 197,
            226, 227, 228, 229, 243, 335, 339, 341, 376, 390, 429, 430, 433, 435, 436,
        ];
        private static readonly HashSet<ushort> Dungeons =
        [
            20, 21, 22, 23, 24, 60, 61, 120, 121, 122, 125, 126, 127, 128, 129, 160, 161, 190, 191, 220, 221, 222, 223,
            224, 233, 244, 245, 246, 247, 248, 249, 276, 277,
        ];

        /// <summary>Outdoor rows that are really the way into a dungeon.</summary>
        public static readonly string[] DungeonDoors = { "Tomb of Mithra", "Catacombs of Cordova", "Keltoi Fogou", "Stonehenge Barrows" };

        /// <summary>
        /// Whether a place is a dungeon players must travel to on foot (owner 2027-01-01). Darkness Falls and the
        /// Labyrinth and the Passage of Conflict stay on the porter. Bots are not affected.
        /// </summary>
        public static bool IsDungeon(string name, int region) =>
            DungeonDoors.Contains(name, StringComparer.OrdinalIgnoreCase) ||
            region != 244 && region != 245 && region != 249 && Dungeons.Contains((ushort)region);

        /// <summary>Whether a word a player sends a realm porter names a dungeon.</summary>
        public static bool IsDungeonWord(eRealm playerRealm, eRealm destinationRealm, string type, string word)
        {
            DbTeleport row = StopsFor(playerRealm, false)
                .Select(stop => stop.Destination)
                .FirstOrDefault(stop => stop.TeleportID.Equals(word, StringComparison.OrdinalIgnoreCase))
                ?? WorldMgr.GetTeleportLocation(destinationRealm, $"{type}:{word}");
            return row != null && IsDungeon(row.TeleportID, row.RegionID);
        }

        /// <summary>Which heading a place is listed under, by region (the zones table has no realm to go on).</summary>
        public static string FamilyOf(ushort region)
        {
            if (ShroudedIsles.Contains(region)) return PorterMenu.IslesWord;
            if (Atlantis.Contains(region)) return PorterMenu.AtlantisWord;
            if (Catacombs.Contains(region)) return PorterMenu.CatacombsWord;
            if (Dungeons.Contains(region)) return PorterMenu.DungeonsWord;
            if (region == NewFrontiersRegion) return PorterMenu.FrontierWord;
            return PorterMenu.TownsWord;
        }

        /// <summary>One place a player may be sent, with the heading it is listed under.</summary>
        public sealed record Stop(string Family, DbTeleport Destination);

        /// <summary>
        /// Every place offered to <paramref name="realm"/> now: its own rows, other realms' lands while the co-op world
        /// is on, and the New Frontiers keeps it holds.
        /// </summary>
        public static List<Stop> StopsFor(eRealm realm, bool liveKeeps = true)
        {
            var stops = new List<Stop>();
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            void Add(DbTeleport row)
            {
                if (row == null || row.RegionID <= 0 || (!AutonomousNewFrontiersPolicy.Reachable && row.RegionID == NewFrontiersRegion) || string.IsNullOrWhiteSpace(row.TeleportID) || !names.Add(row.TeleportID)) return;
                stops.Add(new Stop(FamilyOf((ushort)row.RegionID), row));
            }
            foreach (DbTeleport row in WorldMgr.GetTeleportLocations(realm, OwnType))
                Add(row);
            if (HybridCoopRules.Enabled)
                foreach (DbTeleport row in WorldMgr.GetTeleportLocations(realm, CoopType))
                    Add(row);
            if (liveKeeps)
                foreach (DbTeleport keep in HeldKeeps(realm))
                    Add(keep);
            return stops;
        }

        /// <summary>Every word the catalogue answers for <paramref name="realm"/> now: its place names and its headings.</summary>
        public static HashSet<string> KnownWords(eRealm realm)
        {
            var words = new HashSet<string>(PorterMenu.Headings, StringComparer.OrdinalIgnoreCase) { NewFrontiersWord };
            foreach (Stop stop in StopsFor(realm))
                words.Add(stop.Destination.TeleportID);
            words.Add(DarknessFallsWord); // its rows are named per realm entrance
            return words;
        }

        /// <summary>The teleport rows a gamebot of <paramref name="realm"/> may plan with (no live keeps).</summary>
        public static IEnumerable<DbTeleport> PlannableFor(eRealm realm) => StopsFor(realm, false).Select(stop => stop.Destination);

        /// <summary>New Frontiers keeps (not towers) the realm holds and that are not under attack.</summary>
        public static IEnumerable<DbTeleport> HeldKeeps(eRealm realm)
        {
            ICollection<AbstractGameKeep> keeps = GameServer.KeepManager?.GetKeepsOfRegion(NewFrontiersRegion);
            if (keeps == null) yield break;
            foreach (AbstractGameKeep keep in keeps.OrderBy(k => k.Name, StringComparer.OrdinalIgnoreCase))
            {
                if (keep == null || keep.KeepID >= 256 || keep.IsPortalKeep || keep.Realm != realm || keep.InCombat) continue;
                yield return new DbTeleport
                {
                    Type = OwnType, TeleportID = keep.Name, Realm = (int)realm, RegionID = keep.Region,
                    X = keep.X, Y = keep.Y, Z = keep.Z, Heading = keep.Heading,
                };
            }
        }

        /// <summary>
        /// Handles a word said to a teleporter: a heading or a place. True when the word
        /// was ours; <paramref name="destination"/> is set when the player should be sent.
        /// </summary>
        public static bool TryHandle(GameNPC teleporter, GamePlayer player, string text, out DbTeleport destination)
        {
            destination = null;
            if (teleporter == null || player == null || string.IsNullOrWhiteSpace(text)) return false;
            string said = text.Trim();
            List<Stop> stops = StopsFor(player.Realm);

            bool newFrontiers = said.Equals(NewFrontiersWord, StringComparison.OrdinalIgnoreCase);
            if (PorterMenu.HeadingFor(said) is { } heading || newFrontiers)
            {
                // A list holds the porter's own realm's places; a visitor's own rows still answer the click.
                var own = newFrontiers ? stops : WorldMgr.GetTeleportLocations(teleporter.Realm, OwnType)
                    .Where(row => row.RegionID > 0)
                    .Select(row => new Stop(FamilyOf((ushort)row.RegionID), row)).ToList();
                var places = Elsewhere(teleporter, own).Select(stop => (stop.Family, stop.Destination.TeleportID));
                Speak(teleporter, player, newFrontiers
                    ? PorterMenu.Section(NewFrontiersWord, places.Where(p => p.Family == PorterMenu.FrontierWord).Select(p => p.TeleportID)).TrimStart('\n')
                    : PorterMenu.Page(teleporter.Realm, PorterMenu.HeadingFor(said), places));
                return true;
            }

            bool darknessFalls = said.Equals(DarknessFallsWord, StringComparison.OrdinalIgnoreCase);
            Stop picked = stops.FirstOrDefault(stop => darknessFalls
                ? stop.Destination.RegionID == 249
                : stop.Destination.TeleportID.Equals(said, StringComparison.OrdinalIgnoreCase));
            if (picked == null) return false;
            if (picked.Destination.RegionID == 249 && player.Client?.Account?.PrivLevel <= 1 &&
                !DFEnterJumpPoint.CanRealmEnter(player.Realm))
            {
                teleporter.SayTo(player, "Your realm does not hold the frontier keeps that open Darkness Falls.");
                return true;
            }
            destination = picked.Destination;
            return true;
        }

        /// <summary>The places, less the one the teleporter already stands at.</summary>
        private static IEnumerable<Stop> Elsewhere(GameNPC teleporter, IEnumerable<Stop> stops) =>
            stops.Where(stop => !(stop.Destination.RegionID == teleporter.CurrentRegionID &&
                                  Math.Abs(stop.Destination.X - teleporter.X) < 2000 && Math.Abs(stop.Destination.Y - teleporter.Y) < 2000));

        /// <summary>A popup split so no message passes the client's packet limit, however long a list grows.</summary>
        private static void Speak(GameNPC teleporter, GamePlayer player, string text)
        {
            const int Limit = 1400;
            var chunk = new StringBuilder();
            foreach (string line in text.Split('\n'))
            {
                if (chunk.Length > 0 && chunk.Length + line.Length + 1 > Limit)
                {
                    teleporter.SayTo(player, chunk.ToString());
                    chunk.Clear();
                }
                chunk.Append(line).Append('\n');
            }
            if (chunk.Length > 0) teleporter.SayTo(player, chunk.ToString());
        }
    }
}
