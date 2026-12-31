namespace DOL.GS
{
    /// <summary>
    /// daoc-divided-linux: spells a class gets by character level alone (the main tanks' Battle Vigor): a hybrid
    /// line, so a class without list casting sees and uses it, never trained and never saved.
    /// </summary>
    public class LiveGiftSpecialization : LiveSpellHybridSpecialization
    {
        public LiveGiftSpecialization(string keyname, string displayname, ushort icon, int ID)
            : base(keyname, displayname, icon, ID) { }

        public override bool Trainable => false;
        public override bool AllowSave => false;
        public override int GetSpecLevelForLiving(GameLiving living) => living.Level;
    }
}
