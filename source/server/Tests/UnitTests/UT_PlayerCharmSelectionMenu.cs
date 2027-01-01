using System;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using DOL.Database;
using DOL.GS;
using DOL.GS.PlayerClass;
using DOL.GS.Spells;
using NUnit.Framework;

namespace DOL.UnitTests
{
    [TestFixture]
    public class UT_PlayerCharmSelectionMenu
    {
        private sealed class TestRegion : Region
        {
            private TestRegion() : base(default) { }
            public bool Capital;
            public override bool IsCapitalCity => Capital;
        }
        private sealed class Player : GamePlayer
        {
            private Player() : base(null, null) { }
            public byte TestLevel;
            public ushort RegionId;
            public override ICharacterClass CharacterClass => new ClassSorcerer();
            public override byte Level => TestLevel;
            public override bool IsAlive => true;
            public override ushort CurrentRegionID { get => RegionId; set => RegionId = value; }
        }

        [Test]
        public void NamesCannotInjectMenuLinks()
        {
            var choices = new[] { new DbMob { Name = "strange [Next]\nname", Level = 30 } };
            string page = PlayerCharmSelectionMenu.BuildSavedPage(choices, 0, false);
            Assert.That(Regex.Matches(page, @"\[([^\]]+)\]"), Has.Count.EqualTo(3));
            Assert.That(page, Does.Contain("[1: strange (Next) name, level 30 (Melee)]"));
        }

        [TestCase(131000, 30, 1, false, true)]
        [TestCase(954, 30, 1, false, false)]
        [TestCase(131000, 29, 1, false, false)]
        [TestCase(131000, 30, 2, false, false)]
        [TestCase(131000, 30, 1, true, false)]
        public void SelectionIsSingleUseAndBoundToSpellLevelAndRegion(int spellId, int savedLevel,
            int savedRegion, bool expired, bool expected)
        {
            Player player = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
            player.TestLevel = 30;
            player.RegionId = 1;
            player.ObjectState = GameObject.eObjectState.Active;
            player.CurrentRegion = (TestRegion)RuntimeHelpers.GetUninitializedObject(typeof(TestRegion));
            typeof(GameLiving).GetField("<TempProperties>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(player, new PropertyCollection());
            DbMob mob = new() { Name = "chosen creature", Level = 30 };
            Type choiceType = typeof(PlayerCharmSelectionMenu).GetNestedType("Choice", BindingFlags.NonPublic);
            object choice = Activator.CreateInstance(choiceType, spellId, savedLevel, (ushort)savedRegion,
                GameLoop.GameLoopTime + (expired ? -1L : 30_000L), mob);
            player.TempProperties.SetProperty("OfflineDAoC.PlayerCharmChoice", choice);
            var spell = new Spell(new DbSpell { SpellID = spellId, Type = "Charm", Target = "Enemy" }, 20);
            Assert.That(PlayerCharmSelectionMenu.TakeChoice(player, spell), expected ? Is.SameAs(mob) : Is.Null);
            Assert.That(PlayerCharmSelectionMenu.TakeChoice(player, spell), Is.Null);
        }

        [TestCase(50, 51, 52)]
        [TestCase(50, 50, 51)]
        [TestCase(50, 70, 61)]
        [TestCase(30, 33, 33)]
        public void MinstrelCaptureCap(int level, int instruments, int expected) =>
            Assert.That(CharmPets.LevelCap(level, instruments), Is.EqualTo(expected));

        [TestCase(true, false, false, 0, 300)]
        [TestCase(true, true, false, 0, 300)]
        [TestCase(false, false, true, 100, 300)]
        [TestCase(false, false, false, 49, 300)]
        [TestCase(false, false, false, 50, 30)]
        [TestCase(false, true, true, 10, 30)]
        public void MinstrelSummonCooldown(bool died, bool changedArea, bool inCombat, int health, int expected) =>
            Assert.That(CharmPets.CooldownSeconds(died, changedArea, inCombat, health), Is.EqualTo(expected));

        [Test]
        public void MinstrelListHoldsTwentyDistinctPets()
        {
            DbMinstrelPet[] full = Enumerable.Range(0, 20).Select(i => new DbMinstrelPet { Name = "mob " + i, Level = 30 }).ToArray();
            Assert.That(CharmPets.WhyNotSaved(full.Take(19).ToArray(), "id", "new", 30), Is.Null);
            Assert.That(CharmPets.WhyNotSaved(full, "id", "new", 30), Does.Contain("full"));
            Assert.That(CharmPets.WhyNotSaved(full, "id", "MOB 3", 30), Does.Contain("already"));
            Assert.That(CharmPets.WhyNotSaved(full.Take(5).ToArray(), "id", "mob 3", 31), Is.Null);
            Assert.That(CharmPets.WhyNotSaved(Array.Empty<DbMinstrelPet>(), null, "new", 30), Does.Contain("cannot"));
        }

        [Test]
        public void SavedPetPageOffersSummonAndDelete()
        {
            DbMob[] pets = Enumerable.Range(0, 20).Select(i => new DbMob { Name = "mob " + i, Level = 40 }).ToArray();
            string page = PlayerCharmSelectionMenu.BuildSavedPage(pets, 0, false);
            Assert.That(page, Does.Contain("[" + PlayerCharmSelectionMenu.SavedLabel(0, pets[0]) + "]"));
            Assert.That(page, Does.Contain("level 40").And.Contain("[Delete a pet]").And.Contain("[Next]"));
            Assert.That(PlayerCharmSelectionMenu.BuildSavedPage(pets, 1, true), Does.Contain("DELETE").And.Contain("[Back]"));
        }

        [TestCase(50, 75492, 50, 52)]
        [TestCase(49, 75492, 50, 49)]
        [TestCase(50, 3555, 50, 50)]
        [TestCase(30, 954, 40, 30)]
        public void RankCaptureCap(int level, int spellId, int value, int expected) =>
            Assert.That(CharmPets.RankCap(level, spellId, value), Is.EqualTo(expected));

        [TestCase(eCharacterClass.Minstrel, true, true)]
        [TestCase(eCharacterClass.Sorcerer, true, true)]
        [TestCase(eCharacterClass.Mentalist, true, true)]
        [TestCase(eCharacterClass.Hunter, true, false)]
        [TestCase(eCharacterClass.Cleric, false, false)]
        public void WhoCollectsAndWhoCharmsUntyped(eCharacterClass characterClass, bool collects, bool untyped)
        {
            Assert.That(CharmPets.Collects(characterClass), Is.EqualTo(collects));
            Assert.That(CharmPets.CharmsUntyped(characterClass), Is.EqualTo(untyped));
        }

        [TestCase(0, false)] // untyped
        [TestCase(1, true)]  // animal
        [TestCase(4, true)]  // insect
        [TestCase(8, true)]  // reptile
        [TestCase(6, false)] // humanoid
        public void HuntersCaptureBeastsOnly(int bodyType, bool expected)
        {
            ushort type = bodyType switch
            {
                1 => (ushort)NpcTemplateMgr.eBodyType.Animal, 4 => (ushort)NpcTemplateMgr.eBodyType.Insect,
                8 => (ushort)NpcTemplateMgr.eBodyType.Reptile, 6 => (ushort)NpcTemplateMgr.eBodyType.Humanoid, _ => 0
            };
            Assert.That(CharmPets.HunterCharms(type), Is.EqualTo(expected));
        }

        [Test]
        public void PlayerOnlyApiCannotAcceptGameBotsAndRefusalNamesTheRealReason()
        {
            Assert.That(typeof(GamePlayer).IsAssignableFrom(typeof(GameBot)), Is.False);
            Assert.That(PlayerCharmSelectionMenu.RefusalReason(true), Does.Contain("Release your existing pet"));
            Assert.That(PlayerCharmSelectionMenu.RefusalReason(false), Does.Contain("capital city").And.Not.Contain("Release"));
        }
    }
}
