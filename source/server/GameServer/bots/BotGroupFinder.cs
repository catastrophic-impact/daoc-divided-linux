using System.Collections.Generic;
using System.Linq;

namespace DOL.GS;

/// <summary>
/// daoc-divided-linux: who the casual group finder (/cgf Search) looks for next (owner 2026-12-27/28): tank, healer, speed,
/// ranged damage, buffer, a mezzer, then anyone; never a second main speed class. A main class for a job beats a backup one. Pure.
/// </summary>
public static class BotGroupFinder
{
    public enum Need { Tank, Healer, Speed, RangedDps, Buffer, CrowdControl, Any }

    private static readonly Need[] Order = [Need.Tank, Need.Healer, Need.Speed, Need.RangedDps, Need.Buffer];

    public static bool IsMain(eCharacterClass c, Need need) => need switch
    {
        Need.Tank => BotPartyRoles.For(c) == BotPartyRole.Tank,
        Need.Healer => BotCallRoles.IsMainHealer(c),
        Need.Speed => BotCallRoles.IsSpeed(c),
        Need.RangedDps => c is eCharacterClass.Wizard or eCharacterClass.Cabalist or eCharacterClass.Sorcerer or
            eCharacterClass.Theurgist or eCharacterClass.Necromancer or eCharacterClass.Scout or eCharacterClass.Runemaster or
            eCharacterClass.Spiritmaster or eCharacterClass.Hunter or eCharacterClass.Bonedancer or eCharacterClass.Warlock or
            eCharacterClass.Eldritch or eCharacterClass.Enchanter or eCharacterClass.Mentalist or eCharacterClass.Animist or
            eCharacterClass.Ranger or eCharacterClass.Bainshee,
        Need.Buffer => c is eCharacterClass.Cleric or eCharacterClass.Druid or eCharacterClass.Shaman or
            eCharacterClass.Friar or eCharacterClass.Warden,
        // Mez only. Minstrel, Mentalist and Theurgist can tick it, but the group still looks for one of these.
        Need.CrowdControl => c is eCharacterClass.Sorcerer or eCharacterClass.Bard or eCharacterClass.Healer or
            eCharacterClass.Spiritmaster or eCharacterClass.Eldritch,
        _ => true,
    };

    public static bool IsBackup(eCharacterClass c, Need need) => need switch
    {
        Need.Tank => BotPartyRoles.CanOffTank(c),
        Need.Healer => BotCallRoles.IsBackupHealer(c) || c is eCharacterClass.Bard or eCharacterClass.Heretic or eCharacterClass.Valkyrie,
        Need.Speed => c is eCharacterClass.Theurgist or eCharacterClass.Sorcerer or eCharacterClass.Runemaster or
            eCharacterClass.Healer or eCharacterClass.Enchanter or eCharacterClass.Warden,
        Need.Buffer => c is eCharacterClass.Healer or eCharacterClass.Bard or eCharacterClass.Heretic,
        _ => false,
    };

    /// <summary>The jobs a member can be counted for: by its class, less what it was asked to stop doing.</summary>
    public static HashSet<Need> Covers(eCharacterClass c, BotPartyRole? asked = null)
    {
        var covers = Order.Append(Need.CrowdControl).Where(need => IsMain(c, need) || IsBackup(c, need)).ToHashSet();
        switch (asked)
        {
            case BotPartyRole.Tank:
                return [Need.Tank];
            case BotPartyRole.Support:
                covers.Remove(Need.Tank);
                covers.Remove(Need.RangedDps);
                break;
            case BotPartyRole.Damage:
                covers.Remove(Need.Tank);
                covers.Remove(Need.Healer);
                covers.Remove(Need.Buffer);
                break;
        }
        return covers;
    }

    /// <summary>The jobs nobody is doing, most wanted first, then Any. Each member is counted for one job.</summary>
    public static List<Need> Missing(IReadOnlyList<HashSet<Need>> members)
    {
        var left = members.ToList();
        var missing = new List<Need>();
        foreach (Need need in Order)
        {
            // the member with the fewest other uses takes the job
            HashSet<Need> taker = left.Where(member => member.Contains(need)).OrderBy(member => member.Count).FirstOrDefault();
            if (taker == null)
                missing.Add(need);
            else
                left.Remove(taker);
        }
        // not one job per member: a mezzer doing another job still mezzes
        if (!members.Any(member => member.Contains(Need.CrowdControl)))
            missing.Add(Need.CrowdControl);
        missing.Add(Need.Any);
        return missing;
    }

    /// <summary>The candidate to take and the job it is taken for; null when nobody suits.</summary>
    public static (T Pick, Need Need)? Choose<T>(IReadOnlyList<Need> missing, IEnumerable<T> candidates,
        System.Func<T, eCharacterClass> classOf, bool haveSpeed) where T : class
    {
        List<T> free = candidates.Where(c => !haveSpeed || !BotCallRoles.IsSpeed(classOf(c))).ToList();
        foreach (Need need in missing)
            if ((free.FirstOrDefault(c => IsMain(classOf(c), need)) ?? free.FirstOrDefault(c => IsBackup(classOf(c), need))) is { } pick)
                return (pick, need);
        return null;
    }

    /// <summary>The job the bot is set to once it joins; null = it keeps its build and its class's job.</summary>
    public static BotSpecCall.Plan? PlanFor(eCharacterClass c, Need need) => need switch
    {
        Need.Tank => BotSpecCall.For(c, BotSpecCall.Job.Tank),
        Need.Healer => BotSpecCall.For(c, BotSpecCall.Job.Heal),
        Need.Buffer => c switch
        {
            eCharacterClass.Cleric => new(eSpecType.EnhanceCleric, BotPartyRole.Support),
            eCharacterClass.Druid => new(eSpecType.NurtureDruid, BotPartyRole.Support),
            eCharacterClass.Friar => new(eSpecType.EnhanceFriar, BotPartyRole.Support),
            eCharacterClass.Shaman => new(eSpecType.AugShaman, BotPartyRole.Support),
            eCharacterClass.Warden => new(eSpecType.NurtureWarden, BotPartyRole.Support),
            _ => null,
        },
        _ => null,
    };
}
