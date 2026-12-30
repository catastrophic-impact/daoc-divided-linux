using DOL.GS.PacketHandler.Client.v168;
using NUnit.Framework;

namespace DOL.GS.Tests
{
    [TestFixture]
    public class UT_GroupFinderSettings
    {
        [TestCase(new byte[] { 0, 0, 0, 0 })]
        [TestCase(new byte[] { 1, 0, 1, 0 })]
        [TestCase(new byte[] { 1, 1, 63, 0 })] // daoc-divided-linux: a bit mask of all six roles
        public void IsValid_ValidSettings_ReturnsTrue(byte[] settings)
        {
            Assert.That(GroupFinderSettings.IsValid(settings), Is.True);
        }

        [TestCase(new byte[] { 2, 0, 1, 2 })]
        [TestCase(new byte[] { 1, 2, 1, 2 })]
        [TestCase(new byte[] { 1, 0, 64, 0 })]
        [TestCase(new byte[] { 1, 0, 1, 4 })]
        [TestCase(new byte[] { 1, 0, 1 })]
        [TestCase(new byte[] { 1, 0, 1, 2, 0 })]
        [TestCase(null)]
        public void IsValid_InvalidSettings_ReturnsFalse(byte[] settings)
        {
            Assert.That(GroupFinderSettings.IsValid(settings), Is.False);
        }

        // daoc-divided-linux
        [TestCase(false, false, false, 1, "Not searching")]
        [TestCase(true, false, false, 1, "Searching for a group")]
        [TestCase(true, true, true, 5, "Searching for members (5/8)")]
        [TestCase(true, true, false, 5, "Only the group leader can search")]
        [TestCase(false, true, true, 8, "Your group is full")]
        public void Status_SaysWhereTheSearchStands(bool searching, bool inGroup, bool leader, int members, string expected)
        {
            Assert.That(GroupFinderSearch.Status(searching, inGroup, leader, members, 8), Is.EqualTo(expected));
        }

        [Test]
        public void Reply_PutsTheMarkedTextAfterTheSettings()
        {
            byte[] reply = GroupFinderSearch.Reply([1, 1, 5, 0], "Hi", ["A"]);
            Assert.That(reply, Is.EqualTo(new byte[] { 1, 1, 5, 0, 0xC6, (byte) 'H', (byte) 'i', 0, (byte) 'A', 0, 0, 0, 0, 0, 0, 0 }));
        }

        [TestCase((byte) 0x0F, null)]
        [TestCase((byte) 0x10, 0)]
        [TestCase((byte) 0x16, 6)]
        [TestCase((byte) 0x17, null)]
        public void RowOf_ReadsTheButtonsCommand(byte value, int? row)
        {
            Assert.That(GroupFinderBots.RowOf(value), Is.EqualTo(row));
        }

        [Test]
        public void NextBuild_GoesRoundAndBackToTheStandardOne()
        {
            Assert.That(GroupFinderBots.NextBuild(eCharacterClass.Cleric, eSpecType.SmiteCleric), Is.EqualTo(eSpecType.RejuvCleric));
            Assert.That(GroupFinderBots.NextBuild(eCharacterClass.Bard, eSpecType.MusicBard), Is.EqualTo(eSpecType.RegrowthBard));
            Assert.That(GroupFinderBots.NextBuild(eCharacterClass.Bard, eSpecType.RegrowthBard), Is.EqualTo(eSpecType.None));
            Assert.That(GroupFinderBots.BuildName(eCharacterClass.Cleric, eSpecType.RejuvCleric), Is.EqualTo("Rejuv"));
        }
    }
}
