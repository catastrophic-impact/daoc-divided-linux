using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using DOL.Database;
using DOL.GS.ServerProperties;
using NUnit.Framework;
using Living = DOL.GS.AutonomousLivingServer;
using VC = DOL.GS.AutonomousBotVoiceCorpus;

namespace DOL.GS.Tests
{
    /// <summary>A row of its own for the table store's tests.</summary>
    [DOL.Database.Attributes.DataTable(TableName = "test_living_rows")]
    public sealed class TableTestRecord : DataObject, ILivingServerRow
    {
        public DataObject CopyForSave() => (TableTestRecord)MemberwiseClone();

        [DOL.Database.Attributes.DataElement(AllowDbNull = false, Unique = true, Varchar = 128)] public string Lesson { get; set; } = string.Empty;
        [DOL.Database.Attributes.DataElement(AllowDbNull = false)] public int Wins { get; set; }
        [DOL.Database.Attributes.DataElement(AllowDbNull = false)] public int Deaths { get; set; }
    }

    /// <summary>The Living Server's rules that need no running world (docs/LIVING-SERVER.md).</summary>
    [TestFixture]
    public class UT_AutonomousLivingServer
    {
        #region Settings

        [Test]
        public void TheChatPartsAreOnAndTheRestOffByDefault()
        {
            var fields = typeof(Properties).GetFields();
            // The chat-only parts are on: bot voices, grats, rezzes, frontier alarms, body language (owner 2026-12-22).
            foreach (string name in new[] { "BOT_VOICES_ENABLED", "BOT_LIVING_GRATS", "BOT_VOICES_TELLS",
                         "BOT_LIVING_DEATH", "BOT_LIVING_ALARMS", "BOT_LIVING_BODY_LANGUAGE" })
            {
                var field = fields.Single(f => f.Name == name);
                var attribute = (ServerPropertyAttribute)Attribute.GetCustomAttribute(field, typeof(ServerPropertyAttribute));
                Assert.That(attribute.DefaultValue, Is.EqualTo(true), name);
            }
        }

        #endregion

        #region Memory, alarms, names

        [TestCase(3, "3")]
        [TestCase(8, "8")]
        [TestCase(9, "9")]
        [TestCase(10, "10")]
        [TestCase(14, "10")]
        [TestCase(23, "20")]
        public void AlarmsGiveARoughHeadCount(int count, string size) => Assert.That(Living.AlarmSize(count), Is.EqualTo(size));

        [Test]
        public void RacesAndRealmsAreNamedAsPlayersSaidThem()
        {
            Assert.That(Living.RaceWord((int)eRace.Troll), Is.EqualTo("troll"));
            Assert.That(Living.RaceWord((int)eRace.HalfOgre), Is.EqualTo("half ogre"));
            Assert.That(Living.RaceWord(20), Is.EqualTo("minotaur"));
            Assert.That(Living.RaceWord(0), Is.Empty);
            Assert.That(Living.RealmPlural(eRealm.Midgard), Is.EqualTo("mids"));
            Assert.That(Living.RealmPlural(eRealm.Albion), Is.EqualTo("albs"));
            Assert.That(Living.RealmPlural(eRealm.Hibernia), Is.EqualTo("hibs"));
        }

        [Test]
        public void TablesChangeRowsInPlace()
        {
            var lessons = new LivingServerTable<string, TableTestRecord>("test", r => r.Lesson);
            for (int i = 0; i < 3; i++)
                lessons.Change("bear", () => new TableTestRecord { Lesson = "bear" }, r => r.Wins++);
            Assert.That(lessons.Count, Is.EqualTo(1));
            Assert.That(lessons.TryGet("bear", out var bear) && bear.Wins == 3, Is.True);
        }

        [Test]
        public void TablesWriteChangesDeletesAndReloadThemFromSqlite()
        {
            // Review 2026-10-16: rows were only ever inserted, never updated, because changed rows weren't dirty.
            string folder = DOL.UnitTests.TemporarySqlite.NewFolder("living");
            try
            {
                var database = DOL.Database.ObjectDatabase.GetObjectDatabase(DOL.Database.Connection.EConnectionType.DATABASE_SQLITE,
                    $"Data Source={Path.Combine(folder, "living.db")};Pooling=False");
                database.RegisterDataObject(typeof(TableTestRecord));
                LivingServerTable<string, TableTestRecord> Table() => new("test", r => r.Lesson, null, () => database);
                var table = Table();
                TableTestRecord Create(string lesson) => new() { Lesson = lesson };
                table.Change("troll", () => Create("troll"), r => r.Wins++);
                table.Change("kobold", () => Create("kobold"), r => r.Wins++);
                table.Flush();
                table.Change("troll", () => Create("troll"), r => r.Wins++);
                table.Change("troll", () => Create("troll"), r => r.Deaths++);
                table.Flush();
                Assert.That(table.RemoveWhere(r => r.Lesson == "kobold"), Is.EqualTo(1));
                table.Flush(wait: true);

                var reloaded = Table();
                reloaded.Load(database.SelectAllObjects<TableTestRecord>());
                Assert.That(reloaded.Count, Is.EqualTo(1), "the removed row is deleted");
                Assert.That(reloaded.TryGet("troll", out var troll), Is.True);
                Assert.That((troll.Wins, troll.Deaths), Is.EqualTo((2, 1)), "changes after the first insert are saved");
            }
            finally
            {
                DOL.UnitTests.TemporarySqlite.DeleteFolder(folder);
            }
        }

        #endregion

        #region Lines

        private static VC _corpus;

        private static VC Corpus => _corpus ??= AutonomousBotVoices.Corpus;

        private static Dictionary<string, string> Slots(params (string Key, string Value)[] extra)
        {
            var slots = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["me"] = "Aldwin", ["class"] = "cleric", ["level"] = "30", ["realm"] = "Albion", ["zone"] = "Pennine Mountains",
                ["monster"] = "bwca", ["item"] = "a sword", ["count"] = "3", ["q"] = "", ["keep"] = "Caer Benowyc",
                ["frontier"] = "Pennine Mountains", ["enemy"] = "Midgard", ["capital"] = "Camelot", ["dungeon"] = "Tomb of Mithra",
                ["camp"] = "Tomb of Mithra",
            };
            foreach (var (key, value) in extra)
                slots[key] = value;
            return slots;
        }

        private static VC.Speaker Speaker(params string[] flags) =>
            new(11, "Aldwin", eRealm.Albion, "Cleric", 30, new HashSet<string>(flags, StringComparer.Ordinal));

        [Test]
        public void AlarmLinesNeedTheFrontierAndFillEverySlot()
        {
            var random = new Random(8);
            var slots = Slots(("size", "8"), ("enemy", "mids"), ("place", "Caer Benowyc"), ("classes", "healer, warrior"));
            Assert.That(Corpus.TryPick("alarm", Speaker(), slots, null, DateTime.UtcNow, random, out _, out _),
                Is.False, "no alarm outside the frontier");
            for (int i = 0; i < 30; i++)
            {
                Assert.That(Corpus.TryPick("alarm", Speaker("in_rvr"), slots, null, DateTime.UtcNow, random,
                    out string text, out _), Is.True);
                Assert.That(text, Does.Not.Contain("{"));
            }
        }

        [Test]
        public void TheLivingServerDocumentListsEverySetting()
        {
            string dir = TestContext.CurrentContext.TestDirectory;
            while (dir != null && !File.Exists(Path.Combine(dir, "docs", "LIVING-SERVER.md")))
                dir = Path.GetDirectoryName(dir);
            if (dir == null)
                Assert.Ignore("docs/LIVING-SERVER.md not found beside the tests.");
            string doc = File.ReadAllText(Path.Combine(dir, "docs", "LIVING-SERVER.md"));
            foreach (string key in new[] { "bot_living_grats", "bot_living_firsts", "bot_living_death",
                         "bot_living_alarms" })
                Assert.That(doc, Does.Contain(key));
        }

        #endregion
    }
}
