using System.Collections.Generic;
using System.Linq;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>DR-545: a share of gamebot RvR warbands fights in New Frontiers (region 163).</summary>
    [TestFixture]
    public class UT_NewFrontiersBotTheatre
    {
        [Test]
        public void ShareZeroNeverAndHundredAlwaysPicksNewFrontiers()
        {
            for (long leader = 1; leader < 500; leader++)
            {
                Assert.That(AutonomousNewFrontiersPolicy.ChoosesNewFrontiers(leader, 0, 0), Is.False);
                Assert.That(AutonomousNewFrontiersPolicy.ChoosesNewFrontiers(leader, 0, 100), Is.True);
            }
        }

        [TestCase(10)]
        [TestCase(35)]
        [TestCase(60)]
        public void ShareIsSpreadOverLeaders(int share)
        {
            int picked = Enumerable.Range(1, 4000).Count(leader => AutonomousNewFrontiersPolicy.ChoosesNewFrontiers(leader * 7L + 1000, 0, share));
            Assert.That(picked / 40.0, Is.EqualTo(share).Within(4.0));
        }

        [Test]
        public void PickIsStableWithinWindowAndRerolledAfter()
        {
            long window = AutonomousNewFrontiersPolicy.TheatreWindowMilliseconds;
            int changed = 0;
            for (long leader = 1; leader < 1000; leader++)
            {
                bool first = AutonomousNewFrontiersPolicy.ChoosesNewFrontiers(leader, 5, 35);
                Assert.That(AutonomousNewFrontiersPolicy.ChoosesNewFrontiers(leader, window - 1, 35), Is.EqualTo(first));
                if (AutonomousNewFrontiersPolicy.ChoosesNewFrontiers(leader, window + 5, 35) != first) changed++;
            }
            Assert.That(changed, Is.GreaterThan(100), "the next window rolls again");
        }

        [Test]
        public void NewFrontiersWarbandPlansInRegion163Only()
        {
            var reachable = new HashSet<ushort> { 10, 1, 163, 249 };
            Assert.That(AutonomousNewFrontiersPolicy.Theatre(reachable, true), Is.EquivalentTo(new ushort[] { 163 }));
            Assert.That(AutonomousNewFrontiersPolicy.Theatre(reachable, false), Is.EquivalentTo(new ushort[] { 10, 1, 249 }));
        }

        [Test]
        public void UnreachableNewFrontiersFallsBackToOldFrontiers()
        {
            var reachable = new HashSet<ushort> { 100, 101 };
            Assert.That(AutonomousNewFrontiersPolicy.Theatre(reachable, true), Is.EquivalentTo(new ushort[] { 100, 101 }));
        }

        [Test]
        public void OnlyNewFrontiersReachableStaysUsableForOldFrontiersWarband()
        {
            var reachable = new HashSet<ushort> { 163 };
            Assert.That(AutonomousNewFrontiersPolicy.Theatre(reachable, false), Is.EquivalentTo(new ushort[] { 163 }));
        }

        [TestCase((ushort)100, (ushort)163, (ushort)1, true)]   // Albion in Midgard's frontier: porter home first
        [TestCase((ushort)1, (ushort)163, (ushort)1, false)]     // already home: walk through the zone point
        [TestCase((ushort)10, (ushort)163, (ushort)1, false)]    // capital: ordinary route through the home frontier
        [TestCase((ushort)100, (ushort)200, (ushort)1, false)]   // not New Frontiers
        public void ForeignFrontierRidesHomeForNewFrontiers(ushort current, ushort destination, ushort home, bool porter) =>
            Assert.That(AutonomousNewFrontiersPolicy.NeedsHomeFrontierFirst(current, destination, home), Is.EqualTo(porter));

        [TestCase((ushort)1, 0, true)]
        [TestCase((ushort)100, 0, true)]
        [TestCase((ushort)200, 35, true)]
        [TestCase((ushort)163, 0, false)]
        [TestCase((ushort)163, 35, true)]
        [TestCase((ushort)249, 35, false)]
        public void FrontierRegions(ushort region, int share, bool frontier) =>
            Assert.That(AutonomousNewFrontiersPolicy.IsFrontierRegion(region, share), Is.EqualTo(frontier));

        [Test]
        public void NewFrontiersIsClosedUntilItHasMeshes()
        {
            Assert.Multiple(() =>
            {
                Assert.That(AutonomousNewFrontiersPolicy.Blocks(1, 163), Is.True);
                Assert.That(AutonomousNewFrontiersPolicy.Blocks(163, 1), Is.False, "anyone already there can leave");
                Assert.That(AutonomousNewFrontiersPolicy.Blocks(1, 100), Is.False);
                Assert.That(AutonomousNewFrontiersPolicy.SharePercent, Is.Zero);
            });
        }
    }
}
