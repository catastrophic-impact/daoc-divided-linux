using System.Diagnostics;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests.Gameserver
{
    [TestFixture]
    public class UT_SlowTurnLog
    {
        private static readonly long Ms = Stopwatch.Frequency / 1000;

        [Test]
        public void SlowTurnNamesWhoSearched()
        {
            SlowTurnLog.Begin(200);
            SlowTurnLog.AddQuery(true, 300 * Ms, () => "Camp.Choose");
            SlowTurnLog.AddTiles(12);
            SlowTurnLog.AddQuery(true, 5 * Ms, () => "Road.Walk");
            string line = SlowTurnLog.End(350, 200, () => "bot=\"A\"");

            Assert.That(line, Does.StartWith("SLOW_TURN bot=\"A\" ms=350"));
            Assert.That(line, Does.Contain("searches=2").And.Contain("tilesLoaded=12"));
            Assert.That(line, Does.Contain("n=1 ms=300 tiles=12 Camp.Choose"));
            Assert.That(line.IndexOf("Camp.Choose"), Is.LessThan(line.IndexOf("Road.Walk")));
        }

        [Test]
        public void UnsampledQueriesAreStillCounted()
        {
            SlowTurnLog.Begin(200);
            int walks = 0;
            for (int i = 0; i < 40; i++)
                SlowTurnLog.AddQuery(false, 1, () => { walks++; return "Spot.Check"; });
            string line = SlowTurnLog.End(250, 200, () => "x");

            Assert.That(walks, Is.EqualTo(3));
            Assert.That(line, Does.Contain("searches=40").And.Contain("n=33 "));
        }

        [Test]
        public void QuietWhenFastOrOff()
        {
            SlowTurnLog.Begin(200);
            Assert.That(SlowTurnLog.End(200, 200, () => "x"), Is.Null);

            SlowTurnLog.Begin(0);
            Assert.That(SlowTurnLog.Active, Is.False);
            Assert.That(SlowTurnLog.End(9000, 0, () => "x"), Is.Null);
        }
    }
}
