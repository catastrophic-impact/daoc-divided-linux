using System;
using System.Linq;
using DOL.GS;
using NUnit.Framework;

namespace DOL.Tests.Unit.Gameserver
{
    [TestFixture]
    public class UT_BattlegroundPlay
    {
        [Test]
        public void PartiesRunFromSoloToEight()
        {
            int[] sizes = Enumerable.Range(0, 100).Select(roll => AutonomousBattlegroundParties.SizeFor(roll, roll)).ToArray();
            Assert.That(sizes.Distinct().OrderBy(x => x), Is.EqualTo(new[] { 1, 2, 3, 4, 5, 6, 7, 8 }));
            Assert.That(sizes.Count(x => x == 1), Is.EqualTo(30));
            Assert.That(sizes.Count(x => x == 8), Is.EqualTo(25));
        }

        [Test]
        public void AShareOfThePartiesFollows()
        {
            Assert.That(Enumerable.Range(1, 1000).Count(k => AutonomousBattlegroundKeepCall.Follows(k, 0)), Is.Zero);
            Assert.That(Enumerable.Range(1, 1000).Count(k => AutonomousBattlegroundKeepCall.Follows(k, 101)), Is.EqualTo(1000));
            Assert.That(Enumerable.Range(1, 1000).Count(k => AutonomousBattlegroundKeepCall.Follows(k, 40)), Is.InRange(300, 500));
        }

        [Test]
        public void TheThirdRealmSometimesStealsOrBackstabs()
        {
            var random = new Random(1);
            var seen = Enumerable.Range(0, 2000)
                .Select(_ => AutonomousBattlegroundKeepCall.React(5_000, eRealm.Albion, random)).ToArray();
            Assert.That(seen.Count(s => s.Order == AutonomousBattlegroundKeepCall.Order.Roam), Is.InRange(1100, 1500));
            Assert.That(seen.Count(s => s.Order == AutonomousBattlegroundKeepCall.Order.Attack), Is.GreaterThan(200));
            Assert.That(seen.Count(s => s.Order == AutonomousBattlegroundKeepCall.Order.Backstab), Is.GreaterThan(200));
        }
    }
}
