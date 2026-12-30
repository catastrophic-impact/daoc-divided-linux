using System.Linq;
using DOL.Database;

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
        if (!IsAutonomousWorldBot || BotSpec == null || BotSpec.SpecType == specType ||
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

    // The job asked for in group chat (BotSpecCall). It holds only in the group that asked.
    private BotPartyRole? _askedRole;
    private Group _askedGroup;

    public BotPartyRole? AskedRole => _askedGroup != null && Group == _askedGroup ? _askedRole : null;

    internal void TakeGroupJob(BotSpecCall.Plan plan, Group group, bool keepNone = true)
    {
        (_askedRole, _askedGroup) = (plan.Role, group);
        if (plan.Spec != eSpecType.None || keepNone == false)
            RespecTo(plan.Spec);
        RearmForSpec();
    }

    /// <summary>Puts the build's weapons and shield in hand. What was held goes to the backpack.</summary>
    private void RearmForSpec()
    {
        if (Inventory == null || BotSpec == null)
            return;
        switch (BotSpec.SpecType)
        {
            case eSpecType.OneHandAndShield:
                Rearm(eInventorySlot.RightHandWeapon, BotSpec.WeaponOneType, eHand.oneHand);
                Rearm(eInventorySlot.LeftHandWeapon, eObjectType.Shield, eHand.leftHand);
                break;
            case eSpecType.DualWieldAndShield:
                Rearm(eInventorySlot.RightHandWeapon, BotSpec.WeaponOneType, eHand.oneHand);
                Rearm(eInventorySlot.LeftHandWeapon, eObjectType.Shield, eHand.leftHand);
                break;
            case eSpecType.DualWield:
                Rearm(eInventorySlot.RightHandWeapon, BotSpec.WeaponOneType, eHand.oneHand);
                Rearm(eInventorySlot.LeftHandWeapon, BotSpec.WeaponOneType, eHand.leftHand);
                break;
            case eSpecType.TwoHanded:
            case eSpecType.TwoHandHybrid:
                Rearm(eInventorySlot.TwoHandWeapon, BotSpec.WeaponTwoType, eHand.twoHand);
                break;
        }
        // Generated items default to AllowAdd=false, which a saved inventory rejects.
        foreach (DbInventoryItem item in Inventory.AllItems)
            if (item?.IUWrapper != null)
                item.IUWrapper.AllowAdd = true;
        SwitchWeapon(PrimaryWeaponUsesTwoHands ? eActiveWeaponSlot.TwoHanded : eActiveWeaponSlot.Standard);
        UpdateNPCEquipmentAppearance();
        MarkAutonomousStateDirty();
    }

    private void Rearm(eInventorySlot slot, eObjectType type, eHand hand)
    {
        DbInventoryItem held = Inventory.GetItem(slot);
        if (type == 0 || held != null && held.Object_Type == (int)type)
            return;
        if (held != null)
        {
            eInventorySlot spare = Inventory.FindFirstEmptySlot(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (spare == eInventorySlot.Invalid || !Inventory.MoveItem(slot, spare, held.Count))
                return;
        }
        if (type == eObjectType.Shield)
            SetShield();
        else
            BotEquipment.SetMeleeWeapon(this, type, hand, hand == eHand.twoHand ? BotSpec.DamageType : 0);
    }
}
