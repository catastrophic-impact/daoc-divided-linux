using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    [TestFixture]
    public sealed class UT_RvrDeathLocation : RvrBotFixture
    {
        private static Region Frontier()
        {
            var region = new Region(new RegionData { Id = 163, Name = "Frontiers", Description = "Frontiers", Mobs = [] });
            region.Zones.Add(new Zone(region, 163, "Ellan Vannin", 491520, 425984, 65536, 65536, 163, false, 0, false, 0, 0, 0, 0, 0));
            region.Zones.Add(new Zone(region, 171, "Emain Macha", 425984, 491520, 65536, 65536, 171, false, 0, false, 0, 0, 0, 0, 0));
            return region;
        }

        [TestCase(491468, 491140)]
        [TestCase(490587, 490867)]
        public void DeathBetweenZonesUsesRegionName(int x, int y)
        {
            // Both positions triggered a ReaperService exception before death recovery could start.
            Region region = Frontier();
            Assert.That(region.GetZone(x, y), Is.Null);
            Assert.That(AutonomousDeathDiagnostics.RvrDeathLocation(region, new Point3D(x, y, 7904)), Is.EqualTo("Frontiers"));
        }

        [Test]
        public void InZoneDeathStillPrefersTheNamedArea()
        {
            Region region = Frontier();
            var death = new Point3D(493000, 490000, 7904);
            Assert.That(AutonomousDeathDiagnostics.RvrDeathLocation(region, death), Is.EqualTo("Ellan Vannin"));
            region.AddArea(new Area.Circle("Battlefield", death.X, death.Y, death.Z, 500));
            Assert.That(AutonomousDeathDiagnostics.RvrDeathLocation(region, death), Is.EqualTo("Battlefield"));
        }
    }
}
