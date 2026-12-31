using System;

namespace DOL.GS;

/// <summary>
/// daoc-divided-linux: healers weigh who a player or bot is attacking, and casters and healers move away from their
/// attackers (owner 2026-12-31). Pure rules; the numbers are the owner's or to be tuned.
/// </summary>
public static class BotPvpSupport
{
    /// <summary>An attacked member counts this many health points lower.</summary>
    public const int AttackedWeight = 15;
    /// <summary>An attacked member gets healing from below this.</summary>
    public const int AttackedHealBelow = 85;
    public const int EmergencyBelow = 40;
    public const int HeldStepPercent = 70, FreeStepPercent = 20;
    public const int StepDistance = 350, GroupRange = 1_500;

    /// <summary>Lower is healed first. A member in an emergency beats everyone who is not.</summary>
    public static int HealScore(int healthPercent, bool attacked) =>
        healthPercent - (attacked ? AttackedWeight : 0) - (healthPercent < EmergencyBelow ? 100 : 0);

    public static int HealScore(GameLiving living) => HealScore(living.HealthPercent, BotHesitation.Pressed(living));

    public static bool StepsAway(bool attackerHeld, double roll) =>
        roll * 100 < (attackerHeld ? HeldStepPercent : FreeStepPercent);

    /// <summary>Who keeps its distance: casters and healers, not melee or tanks.</summary>
    public static bool KeepsDistance(eCharacterClass characterClass) =>
        BotIncomingFireReaction.IsPureCaster(characterClass) || characterClass is
            eCharacterClass.Mentalist or eCharacterClass.Bard or eCharacterClass.Cleric or eCharacterClass.Druid or
            eCharacterClass.Healer or eCharacterClass.Shaman;

    /// <summary>A step may not end outside group range, unless it brings the bot no farther than it already is.</summary>
    public static bool StaysWithGroup(float spotToGroup, float nowToGroup) =>
        spotToGroup <= GroupRange || spotToGroup <= nowToGroup;
}
