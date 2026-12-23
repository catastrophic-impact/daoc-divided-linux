using System;
using System.Collections.Generic;
using System.Linq;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests.Gameserver
{
    [TestFixture]
    public class UT_BotRoleQuota
    {
        private static readonly eCharacterClass[] Albion =
            [.. AutonomousBotIdentityGenerator.GetEraClasses(eRealm.Albion)];

        private static Dictionary<eCharacterClass, int> Fill(int bots, Random random)
        {
            var counts = new Dictionary<eCharacterClass, int>();
            for (int i = 0; i < bots; i++)
            {
                eCharacterClass c = BotRoleQuota.PickClass(Albion, counts, random).Value;
                counts[c] = (counts.TryGetValue(c, out int n) ? n : 0) + 1;
            }
            return counts;
        }

        [Test]
        public void FirstPicksGoToTheSpeedClassThenHealersAndTanks()
        {
            var counts = new Dictionary<eCharacterClass, int>();
            Assert.That(BotRoleQuota.PickClass(Albion, counts, new Random(1)), Is.EqualTo(eCharacterClass.Minstrel), "the run-speed class comes first");
            counts[eCharacterClass.Minstrel] = 1;
            Assert.That(BotRoleQuota.RoleOf(BotRoleQuota.PickClass(Albion, counts, new Random(1)).Value), Is.EqualTo(BotRoleQuota.Role.Healer));
        }

        [Test]
        public void AFilledBandHasTheMixAGroupNeeds()
        {
            foreach (int bots in new[] { 16, 40, 80 })
            {
                var counts = Fill(bots, new Random(bots));
                int Role(BotRoleQuota.Role r) => counts.Where(kv => BotRoleQuota.RoleOf(kv.Key) == r).Sum(kv => kv.Value);
                Assert.That(counts.Values.Sum(), Is.EqualTo(bots));
                Assert.That(Role(BotRoleQuota.Role.Healer), Is.GreaterThanOrEqualTo(Math.Min(3, bots)), $"healers at {bots}");
                Assert.That(Role(BotRoleQuota.Role.Tank), Is.GreaterThanOrEqualTo(2), $"tanks at {bots}");
                Assert.That(counts.GetValueOrDefault(eCharacterClass.Minstrel), Is.GreaterThanOrEqualTo(Math.Max(1, bots / 8)), $"speed at {bots}");
                Assert.That(counts.Where(kv => BotRoleQuota.IsCastSpeedClass(kv.Key)).Sum(kv => kv.Value), Is.GreaterThanOrEqualTo(Math.Max(1, bots / 16)));
                if (bots >= 40)
                    Assert.That(counts.Values.Max(), Is.LessThanOrEqualTo((int)Math.Ceiling(bots * 0.12) + 1), $"no class piles up at {bots}");
            }
        }

        [Test]
        public void EmptyRealmGivesNull() =>
            Assert.That(BotRoleQuota.PickClass(Array.Empty<eCharacterClass>(), new Dictionary<eCharacterClass, int>(), new Random(1)), Is.Null);

        [Test]
        public void SpeedClassesAreTheRightOnes()
        {
            Assert.That(new[] { eCharacterClass.Minstrel, eCharacterClass.Skald, eCharacterClass.Bard }.All(BotRoleQuota.IsRunSpeedClass));
            Assert.That(new[] { eCharacterClass.Theurgist, eCharacterClass.Sorcerer, eCharacterClass.Runemaster, eCharacterClass.Healer,
                eCharacterClass.Enchanter, eCharacterClass.Warden }.All(BotRoleQuota.IsCastSpeedClass));
        }
    }
}
