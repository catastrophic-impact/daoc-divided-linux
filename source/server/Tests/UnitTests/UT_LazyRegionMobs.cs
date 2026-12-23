using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests.Gameserver
{
    [TestFixture]
    public class UT_LazyRegionMobs
    {
        [Test]
        public void Parse_ReadsRegionIdsAndIgnoresJunk()
        {
            var set = LazyRegionMobs.Parse(" 73;30, x ;;130 ");
            Assert.That(set, Is.EquivalentTo(new[] { 73, 30, 130 }));
            Assert.That(LazyRegionMobs.Parse(null), Is.Empty);
        }

        [Test]
        public void IsEligible_OnlyPlainMonsters()
        {
            const string plain = "DOL.GS.GameNPC";
            Assert.That(LazyRegionMobs.IsEligible(plain, 0, 0, "", "", "", 0, "DOL.AI.Brain.StandardMobBrain"), Is.True);
            Assert.That(LazyRegionMobs.IsEligible(null, 0, 0, null, null, null, 0, null), Is.True);
            Assert.That(LazyRegionMobs.IsEligible("DOL.GS.GameMerchant", 0, 0, "", "", "", 0, ""), Is.False, "merchant");
            Assert.That(LazyRegionMobs.IsEligible(plain, 1, 0, "", "", "", 0, ""), Is.False, "realm npc or guard");
            Assert.That(LazyRegionMobs.IsEligible(plain, 0, 2, "", "", "", 0, ""), Is.False, "flags");
            Assert.That(LazyRegionMobs.IsEligible(plain, 0, 0, "patrol1", "", "", 0, ""), Is.False, "patrol");
            Assert.That(LazyRegionMobs.IsEligible(plain, 0, 0, "", "", "", 0, "DOL.AI.Brain.GuardBrain"), Is.False, "special brain");
        }

        [Test]
        public void CellNear_UsesTheDistanceToTheCellsEdge()
        {
            int c = LazyMobCells.CellSize;
            Assert.That(LazyMobCells.CellNear(1, 1, c + 10, c + 10, 100), Is.True, "inside the cell");
            Assert.That(LazyMobCells.CellNear(1, 1, c - 50, c + 10, 100), Is.True, "50 from the edge");
            Assert.That(LazyMobCells.CellNear(1, 1, c - 500, c + 10, 100), Is.False, "500 from the edge");
            Assert.That(LazyMobCells.KeyOf(c * 2 + 5, c * 3 + 5), Is.EqualTo(LazyMobCells.KeyOf(c * 2 + 100, c * 3 + 100)));
            Assert.That(LazyMobCells.KeyOf(c * 2 + 5, c * 3 + 5), Is.Not.EqualTo(LazyMobCells.KeyOf(c * 3 + 5, c * 2 + 5)));
        }
    }
}
