using NUnit.Framework;
using K = DOL.GS.AutonomousChatKnowledge;
using Question = DOL.GS.AutonomousChatKnowledge.DirectionQuestion;

namespace DOL.GS.Tests;

[TestFixture]
public class UT_ChatDirections123
{
    // Synthetic locations keep timing, realm and endpoint tests independent of a particular world database.
    private static readonly K.Spot Town = new("Oak Mill", "Green Valley", 1, 10_000, 20_000);
    private static readonly K.Spot Other = new("Oak Mill Gate", "Green Valley", 1, 70_000, 80_000);

    [Test]
    public void PartyAndTellsHaveSeparateSpeakersAndExpireFromDelivery()
    {
        var log = new ChatPlaceMemory();
        object player = new(), stranger = new(), group = new(), teller = new(), anotherBot = new();
        log.Note(player, group, Town, 7, eRealm.Albion, 100);
        log.Note(player, teller, Other, 9, eRealm.Albion, 200);
        Assert.Multiple(() =>
        {
            Assert.That(log.Recent(player, group, eRealm.Albion, 201)?.Place, Is.EqualTo(Town));
            Assert.That(log.Recent(player, group, eRealm.Albion, 201)?.Speaker, Is.EqualTo(7));
            Assert.That(log.Recent(player, teller, eRealm.Albion, 201)?.Place, Is.EqualTo(Other));
            Assert.That(log.Recent(player, anotherBot, eRealm.Albion, 201), Is.Null);
            Assert.That(log.Recent(stranger, group, eRealm.Albion, 201), Is.Null);
            Assert.That(log.Recent(player, new object(), eRealm.Albion, 201), Is.Null);
            Assert.That(log.Recent(player, group, eRealm.Midgard, 201), Is.Null);
            Assert.That(log.Recent(player, teller, eRealm.Albion, 199), Is.Null);
            Assert.That(log.Recent(player, group, eRealm.Albion, 100 + AutonomousChatThreads.FollowUpWindowMs), Is.Null);
        });
        log.Note(player, group, Other, 8, eRealm.Albion, 300);
        Assert.That(log.Recent(player, group, eRealm.Albion, 301)?.Speaker, Is.EqualTo(8));
        log.Note(player, group, null, 8, eRealm.Albion, 302);
        Assert.That(log.Recent(player, group, eRealm.Albion, 303), Is.Null);
        Assert.That(log.Recent(player, teller, eRealm.Albion, 303)?.Speaker, Is.EqualTo(9));
    }

    [Test]
    public void UnresolvedTellAsksThePlayerWhichPlace()
    {
        Assert.That(K.Clarify(K.FollowUp("where is that?")), Does.Contain("which place"));
        Assert.That(K.Clarify(K.FollowUp("how do I get there?")), Does.Contain("where"));
        Assert.That(K.Clarify(K.FollowUp("hello")), Is.Null);
    }

    [TestCase("where is that", Question.Where)]
    [TestCase("ok where's that?", Question.Where)]
    [TestCase("where exactly is he?", Question.Where)]
    [TestCase("how far is it?", Question.Where)]
    [TestCase("and how do I get there?", Question.Travel)]
    [TestCase("which way to it?", Question.Travel)]
    [TestCase("can I take a horse there?", Question.Horse)]
    [TestCase("which stablemaster?", Question.Horse)]
    [TestCase("where are you?", Question.None)]
    [TestCase("where are they?", Question.None)]
    [TestCase("where is my trainer?", Question.None)]
    [TestCase("where can I buy dyes there?", Question.None)]
    [TestCase("how do I respec?", Question.None)]
    [TestCase("hi", Question.None)]
    [TestCase("why?", Question.None)]
    public void OnlyLocationFollowUpsUseThePlace(string line, Question kind) =>
        Assert.That(K.FollowUp(line), Is.EqualTo(kind));

    [Test]
    public void MeetupsAreRememberedOnlyWhenTheyNameAPlace()
    {
        Assert.That(BotLedGroups.NamesAPlace(BotLedGroups.Lead.Welcome), Is.True);
        Assert.That(BotLedGroups.NamesAPlace(BotLedGroups.Lead.WelcomeOnTheWay), Is.True);
        Assert.That(BotLedGroups.NamesAPlace(BotLedGroups.Lead.MeetupReminder), Is.True);
        Assert.That(BotLedGroups.NamesAPlace(BotLedGroups.Lead.RaidWelcome), Is.True);
        Assert.That(BotLedGroups.NamesAPlace(BotLedGroups.Lead.AfkLetGo), Is.False);
        Assert.That(BotLedGroups.NamesAPlace(BotLedGroups.Lead.WelcomeHere), Is.False);
    }

    [Test]
    public void NamedTownQueriesRespectRealmAndWholeNames()
    {
        K.Spot[] towns = [Town, Other];
        Assert.That(K.TownAsked("where is oak mill gate?", eRealm.Albion, towns), Is.EqualTo(Other));
        Assert.That(K.TownAsked("how do i get to Oak Mill?", eRealm.Albion, towns), Is.EqualTo(Town));
        Assert.That(K.TownAsked("where is Oak Mill?", eRealm.Midgard, towns), Is.Null);
        Assert.That(K.TownAsked("where is oak?", eRealm.Albion, towns), Is.Null);
        Assert.That(K.TownAsked("where can i buy dyes in Oak Mill?", eRealm.Albion, towns), Is.Null);
        Assert.That(K.IsTownArea("Oak Mill", "DOL.GS.Area+Circle", 2_000), Is.True);
        Assert.That(K.IsTownArea("Oak Mill bind", "DOL.GS.Area+Circle", 2_000), Is.False);
        Assert.That(K.IsTownArea("Oak Mill", "DOL.GS.Area+Square", 2_000), Is.False);
        Assert.That(K.IsTownArea("Oak Mill", "DOL.GS.Area+Circle", 60_000), Is.False);
    }

    [Test]
    public void TrainerAndTownBearingsUseTheCurrentPositionOnlyWithinTheRegion()
    {
        (string, string, ushort, bool, int, int)[] trainers =
        [
            ("City Trainer", "City", 10, true, 10_000, 25_000),
            ("Local Trainer", "Valley", 1, false, 10_000, 20_000),
            ("Other Trainer", "Gate", 1, false, 70_000, 80_000),
        ];
        var trainer = K.NearestTrainer(trainers, 1, 10_000, 25_000);
        Assert.That(trainer.Name, Is.EqualTo("Local Trainer"));
        Assert.That(K.NearestTrainer(trainers, 50, 10_000, 25_000)?.Name, Is.EqualTo("City Trainer"));
        Assert.That(K.NearestTrainer([], 1, 0, 0), Is.Null);
        Assert.That(K.Directions(trainer, 1, 10_000, 25_000), Does.Contain("Local Trainer").And.Contain("north"));
        Assert.That(K.Directions(trainer, 1, 20_000, 10_000), Does.Contain("southwest"));
        Assert.That(K.Directions(Town, 1, 10_000, 20_100), Does.Contain("right by"));
        Assert.That(K.Directions(Town, 50, 0, 0), Is.EqualTo("Oak Mill is in Green Valley"));
    }

    [Test]
    public void AHorseNeedsARealStopAtTheTargetOrCloseBy()
    {
        var seller = new K.Spot("Tara", "Lake", 1, 1_000, 2_000);
        var wrongTown = new K.HorseRoute(seller, Other.Name, Other.Zone, Other.X, Other.Y);
        var near = new K.HorseRoute(seller, "Old Bridge", Town.Zone, Town.X + 200, Town.Y);
        var direct = new K.HorseRoute(seller with { Name = "Orrin", X = 9_000 }, Town.Name, Town.Zone, Town.X, Town.Y);
        Assert.That(K.RouteTo(Town, [wrongTown], 1, 0, 0), Is.Null);
        Assert.That(K.RouteTo(Town, [direct with { EndZone = "" }], 1, 0, 0), Is.Null);
        Assert.That(K.RouteTo(Town, [direct], 50, 0, 0), Is.Null);
        Assert.That(K.RouteTo(Town, [wrongTown, near], 1, 0, 0), Is.EqualTo(near));
        Assert.That(K.RouteTo(Town, [near, direct], 1, 0, 0), Is.EqualTo(direct));
    }
}
