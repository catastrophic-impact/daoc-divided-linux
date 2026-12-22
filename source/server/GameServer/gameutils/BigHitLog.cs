using DOL.Logging;

namespace DOL.GS
{
    /// <summary>
    /// DR-031: one log line for any single hit on a player or a gamebot of BIG_HIT_THRESHOLD or more (damage plus
    /// critical), with what dealt it, so a one-shot like the Scout's 1,459 can be traced from the server log.
    /// </summary>
    public static class BigHitLog
    {
        public const int Threshold = 1000;
        private static readonly Logger log = LoggerManager.Create(typeof(BigHitLog));

        public static bool ShouldLog(AttackData ad) =>
            ad?.Attacker != null && ad.Target is GamePlayer or GameBot && ad.Damage + ad.CriticalDamage >= Threshold;

        public static string Format(AttackData ad)
        {
            string attackerClass = ad.Attacker switch
            {
                GamePlayer player => player.CharacterClass?.Name,
                GameBot bot => bot.CharacterClass?.Name,
                _ => ad.Attacker.GetType().Name
            };
            string spell = ad.SpellHandler?.Spell is { } s ? $"{s.Name}#{s.ID} dmg={s.Damage} type={s.SpellType}" : "-";
            string ranged = ad.Attacker.rangeAttackComponent?.RangedAttackType.ToString() ?? "-";
            return $"BIG_HIT total={ad.Damage + ad.CriticalDamage} damage={ad.Damage} crit={ad.CriticalDamage} " +
                $"resisted={ad.Modifier} type={ad.AttackType} result={ad.AttackResult} dmgtype={ad.DamageType} " +
                $"attacker=\"{ad.Attacker.Name}\" class={attackerClass} lvl={ad.Attacker.Level} spell={spell} " +
                $"style={ad.Style?.Name ?? "-"} weapon={ad.Weapon?.Id_nb ?? "-"} ranged={ranged} " +
                $"target=\"{ad.Target.Name}\" tclass={(ad.Target as GamePlayer)?.CharacterClass?.Name ?? (ad.Target as GameBot)?.CharacterClass?.Name} " +
                $"tlvl={ad.Target.Level} armor={ad.ArmorHitLocation} region={ad.Target.CurrentRegionID}";
        }

        public static void Note(AttackData ad)
        {
            if (ShouldLog(ad) && log.IsWarnEnabled)
                log.Warn(Format(ad));
        }
    }
}
