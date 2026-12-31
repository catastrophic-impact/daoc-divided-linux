using System.Linq;
using DOL.GS;
using DOL.GS.Scripts;
using NUnit.Framework;

namespace DOL.UnitTests;

[TestFixture]
public class UT_PorterMenu
{
    private static bool All(string name) => true;

    [Test]
    public void RealmWarGreetingListsOnlyTheOwnRealm()
    {
        string text = PorterMenu.Greeting(eRealm.Albion, false, All);
        Assert.That(text, Does.Contain("\n\nFrontier\n[Border Keeps]\n[Battlegrounds]\n[Frontier Regions]"));
        Assert.That(text, Does.Contain("\n\nCities\n[Camelot]\n\nShrouded Isles\n[Gothwaite Harbor]\n[Shrouded Isles]"));
        Assert.That(text, Does.Contain("\n\nChallenges\n[Oceanus]\n[Inconnu Crypt]\n[Epic Dungeon]\n[Labyrinth]"));
        Assert.That(text, Does.Contain("\n\nTowns and housing\n[towns]\n[housing]\n[Caerwent]\n\nEverywhere else\n[anywhere else]"));
        Assert.That(text, Does.Not.Contain("Jordheim").And.Not.Contain("Tir na Nog").And.Not.Contain("Aegirhamn"));
    }

    [Test]
    public void CoopGreetingListsAllThreeRealmsOwnFirst()
    {
        string text = PorterMenu.Greeting(eRealm.Midgard, true, All);
        Assert.That(text, Does.Contain("Cities\n[Jordheim]\n[Camelot]\n[Tir na Nog]"));
        Assert.That(text, Does.Contain("Wilds\n[Gotar]\n[Avalon Marsh]\n[Shannon Estuary]"));
        Assert.That(text, Does.Contain("[Erikstaad]\n[Caerwent]\n[Meath]"));
    }

    [Test]
    public void NamesWithNoTeleportRowAreLeftOut()
    {
        string text = PorterMenu.Greeting(eRealm.Hibernia, false, name => name != "Labyrinth" && name != "Oceanus");
        Assert.That(text, Does.Not.Contain("[Labyrinth]").And.Not.Contain("[Oceanus]"));
        Assert.That(text, Does.Contain("Challenges\n[Shar Labyrinth]\n[Epic Dungeon]"));
    }

    [Test]
    public void BorderKeepsListOldThenNewFrontiers()
    {
        Assert.That(PorterMenu.BorderKeeps(eRealm.Hibernia, false, All), Is.EqualTo(
            "Hibernia border keeps\n[Druim Ligen]\n[Druim Cain]\n[Druim Ligen (New Frontiers)]\n[Druim Cain (New Frontiers)]"));
        Assert.That(PorterMenu.BorderKeeps(eRealm.Hibernia, false, _ => false), Does.StartWith("I cannot reach"));
    }

    [Test]
    public void SubMenusAreOneLinkPerLine()
    {
        foreach (eRealm realm in new[] { eRealm.Albion, eRealm.Midgard, eRealm.Hibernia })
        foreach (string word in new[] { "shrouded isles", "Towns", "housing" })
        {
            string[] lines = PorterMenu.SubMenu(realm, word).Split('\n');
            Assert.That(lines.Skip(1), Is.All.Matches<string>(l => l.StartsWith('[') && l.EndsWith(']')), $"{realm} {word}");
        }
        Assert.That(PorterMenu.SubMenu(eRealm.Albion, "Camelot"), Is.Null);
    }

    [Test]
    public void EveryLinkInTheGreetingIsAWordThePorterAnswers()
    {
        // Words the porter answers itself rather than through teleport rows.
        string[] own = { "Border Keeps", "Battlegrounds", "Frontier Regions", "Shrouded Isles", "towns", "housing", "Epic Dungeon", "anywhere else" };
        var places = PorterMenu.Realms.SelectMany(r => new[] { r.Capital, r.Harbour, r.Wilds, r.Catacombs, r.Market }).Concat(new[] { "Oceanus", "Labyrinth" });
        foreach (eRealm realm in new[] { eRealm.Albion, eRealm.Midgard, eRealm.Hibernia })
        {
            string text = PorterMenu.Greeting(realm, true, All);
            var links = System.Text.RegularExpressions.Regex.Matches(text, @"\[([^\]]+)\]").Select(m => m.Groups[1].Value);
            foreach (string link in links)
                Assert.That(own.Contains(link) || places.Contains(link), $"{realm}: [{link}] has no answer");
        }
    }
}
