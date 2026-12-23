using System;
using System.Collections.Generic;
using System.Linq;
using DOL.Events;
using DOL.GS.PacketHandler;
using DOL.GS.Spells;
using DOL.GS.ServerProperties;

namespace DOL.GS
{
    /// <summary>
    /// Offline Master Level progression. Experience earned at level 50 fills the ML bar and each full bar
    /// raises the Master Level (1-10); finishing all of a level's Trials of Atlantis raises it too (see
    /// Trials/TrialManager). Every class may follow any of the eight paths (class 0 careers); /ml chooses
    /// or changes the path.
    /// </summary>
    public static class MasterLevelRules
    {
        /// <summary>The level-50 experience one Master Level costs at ml_xp_rate 1: one level 49 to 50.</summary>
        public static long LevelSpan => GamePlayer.GetExperienceAmountForLevel(GamePlayer.MAX_LEVEL - 1) - GamePlayer.GetExperienceAmountForLevel(GamePlayer.MAX_LEVEL - 2);

        public static long ToMasterExperience(long experience, long perMasterLevel, long levelSpan, double rate)
        {
            if (experience <= 0 || levelSpan <= 0 || rate <= 0)
                return 0;
            return (long)Math.Min(long.MaxValue / 2, experience * (double)perMasterLevel / levelSpan * rate);
        }

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<int, string[]> _pathNames = new();

        /// <summary>
        /// DR-640: Perfecter ML4 Greatness, "Increases concentration pool by 20%" in every source found (the live spell
        /// table row ML_Perfecter_4, the ML ability table, the Camelot Herald wiki, DOL's own comment, player write-ups).
        /// Players had 30% here and bots 20%.
        /// </summary>
        public const int GreatnessConcentrationPercent = 20;

        /// <summary>The concentration a pool of <paramref name="conc"/> has with Greatness. Pure.</summary>
        public static int WithGreatness(int conc) => conc + GreatnessConcentrationPercent * conc / 100;

        /// <summary>
        /// Whether an account companion holds a Master Level passive: its character's path (MLLine indexes the class
        /// career's Master Level paths, as for a player) at the companion's Master Level.
        /// </summary>
        public static bool CompanionHasPassive(GameBot bot, string path, int masterLevel)
        {
            if (bot is not { IsAccountCompanion: true } || bot.CompanionMLLevel < masterLevel || bot.CharacterClass == null ||
                bot.CompanionCharacter == null)
                return false;
            string[] names = _pathNames.GetOrAdd(bot.CharacterClass.ID, id => SkillBase.GetSpecializationCareer(id).Keys
                .Where(spec => spec is IMasterLevelsSpecialization).Select(spec => spec.KeyName).ToArray());
            int line = bot.CompanionCharacter.ML;
            return line >= 0 && line < names.Length && names[line] == path;
        }

        /// <summary>The player's chosen path, or null. Cached per class because calculators ask often.</summary>
        public static string CurrentPath(GamePlayer player)
        {
            string[] names = _pathNames.GetOrAdd(player.CharacterClass.ID, _ => Paths(player).Select(p => p.KeyName).ToArray());
            return player.MLLine < names.Length ? names[player.MLLine] : null;
        }

        /// <summary>True when a player follows this path and has reached the given Master Level (passives).</summary>
        public static bool HasPassive(GameLiving living, string path, int masterLevel) =>
            living is GamePlayer player && player.MLLevel >= masterLevel && CurrentPath(player) == path;

        /// <summary>The paths in career order; a character's MLLine is an index into this list.</summary>
        public static List<Specialization> Paths(GamePlayer player) =>
            SkillBase.GetSpecializationCareer(player.CharacterClass.ID).Keys.Where(spec => spec is IMasterLevelsSpecialization).ToList();

        /// <summary>Activate both endgame bars at 50, including existing characters on login.
        /// This does not reset progress or require choosing a Master Level path.</summary>
        public static void EnsureTraining(GamePlayer player)
        {
            if (player.Level < GamePlayer.MAX_LEVEL || ChampionRules.PathFor(player.Realm) == null)
                return;
            if (!player.MLGranted)
            {
                player.MLGranted = true;
                player.Out.SendMessage("Master Level training is active. Experience now advances your Master Levels; /ml lets you change your path.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            }
            // Champion training is no longer switched on here: the player starts it at the King in the throne room
            // (ChampionRules.BecomeChampion). Characters who already have it keep it.
        }

        public static void GainExperience(GamePlayer player, long experience)
        {
            if (player.Level < GamePlayer.MAX_LEVEL || player.MLLevel >= GamePlayer.ML_MAX_LEVEL)
                return;
            long gained = ToMasterExperience(experience, player.GetMLExperienceForLevel(player.MLLevel + 1), LevelSpan, Properties.ML_XP_RATE);
            if (gained <= 0)
                return;

            EnsureTraining(player);

            player.MLExperience += gained;
            int before = player.MLLevel;
            while (player.MLLevel < GamePlayer.ML_MAX_LEVEL && player.MLExperience >= player.GetMLExperienceForLevel(player.MLLevel + 1))
            {
                player.MLExperience -= player.GetMLExperienceForLevel(player.MLLevel + 1);
                player.MLLevel++;
                GuildEventHandler.MasterLevelUp(player);
                player.Out.SendMessage($"You have reached Master Level {player.MLLevel}!", eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
            }
            if (player.MLLevel >= GamePlayer.ML_MAX_LEVEL)
                player.MLExperience = 0;

            if (player.MLLevel != before)
                Refresh(player);
        }

        /// <summary>
        /// Pure rule: a trial step counts for any Master Level the player has not reached yet, not only the next one
        /// (DR-359: live let an ML2 player hold an ML6 step, patch 1.76).
        /// </summary>
        public static bool CanEarnStep(int mlLevel, int masterLevel, bool finished) => mlLevel < masterLevel && !finished;

        /// <summary>A step of a Master Level the player already holds (reached by experience) that was never recorded.</summary>
        public static bool IsPastStep(int mlLevel, int masterLevel, bool finished) => mlLevel >= masterLevel && !finished;

        /// <summary>
        /// Records a finished trial for a Master Level the player has not reached. The next Master Level is raised when
        /// all its steps are done, and so is each one after it whose steps were already earned ahead.
        /// </summary>
        public static bool CompleteTrialStep(GamePlayer player, int masterLevel, int step)
        {
            bool finished = player.HasFinishedMLStep(masterLevel, step);
            if (IsPastStep(player.MLLevel, masterLevel, finished))
            {
                // DR-422: kill experience raised them past this level mid-trials; the step is still theirs and they are told.
                player.SetFinishedMLStep(masterLevel, step);
                player.Out.SendMessage($"You have finished trial {masterLevel}.{step}! You are already Master Level {player.MLLevel}, so it adds nothing more.",
                    eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return true;
            }
            if (!CanEarnStep(player.MLLevel, masterLevel, finished))
                return false;

            EnsureTraining(player);
            player.SetFinishedMLStep(masterLevel, step);
            player.Out.SendMessage($"You have finished trial {masterLevel}.{step}!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);

            if (masterLevel > player.MLLevel + 1)
                player.Out.SendMessage($"It is kept for Master Level {masterLevel} and counts once you reach Master Level {masterLevel - 1}.",
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);

            bool raised = false;
            while (PromoteFinishedLevel(player))
                raised = true;

            if (!raised)
                player.Out.SendMasterLevelWindow((byte)masterLevel);
            return true;
        }

        /// <summary>
        /// Raises a character whose next Master Level has every step recorded but who was never promoted (a step credited
        /// while they were relogging). Without this every further step is "already finished" and the level never comes.
        /// </summary>
        public static bool PromoteFinishedLevel(GamePlayer player)
        {
            int next = player.MLLevel + 1;
            if (player.Level < GamePlayer.MAX_LEVEL || next > GamePlayer.ML_MAX_LEVEL)
                return false;
            byte steps = player.GetStepCountForML((byte)next);
            if (steps == 0 || player.GetCountMLStepsCompleted((byte)next) < steps)
                return false;
            player.MLLevel = next;
            GuildEventHandler.MasterLevelUp(player);
            player.MLExperience = 0;
            player.Out.SendMessage($"You have reached Master Level {player.MLLevel}!", eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
            Refresh(player);
            return true;
        }

        public static bool ChoosePath(GamePlayer player, string name, out string message)
        {
            List<Specialization> paths = Paths(player);
            int index = paths.FindIndex(path => path.KeyName.Equals(name, StringComparison.OrdinalIgnoreCase) ||
                                                path.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (index < 0)
            {
                message = $"Unknown path. Choose one of: {string.Join(", ", paths.Select(path => path.KeyName))}.";
                return false;
            }
            if (player.InCombat)
            {
                message = "You can't change your Master Level path in combat.";
                return false;
            }
            player.MLLine = (byte)index;
            // Leaving a path drops its spec on refresh, but its spell line would otherwise stay registered.
            foreach (Specialization other in paths.Where((_, i) => i != index))
                player.RemoveSpellLine(other.KeyName);
            Refresh(player);
            message = $"Your Master Level path is now {paths[index].KeyName}.";
            return true;
        }

        public static string Describe(GamePlayer player)
        {
            List<Specialization> paths = Paths(player);
            string path = player.MLLine < paths.Count ? paths[player.MLLine].KeyName : "none";
            string progress = "complete";
            if (player.MLLevel < GamePlayer.ML_MAX_LEVEL)
            {
                int next = player.MLLevel + 1;
                long required = Math.Max(1, player.GetMLExperienceForLevel(next));
                long current = player.MLExperience;
                // A single RvR payout can be less than 1% of the bar.
                progress = FormattableString.Invariant($"{current:N0}/{required:N0} MLXP, {100m * current / required:0.###}% toward ML{next}");
            }

            return player.Level < GamePlayer.MAX_LEVEL
                ? $"Master Levels start at level {GamePlayer.MAX_LEVEL}. Paths: {string.Join(", ", paths.Select(p => p.KeyName))}."
                : $"Master Level {player.MLLevel} {path} ({progress}). Paths: {string.Join(", ", paths.Select(p => p.KeyName))}. Use /ml path <name> to change.";
        }

        public static void Refresh(GamePlayer player)
        {
            player.RefreshSpecDependantSkills(true);
            player.Out.SendUpdatePlayerSkills(true);
            SyncPassives(player);
            player.Out.SendUpdatePlayer();
            player.Out.SendMasterLevelWindow((byte)player.MLLevel);
            player.SaveIntoDatabase();
        }

        /// <summary>
        /// Shows each unlocked passive of the current path as a permanent effect icon and removes those of
        /// other paths. The bonuses themselves come from <see cref="HasPassive"/> checks in the calculators.
        /// </summary>
        public static void SyncPassives(GamePlayer player)
        {
            if (player?.ObjectState != GameObject.eObjectState.Active)
                return;
            List<Specialization> paths = Paths(player);
            string path = player.MLLevel > 0 && player.MLLine < paths.Count ? paths[player.MLLine].KeyName : null;
            string championPath = player.ChampionLevel > 0 ? ChampionRules.PathFor(player.Realm) : null;
            var shown = new HashSet<int>();
            foreach (ECSGameSpellEffect effect in player.effectListComponent.GetSpellEffects(eEffect.MasterLevel))
            {
                if (effect.IsEnding || effect.SpellHandler is not MasterLevelAbilityHandler { Ability: { Passive: true } ability })
                    continue;
                bool keep = ability.Path == championPath ? ability.Level <= player.ChampionLevel
                    : ability.Path == path && ability.Level <= player.MLLevel;
                if (!keep)
                    effect.End();
                else
                    shown.Add(effect.SpellHandler.Spell.ID);
            }
            if (path != null)
            {
                int pathIndex = Array.IndexOf(MasterLevelAbilities.Paths, path);
                for (int level = 1; level <= player.MLLevel && pathIndex >= 0; level++)
                {
                    int id = MasterLevelAbilities.FirstId + pathIndex * 10 + level - 1;
                    if (MasterLevelAbilities.For(id) is not { Passive: true } || shown.Contains(id) || SkillBase.GetSpellByID(id) is not Spell spell)
                        continue;
                    var handler = new MasterLevelAbilityHandler(player, spell, player.GetSpellLine(path) ?? SkillBase.GetSpellLine(path));
                    ECSGameEffectFactory.Create(new(player, 0, 1, handler), static (in i) => new MasterLevelEffect(i, permanent: true));
                }
            }
            if (championPath != null)
            {
                for (int level = 1; level <= player.ChampionLevel; level++)
                {
                    int id = ChampionAbilities.IdFor(player.Realm, level);
                    if (MasterLevelAbilities.For(id) is not { Passive: true } || shown.Contains(id) || SkillBase.GetSpellByID(id) is not Spell spell)
                        continue;
                    var handler = new MasterLevelAbilityHandler(player, spell, player.GetSpellLine(championPath) ?? SkillBase.GetSpellLine(championPath));
                    ECSGameEffectFactory.Create(new(player, 0, 1, handler), static (in i) => new MasterLevelEffect(i, permanent: true));
                }
            }
            MLMod.Refresh(player);
        }

        [GameServerStartedEvent]
        public static void OnServerStart(DOLEvent e, object sender, EventArgs arguments) =>
            GameEventMgr.AddHandler(GamePlayerEvent.GameEntered, new DOLEventHandler(PlayerEntered));

        [GameServerStoppedEvent]
        public static void OnServerStop(DOLEvent e, object sender, EventArgs arguments) =>
            GameEventMgr.RemoveHandler(GamePlayerEvent.GameEntered, new DOLEventHandler(PlayerEntered));

        private static void PlayerEntered(DOLEvent e, object sender, EventArgs arguments)
        {
            if (sender is GamePlayer player)
            {
                EnsureTraining(player);
                PromoteFinishedLevel(player);
                ChampionRules.RemindToVisitKing(player);
                if (player.MLLevel > 0 || player.ChampionLevel > 0)
                    SyncPassives(player);
            }
        }
    }
}
