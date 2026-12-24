using System.Collections.Generic;
using System.Numerics;
using DOL.GS;
using NUnit.Framework;

namespace DOL.Tests.Unit.Gameserver
{
    [TestFixture]
    public class UT_ZonePointCandidates
    {
        [Test]
        public void SpotsJoinedToAnUnreachableOneAreNotSearched()
        {
            // X < 100 is one patch of ground the actor cannot reach, the rest is reachable.
            static bool Far(Vector3 p) => p.X < 100;
            var searched = new List<float>();
            var candidates = new[] { new Vector3(1, 0, 0), new Vector3(2, 0, 0), new Vector3(3, 0, 0), new Vector3(200, 0, 0) };

            bool found = AutonomousZonePointApproach.TryFirstReachable(candidates,
                p => { searched.Add(p.X); return !Far(p); }, (a, b) => Far(a) == Far(b), out Vector3 point);

            Assert.Multiple(() =>
            {
                Assert.That(found, Is.True);
                Assert.That(point.X, Is.EqualTo(200));
                Assert.That(searched, Is.EqualTo(new float[] { 1, 200 }));
            });
        }
    }
}
