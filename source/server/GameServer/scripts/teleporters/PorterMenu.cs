using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using DOL.Database;

namespace DOL.GS.Scripts
{
    /// <summary>
    /// The realm porter's menu (owner 2027-01-01): a greeting and one flat list of links, no prose, each porter naming
    /// its own realm's places. A place is named only when it can be reached, so no link is dead.
    /// </summary>
    public static class PorterMenu
    {
        public const string BorderKeepsWord = "Border Keeps";
        public const string FrontierRegionsWord = "Frontier Regions";

        /// <summary>One realm's places that the greeting names.</summary>
        public sealed record RealmPlaces(eRealm Realm, string Capital, string Harbour, string[] BorderKeeps, string Market);

        public static readonly RealmPlaces[] Realms =
        {
            new(eRealm.Albion, "Camelot", "Gothwaite Harbor", new[] { "Castle Sauvage", "Snowdonia Fortress" }, "Caerwent"),
            new(eRealm.Midgard, "Jordheim", "Aegirhamn", new[] { "Svasud Faste", "Vindsaul Faste" }, "Erikstaad"),
            new(eRealm.Hibernia, "Tir na Nog", "Grove of Domnann", new[] { "Druim Ligen", "Druim Cain" }, "Meath"),
        };

        public static RealmPlaces For(eRealm realm) => Realms.FirstOrDefault(r => r.Realm == realm);

        public const string TownsWord = "Towns";
        public const string IslesWord = "Shrouded Isles";
        public const string CatacombsWord = "Catacombs";
        public const string HousingWord = "Housing";

        // Family names that places are sorted into but that have no link of their own.
        public const string AtlantisWord = "Atlantis";
        public const string DungeonsWord = "Dungeons";
        public const string FrontierWord = "Frontier";

        /// <summary>The links that open a second list.</summary>
        public static readonly string[] Headings =
        {
            TownsWord, IslesWord, CatacombsWord, HousingWord,
            // Dungeons are off the porter (owner 2027-01-01: travel there on foot). To bring them back, uncomment this
            // line, the one in Greeting() and the refusal in LiveTeleporter.WhisperReceive.
            // DungeonsWord,
        };

        public static string HeadingFor(string word) =>
            Headings.FirstOrDefault(h => h.Equals(word?.Trim(), StringComparison.OrdinalIgnoreCase));

        /// <summary>A heading and its links, one per line; empty when there is nothing to list.</summary>
        public static string Section(string heading, IEnumerable<string> names)
        {
            var list = names.Where(n => !string.IsNullOrEmpty(n)).ToList();
            return list.Count == 0 ? string.Empty : $"\n\n{heading}" + string.Concat(list.Select(n => $"\n[{n}]"));
        }

        public static string Greeting(string playerName, eRealm porterRealm, Func<string, bool> resolves)
        {
            RealmPlaces own = For(porterRealm);
            string IfReachable(string name) => resolves(name) ? name : null;
            string[] links =
            {
                BorderKeepsWord, "Battlegrounds", FrontierRegionsWord, IfReachable(own.Capital), IfReachable(own.Harbour),
                IslesWord, IfReachable("Oceanus"), CatacombsWord, TownsWord, HousingWord,
                "Epic Dungeon", "Darkness Falls", IfReachable("Labyrinth"), IfReachable("Passage of Conflict"),
                // DungeonsWord,
            };
            return $"Greetings {playerName}, where would you like to go?" +
                   string.Concat(links.Where(n => n != null).Select(n => $"\n[{n}]"));
        }

        /// <summary>
        /// What one heading lists. <paramref name="places"/> are the porter's own realm's places with the family each
        /// falls under.
        /// </summary>
        public static string Page(eRealm porterRealm, string heading, IEnumerable<(string Heading, string Name)> places)
        {
            RealmPlaces own = For(porterRealm);
            IEnumerable<string> names = places.Where(p => p.Heading == heading).Select(p => p.Name)
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase);
            if (heading == TownsWord)
            {
                // These have their own link, or are dungeon doors.
                var elsewhere = new HashSet<string>(own.BorderKeeps.Append(own.Capital).Append(own.Market)
                    .Concat(TravelCatalogue.DungeonDoors), StringComparer.OrdinalIgnoreCase);
                names = names.Where(n => !elsewhere.Contains(n));
            }
            else if (heading == IslesWord)
                names = names.Where(n => n != "Domnann"); // the same place as Grove of Domnann
            else if (heading == HousingWord)
                names = new[] { "Personal", "Guild", "Entrance", "Hearth" };
            var list = names.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            return list.Count == 0 ? $"There is nowhere in {heading} I can send you." : Section(heading, list).TrimStart('\n');
        }

        /// <summary>The border keeps a porter offers: the Old Frontiers pair, then the New Frontiers pair.</summary>
        public static string BorderKeeps(eRealm porterRealm, Func<string, bool> resolves)
        {
            var text = new StringBuilder();
            foreach (RealmPlaces realm in Realms.Where(r => r.Realm == porterRealm))
            {
                var keeps = realm.BorderKeeps.Concat(realm.BorderKeeps.Select(k => $"{k} (New Frontiers)")).Where(resolves);
                text.Append(Section($"{GlobalConstants.RealmToName(realm.Realm)} border keeps", keeps));
            }
            return text.Length == 0 ? "I cannot reach any border keep right now." : text.ToString().TrimStart('\n');
        }

        /// <summary>The first part of the [Frontier Regions] answer; the New Frontiers list follows it.</summary>
        public static string FrontierRegionsIntro(Func<string, bool> resolves)
        {
            var links = new List<string> { BorderKeepsWord };
            if (resolves("Darkness Falls")) links.Add("Darkness Falls");
            return Section("Old Frontiers", links).TrimStart('\n');
        }
    }
}
