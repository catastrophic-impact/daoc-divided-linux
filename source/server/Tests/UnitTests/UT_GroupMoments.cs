using DOL.GS;
using NUnit.Framework;

namespace DOL.Tests.Units;

[TestFixture]
public class UT_GroupMoments
{
    private const long Minute = 60_000;

    private static GroupMoments.Facts Facts(long now, int kills = 0, long lastKill = long.MinValue / 2, long stillSince = -1, bool afkSaid = false) =>
        new(now, 0, lastKill, lastKill < 0 ? 0 : lastKill, kills, stillSince < 0 ? now : stillSince, afkSaid);

    [Test]
    public void NewGroupHasNothingToCheer() =>
        Assert.That(GroupMoments.Of(Facts(Minute)), Is.EqualTo(new[] { GroupMoments.Fresh }));

    [Test]
    public void KillThenIdle()
    {
        Assert.That(GroupMoments.Of(Facts(2 * Minute, 1, 2 * Minute - 1_000)), Does.Contain(GroupMoments.AfterFight).And.Not.Contain(GroupMoments.Fresh));
        Assert.That(GroupMoments.Of(Facts(7 * Minute, 1, 2 * Minute)), Does.Contain(GroupMoments.Idle).And.Not.Contain(GroupMoments.AfterFight));
    }

    [Test]
    public void LongSessionAndAfkOnce()
    {
        Assert.That(GroupMoments.Of(Facts(40 * Minute, 20, 39 * Minute)), Does.Contain(GroupMoments.Long));
        Assert.That(GroupMoments.Of(Facts(10 * Minute, stillSince: Minute))[0], Is.EqualTo(GroupMoments.Afk));
        Assert.That(GroupMoments.Of(Facts(10 * Minute, stillSince: Minute, afkSaid: true)), Does.Not.Contain(GroupMoments.Afk));
    }

    [TestCase("how far to level?")]
    [TestCase("how close are you to ding")]
    [TestCase("how many bubbles u got")]
    [TestCase("close to leveling?")]
    public void HowFarToLevel(string line) =>
        Assert.That(DOL.GS.Tests.ChatAuditRoute.Route(new DOL.GS.Tests.ChatAuditRoute.Item(line, "group", "", "", ""), new System.Random(1)).Path, Does.Contain("ask_xp"));

    [TestCase("you guys ready?", true)]
    [TestCase("rdy", true)]
    [TestCase("i will be ready in an hour i think", false)]
    [TestCase("pull", false)]
    public void ReadyCheck(string line, bool expected) => Assert.That(GroupMoments.AsksIfReady(line), Is.EqualTo(expected));
}
