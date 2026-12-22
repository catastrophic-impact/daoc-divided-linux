using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>/bots why: every Think gate has a sentence, and the headline picks the reason a player needs first.</summary>
    [TestFixture]
    public class UT_CompanionWhy
    {
        private static CompanionWhy.Facts Idle(string name = "Ailidh") => new(
            Name: name, Alive: true, Mezzed: false, Stunned: false, Silenced: false,
            Gate: "fsm", GateAgeMs: 100, State: "FOLLOW_THE_LEADER",
            CastingSpell: null, CastingAt: null, Attacking: false,
            TargetName: null, TargetMezzed: false, TargetDistance: -1,
            LeaderTargetName: null, LeaderTargetMezzed: false,
            Resting: false, HealthPercent: 100, ManaPercent: 90, EndurancePercent: 80, Weapon: "Lute");

        [Test]
        public void EveryGateInThinkHasASentence()
        {
            DirectoryInfo dir = new(TestContext.CurrentContext.TestDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "GameServer", "bots", "BotBrain.cs")))
                dir = dir.Parent;
            if (dir == null)
                Assert.Ignore("BotBrain.cs source not found beside the test build");
            string brain = File.ReadAllText(Path.Combine(dir.FullName, "GameServer", "bots", "BotBrain.cs"));
            string[] gates = Regex.Matches(brain, "Gate\\(\"([a-z\\-]+)\"\\)").Select(m => m.Groups[1].Value)
                .Where(gate => gate != "fsm").Distinct().ToArray();
            Assert.That(gates, Is.Not.Empty);
            Assert.That(gates.Where(gate => CompanionWhy.GateSentence(gate) == null), Is.Empty,
                "a gate in BotBrain.Think has no /bots why sentence");
        }

        [Test]
        public void DeadAndCrowdControlledComeFirst()
        {
            Assert.That(CompanionWhy.Describe(Idle() with { Alive = false }), Is.EqualTo("Ailidh is dead."));
            Assert.That(CompanionWhy.Headline(Idle() with { Mezzed = true, Attacking = true, TargetName = "cambion" }),
                Does.Contain("mesmerized and can't act"));
            Assert.That(CompanionWhy.Headline(Idle() with { Stunned = true }), Does.Contain("stunned"));
        }

        [Test]
        public void CastingAndFightingSayWhatAndAtWhom()
        {
            Assert.That(CompanionWhy.Headline(Idle() with { CastingSpell = "Cleanse Mind", CastingAt = "Gwarp" }),
                Is.EqualTo("is casting Cleanse Mind on Gwarp"));
            Assert.That(CompanionWhy.Headline(Idle() with { Attacking = true, TargetName = "succubus" }),
                Is.EqualTo("is fighting succubus"));
        }

        [Test]
        public void AFreshGateExplainsTheTurnAndAStaleOneDoesNot()
        {
            Assert.That(CompanionWhy.Headline(Idle() with { Gate = "waiting-for-pull", GateAgeMs = 1_000 }),
                Does.Contain("waiting for the tank to pull"));
            Assert.That(CompanionWhy.Headline(Idle() with { Gate = "waiting-for-pull", GateAgeMs = CompanionWhy.FreshGateMilliseconds + 1 }),
                Does.Not.Contain("waiting for the tank"));
        }

        [Test]
        public void AMezzedTargetIsNamedAsTheReasonForNotAttacking()
        {
            Assert.That(CompanionWhy.Headline(Idle() with { TargetName = "cambion", TargetMezzed = true }),
                Does.Contain("cambion alone: it is mesmerized"));
            Assert.That(CompanionWhy.Headline(Idle() with { LeaderTargetName = "cambion", LeaderTargetMezzed = true }),
                Does.Contain("your target cambion"));
        }

        [Test]
        public void NoTargetPointsAtTheOrderThatSendsIt()
        {
            Assert.That(CompanionWhy.Headline(Idle() with { LeaderTargetName = "plated fiend" }),
                Does.Contain("/bots attack"));
            Assert.That(CompanionWhy.Headline(Idle()), Is.EqualTo("is following you with nothing to do"));
        }

        [Test]
        public void TheLineCarriesHealthPowerEnduranceAndWeapon()
        {
            string line = CompanionWhy.Describe(Idle() with { Weapon = null });
            Assert.That(line, Does.Contain("health 100%").And.Contain("power 90%").And.Contain("endurance 80%").And.Contain("no weapon in hand"));
        }

        // DR-572
        [Test]
        public void AMezzedLeaderIsCuredBeforeEmergencyHeals()
        {
            Assert.That(CompanionCureMez.LeaderComesFirst(true, true, true, true), Is.True);
            Assert.That(CompanionCureMez.LeaderComesFirst(false, true, true, true), Is.False, "not a player's party");
            Assert.That(CompanionCureMez.LeaderComesFirst(true, false, true, true), Is.False, "leader not mezzed");
            Assert.That(CompanionCureMez.LeaderComesFirst(true, true, false, true), Is.False, "out of reach");
            Assert.That(CompanionCureMez.LeaderComesFirst(true, true, true, false), Is.False, "no cure ready");
        }
    }
}
