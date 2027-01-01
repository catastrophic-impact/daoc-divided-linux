using System;
using System.Linq;
using DOL.Database;
using DOL.Database.Handlers;
using NUnit.Framework;

namespace DOL.UnitTests
{
    // daoc-divided-linux: the Minstrel pet list and summon wait survive a restart.
    [TestFixture, NonParallelizable]
    public class UT_MinstrelPetStorage
    {
        [Test]
        public void SavedPetsAndCooldownRoundTrip()
        {
            string path = TemporarySqlite.NewDatabasePath("daoc-minstrel-pets");
            try
            {
                SqliteObjectDatabase database = Open(path);
                long ready = new DateTime(2031, 1, 2, 3, 4, 5, DateTimeKind.Utc).Ticks;
                Assert.That(database.AddObject(new DbMinstrelPet
                    { CharacterID = "me", MobID = "spawn", Name = "forest bear", Level = 52, Model = 70, Size = 60 }), Is.True);
                Assert.That(database.AddObject(new DbMinstrelPetCooldown { CharacterID = "me", ReadyTicks = ready }), Is.True);

                SqliteObjectDatabase fresh = Open(path);
                DbMinstrelPet pet = fresh.SelectAllObjects<DbMinstrelPet>().Single();
                Assert.That((pet.CharacterID, pet.MobID, pet.Name, pet.Level, pet.Model, pet.Size),
                    Is.EqualTo(("me", "spawn", "forest bear", 52, 70, 60)));
                Assert.That(fresh.SelectAllObjects<DbMinstrelPetCooldown>().Single().ReadyTicks, Is.EqualTo(ready));
                Assert.That(fresh.DeleteObject(pet), Is.True);
                Assert.That(Open(path).SelectAllObjects<DbMinstrelPet>(), Is.Empty);
            }
            finally
            {
                TemporarySqlite.DeleteDatabase(path);
            }
        }

        private static SqliteObjectDatabase Open(string path)
        {
            SqliteObjectDatabase database = new($"Data Source={path};Version=3;Pooling=False;");
            database.RegisterDataObject(typeof(DbMinstrelPet));
            database.RegisterDataObject(typeof(DbMinstrelPetCooldown));
            return database;
        }
    }
}
