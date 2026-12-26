using System.Linq;

namespace DOL.GS;

public partial class GameBot
{
    /// <summary>
    /// daoc-divided-linux: switches a gamebot to another spec of its class on the spot, to fill the role a player called for
    /// (owner 2026-12-25). Its lines start over and every point is spent on the new build, which is then the saved one.
    /// </summary>
    public void RespecTo(eSpecType specType)
    {
        eCharacterClass botClass = (eCharacterClass)CharacterClass.ID;
        if (!IsAutonomousWorldBot || specType == eSpecType.None || BotSpec == null || BotSpec.SpecType == specType ||
            !BotSpec.GetSpecializationChoices(botClass).Contains(specType))
            return;
        BotSpec = BotSpec.GetSpec(botClass, specType);
        lock (_experienceLock)
        {
            foreach (Specialization spec in GetSpecList().Where(spec => spec.Trainable))
                spec.Level = 1;
            m_leftOverSpecPoints = 0;
            SpendSpecPoints(Level, 0);
            _lastAutonomousTrainedLevel = Level;
        }
        RefreshSpecDependantSkills(false);
        SetBotSpells();
        SortStyles();
        SortSpells();
        if (PersistentRecord != null)
            PersistentRecord.SerializedBuildPlan = BotLifetimeBuild.Encode(BotSpec);
        MarkAutonomousStateDirty();
        AutonomousBotStatusPersistence.Queue(this, true);
    }
}
