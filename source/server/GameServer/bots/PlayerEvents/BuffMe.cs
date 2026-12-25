using System;
using System.Collections.Generic;
using System.Linq;
using DOL.Database;
using DOL.GS.PacketHandler;
using DOL.GS.Spells;

namespace DOL.GS
{
    /// <summary>
    /// DR-577 (owner yes 2026-12-05, idea from _frostalf's community BuffMe script): /buffme gives the player a full set
    /// of buffs for free, /buffme group also their own companions (and everyone's pets). The buffs come from the realm's
    /// own buff lines at full strength: the best lasting spell of each kind a level 50 buffer of that realm has (the
    /// seven stat and armor buffs: strength, constitution, dexterity, armor, strength/constitution, dexterity/quickness,
    /// spec armor; then the realm's acuity, haste and regeneration lines). Each is read from the spell lines at run time,
    /// so a later spell fix carries over. They are cast as free self buffs (no concentration, no power, no cast time) for
    /// <see cref="DurationMinutes"/> minutes, at full effectiveness whatever the player's class or level.
    ///
    /// Unlike the community script this never touches gamebots, never runs on login and never changes a real spell.
    /// No guard on who may use it (owner rule: no limits on player cheat commands).
    /// </summary>
    public static class BuffMe
    {
        // daoc-divided-linux: off (owner 2026-12-25): free buffs break immersion; buff NPCs will replace the command.
        [DOL.GS.ServerProperties.ServerProperty("bots", "buffme_enabled", "Whether players may use /buffme (free full buffs).", false)]
        public static bool BUFFME_ENABLED;

        public const int DurationMinutes = 60;
        public const int MaxSpellLevel = 50;

        /// <summary>One buff: the kind of spell to look for in the lines, and the kind it is applied as.</summary>
        public sealed record Slot(string Name, eSpellType Source, string[] Lines, eSpellType? AppliedAs = null, int? AppliedGroup = null)
        {
            public eSpellType Applied => AppliedAs ?? Source;
        }

        // Albion: Cleric (Enhancement base, Guardian Angel spec), Friar haste, Sorcerer power regeneration.
        // Midgard: Healer (Augmentation base, Augmentation spec: haste), Shaman (Augmentation spec), Healer Pacification.
        // Hibernia: Druid (Nurture base and spec), Mentalist Holism.
        // Spec armor: Midgard's and Hibernia's (Eir's Barrier, Blanket of Ivy) are stored as base armor buffs in effect
        // group 1, so they would just replace the 150 base armor buff; they are applied as spec armor (group 2) like
        // Albion's Holy Barrier, so every realm gets both armor buffs.
        public static readonly IReadOnlyDictionary<eRealm, Slot[]> Slots = new Dictionary<eRealm, Slot[]>
        {
            [eRealm.Albion] =
            [
                new("Strength", eSpellType.StrengthBuff, ["Enhancement"]),
                new("Constitution", eSpellType.ConstitutionBuff, ["Enhancement"]),
                new("Dexterity", eSpellType.DexterityBuff, ["Enhancement"]),
                new("Armor", eSpellType.BaseArmorFactorBuff, ["Enhancement"]),
                new("Strength/Constitution", eSpellType.StrengthConstitutionBuff, ["Guardian Angel"]),
                new("Dexterity/Quickness", eSpellType.DexterityQuicknessBuff, ["Guardian Angel"]),
                new("Spec armor", eSpellType.SpecArmorFactorBuff, ["Guardian Angel"]),
                new("Acuity", eSpellType.AcuityBuff, ["Guardian Angel"]),
                new("Haste", eSpellType.CombatSpeedBuff, ["Friar Enhancement Spec"]),
                new("Health regeneration", eSpellType.HealthRegenBuff, ["Guardian Angel"]),
                new("Power regeneration", eSpellType.PowerRegenBuff, ["Domination"]),
            ],
            [eRealm.Midgard] =
            [
                new("Strength", eSpellType.StrengthBuff, ["Augmentation"]),
                new("Constitution", eSpellType.ConstitutionBuff, ["Augmentation"]),
                new("Dexterity", eSpellType.DexterityBuff, ["Augmentation"]),
                new("Armor", eSpellType.BaseArmorFactorBuff, ["Augmentation"]),
                new("Strength/Constitution", eSpellType.StrengthConstitutionBuff, ["Shaman Augmentation Spec"]),
                new("Dexterity/Quickness", eSpellType.DexterityQuicknessBuff, ["Shaman Augmentation Spec"]),
                new("Spec armor", eSpellType.BaseArmorFactorBuff, ["Healer Augmentation Spec"], eSpellType.SpecArmorFactorBuff, 2),
                new("Acuity", eSpellType.AcuityBuff, ["Shaman Augmentation Spec"]),
                new("Haste", eSpellType.CombatSpeedBuff, ["Healer Augmentation Spec"]),
                new("Endurance regeneration", eSpellType.EnduranceRegenBuff, ["Shaman Augmentation Spec"]),
                new("Power regeneration", eSpellType.PowerRegenBuff, ["Pacification Spec"]),
            ],
            [eRealm.Hibernia] =
            [
                new("Strength", eSpellType.StrengthBuff, ["Nurture"]),
                new("Constitution", eSpellType.ConstitutionBuff, ["Nurture"]),
                new("Dexterity", eSpellType.DexterityBuff, ["Nurture"]),
                new("Armor", eSpellType.BaseArmorFactorBuff, ["Nurture"]),
                new("Strength/Constitution", eSpellType.StrengthConstitutionBuff, ["Druid Nurture Spec"]),
                new("Dexterity/Quickness", eSpellType.DexterityQuicknessBuff, ["Druid Nurture Spec"]),
                new("Spec armor", eSpellType.BaseArmorFactorBuff, ["Bard Nurture Spec"], eSpellType.SpecArmorFactorBuff, 2),
                new("Acuity", eSpellType.AcuityBuff, ["Druid Nurture Spec"]),
                new("Haste", eSpellType.CombatSpeedBuff, ["Druid Nurture Spec"]),
                new("Power regeneration", eSpellType.PowerRegenBuff, ["Holism"]),
            ],
        };

        /// <summary>The realm whose lines a character uses (realmless characters take Albion's).</summary>
        public static Slot[] For(eRealm realm) => Slots.TryGetValue(realm, out Slot[] slots) ? slots : Slots[eRealm.Albion];

        /// <summary>A buff that lasts (concentration, or ten minutes and more), is not a pulse or a timed ability, and a
        /// level 50 has. Pure.</summary>
        public static bool IsLasting(Spell spell, eSpellType type) => spell != null && spell.SpellType == type &&
            spell.Level <= MaxSpellLevel && spell.Frequency == 0 && spell.RecastDelay == 0 &&
            (spell.Concentration > 0 || spell.Duration >= 600_000);

        /// <summary>The strongest lasting spell of the slot's kind among <paramref name="spells"/> (the higher level on a tie). Pure.</summary>
        public static Spell Pick(Slot slot, IEnumerable<Spell> spells) => (spells ?? [])
            .Where(s => IsLasting(s, slot.Source))
            .OrderByDescending(s => s.Value).ThenByDescending(s => s.Level).FirstOrDefault();

        /// <summary>The free self buff made from <paramref name="source"/>: same kind (or the slot's), value, icon and effect
        /// group, no concentration, power or cast time, <see cref="DurationMinutes"/> long, and level 0 so it lands at full
        /// strength. Pure.</summary>
        public static Spell Build(Slot slot, Spell source)
        {
            var db = new DbSpell
            {
                SpellID = source.ID, Name = source.Name, Description = source.Description, Icon = source.Icon,
                ClientEffect = source.ClientEffect, Target = eSpellTarget.SELF.ToString(), Type = slot.Applied.ToString(),
                Value = source.Value, Damage = source.Damage, DamageType = (int)source.DamageType,
                Duration = DurationMinutes * 60, Concentration = 0, CastTime = 0, Power = 0, Range = 0, RecastDelay = 0,
                SpellGroup = source.Group, EffectGroup = slot.AppliedGroup ?? source.EffectGroup,
                Message1 = source.Message1, Message2 = source.Message2, Message3 = source.Message3, Message4 = source.Message4,
            };
            return new Spell(db, 0);
        }

        /// <summary>The realm's buffs, read from the loaded spell lines; slots whose line has no fitting spell are left out.</summary>
        public static List<(Slot Slot, Spell Spell)> Resolve(eRealm realm)
        {
            var list = new List<(Slot, Spell)>();
            foreach (Slot slot in For(realm))
            {
                Spell best = Pick(slot, slot.Lines.SelectMany(SkillBase.GetSpellList));
                if (best != null) list.Add((slot, Build(slot, best)));
            }
            return list;
        }

        /// <summary>Who /buffme (or /buffme group) buffs: the player and their pet; with group, also the companions the player
        /// owns in their group, and those companions' pets.</summary>
        public static List<GameLiving> Targets(GamePlayer player, bool group)
        {
            var targets = new List<GameLiving> { player };
            if (player.ControlledBrain?.Body is GameLiving pet) targets.Add(pet);
            if (!group || player.Group == null) return targets;
            foreach (GameBot bot in player.Group.GetMembersInTheGroup().OfType<GameBot>())
            {
                if (!bot.IsTemporaryGroupHelper || bot.Owner != player || !bot.IsAlive) continue;
                targets.Add(bot);
                if (bot.ControlledBrain?.Body is GameLiving botPet) targets.Add(botPet);
            }
            return targets;
        }

        /// <summary>Buffs every target with the player's realm's set; returns how many buffs landed.</summary>
        public static int Apply(GamePlayer player, bool group, out List<string> names)
        {
            List<(Slot Slot, Spell Spell)> buffs = Resolve(player.Realm);
            names = buffs.Select(b => b.Spell.Name).ToList();
            SpellLine line = SkillBase.GetSpellLine(GlobalSpellsLines.Item_Effects);
            int landed = 0;
            foreach (GameLiving target in Targets(player, group))
            {
                if (target == null || !target.IsAlive || target.ObjectState != GameObject.eObjectState.Active) continue;
                foreach ((Slot _, Spell spell) in buffs)
                {
                    // Cast by the target on itself, as the buff merchants do: a self buff with no range or line of sight rule.
                    if (ScriptMgr.CreateSpellHandler(target, spell, line) is ISpellHandler handler && handler.StartSpell(target))
                        landed++;
                }
            }
            return landed;
        }
    }
}
