using System;
using System.Linq;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    [TestFixture]
    public class UT_HumanNamesAndCompanionAccess
    {
        [Test]
        public void Names_ArePlainLettersAndMatchGender()
        {
            var random = new Random(7);
            for (int i = 0; i < 400; i++)
            {
                bool female = i % 2 == 0;
                string name = HumanBotNames.Generate(female, random, _ => false, null);
                Assert.That(name, Does.Match("^[A-Z][a-z]{2,17}$"));
                bool inFemale = Enumerable.Range(0, 4).Any(c => HumanBotNames.FirstNames(c, true).Contains(name));
                bool inMale = Enumerable.Range(0, 4).Any(c => HumanBotNames.FirstNames(c, false).Contains(name));
                Assert.That(female ? inFemale : inMale, Is.True, name);
            }
        }

        [Test]
        public void TakenName_GetsASurnameJoinedOn()
        {
            var random = new Random(3);
            string first = HumanBotNames.Generate(false, new Random(3), _ => false, null);
            string second = HumanBotNames.Generate(false, random, n => n == first, null);
            Assert.That(second, Is.Not.EqualTo(first));
            Assert.That(second, Does.Match("^[A-Z][a-z]+$"));
        }

        [Test]
        public void CompanionAccess_GmAlwaysAllowed_PlayersNotInRvrOrWhenGmOnly()
        {
            Assert.That(CompanionAccess.Refusal(true, true, true), Is.Null);
            Assert.That(CompanionAccess.Refusal(false, false, false), Is.Null);
            Assert.That(CompanionAccess.Refusal(false, false, true), Does.Contain("frontier"));
            Assert.That(CompanionAccess.Refusal(false, true, false), Does.Contain("temporary helper"));
        }
    }
}
