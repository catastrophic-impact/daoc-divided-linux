using System;
using System.Linq;
using System.Reflection;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests;

/// <summary>daoc-divided-linux: owner's play findings of 2026-12-25.</summary>
[TestFixture]
public sealed class UT_PlayFindings
{
    [TestCase("pull", true)]
    [TestCase("Pull!", true)]
    [TestCase("pull my target", true)]
    [TestCase("dont pull yet", false)]
    [TestCase("pulling", false)]
    public void PullSaidInGroupChatIsAnOrder(string line, bool expected) =>
        Assert.That(PlayerGroupOrders.IsPullCall(line), Is.EqualTo(expected));

    [TestCase("any lfg level 2?", true)]
    [TestCase("anyone lfg", true)]
    [TestCase("any healers lfg?", true)]
    [TestCase("lfg 2 hunter", false)]
    [TestCase("1 hunter lfg", false)]
    [TestCase("anyone need a hunter? lfg", false)]
    public void AskingWhoIsLookingIsNotLooking(string line, bool asks)
    {
        Assert.That(AutonomousLivingServer.AsksWhoIsLfg(line), Is.EqualTo(asks));
        if (asks)
            Assert.That(AutonomousLivingServer.SaysLookingForGroup(line), Is.False);
    }

    [Test]
    public void TwoLevelsEitherWayAnswer()
    {
        Assert.That(Enumerable.Range(1, 6).Where(level => AutonomousLivingServer.FitsLfgCall(level, 1)), Is.EqualTo(new[] { 1, 2, 3 }));
    }

    private static string[] Said(bool inGroup, bool atCamp, bool lowPower)
    {
        var facts = new AutonomousChatFieldTalk.Facts(1, eRealm.Midgard, "Spiritmaster", 3, "Gotar", "Varulvhamn", false, false,
            false, inGroup, inGroup ? 3 : 1, false, false, false, atCamp, "huldu lurker", null, 0, false, null, 0, 20, false, null)
        { LowPower = lowPower, Sitting = false };
        MethodInfo say = typeof(AutonomousChatFieldTalk).GetMethod("Say", BindingFlags.NonPublic | BindingFlags.Static);
        var random = new Random(1);
        return Enumerable.Range(0, 2000).Select(_ => say.Invoke(null, [facts, random, false]))
            .Select(said => (string)said.GetType().GetProperty("Text").GetValue(said)).Distinct().ToArray();
    }

    [Test]
    public void ABotAtFullPowerNeverSaysItIsOut()
    {
        Assert.That(Said(true, true, false), Has.None.AnyOf("oom", "need pow", "sitting"));
        Assert.That(Said(false, true, false), Has.None.EqualTo("oom brb"));
        Assert.That(Said(true, true, true), Has.Member("oom"));
    }

    [Test]
    public void CampCallsAreOnlyForABotAtItsCamp()
    {
        Assert.That(Said(false, true, false), Has.Member("careful adds"));
        Assert.That(Said(false, false, false), Has.None.EqualTo("careful adds"));
    }
}
