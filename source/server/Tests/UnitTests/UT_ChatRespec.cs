using System.Runtime.CompilerServices;
using DOL.GS;
using DOL.GS.ServerProperties;
using NUnit.Framework;

namespace DOL.UnitTests;

[TestFixture, NonParallelizable]
public sealed class UT_ChatRespec
{
    // An uninitialized actor has no account or character record. A public answer should need neither.
    private readonly GamePlayer _player = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));

    [TestCase("how do I respec?", "/respec all")]
    [TestCase("how do i respec my RAs", "/respec realm")]
    [TestCase("can i respec a single line?", "2 or higher")]
    [TestCase("how many respecs do i have left?", "type /respec")]
    [TestCase("what do i do with a respec stone?", "class trainer")]
    public void LocalRulesAreUsedByPlayerKnowledge(string question, string expected)
    {
        Assert.That(AutonomousChatKnowledge.TryAnswer(_player, question, out string answer), Is.True);
        Assert.That(answer, Does.Contain(expected));
    }

    [TestCase(true, "free here")]
    [TestCase(false, "24 hours of play")]
    public void FreeWindowFollowsServerSetting(bool free, string expected)
    {
        bool previous = Properties.FREE_RESPEC;
        try
        {
            Properties.FREE_RESPEC = free;
            Assert.That(AutonomousChatRespec.TryAnswer(_player, "is it free to respec?", out string answer), Is.True);
            Assert.That(answer, Does.Contain(expected));
        }
        finally { Properties.FREE_RESPEC = previous; }
    }

    [TestCase("i used my respec yesterday")]
    [TestCase("respect the pull")]
    [TestCase("any respec tips at 50?")]
    [TestCase("how do i respec my CL?")]
    [TestCase("which build should i respec to?")]
    public void DoesNotHijackOtherConversations(string line) =>
        Assert.That(AutonomousChatRespec.IsQuestion(line), Is.False);
}
