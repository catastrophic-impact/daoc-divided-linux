using DOL.GS;
using DOL.GS.Commands;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Discord 2026-11-18 (BornToReignGamingYT): DR-291 gem reuse, DR-487 /bank.</summary>
    [TestFixture]
    public class UT_DiscordFixes1118
    {
        [Test]
        public void MerchantGemCanBeCalledAgainAsSoonAsTheCampLeaves() =>
            Assert.That(SummonedMerchantCamp.ReuseMs, Is.EqualTo(SummonedMerchantCamp.DurationMs));

        [TestCase(true, false, null)]
        [TestCase(true, true, "You can't reach your vaults while in combat.")]
        [TestCase(false, false, "You can't reach your vaults while dead.")]
        public void BankOnlyRefusesTheDeadAndThoseInCombat(bool alive, bool inCombat, string expected) =>
            Assert.That(BankCommandHandler.Refusal(alive, inCombat), Is.EqualTo(expected));

        [Test]
        public void ArtifactCreditMissTellsThePlayerWhy()
        {
            Assert.That(ArtifactEncounters.MissedMessage("The weakened criosphinx", "Shades of Mist", "dead"), Does.Contain("while you were dead"));
            Assert.That(ArtifactEncounters.MissedMessage("Danos", "Guard of Valor", "far"), Does.Contain("too far").And.Contain("7000"));
            Assert.That(ArtifactEncounters.MissedMessage("Danos", "Guard of Valor", "offline"), Is.Null);
            Assert.That(ArtifactEncounters.MissedReason(null, null), Is.EqualTo("offline"));
        }

        [TestCase(true, true, false, true)]
        [TestCase(true, true, true, false)]    // the group mate's target is mezzed too
        [TestCase(false, true, false, false)]  // a group mate who is not fighting
        [TestCase(true, false, false, false)]  // a heal target or a dead monster
        public void GroupFightKeepsCompanionsOffTheMezzedAdd(bool fighting, bool enemy, bool controlled, bool expected) =>
            Assert.That(DOL.AI.Brain.BotBrain.UncontrolledFightRule(fighting, enemy, controlled), Is.EqualTo(expected));

        [Test]
        public void LevelFiftyCompanionKillsFillTheMasterLevelBar()
        {
            // one span of level 49->50 experience at rate 1 is one Master Level
            var one = AccountCompanionEndgame.AddMasterExperience(0, 0, 1000, 1000, 1.0);
            Assert.That((one.Level, one.Experience, one.LevelsGained), Is.EqualTo((1, 0L, 1)));
            var half = AccountCompanionEndgame.AddMasterExperience(3, 100, 500, 1000, 1.0);
            Assert.That((half.Level, half.Experience), Is.EqualTo((3, 16100L)));
            var capped = AccountCompanionEndgame.AddMasterExperience(9, 0, 100000, 1000, 1.0);
            Assert.That((capped.Level, capped.Experience), Is.EqualTo((10, 0L)));
        }

        // DR-640: Perfecter ML4 Greatness is +20% concentration (every source), for players and bots alike.
        [Test]
        public void GreatnessAddsTwentyPercentConcentration()
        {
            Assert.That(MasterLevelRules.GreatnessConcentrationPercent, Is.EqualTo(20));
            Assert.That(MasterLevelRules.WithGreatness(500), Is.EqualTo(600));
            Assert.That(MasterLevelRules.CompanionHasPassive(null, "Perfecter", 4), Is.False);
        }

        // DR-641: a companion's kill experience follows the player rule, zone bonus included.
        [Test]
        public void CompanionKillExperienceCountsTheZoneBonusLikeAPlayer()
        {
            // total 1500 = base 1000 + 500 camp/group; xp_rate 10, no RvR, no item bonus
            Assert.That(GameBot.CompanionKillExperience(1500, 1000, 10, 1, 0, 0), Is.EqualTo(500 + 10_000));
            // a 20% zone bonus adds 200 at the level rate (2,000), not times the RvR rate
            Assert.That(GameBot.CompanionKillExperience(1500, 1000, 10, 0.5, 20, 0), Is.EqualTo(500 + 2_000 + 5_000));
            // item XP bonus scales the rated base only
            Assert.That(GameBot.CompanionKillExperience(1000, 1000, 1, 1, 0, 10), Is.EqualTo(1_100));
            // realm points: rate 2, 10% zone bonus (paid at the rate again, as GamePlayer does), 5% item bonus
            Assert.That(GameBot.CompanionRealmPointAmount(100, 2, 10, 5), Is.EqualTo(210 + 40));
            Assert.That(GameBot.CompanionRealmPointAmount(100, 2, 0, 0), Is.EqualTo(200));
        }

        // DR-512: the Master Level bar a companion fills is shown on /companion list.
        [Test]
        public void CompanionListShowsTheMasterLevelBar()
        {
            Assert.That(AccountCompanionEndgame.MasterLevelNote(49, 0, 0), Is.Empty);
            Assert.That(AccountCompanionEndgame.MasterLevelNote(50, 2, 12000), Is.EqualTo(", Master Level 2 (12,000/32,000 MLXP, 37.5% to 3)"));
            Assert.That(AccountCompanionEndgame.MasterLevelNote(50, 0, 70), Is.EqualTo(", Master Level 0 (70/32,000 MLXP, 0.219% to 1)"));
            Assert.That(AccountCompanionEndgame.MasterLevelNote(50, 10, 0), Is.EqualTo(", Master Level 10"));
        }

        [Test]
        public void CompanionChampionExperienceComesFromRealmPointsOnlyForChampions()
        {
            Assert.That(AccountCompanionEndgame.AddChampionExperience(false, 0, 0, 100000, 1.0).Experience, Is.EqualTo(0));
            var p = AccountCompanionEndgame.AddChampionExperience(true, 0, 0, 60000, 1.0);
            Assert.That((p.Level, p.Experience, p.LevelsGained), Is.EqualTo((2, 60000L, 2)));
        }

        [TestCase(true, true, true, true)]
        [TestCase(false, true, true, false)]
        [TestCase(true, true, false, false)]
        public void CompanionEarnsArtifactCreditWhenAliveAndNear(bool alive, bool inWorld, bool near, bool expected) =>
            Assert.That(ArtifactEncounters.CompanionEarns(alive, inWorld, near), Is.EqualTo(expected));

        [TestCase(eCraftingSkill.ArmorCrafting, true, true)]   // armor crafter with spellcraft as a secondary trade
        [TestCase(eCraftingSkill.WeaponCrafting, true, true)]
        [TestCase(eCraftingSkill.NoCrafting, true, false)]     // dropped (not crafted) gear
        [TestCase(eCraftingSkill.Tailoring, false, false)]     // no spellcraft or alchemy
        public void SpellcraftButtonLightsForAnySpellcrafter(eCraftingSkill itemSkill, bool knows, bool expected) =>
            Assert.That(DOL.GS.PacketHandler.PacketLib1124.CraftButtonEnabled(itemSkill, knows), Is.EqualTo(expected));

        [TestCase(1, 2, false, true)]   // the next Master Level, as before
        [TestCase(2, 6, false, true)]   // live 1.76: an ML2 player may hold an ML6 step
        [TestCase(5, 5, false, false)]  // a level already reached
        [TestCase(2, 6, true, false)]   // the step is already done
        public void TrialStepsCountForAnyMasterLevelNotYetReached(int ml, int stepMl, bool finished, bool expected) =>
            Assert.That(MasterLevelRules.CanEarnStep(ml, stepMl, finished), Is.EqualTo(expected));

        [TestCase(true, false, true)]
        [TestCase(false, true, true)]   // Ring of Unyielding Will, Crocodile Tear Ring: in water, not flagged
        [TestCase(false, false, false)]
        public void SeaFloorFightsLendBreath(bool flagged, bool belowWater, bool expected) =>
            Assert.That(SeaFloorBreath.FightIsUnderwater(flagged, belowWater), Is.EqualTo(expected));

        [TestCase(2, false)]
        [TestCase(1, true)]    // Oxomis or Arxem down: either chief gives credit (DR-375)
        [TestCase(0, true)]
        public void GreaterGoodIsWonByEitherChief(int standing, bool won) =>
            Assert.That(DOL.GS.Trials.Ml1.ChiefFallen(standing), Is.EqualTo(won));

        [TestCase(0, 29_999, true)]
        [TestCase(0, 30_000, false)]   // not seen for the window: forgotten, so bots stop taking the lock (DR-274)
        public void BlastTrackerForgetsBossesOutOfTheFight(long seen, long now, bool kept) =>
            Assert.That(EpicEncounterTactics.KeepBlastEntry(seen, now), Is.EqualTo(kept));

        [TestCase(5_000, 5_000, false)]
        [TestCase(5_001, 5_000, true)]  // every melee order expired: no lock on the follow path (DR-275)
        public void MeleeStationOrdersAllExpire(long now, long latestUntil, bool expired) =>
            Assert.That(EncounterMeleeStations.AllExpired(now, latestUntil), Is.EqualTo(expired));

        [TestCase(163054803, 163054800)]   // a milegate's third piece belongs with gate doors 163054801/02 (DR-472)
        [TestCase(163000401, 163000400)]
        public void DoorPiecesShareTheirFixture(int doorId, int fixtureBase) =>
            Assert.That(DOL.GS.PacketHandler.Client.v168.DoorRequestHandler.FixtureBase(doorId), Is.EqualTo(fixtureBase));
    }
}
