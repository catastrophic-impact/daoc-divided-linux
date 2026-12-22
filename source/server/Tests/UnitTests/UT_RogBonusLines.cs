using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using DOL.Database;
using DOL.GS;
using DOL.GS.ServerProperties;
using DOL.GS.ServerRules;
using NUnit.Framework;

namespace DOL.UnitTests
{
    // DR-575 (owner 2026-12-05): a host may let random items roll more than the standard 4-5 bonus lines
    // (loot-rules RandomItems.MaxBonusLines, 5 = off), each extra line at a falling chance and adding to the budget.
    [TestFixture, NonParallelizable]
    public class UT_RogBonusLines
    {
        private sealed class TestServer : GameServer
        {
            protected override IServerRules ServerRulesImpl => new NormalServerRules();
            protected override IObjectDatabase DataBaseImpl => Db;
        }

        private static readonly IObjectDatabase Db = DispatchProxy.Create<IObjectDatabase, UT_LootPhase3.EmptyDb>();
        private readonly Dictionary<FieldInfo, object> _rogDefaults = new();
        private GameServer _previous;

        [OneTimeSetUp]
        public void InitializeItemFactory()
        {
            foreach (FieldInfo field in typeof(Properties).GetFields(BindingFlags.Public | BindingFlags.Static)
                         .Where(field => field.Name.StartsWith("ROG_")))
            {
                _rogDefaults[field] = field.GetValue(null);
                field.SetValue(null, field.GetCustomAttribute<ServerPropertyAttribute>().DefaultValue);
            }
            var prefixes = (IDictionary)typeof(GeneratedUniqueItem).GetField("hPropertyToMagicPrefix",
                BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
            if (prefixes.Count == 0) GeneratedUniqueItem.InitializeHashtables();
        }

        [OneTimeTearDown]
        public void RestoreItemDefaults()
        {
            foreach (var entry in _rogDefaults) entry.Key.SetValue(null, entry.Value);
        }

        [SetUp]
        public void SetUp()
        {
            _previous = GameServer.Instance;
            GameServer.LoadTestDouble((TestServer)RuntimeHelpers.GetUninitializedObject(typeof(TestServer)));
        }

        [TearDown]
        public void TearDown()
        {
            LootRulesFile.TestOverride = null;
            GameServer.LoadTestDouble(_previous);
        }

        [Test]
        public void TheStandardGameRollsNoExtraLines()
        {
            Assert.That(GeneratedUniqueItem.ExtraBonusLines(4, 5, 100, 1, _ => true), Is.EqualTo(0), "MaxBonusLines 5 is the standard game");
            Assert.That(GeneratedUniqueItem.ExtraBonusLines(3, 10, 100, 1, _ => true), Is.EqualTo(0), "only an item with its full 4 lines rolls for more");
        }

        [Test]
        public void ExtraLinesStopAtTheCapAndAtTheFirstMiss()
        {
            Assert.That(GeneratedUniqueItem.ExtraBonusLines(4, 8, 100, 1, _ => true), Is.EqualTo(4), "4 normal + 4 extra = 8");
            Assert.That(GeneratedUniqueItem.ExtraBonusLines(5, 10, 100, 1, _ => true), Is.EqualTo(5), "a level 75+ item's 5th line counts");
            Assert.That(GeneratedUniqueItem.ExtraBonusLines(4, 10, 100, 1, _ => false), Is.EqualTo(0));
            int rolls = 0;
            Assert.That(GeneratedUniqueItem.ExtraBonusLines(4, 10, 50, 0.75, _ => ++rolls < 3), Is.EqualTo(2), "hit, hit, miss");
        }

        [Test]
        public void EachExtraLineRollsAtAFallingChance()
        {
            var asked = new List<double>();
            GeneratedUniqueItem.ExtraBonusLines(4, 10, 50, 0.5, chance => { asked.Add(chance); return true; });
            Assert.That(asked, Is.EqualTo(new[] { 50.0, 25.0, 12.5, 6.25, 3.125, 1.5625 }));
        }

        [Test]
        public void ExtraLinesRaiseTheBudgetUpToItsMax()
        {
            Assert.That(GeneratedUniqueItem.ExtraLineTarget(40, 0, 0.5, 80), Is.EqualTo(40));
            Assert.That(GeneratedUniqueItem.ExtraLineTarget(40, 2, 0.5, 80), Is.EqualTo(50), "two half lines: +25%");
            Assert.That(GeneratedUniqueItem.ExtraLineTarget(40, 6, 2, 80), Is.EqualTo(80), "Budget.Max still caps it");
            Assert.That(GeneratedUniqueItem.ExtraLineTarget(40, 3, 0, 80), Is.EqualTo(40), "share 0 spreads the same budget thinner");
        }

        [TestCase("""{ "RandomItems": { "MaxBonusLines": 4 } }""")]
        [TestCase("""{ "RandomItems": { "MaxBonusLines": 11 } }""")]
        [TestCase("""{ "RandomItems": { "ExtraLineChance": 101 } }""")]
        [TestCase("""{ "RandomItems": { "ExtraLineFalloff": 1.5 } }""")]
        public void BadLineSettingsAreRefused(string json)
        {
            Assert.Throws<InvalidDataException>(() => LootRules.Parse(json));
        }

        [Test]
        public void TheDefaultItemNeverPassesFiveLines()
        {
            LootRulesFile.TestOverride = LootRules.Defaults;
            int most = Items(60).Max(Lines);
            Assert.That(most, Is.LessThanOrEqualTo(5));
        }

        [Test]
        public void AHostCanAllowUpToTenDistinctLines()
        {
            LootRulesFile.TestOverride = LootRules.Defaults with
            {
                RandomItems = LootRules.Defaults.RandomItems with { MaxBonusLines = 10, ExtraLineChance = 100, ExtraLineFalloff = 1 },
            };
            var items = Items(60);
            Assert.That(items.Max(Lines), Is.InRange(8, 10), "with every extra roll a hit, items reach 8-10 lines");
            foreach (var item in items)
            {
                int[] types = Types(item).Where(t => t != 0).ToArray();
                Assert.That(types, Is.Unique, "no property twice");
            }
        }

        private static List<GeneratedUniqueItem> Items(int count) =>
            Enumerable.Range(0, count).Select(_ => new GeneratedUniqueItem(eRealm.Albion, eCharacterClass.Wizard, 51, eObjectType.Magical)).ToList();

        private static int[] Types(GeneratedUniqueItem item) =>
            [item.Bonus1Type, item.Bonus2Type, item.Bonus3Type, item.Bonus4Type, item.Bonus5Type,
             item.Bonus6Type, item.Bonus7Type, item.Bonus8Type, item.Bonus9Type, item.Bonus10Type];

        private static int Lines(GeneratedUniqueItem item)
        {
            int[] values = [item.Bonus1, item.Bonus2, item.Bonus3, item.Bonus4, item.Bonus5,
                            item.Bonus6, item.Bonus7, item.Bonus8, item.Bonus9, item.Bonus10];
            return Types(item).Zip(values).Count(line => line.First != 0 && line.Second != 0);
        }
    }
}
