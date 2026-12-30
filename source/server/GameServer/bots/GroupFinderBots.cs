using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using DOL.GS.PacketHandler;

namespace DOL.GS;

/// <summary>
/// daoc-divided-linux: the bot list in the casual group finder window (owner 2026-12-28): the group's bots with class and
/// build; a row's CHANGE button moves that bot to its class's next build, with the points, weapons and group job to match.
/// </summary>
public static class GroupFinderBots
{
    public const int Rows = 7;
    private const byte Command = 0x10;

    /// <summary>The row whose button the client's queue byte stands for, else null.</summary>
    public static int? RowOf(byte value) => value is >= Command and < Command + Rows ? value - Command : null;

    private static List<GameBot> BotsOf(GamePlayer player) =>
        player.Group?.GetMembersInTheGroup().OfType<GameBot>().Take(Rows).ToList() ?? [];

    public static List<string> Lines(GamePlayer player) => BotsOf(player).Select(bot =>
    {
        var c = (eCharacterClass)bot.CharacterClass.ID;
        string line = $"{bot.Name}  {bot.CharacterClass.Name}";
        return BotSpec.GetSpecializationChoices(c).Count > 1 && bot.BotSpec != null ? $"{line}, {BuildName(c, bot.BotSpec.SpecType)}" : line;
    }).ToList();

    public static string BuildName(eCharacterClass c, eSpecType spec)
    {
        // A class with an unnamed first build reports that build by one of its own inner types.
        IReadOnlyList<eSpecType> choices = BotSpec.GetSpecializationChoices(c);
        if (choices.Contains(eSpecType.None) && !choices.Contains(spec))
            return "Standard";
        return spec switch
        {
            eSpecType.OneHandAndShield => "Shield",
            eSpecType.TwoHanded or eSpecType.TwoHandHybrid => "Two-handed",
            eSpecType.OneHandHybrid => "One-handed",
            eSpecType.DualWield => "Dual",
            eSpecType.DualWieldAndShield => "Dual, shield",
            eSpecType.LeftAxe => "Left axe",
            eSpecType.DeathServantNecro => "Servant",
            // "RejuvCleric" -> "Rejuv"
            _ => Regex.Match(spec.ToString(), "^[A-Z][a-z]*").Value,
        };
    }

    /// <summary>The build after the current one. Pure.</summary>
    public static eSpecType NextBuild(eCharacterClass c, eSpecType current)
    {
        IReadOnlyList<eSpecType> choices = BotSpec.GetSpecializationChoices(c);
        int at = choices.ToList().IndexOf(current);
        if (at < 0)
            at = Math.Max(0, choices.ToList().IndexOf(eSpecType.None));
        return choices[(at + 1) % choices.Count];
    }

    /// <summary>The group job that goes with a build. Pure.</summary>
    public static BotPartyRole JobFor(eCharacterClass c, eSpecType spec)
    {
        bool tankClass = BotPartyRoles.For(c) == BotPartyRole.Tank || BotPartyRoles.CanOffTank(c);
        if (tankClass)
            return spec is eSpecType.OneHandAndShield or eSpecType.DualWieldAndShield ? BotPartyRole.Tank : BotPartyRole.Damage;
        if (spec is eSpecType.SmiteCleric or eSpecType.StaffFriar or eSpecType.NatureDruid or eSpecType.BattleWarden or
            eSpecType.SubtShaman)
            return BotPartyRole.Damage;
        return BotCallRoles.IsMainHealer(c) || BotCallRoles.IsBackupHealer(c) ? BotPartyRole.Support : BotPartyRoles.For(c);
    }

    public static void Change(GamePlayer player, int row)
    {
        List<GameBot> bots = BotsOf(player);
        if (row >= bots.Count)
            return;
        GameBot bot = bots[row];
        var c = (eCharacterClass)bot.CharacterClass.ID;
        if (player.Group.Leader != player)
            Say(player, "Only the group leader can change builds.");
        else if (!bot.IsAutonomousWorldBot)
            Say(player, $"{bot.Name} is a companion or helper: use /companion or /spawn to change its build.");
        else if (BotSpec.GetSpecializationChoices(c).Count < 2)
            Say(player, $"A {bot.CharacterClass.Name} has one build.");
        else if (!bot.IsAlive || bot.InCombat || bot.IsCasting)
            Say(player, $"{bot.Name} can change when it is alive and out of combat.");
        else
        {
            eSpecType next = NextBuild(c, bot.BotSpec?.SpecType ?? eSpecType.None);
            bot.TakeGroupJob(new BotSpecCall.Plan(next, JobFor(c, next)), player.Group, keepNone: false);
            Say(player, $"{bot.Name} is now {BuildName(c, bot.BotSpec.SpecType)}.");
        }
    }

    private static void Say(GamePlayer player, string text) => ChatUtil.SendSystemMessage(player, text);
}
