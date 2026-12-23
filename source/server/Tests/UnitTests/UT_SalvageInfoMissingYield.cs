using DOL.Database;
using DOL.GS.Commands;
using NUnit.Framework;

namespace DOL.GS.Tests
{
    // DR-676: /item salvageinfo threw a NullReferenceException when no SalvageYield row matched the item.
    [TestFixture, NonParallelizable]
    public class UT_SalvageInfoMissingYield
    {
        [Test]
        public void AnExplicitIdWithNoRowSaysSalvageRefusesWithoutCalculating()
        {
            using var server = new DOL.UnitTests.EpicTestServerScope();
            bool calculated = false;

            var lines = ItemCommandHandler.MissingSalvageYieldLines(false, () =>
            {
                calculated = true;
                return new DbSalvageYield();
            });

            Assert.That(calculated, Is.False, "real salvage refuses a missing explicit recipe, so the preview must not calculate one");
            Assert.That(lines, Has.Count.EqualTo(1));
            Assert.That(lines[0], Does.Contain("refuses"));
        }

        [Test]
        public void NoRowAndNoIdShowsTheCalculatedYieldRealSalvageUses()
        {
            // E.g. jewelry (ObjectType 41) with SalvageYieldID 0: the table has no row for it, Salvage.BeginWork calculates.
            using var server = new DOL.UnitTests.EpicTestServerScope();

            var lines = ItemCommandHandler.MissingSalvageYieldLines(true,
                () => new DbSalvageYield { MaterialId_nb = "Black_Sapphire", Count = 2 });

            Assert.That(lines, Has.Count.EqualTo(3));
            Assert.That(lines[0], Does.Contain("calculator"));
            Assert.That(lines[1], Does.Contain("(Black_Sapphire)"));
            Assert.That(lines[2], Does.EndWith("2"));
        }
    }
}
