using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using DOL.GS;
using NUnit.Framework;
using static DOL.UnitTests.RvrBotTestKit;
using static DOL.GS.RvrPartyContacts;

namespace DOL.UnitTests;

[TestFixture, NonParallelizable]
public sealed class UT_RvrPartyContacts : RvrBotFixture
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private const int Lifetime = AutonomousRvrPerception.ForgetAfterMilliseconds;
    private Bot _one, _two, _enemy;

    private static Bot Live(ushort id, eRealm realm = eRealm.Albion)
    {
        Bot bot = Gamebot(realm: realm);
        bot.ObjectID = id;
        bot.ObjectState = GameObject.eObjectState.Active;
        return bot;
    }

    private static List<GameLiving> Members(Group group) =>
        (List<GameLiving>)typeof(Group).GetField("_groupMembers", Hidden)!.GetValue(group)!;

    private static void Party(params GameLiving[] actors)
    {
        var group = new Group(actors[0]);
        Members(group).AddRange(actors);
        foreach (GameLiving actor in actors) actor.Group = group;
    }

    [SetUp]
    public void Assemble()
    {
        _one = Live(1);
        _two = Live(2);
        _enemy = Live(3, eRealm.Midgard);
        Party(_one, _two);
    }

    [Test]
    public void ReadsNeverAddOrRefreshReportsAndRepeatedSightingsDoNotAddVotes()
    {
        Assert.That(Candidates(_two, 10), Is.Empty);
        Assert.That(Note(_one, _enemy, 10), Is.True);
        Assert.That(Note(_one, _enemy, 15), Is.True);
        Assert.That(Candidates(_two, 15).Single(), Is.EqualTo(new Contact(_enemy, 1, 10)));
        Assert.That(Note(_two, _enemy, 20), Is.True);
        Assert.That(Candidates(_one, 15 + Lifetime).Single(), Is.EqualTo(new Contact(_enemy, 2, 10)));
        Assert.That(Candidates(_one, 16 + Lifetime).Single(), Is.EqualTo(new Contact(_enemy, 1, 20)));
        Assert.That(Candidates(_one, 21 + Lifetime), Is.Empty);
        Assert.That(Note(_one, _enemy, 22 + Lifetime), Is.True);
        Assert.That(Candidates(_two, 22 + Lifetime).Single().FirstSeen, Is.EqualTo(22 + Lifetime));
    }

    [Test]
    public void BatchIncludesOnlyTheEligibleRivalsSuppliedByTheCaller()
    {
        Bot another = Live(4, eRealm.Hibernia);
        Bot dead = Live(5, eRealm.Midgard);
        dead.Alive = false;
        GameLiving[] eligible = [null, _one, _two, _enemy, dead, another];
        Assert.That(Note(_one, eligible, 10), Is.EqualTo(2));
        Assert.That(Candidates(_two, 11).Select(c => c.Target), Is.EquivalentTo(new[] { _enemy, another }));
    }

    [Test]
    public void ObserversMustStillBelongToTheSameAutonomousGroup()
    {
        Note(_one, _enemy, 10);
        Note(_two, _enemy, 20);
        Members(_one.Group).Remove(_one);
        Assert.That(Candidates(_two, 25).Single(), Is.EqualTo(new Contact(_enemy, 1, 20)));
        Assert.That(Note(_one, _enemy, 26), Is.False, "A stale Group reference is insufficient.");
        Party(_one, Live(4));
        Assert.That(Candidates(_one, 30), Is.Empty);
        _two.Alive = false;
        Assert.That(Note(_two, _enemy, 31), Is.False);
    }

    [Test]
    public void AHumanOrCompanionCannotShareOrPopulateAnAutonomousPartysMemory()
    {
        Note(_one, _enemy, 10);
        Members(_one.Group).Add(RealPlayer());
        Assert.That(Candidates(_two, 11), Is.Empty);
        Assert.That(Note(_one, _enemy, 12), Is.False);
        Party(_one, _two, Companion());
        Assert.That(Note(_one, _enemy, 13), Is.False);
        _one.Group = null;
        Assert.That(Note(_one, _enemy, 14), Is.False);
        Assert.That(Candidates(_one, 15), Is.Empty);
    }

    [Test]
    public void ARemoteScoutKeepsItsOwnSightingButCannotCallItAcrossTheZone()
    {
        _one.TestX = RvrPartyChoice.CallRadius + 1;
        Assert.That(Note(_one, _enemy, 10), Is.True);
        Assert.That(Candidates(_two, 11), Is.Empty);
        Assert.That(Candidates(_one, 11).Single().Reports, Is.EqualTo(1));
        _one.TestX--;
        Assert.That(Candidates(_two, 12).Single().FirstSeen, Is.EqualTo(10));
    }

    [Test]
    public void AReporterChangingRegionOrIdentityLosesItsVote()
    {
        Note(_one, _enemy, 10);
        Note(_two, _enemy, 20);
        _one.Region++;
        Assert.That(Candidates(_two, 21).Single(), Is.EqualTo(new Contact(_enemy, 1, 20)));
        _one.Region--;
        _two.DatabaseID++;
        Assert.That(Candidates(_one, 22), Is.Empty);
    }

    [TestCase("dead")]
    [TestCase("hidden")]
    [TestCase("inactive")]
    [TestCase("friendly")]
    [TestCase("neutral")]
    [TestCase("region")]
    public void LostOrInvalidEnemiesAreDiscardedAndCannotBeReported(string change)
    {
        Note(_one, _enemy, 10);
        switch (change)
        {
            case "dead": _enemy.Alive = false; break;
            case "hidden":
                _enemy.ObjectState = GameObject.eObjectState.Inactive;
                _enemy.Flags = GameNPC.eFlags.STEALTH;
                _enemy.ObjectState = GameObject.eObjectState.Active;
                break;
            case "inactive": _enemy.ObjectState = GameObject.eObjectState.Inactive; break;
            case "friendly": _enemy.Realm = _one.Realm; break;
            case "neutral": _enemy.Realm = eRealm.None; break;
            case "region": _enemy.Region++; break;
        }
        Assert.That(Candidates(_two, 11), Is.Empty);
        Assert.That(Note(_one, _enemy, 12), Is.False);
        _enemy.ObjectState = GameObject.eObjectState.Inactive;
        _enemy.Flags = 0;
        _enemy.Alive = true;
        _enemy.Region = 1;
        _enemy.Realm = eRealm.Midgard;
        _enemy.ObjectState = GameObject.eObjectState.Active;
        Assert.That(Candidates(_two, 13), Is.Empty);
    }

    [Test]
    public void ReusedObjectSlotsDoNotRevealReplacementsAndOldReportsCannotRollBackTime()
    {
        var region = (Region)RuntimeHelpers.GetUninitializedObject(typeof(Region));
        GameObject[] objects = [_one, _two, _enemy];
        typeof(Region).GetField("m_objects", Hidden)!.SetValue(region, objects);
        _enemy.CurrentRegion = region;
        Assert.That(Note(_one, _enemy, 10), Is.True);
        Bot replacement = Live(_enemy.ObjectID, _enemy.Realm);
        replacement.CurrentRegion = region;
        objects[2] = replacement;
        Assert.That(Candidates(_two, 11), Is.Empty);
        Assert.That(Note(_two, replacement, 20), Is.True);
        Assert.That(Note(_one, replacement, 18), Is.False);
        Assert.That(Candidates(_one, 19), Is.Empty);
        Assert.That(Candidates(_one, 20).Single(), Is.EqualTo(new Contact(replacement, 1, 20)));
        replacement.DatabaseID++;
        Assert.That(Candidates(_one, 21), Is.Empty);
    }

    [Test]
    public void ANewActorWithTheSameIdStartsWithOnlyItsOwnReport()
    {
        Note(_one, _enemy, 10);
        Bot replacement = Live(_enemy.ObjectID, _enemy.Realm);
        Assert.That(Note(_two, replacement, 12), Is.True);
        Assert.That(Note(_one, _enemy, 11), Is.False);
        Assert.That(Candidates(_one, 13).Single(), Is.EqualTo(new Contact(replacement, 1, 12)));
        replacement.ObjectID++;
        Assert.That(Candidates(_two, 14), Is.Empty);
    }

    [Test]
    public void BoundedHistoryEvictsTheLeastRecentlyReportedTarget()
    {
        Bot[] rivals = Enumerable.Range(100, MaxTargets + 1).Select(i => Live((ushort)i, eRealm.Midgard)).ToArray();
        for (int i = 0; i < MaxTargets; i++) Note(_one, rivals[i], i);
        Note(_one, rivals[0], MaxTargets);
        Note(_one, rivals[^1], MaxTargets + 1);
        Contact[] contacts = Candidates(_two, MaxTargets + 2);
        Assert.That(contacts, Has.Length.EqualTo(MaxTargets));
        Assert.That(contacts.Select(c => c.Target), Does.Not.Contain(rivals[1]));
        GC.KeepAlive(rivals);
    }

    [Test]
    public void ConcurrentReadersAndWritersKeepOneReportPerObserver()
    {
        Parallel.For(0, 128, i =>
        {
            Note((i & 1) == 0 ? _one : _two, _enemy, 10);
            Candidates(_two, 10);
        });
        Assert.That(Candidates(_two, 10).Single(), Is.EqualTo(new Contact(_enemy, 2, 10)));
    }
}
