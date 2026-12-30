using DOL.GS;
using NUnit.Framework;
using static DOL.GS.BotSpecCall;

namespace DOL.Tests.Unit.Gameserver
{
    [TestFixture]
    public class UT_BotSpecCall
    {
        [TestCase("Aldric spec heal", "Aldric", Job.Heal)]
        [TestCase("aldric, SPEC dps!", "aldric", Job.Dps)]
        [TestCase("Bran spec tank", "Bran", Job.Tank)]
        public void Reads(string line, string name, Job job) => Assert.That(Parse(line), Is.EqualTo((name, job)));

        [TestCase("what spec are you")]
        [TestCase("spec heal")]
        [TestCase("Aldric spec fire")]
        public void Ignores(string line) => Assert.That(Parse(line), Is.Null);

        [TestCase(eCharacterClass.Cleric, Job.Dps, eSpecType.SmiteCleric, BotPartyRole.Damage)]
        [TestCase(eCharacterClass.Shaman, Job.Heal, eSpecType.MendShaman, BotPartyRole.Support)]
        [TestCase(eCharacterClass.Armsman, Job.Tank, eSpecType.OneHandAndShield, BotPartyRole.Tank)]
        [TestCase(eCharacterClass.Armsman, Job.Dps, eSpecType.TwoHanded, BotPartyRole.Damage)]
        [TestCase(eCharacterClass.Mercenary, Job.Tank, eSpecType.DualWieldAndShield, BotPartyRole.Tank)]
        [TestCase(eCharacterClass.Wizard, Job.Dps, eSpecType.None, BotPartyRole.Damage)]
        public void Plans(eCharacterClass c, Job job, eSpecType spec, BotPartyRole role) =>
            Assert.That(For(c, job), Is.EqualTo(new Plan(spec, role)));

        [TestCase(eCharacterClass.Wizard, Job.Heal)]
        [TestCase(eCharacterClass.Cleric, Job.Tank)]
        [TestCase(eCharacterClass.Healer, Job.Dps)]
        public void Refuses(eCharacterClass c, Job job) => Assert.That(For(c, job), Is.Null);
    }
}
