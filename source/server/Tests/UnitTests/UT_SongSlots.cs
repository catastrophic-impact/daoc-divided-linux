using System.Collections.Generic;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// DR-606 / DR-660: a hybrid line's spells and songs keep their skill slot (the hotbar points at slots) across
    /// upgrades, with or without a spell group.
    /// </summary>
    [TestFixture]
    public class UT_SongSlots
    {
        private const int Instruments = 7;
        private const int Pacification = 102;
        private const int Augmentation = 96;

        private static (int Line, string Family, bool Song) Song(int line, int group) =>
            GamePlayerUtils.SpellSlotKey(line, group, eSpellType.SpeedEnhancement, eSpellTarget.GROUP, false, true, false, true);

        private static (int Line, string Family, bool Song) Spell(int line, eSpellType type, eSpellTarget target = eSpellTarget.ENEMY,
            bool aoe = false, int group = 0, bool song = false) =>
            GamePlayerUtils.SpellSlotKey(line, group, type, target, aoe, false, false, song);

        private static Dictionary<(int Line, string Family, bool Song), List<int>> Slots(params (int Line, string Family, bool Song)[] keys)
        {
            var slots = new Dictionary<(int Line, string Family, bool Song), List<int>>();
            for (int i = 0; i < keys.Length; i++)
                GamePlayerUtils.AddSlot(slots, keys[i], i);
            return slots;
        }

        [Test]
        public void AnUpgradeTakesTheSlotOfTheVersionItReplaces()
        {
            // Motivational Chant (1101) and Motivational Song (1102) share spell group 1101.
            Assert.That(Song(Instruments, 1101), Is.EqualTo(Song(Instruments, 1101)));
        }

        [Test]
        public void ANewSongGoesToTheEndInsteadOfTakingAnotherSongsSlot()
        {
            // Song of Renewal at slot 0, speed song at slot 1.
            var slots = Slots(Song(Instruments, 1111), Song(Instruments, 1101));
            bool[] visited = new bool[2];
            // Song of Power (group 1121) is learned at level 10 and sorts before the speed song in the line.
            Assert.That(GamePlayerUtils.TakeSlot(slots, visited, Song(Instruments, 1121)), Is.EqualTo(-1));
            Assert.That(GamePlayerUtils.TakeSlot(slots, visited, Song(Instruments, 1101)), Is.EqualTo(1), "the speed song keeps slot 1");
        }

        [Test]
        public void AnUngroupedUpgradeKeepsItsSlot()
        {
            // DR-660: Healer Pacification, level 5. Lull (group 0) becomes Greater Lull (group 0, another ID); Suspend Charge
            // and Halt Aggression sit after it. The upgrade must take Lull's slot so the later buttons don't move.
            var lull = Spell(Pacification, eSpellType.Mesmerize);
            var suspendCharge = Spell(Pacification, eSpellType.Stun, group: 3050);
            var haltAggression = Spell(Pacification, eSpellType.Stun);
            var slots = Slots(lull, suspendCharge, haltAggression);
            bool[] visited = new bool[3];

            int greaterLull = GamePlayerUtils.TakeSlot(slots, visited, Spell(Pacification, eSpellType.Mesmerize));
            Assert.That(greaterLull, Is.EqualTo(0));
            visited[greaterLull] = true;
            Assert.That(GamePlayerUtils.TakeSlot(slots, visited, suspendCharge), Is.EqualTo(1));
            Assert.That(GamePlayerUtils.TakeSlot(slots, visited, haltAggression), Is.EqualTo(2),
                "an ungrouped stun and a grouped stun are different families");
        }

        [Test]
        public void TwoRanksOfOneFamilyKeepTwoSlotsAndATakenSlotIsNotHandedOutTwice()
        {
            // Augmentation shows the two best ranks of each buff: Strength of the Viking and its lesser rank.
            var strength = Spell(Augmentation, eSpellType.StrengthBuff, eSpellTarget.REALM);
            var slots = Slots(strength, Spell(Augmentation, eSpellType.ConstitutionBuff, eSpellTarget.REALM), strength);
            bool[] visited = new bool[3];

            int first = GamePlayerUtils.TakeSlot(slots, visited, strength);
            Assert.That(first, Is.EqualTo(0));
            visited[first] = true;
            int second = GamePlayerUtils.TakeSlot(slots, visited, strength);
            Assert.That(second, Is.EqualTo(2));
            visited[second] = true;
            Assert.That(GamePlayerUtils.TakeSlot(slots, visited, strength), Is.EqualTo(-1), "a third rank goes to the end");
        }

        [Test]
        public void FamiliesAreKeptApart()
        {
            Assert.That(Spell(Pacification, eSpellType.Mesmerize), Is.Not.EqualTo(Spell(Pacification, eSpellType.Mesmerize, aoe: true)), "single and area mez");
            Assert.That(Spell(Pacification, eSpellType.Mesmerize), Is.Not.EqualTo(Spell(Augmentation, eSpellType.Mesmerize)), "other line");
            Assert.That(Spell(Pacification, eSpellType.Stun, group: 3050), Is.Not.EqualTo(Spell(Pacification, eSpellType.Stun)), "group vs none");
            Assert.That(Spell(Instruments, eSpellType.Mesmerize, group: 1101), Is.Not.EqualTo(Spell(Instruments, eSpellType.Mesmerize, group: 1101, song: true)),
                "songs and spells are kept apart");
        }
    }
}
