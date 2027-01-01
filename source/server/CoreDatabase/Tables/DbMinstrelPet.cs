using DOL.Database.Attributes;

namespace DOL.Database
{
    /// <summary>daoc-divided-linux: a creature a Minstrel has charmed and can summon again.</summary>
    [DataTable(TableName = "MinstrelPet")]
    public class DbMinstrelPet : DataObject
    {
        private string _characterID = string.Empty;
        private string _mobID = string.Empty;
        private string _name = string.Empty;
        private int _level;
        private int _model;
        private int _size;

        [DataElement(AllowDbNull = false, Varchar = 100, Index = true)]
        public string CharacterID { get => _characterID; set { Dirty = true; _characterID = value; } }

        /// <summary>Mob_ID of the spawn it was captured from; the summoned pet is built from that row.</summary>
        [DataElement(AllowDbNull = false, Varchar = 255)]
        public string MobID { get => _mobID; set { Dirty = true; _mobID = value; } }

        [DataElement(AllowDbNull = false, Varchar = 255)]
        public string Name { get => _name; set { Dirty = true; _name = value; } }

        [DataElement(AllowDbNull = false)]
        public int Level { get => _level; set { Dirty = true; _level = value; } }

        [DataElement(AllowDbNull = false)]
        public int Model { get => _model; set { Dirty = true; _model = value; } }

        [DataElement(AllowDbNull = false)]
        public int Size { get => _size; set { Dirty = true; _size = value; } }
    }

    /// <summary>daoc-divided-linux: when a Minstrel may summon again; kept through logout.</summary>
    [DataTable(TableName = "MinstrelPetCooldown")]
    public class DbMinstrelPetCooldown : DataObject
    {
        private string _characterID = string.Empty;
        private long _readyTicks;

        [DataElement(AllowDbNull = false, Varchar = 100, Index = true)]
        public string CharacterID { get => _characterID; set { Dirty = true; _characterID = value; } }

        /// <summary>UTC ticks: a stored DateTime comes back shifted to local time.</summary>
        [DataElement(AllowDbNull = false)]
        public long ReadyTicks { get => _readyTicks; set { Dirty = true; _readyTicks = value; } }
    }
}
