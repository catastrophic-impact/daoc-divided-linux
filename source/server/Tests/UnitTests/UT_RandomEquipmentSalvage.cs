using System.Net.Sockets;
using System.Runtime.CompilerServices;
using DOL.Database;
using NUnit.Framework;
using Props = DOL.GS.ServerProperties.Properties;

namespace DOL.GS.Tests
{
    [TestFixture, NonParallelizable]
    public class UT_RandomEquipmentSalvage
    {
        private sealed class Crafter : GamePlayer
        {
            private Crafter() : base(null, null) { }
            public GameClient Connection;
            public int Skill;
            public override GameClient Client => Connection;
            public override eRealm Realm { get; set; }
            public override int GetCraftingSkillValue(eCraftingSkill skill) => Skill;
        }

        private DOL.UnitTests.EpicTestServerScope _server;

        [OneTimeSetUp]
        public void InitializeServer() => _server = new DOL.UnitTests.EpicTestServerScope();

        [OneTimeTearDown]
        public void RestoreServer() => _server.Dispose();

        private Crafter _player;
        private double _multiplier;
        private bool _preview;

        [SetUp]
        public void SetUp()
        {
            _multiplier = Props.SALVAGE_YIELD_MULTIPLIER;
            _preview = Props.USE_NEW_SALVAGE;
            Props.SALVAGE_YIELD_MULTIPLIER = 0.5;
            _player = (Crafter)RuntimeHelpers.GetUninitializedObject(typeof(Crafter));
            _player.Connection = new GameClient((Socket)null) { Account = new DbAccount { PrivLevel = 1 } };
            _player.Realm = eRealm.Albion;
            _player.Skill = 1100;
        }

        [TearDown]
        public void TearDown()
        {
            Props.SALVAGE_YIELD_MULTIPLIER = _multiplier;
            Props.USE_NEW_SALVAGE = _preview;
        }

        private static GameInventoryItem Drop(eObjectType type, int slot, bool random = true, long price = 1000)
        {
            return new GameInventoryItem(new DbItemTemplate
            {
                Id_nb = "salvage_test", Level = 50, Object_Type = (int)type, Item_Type = slot,
                Description = random ? "Atlas ROG | Armsman" : "", Price = price
            });
        }

        [TestCase(false, 0.5, 7, 2)]
        [TestCase(true, 0.5, 7, 2)]
        [TestCase(false, 1.0, 15, 5)]
        [TestCase(true, 0.0, 0, 0)]
        public void RandomEquipmentUsesTheSameSizeAndMultiplierAsOrdinaryDrops(bool preview, double multiplier, int twoHanded, int hands)
        {
            Props.USE_NEW_SALVAGE = preview;
            Props.SALVAGE_YIELD_MULTIPLIER = multiplier;
            foreach (bool random in new[] { true, false })
            {
                DbSalvageYield weapon = Salvage.GetCalculatedYield(_player, Drop(eObjectType.TwoHandedWeapon, Slot.TWOHAND, random));
                DbSalvageYield gloves = Salvage.GetCalculatedYield(_player, Drop(eObjectType.Plate, Slot.HANDS, random));
                Assert.That(weapon.MaterialId_nb, Is.EqualTo("arcanium_metal_bars"));
                Assert.That(gloves.MaterialId_nb, Is.EqualTo(weapon.MaterialId_nb));
                Assert.That(weapon.Count, Is.EqualTo(twoHanded));
                Assert.That(gloves.Count, Is.EqualTo(hands));
            }
        }

        [Test]
        public void SkillPenaltyAppliesOnceAfterTheMultiplierAndRespectsTheRealm()
        {
            _player.Realm = eRealm.Hibernia;
            _player.Skill = 796; // 80% of the level-50 weapon's 995 craft level
            DbSalvageYield result = Salvage.GetCalculatedYield(_player, Drop(eObjectType.LargeWeapons, Slot.TWOHAND));
            Assert.That(result.MaterialId_nb, Is.EqualTo("arcanite_metal_bars"));
            Assert.That(result.Count, Is.EqualTo(5)); // floor(15 * 0.5) = 7, then floor(7 * 0.8) = 5
        }

        [TestCase(0, true)]
        [TestCase(123, false)]
        [TestCase(-1, false)]
        public void PreviewRespectsExplicitRecipesAndDisabledItems(int recipe, bool calculated)
        {
            var item = Drop(eObjectType.TwoHandedWeapon, Slot.TWOHAND);
            item.SalvageYieldID = recipe;
            Assert.That(Salvage.UsesCalculatedAtlasYield(item), Is.EqualTo(calculated));
            Assert.That(Salvage.UsesCalculatedAtlasYield(Drop(eObjectType.Plate, Slot.HANDS, false)), Is.False);
        }

        [Test]
        public void ZeroPriceEquipmentCannotGenerateMaterials()
        {
            var item = Drop(eObjectType.TwoHandedWeapon, Slot.TWOHAND, price: 0);
            Assert.That(Salvage.GetCalculatedYield(_player, item).Count, Is.Zero);
        }

        [Test]
        public void RandomJewelryKeepsItsFixedReturn()
        {
            var ring = Drop(eObjectType.Magical, Slot.LEFTRING);
            DbSalvageYield result = Salvage.GetCalculatedYield(_player, ring);
            Assert.That(result.MaterialId_nb, Is.EqualTo("Black_Sapphire"));
            Assert.That(result.Count, Is.EqualTo(2));
            Assert.That(ring.Object_Type, Is.EqualTo((int)eObjectType.Magical));
        }
    }
}
