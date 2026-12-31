using DOL.GS;
using NUnit.Framework;
using VC = DOL.GS.AutonomousBotVoiceCorpus;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-12-31: paired group answers, /region replies and common tells.</summary>
    [TestFixture]
    public class UT_ChatSocialFixes
    {
        [Test]
        public void AGroupQuestionIsOnlyAnsweredByItsOwnReplies()
        {
            Assert.That(VC.AnswerChain("ask_grp_next"), Is.EqualTo(new[] { "ask_grp_next" }));
            Assert.That(VC.AnswerChain("ask_where"), Is.EqualTo(new[] { "ask_where", "ask" }));
        }

        [TestCase("hi all", true)]
        [TestCase("anyone want to group?", true)]
        [TestCase("lol", false)]
        public void RegionReplies(string line, bool wanted) =>
            Assert.That(AutonomousBotChatCoordinator.RegionLineWantsReply(line), Is.EqualTo(wanted));

        [TestCase("sorry", "player_sorry")]
        [TestCase("can you come here?", "player_come")]
        [TestCase("want to come to my camp?", "player_come")]
        [TestCase("selling anything?", "ask_selling")]
        [TestCase("got any money?", "ask_money")]
        [TestCase("do you like your class?", "ask_likeclass")]
        [TestCase("any tips for a new player?", "ask_tips")]
        [TestCase("how is the xp there?", "ask_xpthere")]
        [TestCase("got any buffs?", "ask_buffs")]
        public void CommonTells(string line, string shape) =>
            Assert.That(AutonomousChatShortTalk.QuestionShape(line), Is.EqualTo(shape));
    }
}
