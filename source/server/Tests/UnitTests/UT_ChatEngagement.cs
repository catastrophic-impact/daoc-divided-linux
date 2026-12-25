using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Engagement = DOL.GS.AutonomousChatEngagement;
using Ex = DOL.GS.AutonomousChatExchange;
using Field = DOL.GS.AutonomousChatFieldTalk;
using Regulars = DOL.GS.AutonomousChatRegulars;

namespace DOL.GS.Tests;

/// <summary>
/// 1.1.3, the realism gaps of the owner's evening (RC3 on the owner's PC: 5 bot lines named the player in 2.5 hours; no topic
/// ever came back; 301 bots spoke in /faction and the top ten carried a quarter of it). Bots that take notice of the player
/// (paced), follow-ups to what the channel really carried, and a stable cast of regulars with running bits. The last test plays
/// an evening on a simulated clock the old way and the new, writes both transcripts for source/tools/chat_audit.py and prints
/// the measurements. These are tests: nothing here was seen on the owner's PC yet.
/// </summary>
[TestFixture]
public class UT_ChatEngagement
{
    // ---- 1. pacing ------------------------------------------------------------------------------------------------------------

    [Test]
    public void ASoloPlayerHearsAFewUnpromptedLinesAnHourAndMoreWhenGrouped()
    {
        Assert.That(Engagement.Allowance(false), Is.EqualTo((Engagement.SoloPerHour, Engagement.SoloGapMs)));
        Assert.That(Engagement.Allowance(true).PerHour, Is.GreaterThan(Engagement.SoloPerHour));
        var pacer = new Engagement.Pacer();
        int solo = 0, grouped = 0;
        for (long now = 0; now < 60 * 60_000; now += 10_000)
        {
            if (pacer.TryTake("Questor", now, false))
                solo++;
            if (pacer.TryTake("Grouper", now, true))
                grouped++;
        }
        Assert.That(solo, Is.EqualTo(Engagement.SoloPerHour));
        Assert.That(grouped, Is.EqualTo(Engagement.WarmPerHour));
        // A death seen in front of a bot still gets its line in a full hour, a minute after the last one.
        Assert.That(pacer.TryTake("Questor", 59 * 60_000, false), Is.False);
        Assert.That(pacer.TryTake("Questor", 59 * 60_000, false, witnessed: true), Is.True);
        Assert.That(pacer.TryTake("Questor", 59 * 60_000 + 30_000, false, witnessed: true), Is.False);
    }

    [Test]
    public void LinesFromOtherPathsCountAgainstTheAllowance()
    {
        var pacer = new Engagement.Pacer();
        pacer.Note("Questor", 0);
        Assert.That(pacer.TryTake("Questor", 60_000, false), Is.False, "five minutes apart at the least");
        Assert.That(pacer.TryTake("Questor", Engagement.SoloGapMs, false), Is.True);
        Assert.That(pacer.LastHour("Questor", Engagement.SoloGapMs), Is.EqualTo(2));
        Assert.That(pacer.LastHour("Questor", 2 * 60 * 60_000), Is.Zero, "an hour later it's forgotten");
    }

    // ---- 2. the words ---------------------------------------------------------------------------------------------------------

    [Test]
    public void EveryEngagementLineNamesWhatReallyHappened()
    {
        var random = new Random(4);
        for (int i = 0; i < 50; i++)
        {
            Assert.That(Engagement.GearLine("Ghostly Cloak", random), Does.Contain("Ghostly Cloak"));
            Assert.That(Engagement.RezOffer(random), Does.Contain("rez"));
        }
    }

    [Test]
    public void OnlyNotableGearDrawsARemark()
    {
        Assert.That(Engagement.NotableGear(100, 30, 30, true), Is.True, "100% quality");
        Assert.That(Engagement.NotableGear(90, 35, 30, true), Is.True, "above the player's level");
        Assert.That(Engagement.NotableGear(90, 28, 30, true), Is.False);
        Assert.That(Engagement.NotableGear(100, 30, 30, false), Is.False);
    }

    [TestCase(BotGroupInvite.Duty.RealmRaid, "Krondon", "Krondon")]
    [TestCase(BotGroupInvite.Duty.Siege, null, "keep")]
    [TestCase(BotGroupInvite.Duty.StableRoute, null, "horse")]
    [TestCase(BotGroupInvite.Duty.Relic, null, "relic")]
    public void ABotTurningAnInviteDownSaysWhyLikeAPlayer(BotGroupInvite.Duty duty, string zone, string mentions)
    {
        var random = new Random(2);
        for (int i = 0; i < 20; i++)
        {
            string reply = Engagement.DeclineReply(duty, false, zone, random);
            if (duty == BotGroupInvite.Duty.RealmRaid)
                Assert.That(reply, Does.Contain(mentions), reply);
            else
                Assert.That(reply, Does.Contain(mentions).Or.Contain("riding").Or.Contain("siege"), reply);
        }
        Assert.That(Engagement.DeclineReply(BotGroupInvite.Duty.None, true, null, random), Does.Contain("grp").Or.Contain("grouped"));
        Assert.That(Engagement.DeclineReply(BotGroupInvite.Duty.Helper, false, null, random), Is.Null, "a companion helper isn't ours to voice");
    }

    [TestCase("ty for the inv, where are you all?", 2, false, false)]
    [TestCase("ty for the inv, where are you all?", 4, false, true)]
    [TestCase("who is main assist?", 2, false, false)]
    [TestCase("who is main assist?", 5, false, true)]
    [TestCase("hi all", 2, false, false)]
    [TestCase("back", 2, false, false)]
    [TestCase("back", 2, true, true)]
    [TestCase("brb, door", 2, false, true)]
    [TestCase("nice pull", 2, false, true)]
    [TestCase("all good here", 2, false, true)]
    public void AGroupLineFitsTheGroupsRealSize(string text, int size, bool away, bool fits) =>
        Assert.That(Engagement.FitsGroup(text, size, away), Is.EqualTo(fits), text);

    [Test]
    public void BackComesOnlyAfterABrb()
    {
        Engagement.NoteGroupLine(4242, "nice pull", 0);
        Assert.That(Engagement.WasAway(4242, 1_000, false), Is.False);
        Engagement.NoteGroupLine(4242, "brb, door", 1_000);
        Assert.That(Engagement.WasAway(4242, 60_000, false), Is.True);
        Engagement.NoteGroupLine(4242, "back", 70_000);
        Assert.That(Engagement.WasAway(4242, 80_000, false), Is.False, "back once");
        Assert.That(Engagement.WasAway(4242, 80_000, true), Is.True, "after a death");
    }

    [Test]
    public void AnInvitedBotThatWalkedOverSaysHereNotBack()
    {
        var random = new Random(1);
        for (int i = 0; i < 20; i++)
            Assert.That(GameBot.GamebotReturnLine("arrive_walk", random, null, null), Is.Not.EqualTo("back"));
    }

    // ---- 4. regulars ----------------------------------------------------------------------------------------------------------

    [Test]
    public void AnEveningKeepsOneCast()
    {
        HashSet<long> At(long now) => Enumerable.Range(1, 600).Select(i => (long)i)
            .Where(id => Regulars.IsRegular(id, now, 600)).ToHashSet();
        HashSet<long> eight = At(10 * 60_000), eleven = At(3 * 60 * 60_000 + 10 * 60_000);
        Assert.That(eight.SetEquals(eleven), Is.True, "the same cast three hours later");
        Assert.That(eight.Count, Is.InRange(3, 14), "about seven at 600 bots");
        Assert.That(At(Regulars.RotationMs + 60_000).SetEquals(eight), Is.False, "another cast another evening");
    }

    [Test]
    public void ARegularHasAPartAndARunningBitOfItsOwn()
    {
        var parts = new HashSet<Regulars.Archetype>();
        for (long id = 1; id < 400; id++)
        {
            Regulars.Archetype part = Regulars.ArchetypeOf(id, true);
            parts.Add(part);
            string first = Regulars.BitOf(id, part, "Order of the Chalice", 0), second = Regulars.BitOf(id, part, "Order of the Chalice", 1);
            Assert.That(first, Is.Not.Null.And.Not.Empty);
            Assert.That(first, Is.Not.EqualTo(second), "two bits to come back to");
            Assert.That(Regulars.BitOf(id, part, "Order of the Chalice", 2), Is.EqualTo(first), "the same two, in turn");
            Assert.That(Ex.IsShort(first), Is.False);
            Assert.That(Regulars.BitRestMs(id), Is.InRange(35 * 60_000, 65 * 60_000));
        }
        Assert.That(parts, Is.EquivalentTo(Enum.GetValues<Regulars.Archetype>()));
        Assert.That(Regulars.BitOf(5, Regulars.Archetype.Recruiter, null, 0), Is.Null, "a recruiter names its real guild or says nothing");
    }

    [Test]
    public void TheQuietManyTellFewerOfTheirDeaths()
    {
        var random = new Random(9);
        Assert.That(Enumerable.Range(0, 100).All(_ => Regulars.TellsOwnStory(true, random)), Is.True);
        int told = Enumerable.Range(0, 2_000).Count(_ => Regulars.TellsOwnStory(false, random));
        Assert.That(told / 2_000.0, Is.InRange(Regulars.OthersTellStory - 0.05, Regulars.OthersTellStory + 0.05));
    }

    // ---- 5. the simulated evening ---------------------------------------------------------------------------------------------

    private static readonly Field.WorldView Frontier = new(["Caer Benowyc", "Caer Berkstead"], [], ["Caer Renaris"], ["Midgard"], 0, 1, "Forest Sauvage");

    private static readonly string[] Albion =
        ["Armsman", "Paladin", "Mercenary", "Reaver", "Cleric", "Friar", "Minstrel", "Scout", "Infiltrator", "Sorcerer", "Wizard", "Theurgist", "Cabalist", "Necromancer"];

    private static readonly string[] Zones = ["Camelot Hills", "Salisbury Plains", "Lyonesse", "Dartmoor", "Avalon Marsh", "Cornwall", "Forest Sauvage"];

    private static readonly string[] Monsters = ["large skeleton", "bwgan horde", "cornish hen", "moor boogey", "dartmoor wolf", "brigand"];

    private sealed class SimBot
    {
        public long Id;
        public string Name, Class, Zone, Monster;
        public int Level;
        public long RestUntil;
        public bool Grouped, AtCamp;

        public Field.Facts Facts => new(Id, eRealm.Albion, Class, Level, Zone, AutonomousBotVoices.DungeonFor(eRealm.Albion, Level, new Random((int)Id)),
            false, false, false, Grouped, Grouped ? 4 : 1, false, false, false, AtCamp, Monster, null, 0, false, null, 3, 20, Field.Fills(Class, "healer"), Frontier);
    }

}
