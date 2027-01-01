using DOL.GS.Scripts;
using NUnit.Framework;

namespace DOL.UnitTests;

[TestFixture]
public class UT_TravelCatalogue
{
    [TestCase(10, "Towns")] [TestCase(1, "Towns")] [TestCase(200, "Towns")]
    [TestCase(51, "Shrouded Isles")] [TestCase(181, "Shrouded Isles")]
    [TestCase(73, "Atlantis")] [TestCase(147, "Atlantis")]
    [TestCase(65, "Catacombs")] [TestCase(244, "Dungeons")] [TestCase(249, "Dungeons")] [TestCase(191, "Dungeons")]
    [TestCase(163, "Frontier")]
    public void PlacesAreListedUnderTheirLand(int region, string family) =>
        Assert.That(TravelCatalogue.FamilyOf((ushort)region), Is.EqualTo(family));
}
