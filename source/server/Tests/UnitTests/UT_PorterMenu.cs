using System.Linq;
using DOL.GS;
using DOL.GS.Scripts;
using NUnit.Framework;

namespace DOL.UnitTests;

[TestFixture]
public class UT_PorterMenu
{
    private static bool All(string name) => true;

    private static readonly (string, string)[] Places =
    {
        (PorterMenu.TownsWord, "Cotswold Village"), (PorterMenu.TownsWord, "Caerwent"), (PorterMenu.TownsWord, "Camelot"),
        (PorterMenu.CatacombsWord, "Inconnu Crypt"), (PorterMenu.TownsWord, "Tomb of Mithra"),
    };

    [Test]
    public void TheGreetingIsOneFlatList() => Assert.That(PorterMenu.Greeting("Ann", eRealm.Midgard, All), Is.EqualTo(
        "Greetings Ann, where would you like to go?\n[Border Keeps]\n[Battlegrounds]\n[Frontier Regions]\n[Jordheim]" +
        "\n[Aegirhamn]\n[Shrouded Isles]\n[Oceanus]\n[Catacombs]\n[Towns]\n[Housing]\n[Epic Dungeon]" +
        "\n[Darkness Falls]\n[Labyrinth]\n[Passage of Conflict]"));

    [Test]
    public void BorderKeepsListOldThenNewFrontiers()
    {
        Assert.That(PorterMenu.BorderKeeps(eRealm.Hibernia, All), Is.EqualTo(
            "Hibernia border keeps\n[Druim Ligen]\n[Druim Cain]\n[Druim Ligen (New Frontiers)]\n[Druim Cain (New Frontiers)]"));
        Assert.That(PorterMenu.BorderKeeps(eRealm.Hibernia, _ => false), Does.StartWith("I cannot reach"));
    }

    [Test]
    public void TownsLeaveOutWhatHasItsOwnLinkAndDungeonDoors()
    {
        Assert.That(PorterMenu.Page(eRealm.Albion, PorterMenu.TownsWord, Places),
            Is.EqualTo("Towns\n[Cotswold Village]"));
        Assert.That(PorterMenu.Page(eRealm.Albion, PorterMenu.HousingWord, Places),
            Is.EqualTo("Housing\n[Personal]\n[Guild]\n[Entrance]\n[Hearth]"));
        Assert.That(PorterMenu.Page(eRealm.Albion, PorterMenu.CatacombsWord, Places),
            Is.EqualTo("Catacombs\n[Inconnu Crypt]"));
        Assert.That(PorterMenu.Page(eRealm.Albion, PorterMenu.IslesWord, Places), Does.StartWith("There is nowhere"));
    }

    [Test]
    public void DungeonsAreClosedButDarknessFallsAndTheLabyrinthAreNot()
    {
        Assert.That(TravelCatalogue.IsDungeon("Caer Sidi", 60), Is.True);
        Assert.That(TravelCatalogue.IsDungeon("Tomb of Mithra", 1), Is.True);
        Assert.That(TravelCatalogue.IsDungeon("Darkness Falls (Albion entrance)", 249), Is.False);
        Assert.That(TravelCatalogue.IsDungeon("Labyrinth", 245), Is.False);
        Assert.That(TravelCatalogue.IsDungeon("Passage of Conflict", 244), Is.False);
        Assert.That(TravelCatalogue.IsDungeon("Inconnu Crypt", 65), Is.False);
    }
}
