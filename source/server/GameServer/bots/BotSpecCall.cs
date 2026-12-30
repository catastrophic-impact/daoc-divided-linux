using System;
using System.Linq;
using System.Text.RegularExpressions;
using DOL.GS.PacketHandler;

namespace DOL.GS;

/// <summary>
/// daoc-divided-linux: "&lt;name&gt; spec heal|dps|tank" in group chat (owner 2026-12-27) switches that bot's build, weapons
/// and group job. Only for jobs its class can do.
/// </summary>
public static class BotSpecCall
{
    public enum Job { Heal, Dps, Tank }

    /// <param name="Spec">The build to take; None = the bot keeps its build.</param>
    /// <param name="Role">How it behaves in the group from now on.</param>
    public readonly record struct Plan(eSpecType Spec, BotPartyRole Role);

    public static (string Name, Job Job)? Parse(string message)
    {
        Match line = Regex.Match(message?.Trim() ?? "", @"^(.+?),?\s+spec\s+(heal|heals|healer|dps|damage|tank)\s*[.!]?$",
            RegexOptions.IgnoreCase);
        if (!line.Success)
            return null;
        string word = line.Groups[2].Value.ToLowerInvariant();
        Job job = word == "tank" ? Job.Tank : word is "dps" or "damage" ? Job.Dps : Job.Heal;
        return (line.Groups[1].Value.Trim(), job);
    }

    /// <summary>Null when the class cannot do the job. Pure.</summary>
    public static Plan? For(eCharacterClass c, Job job)
    {
        switch (job)
        {
            case Job.Tank:
                if (BotPartyRoles.For(c) != BotPartyRole.Tank && !BotPartyRoles.CanOffTank(c))
                    return null;
                return new Plan(Has(c, eSpecType.OneHandAndShield) ? eSpecType.OneHandAndShield :
                    Has(c, eSpecType.DualWieldAndShield) ? eSpecType.DualWieldAndShield : eSpecType.None, BotPartyRole.Tank);

            case Job.Heal:
                eSpecType heal = c switch
                {
                    eCharacterClass.Cleric => eSpecType.RejuvCleric,
                    eCharacterClass.Healer => eSpecType.MendHealer,
                    eCharacterClass.Druid => eSpecType.RegrowthDruid,
                    eCharacterClass.Friar => eSpecType.RejuvFriar,
                    eCharacterClass.Shaman => eSpecType.MendShaman,
                    eCharacterClass.Warden => eSpecType.RegrowthWarden,
                    eCharacterClass.Bard => eSpecType.RegrowthBard,
                    eCharacterClass.Heretic => eSpecType.RejuvHeretic,
                    _ => eSpecType.None,
                };
                return heal == eSpecType.None ? null : new Plan(heal, BotPartyRole.Support);

            default:
                // A Healer has no damage line to switch to.
                if (c == eCharacterClass.Healer)
                    return null;
                eSpecType dps = c switch
                {
                    eCharacterClass.Cleric => eSpecType.SmiteCleric,
                    eCharacterClass.Friar => eSpecType.StaffFriar,
                    eCharacterClass.Druid => eSpecType.NatureDruid,
                    eCharacterClass.Warden => eSpecType.BattleWarden,
                    eCharacterClass.Shaman => eSpecType.SubtShaman,
                    eCharacterClass.Paladin or eCharacterClass.Hero => eSpecType.TwoHandHybrid,
                    eCharacterClass.Mercenary or eCharacterClass.Blademaster => eSpecType.DualWield,
                    _ => BotPartyRoles.For(c) == BotPartyRole.Tank && Has(c, eSpecType.TwoHanded) ? eSpecType.TwoHanded : eSpecType.None,
                };
                return new Plan(dps, BotPartyRole.Damage);
        }
    }

    private static bool Has(eCharacterClass c, eSpecType spec) => BotSpec.GetSpecializationChoices(c).Contains(spec);

    /// <summary>True when the line named a bot in the player's group, whether or not it could switch.</summary>
    public static bool TryHandle(GamePlayer player, string message)
    {
        if (player?.Group is not Group group || Parse(message) is not { } call)
            return false;
        GameBot bot = group.GetMembersInTheGroup().OfType<GameBot>()
            .FirstOrDefault(member => member.Name.Equals(call.Name, StringComparison.OrdinalIgnoreCase));
        if (bot == null)
            return false;

        string word = call.Job.ToString().ToLowerInvariant();
        if (!bot.IsAutonomousWorldBot)
            ChatUtil.SendSystemMessage(player, $"{bot.Name} is a companion or helper: use /companion or /spawn to change its build.");
        else if (For((eCharacterClass)bot.CharacterClass.ID, call.Job) is not { } plan)
            ChatUtil.SendSystemMessage(player, $"A {bot.CharacterClass.Name} cannot {word}.");
        else if (!bot.IsAlive || bot.InCombat || bot.IsCasting)
            ChatUtil.SendSystemMessage(player, $"{bot.Name} can change when it is alive and out of combat.");
        else
        {
            bot.TakeGroupJob(plan, group);
            ChatUtil.SendSystemMessage(player, $"{bot.Name} is now set to {word}.");
        }
        return true;
    }
}
