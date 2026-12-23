using System;
using System.Collections.Generic;
using System.Linq;

namespace DOL.GS
{
    /// <summary>
    /// Which classes a recycled bot should become (daoc-divided-linux addition). Per realm and per level band the roster should hold about
    /// the same mix a group needs: healers, tanks, speed classes and so on. Targets are rough (owner 2026-12-22, from the DAoC group guides):
    /// healer 20, tank 18, support (songs, enchanter, mentalist) 14, caster damage 20, melee 12, archer 8, stealth 8, minimums of 3 healers
    /// and 2 tanks, one run-speed class (Minstrel, Skald, Bard) per 8 bots and one cast-speed class per 16, and no class above 12 percent.
    /// </summary>
    public static class BotRoleQuota
    {
        public enum Role { Tank, Healer, Support, CasterDamage, Melee, Archer, Stealth }

        public static readonly (Role Role, int Percent)[] Targets =
        [
            (Role.Healer, 20), (Role.Tank, 18), (Role.Support, 14), (Role.CasterDamage, 20), (Role.Melee, 12), (Role.Archer, 8), (Role.Stealth, 8),
        ];

        public const int MinHealers = 3, MinTanks = 2, RunSpeedPerBots = 8, CastSpeedPerBots = 16, MaxClassPercent = 12;

        public static Role RoleOf(eCharacterClass c) => c switch
        {
            eCharacterClass.Armsman or eCharacterClass.Paladin or eCharacterClass.Warrior or eCharacterClass.Hero or eCharacterClass.Champion => Role.Tank,
            eCharacterClass.Cleric or eCharacterClass.Healer or eCharacterClass.Shaman or eCharacterClass.Druid or eCharacterClass.Warden => Role.Healer,
            eCharacterClass.Minstrel or eCharacterClass.Skald or eCharacterClass.Bard or eCharacterClass.Enchanter or eCharacterClass.Mentalist => Role.Support,
            eCharacterClass.Wizard or eCharacterClass.Sorcerer or eCharacterClass.Theurgist or eCharacterClass.Cabalist or eCharacterClass.Necromancer
                or eCharacterClass.Eldritch or eCharacterClass.Runemaster or eCharacterClass.Spiritmaster or eCharacterClass.Bonedancer
                or eCharacterClass.Animist or eCharacterClass.Warlock or eCharacterClass.Bainshee => Role.CasterDamage,
            eCharacterClass.Scout or eCharacterClass.Hunter or eCharacterClass.Ranger => Role.Archer,
            eCharacterClass.Infiltrator or eCharacterClass.Shadowblade or eCharacterClass.Nightshade => Role.Stealth,
            _ => Role.Melee,
        };

        /// <summary>The classes whose song gives the group run speed.</summary>
        public static bool IsRunSpeedClass(eCharacterClass c) => c is eCharacterClass.Minstrel or eCharacterClass.Skald or eCharacterClass.Bard;

        /// <summary>The two classes per realm whose spells give the group run speed (the speed lines in the spell data: Path of Air, Mind Magic,
        /// Runecarving, Pacification, Enchantments, Warden Nurture).</summary>
        public static bool IsCastSpeedClass(eCharacterClass c) =>
            c is eCharacterClass.Theurgist or eCharacterClass.Sorcerer or eCharacterClass.Runemaster or eCharacterClass.Healer
                or eCharacterClass.Enchanter or eCharacterClass.Warden;

        /// <summary>The class a recycled bot becomes, given the classes already in its realm and level band (not counting this bot).
        /// Run speed first, then the healer and tank minimums, then cast speed, then the role furthest below its share, then the class of that
        /// role with the fewest bots that is under the per-class cap. Null when the realm has no classes. Pure.</summary>
        public static eCharacterClass? PickClass(IReadOnlyCollection<eCharacterClass> available, IReadOnlyDictionary<eCharacterClass, int> inBand, Random random)
        {
            if (available == null || available.Count == 0)
                return null;
            int Have(eCharacterClass c) => inBand.TryGetValue(c, out int n) ? n : 0;
            int total = inBand.Values.Sum() + 1;
            int HaveWhere(Func<eCharacterClass, bool> test) => inBand.Where(kv => test(kv.Key)).Sum(kv => kv.Value);
            int cap = Math.Max(1, (int)Math.Ceiling(total * MaxClassPercent / 100.0));

            IEnumerable<eCharacterClass> Fewest(IEnumerable<eCharacterClass> classes)
            {
                List<eCharacterClass> list = classes.ToList();
                if (list.Count == 0)
                    return list;
                List<eCharacterClass> underCap = list.Where(c => Have(c) < cap).ToList();
                if (underCap.Count > 0)
                    list = underCap;
                int least = list.Min(Have);
                return list.Where(c => Have(c) == least);
            }
            eCharacterClass Choose(IEnumerable<eCharacterClass> classes) { var list = Fewest(classes).ToList(); return list[random.Next(list.Count)]; }
            bool Any(IEnumerable<eCharacterClass> classes) => classes.Any();

            var runSpeed = available.Where(IsRunSpeedClass).ToList();
            if (Any(runSpeed) && HaveWhere(IsRunSpeedClass) < Math.Max(1, total / RunSpeedPerBots))
                return Choose(runSpeed);
            var healers = available.Where(c => RoleOf(c) == Role.Healer).ToList();
            if (Any(healers) && HaveWhere(c => RoleOf(c) == Role.Healer) < MinHealers)
                return Choose(healers);
            var tanks = available.Where(c => RoleOf(c) == Role.Tank).ToList();
            if (Any(tanks) && HaveWhere(c => RoleOf(c) == Role.Tank) < MinTanks)
                return Choose(tanks);
            var castSpeed = available.Where(IsCastSpeedClass).ToList();
            if (Any(castSpeed) && HaveWhere(IsCastSpeedClass) < Math.Max(1, total / CastSpeedPerBots))
                return Choose(castSpeed);

            Role bestRole = Role.Melee;
            double bestDeficit = double.MinValue;
            foreach ((Role role, int percent) in Targets)
            {
                int classesInRole = available.Count(c => RoleOf(c) == role);
                if (classesInRole == 0 || HaveWhere(c => RoleOf(c) == role) >= classesInRole * cap)
                    continue; // a role with few classes (Albion has one support) cannot take more than the per-class cap allows
                double deficit = total * percent / 100.0 - HaveWhere(c => RoleOf(c) == role) + random.NextDouble() * 0.01;
                if (deficit > bestDeficit)
                {
                    bestDeficit = deficit;
                    bestRole = role;
                }
            }
            return Choose(available.Where(c => RoleOf(c) == bestRole));
        }
    }
}
