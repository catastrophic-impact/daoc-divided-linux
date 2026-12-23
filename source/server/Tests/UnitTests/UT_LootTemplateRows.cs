using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using DOL.Database;
using DOL.GS;
using DOL.GS.ServerRules;
using NUnit.Framework;

namespace DOL.UnitTests
{
    // Owner 2026-10-31 audit: a mob with two MobXLootTemplate rows used to re-read its own loot table per row and carry
    // the list over, so its 100% items dropped twice and every other item was rolled three times, while the second
    // row's own table was never read. Each row now reads its own LootTemplateName once.
    [TestFixture, NonParallelizable]
    public class UT_LootTemplateRows
    {
        private sealed class Mob : GameNPC
        {
            public override byte Level { get; set; }
            public override ushort CurrentRegionID { get; set; }
            public override int X => 0;
            public override int Y => 0;
            public override int Z => 0;
        }

        private sealed class TestServer : GameServer
        {
            protected override IServerRules ServerRulesImpl => new NormalServerRules();
            protected override IObjectDatabase DataBaseImpl => Db;
        }

        // The generator only reads: Select* returns empty lists, FindObjectByKey<DbItemTemplate> returns Items[key].
        public class ReadOnlyDb : DispatchProxy
        {
            protected override object Invoke(MethodInfo method, object[] args)
            {
                if (method.Name == "FindObjectByKey" && method.ReturnType == typeof(DbItemTemplate))
                    return Items.TryGetValue(Convert.ToString(args[0]) ?? string.Empty, out DbItemTemplate item) ? item : null;
                if (!method.Name.StartsWith("Select") && !method.Name.StartsWith("Find"))
                    throw new InvalidOperationException("loot test attempted a database write: " + method.Name);
                Type result = method.ReturnType;
                if (result.IsGenericType && typeof(IEnumerable).IsAssignableFrom(result))
                    return Activator.CreateInstance(typeof(List<>).MakeGenericType(result.GetGenericArguments()[0]));
                return null;
            }
        }

        private static readonly IObjectDatabase Db = DispatchProxy.Create<IObjectDatabase, ReadOnlyDb>();
        private static readonly Dictionary<string, DbItemTemplate> Items = new(StringComparer.OrdinalIgnoreCase);

        // Gives the test access to the generator's loaded tables.
        private sealed class Generator : LootGeneratorTemplate
        {
            public static void Use(Dictionary<string, Dictionary<string, DbLootTemplate>> loot, Dictionary<string, List<DbMobXLootTemplate>> mobx)
            {
                m_lootTemplates = loot;
                m_mobXLootTemplates = mobx;
            }
        }

        private GameServer _previous;

        [SetUp]
        public void SetUp()
        {
            _previous = GameServer.Instance;
            GameServer.LoadTestDouble((TestServer)RuntimeHelpers.GetUninitializedObject(typeof(TestServer)));
            Items.Clear();
        }

        [TearDown]
        public void TearDown()
        {
            Generator.Use(null, null);
            GameServer.LoadTestDouble(_previous);
        }

        private static T Inert<T>() where T : GameNPC
        {
            T npc = (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
            typeof(GameLiving).GetField("<TempProperties>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(npc, new PropertyCollection());
            typeof(GameNPC).GetField("m_brains", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(npc, new ArrayList());
            return npc;
        }

        private static DbLootTemplate Row(string table, string item, int chance)
        {
            Items[item] = new DbItemTemplate { Id_nb = item, Name = item, Realm = 0 };
            return new DbLootTemplate { TemplateName = table, ItemTemplateID = item, Chance = chance, Count = 1 };
        }

        private static (int Fixed, int Random) Counts(LootList loot)
        {
            var f = (IList)typeof(LootList).GetField("m_fixedItemDrops", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(loot);
            var r = (IList)typeof(LootList).GetField("m_randomItemDrops", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(loot);
            return (f.Count, r.Count);
        }

        private static LootList Kill(string mobName, Dictionary<string, Dictionary<string, DbLootTemplate>> loot,
            List<DbMobXLootTemplate> rows, ushort region = 0)
        {
            Generator.Use(loot, new Dictionary<string, List<DbMobXLootTemplate>> { [mobName.ToLower()] = rows });
            var generator = (LootGeneratorTemplate)RuntimeHelpers.GetUninitializedObject(typeof(LootGeneratorTemplate));
            Mob mob = Inert<Mob>();
            mob.Name = mobName;
            mob.CurrentRegionID = region;
            return generator.GenerateLoot(mob, Owner());
        }

        // ResolveLootOwner accepts GamePlayer or GameBot; a GameBot test double built the same inert way.
        private sealed class Bot : GameBot
        {
            private Bot() : base((OfflineWorldBotRecord)null) { }
            public override eRealm Realm { get; set; }
        }

        private static GameObject Owner()
        {
            Bot bot = (Bot)RuntimeHelpers.GetUninitializedObject(typeof(Bot));
            typeof(GameLiving).GetField("<TempProperties>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(bot, new PropertyCollection());
            bot.Realm = eRealm.Albion;
            return bot;
        }

        // These shared tables also serve monsters in the Labyrinth and other regions.
        private const string Shared = "official drops 293d1fbdd3";
        private const string Armor = "official drops armor 7eb33420c8";

        [TestCase("chaosian")]
        [TestCase("chthonian crawler")]
        [TestCase("Essence Shredder")]
        [TestCase("mahr")]
        [TestCase("naburite drinker")]
        [TestCase("nightmare")]
        [TestCase("succubus")]
        [TestCase("umbrood warrior")]
        public void CommonDarknessFallsMobsLeaveMythiriansToTheBonusGenerator(string mob)
        {
            string key = mob.ToLowerInvariant();
            string extras = "lv accessories " + key;
            var own = Row(key, "ordinary", 15);
            var bonus = Row(extras, "an_accessory", 7);
            var myth = Row("live drops 017f9c8c52", "a_lesser_drop", 7);
            Items[bonus.ItemTemplateID].Item_Type = Items[myth.ItemTemplateID].Item_Type = (int)eInventorySlot.Mythical;
            var drops = Kill(mob, new()
            {
                [key] = new() { ["ordinary"] = own },
                [extras] = new() { ["an_accessory"] = bonus },
                [myth.TemplateName] = new() { ["a_lesser_drop"] = myth }
            }, [Link(key, key), Link(key, extras), Link(key, myth.TemplateName)], 249);
            Assert.That(Counts(drops), Is.EqualTo((0, 1)), "keep the unrelated 15% row");
        }

        private static DbMobXLootTemplate Link(string mob, string name, int limit = 1) =>
            new() { MobName = mob, LootTemplateName = name, DropCount = limit };

        [TestCase("succubus", (ushort)245)]
        [TestCase("essence shredder", (ushort)163)]
        [TestCase("unrelated mob", (ushort)249)]
        public void SharedTableStillRollsNormallyElsewhere(string key, ushort region)
        {
            var myth = Row(key, "accessory", 7);
            Items["accessory"].Item_Type = (int)eInventorySlot.Mythical;
            var drops = Kill(key, new()
            {
                [key] = new() { ["accessory"] = myth },
                [Shared] = new() { ["gear"] = Row(Shared, "gear", 1) },
                [Armor] = new() { ["armor"] = Row(Armor, "armor", 11) }
            }, [Link(key, key), Link(key, Shared), Link(key, Armor)], region);
            Assert.That(Counts(drops), Is.EqualTo((0, 3)));
        }

        [Test]
        public void CommonMobWithoutAnExplicitDropLimitStillUsesTheBonusOnly()
        {
            const string key = "chaosian";
            var accessory = Row(key, "accessory", 7);
            Items["accessory"].Item_Type = (int)eInventorySlot.Mythical;
            var drops = Kill(key, new() { [key] = new()
            {
                ["accessory"] = accessory,
                ["seal"] = Row(key, "seal", 40),
                ["extra"] = Row(key, "extra", 100)
            } }, null, 249);
            Assert.That(Counts(drops), Is.EqualTo((1, 1)));
        }

        [Test]
        public void PrinceKeepsHisGuaranteedNamedDrop()
        {
            const string key = "prince asmoien";
            var myth = Row(key, "accessory", 7);
            Items["accessory"].Item_Type = (int)eInventorySlot.Mythical;
            var drops = Kill(key, new() { [key] = new() { ["accessory"] = myth } }, [Link(key, key)], 249);
            Assert.That(drops.GetLoot(), Is.EqualTo(new[] { Items["accessory"] }));
        }

        [TestCase("essence shredder", 1)]
        [TestCase("chaosian", 1)]
        [TestCase("succubus", 2)]
        public void SharedGearUsesOneFifthOfKillsEvenWhenOtherCandidatesWin(string key, int cap)
        {
            // One eligible imported item plus an armor row. The chaosian's import lives in its own table.
            string source = key == "chaosian" ? key : Shared;
            var tables = new Dictionary<string, Dictionary<string, DbLootTemplate>>
            {
                [key] = new() { ["seal"] = Row(key, "seal", 99), ["fixed"] = Row(key, "fixed", 100) },
                [Armor] = new() { ["armor"] = Row(Armor, "armor", 11) }
            };
            var links = new List<DbMobXLootTemplate> { Link(key, key, cap), Link(key, Armor) };
            if (source != key)
            {
                tables[source] = new();
                links.Add(Link(key, source));
            }
            tables[source]["gear"] = Row(source, "gear", 1);
            tables[source]["wrong_realm"] = Row(source, "wrong_realm", 1);
            Items["wrong_realm"].Realm = (int)eRealm.Hibernia;
            bool previous = GS.ServerProperties.Properties.ALLOW_CROSS_REALM_ITEMS;
            try
            {
                GS.ServerProperties.Properties.ALLOW_CROSS_REALM_ITEMS = false;
                const int kills = 4096;
                int wins = 0, seals = 0, gear = 0, armor = 0;
                for (int i = 0; i < kills; ++i)
                {
                    var loot = Kill(key, tables, links, 249);
                    // The drop limit of another generator must not reopen a consumed slot.
                    loot.AddAll(new LootList(3));
                    var drops = loot.GetLoot();
                    if (drops.Length > cap + 1 || Array.IndexOf(drops, Items["fixed"]) < 0 ||
                        Array.IndexOf(drops, Items["wrong_realm"]) >= 0)
                        Assert.Fail("preserve the table cap, fixed loot and realm filter");
                    bool hasGear = Array.IndexOf(drops, Items["gear"]) >= 0;
                    bool hasArmor = Array.IndexOf(drops, Items["armor"]) >= 0;
                    if (hasGear && hasArmor)
                        Assert.Fail("two shared gear drops on one kill");
                    if (hasGear || hasArmor) wins++;
                    if (hasGear) gear++;
                    if (hasArmor) armor++;
                    if (Array.IndexOf(drops, Items["seal"]) >= 0) seals++;
                }
                // Wide bounds (>7 standard deviations) catch per-row rolls and competition at the one-item cap.
                Assert.That(wins / (double)kills, Is.InRange(0.15, 0.25));
                Assert.That(gear, Is.Positive);
                Assert.That(armor, Is.GreaterThan(gear), "preserve the imported relative weights");
                Assert.That(seals, Is.GreaterThan((cap == 1 ? 0.70 : 0.95) * kills));
            }
            finally
            {
                GS.ServerProperties.Properties.ALLOW_CROSS_REALM_ITEMS = previous;
            }
        }

        [Test]
        public void TwoRowsReadEachTableOnce()
        {
            var own = new Dictionary<string, DbLootTemplate>
            {
                ["sure_thing"] = Row("ghoulic viper", "sure_thing", 100),
                ["maybe_thing"] = Row("ghoulic viper", "maybe_thing", 30),
            };
            var other = new Dictionary<string, DbLootTemplate> { ["other_thing"] = Row("viper extras", "other_thing", 20) };
            LootList loot = Kill("Ghoulic Viper",
                new() { ["ghoulic viper"] = own, ["viper extras"] = other },
                [new DbMobXLootTemplate { MobName = "Ghoulic Viper", LootTemplateName = "Ghoulic Viper", DropCount = 2 },
                 new DbMobXLootTemplate { MobName = "Ghoulic Viper", LootTemplateName = "viper extras", DropCount = 1 }]);
            Assert.That(Counts(loot), Is.EqualTo((1, 2)), "the 100% item once, each other item rolled once");
        }

        [Test]
        public void ADeadRowNoLongerDoublesTheOwnTable()
        {
            var own = new Dictionary<string, DbLootTemplate> { ["fang"] = Row("ghoulic viper", "fang", 25) };
            LootList loot = Kill("Ghoulic Viper", new() { ["ghoulic viper"] = own },
                [new DbMobXLootTemplate { MobName = "Ghoulic Viper", LootTemplateName = "Ghoulic Viper", DropCount = 1 },
                 new DbMobXLootTemplate { MobName = "Ghoulic Viper", LootTemplateName = "ghoulic_viper_fang", DropCount = 1 }]);
            Assert.That(Counts(loot), Is.EqualTo((0, 1)), "rolled once, not three times");
        }

        [Test]
        public void OnlyADeadRowStillUsesTheOwnTable()
        {
            var own = new Dictionary<string, DbLootTemplate> { ["fang"] = Row("ghoulic viper", "fang", 25) };
            LootList loot = Kill("Ghoulic Viper", new() { ["ghoulic viper"] = own },
                [new DbMobXLootTemplate { MobName = "Ghoulic Viper", LootTemplateName = "ghoulic_viper_fang", DropCount = 1 }]);
            Assert.That(Counts(loot), Is.EqualTo((0, 1)), "no lootless mob when its only row names a missing table");
        }
    }
}
