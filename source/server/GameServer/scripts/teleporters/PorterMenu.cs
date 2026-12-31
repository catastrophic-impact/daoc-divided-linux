using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using DOL.Database;

namespace DOL.GS.Scripts
{
    /// <summary>
    /// The realm porter's menus: short headed lists, one [link] per line, no prose (owner 2026-12-30). While the co-op
    /// world is on (the porter welcomes visitors) each list holds all three realms' places, own realm first; otherwise
    /// only the porter's own realm. A place is named only when a teleport row answers it, so no link is dead.
    /// </summary>
    public static class PorterMenu
    {
        public const string BorderKeepsWord = "Border Keeps";
        public const string FrontierRegionsWord = "Frontier Regions";

        /// <summary>One realm's places, in the order the greeting names them.</summary>
        public sealed record RealmPlaces(
            eRealm Realm, string Capital, string Harbour, string Wilds, string Catacombs, string[] BorderKeeps, string Market);

        public static readonly RealmPlaces[] Realms =
        {
            new(eRealm.Albion, "Camelot", "Gothwaite Harbor", "Avalon Marsh", "Inconnu Crypt",
                new[] { "Castle Sauvage", "Snowdonia Fortress" }, "Caerwent"),
            new(eRealm.Midgard, "Jordheim", "Aegirhamn", "Gotar", "Kobold Undercity",
                new[] { "Svasud Faste", "Vindsaul Faste" }, "Erikstaad"),
            new(eRealm.Hibernia, "Tir na Nog", "Grove of Domnann", "Shannon Estuary", "Shar Labyrinth",
                new[] { "Druim Ligen", "Druim Cain" }, "Meath"),
        };

        public static RealmPlaces For(eRealm realm) => Realms.FirstOrDefault(r => r.Realm == realm);

        /// <summary>The realms a porter of <paramref name="porterRealm"/> lists: its own first, the others in co-op.</summary>
        public static IEnumerable<RealmPlaces> Shown(eRealm porterRealm, bool coop) =>
            Realms.Where(r => r.Realm == porterRealm).Concat(coop ? Realms.Where(r => r.Realm != porterRealm) : []);

        /// <summary>A heading and its links, one per line; empty when there is nothing to list.</summary>
        public static string Section(string heading, IEnumerable<string> names)
        {
            var list = names.Where(n => !string.IsNullOrEmpty(n)).ToList();
            return list.Count == 0 ? string.Empty : $"\n\n{heading}" + string.Concat(list.Select(n => $"\n[{n}]"));
        }

        /// <summary>
        /// The greeting. <paramref name="resolves"/> says whether a name sent back to this porter reaches a place.
        /// </summary>
        public static string Greeting(eRealm porterRealm, bool coop, Func<string, bool> resolves)
        {
            var shown = Shown(porterRealm, coop).ToList();
            IEnumerable<string> Pick(Func<RealmPlaces, string> field) =>
                shown.Select(field).Where(name => name != null && resolves(name));

            var harbours = Pick(r => r.Harbour).ToList();
            if (harbours.Count > 0)
                harbours.Add("Shrouded Isles");

            var challenges = new List<string>();
            if (resolves("Oceanus")) challenges.Add("Oceanus");
            challenges.AddRange(Pick(r => r.Catacombs));
            challenges.Add("Epic Dungeon");
            if (resolves("Labyrinth")) challenges.Add("Labyrinth");

            var text = new StringBuilder("Where to?");
            text.Append(Section("Frontier", new[] { BorderKeepsWord, "Battlegrounds", FrontierRegionsWord }));
            text.Append(Section("Cities", Pick(r => r.Capital)));
            text.Append(Section("Shrouded Isles", harbours));
            text.Append(Section("Wilds", Pick(r => r.Wilds)));
            text.Append(Section("Challenges", challenges));
            // The housing market towns (owner 2026-11-15); housing is a co-op area, so in co-op every realm's market is offered.
            text.Append(Section("Towns and housing", new[] { "towns", "housing" }.Concat(Pick(r => r.Market))));
            text.Append(Section("Everywhere else", new[] { TravelCatalogue.MenuWord }));
            return text.ToString();
        }

        /// <summary>The border keeps a porter offers: the Old Frontiers pair, then the New Frontiers pair.</summary>
        public static string BorderKeeps(eRealm porterRealm, bool coop, Func<string, bool> resolves)
        {
            var text = new StringBuilder();
            foreach (RealmPlaces realm in Shown(porterRealm, coop))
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

        /// <summary>The [Shrouded Isles], [towns] and [housing] lists; null for any other word.</summary>
        public static string SubMenu(eRealm realm, string word)
        {
            string key = word?.Trim().ToLowerInvariant();
            if (key == "housing")
                return Section("Housing", new[] { "personal", "guild", "entrance", "hearth" }).TrimStart('\n');

            (string[] Isles, string[] Towns) places = realm switch
            {
                eRealm.Albion => (new[] { "Gothwaite", "Wearyall Village", "Gwyntell", "Caer Diogel" },
                    new[] { "Cotswold Village", "Prydwen Keep", "Caer Ulfwych", "Campacorentin Station", "Adribard's Retreat", "Yarley's Farm" }),
                eRealm.Midgard => (new[] { "Aegirhamn", "Bjarken", "Hagall", "Knarr" },
                    new[] { "Mularn", "Fort Veldon", "Audliten", "Huginfell", "Fort Atla", "West Skona" }),
                eRealm.Hibernia => (new[] { "Domnann", "Droighaid", "Aalid Feie", "Necht" },
                    new[] { "Mag Mell", "Tir na mBeo", "Ardagh", "Howth", "Connla", "Innis Carthaig" }),
                _ => (null, null),
            };
            return key switch
            {
                "shrouded isles" when places.Isles != null => Section("Shrouded Isles", places.Isles).TrimStart('\n'),
                "towns" when places.Towns != null => Section("Towns", places.Towns).TrimStart('\n'),
                _ => null,
            };
        }
    }
}
