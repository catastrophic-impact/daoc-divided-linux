using System;
using System.Collections.Generic;
using System.Linq;
using DOL.Database;
using DOL.GS.PacketHandler;

namespace DOL.GS.Spells
{
    /// <summary>
    /// daoc-divided-linux: the pet collection of Minstrels, Sorcerers, Mentalists and Hunters. A charm captures a wild
    /// monster and saves it; Summon Pet calls a saved one. Players only; bots keep their own generated pets.
    /// </summary>
    public static class CharmPets
    {
        public const int SummonSpellId = 131000;
        public const int ListSize = 20;
        public const int LongCooldownSeconds = 300;
        public const int ShortCooldownSeconds = 30;

        public static bool Collects(eCharacterClass characterClass) => characterClass is
            eCharacterClass.Minstrel or eCharacterClass.Sorcerer or eCharacterClass.Mentalist or eCharacterClass.Hunter;

        public static bool IsCollector(GameLiving living) => living is GamePlayer player &&
            player.CharacterClass != null && Collects((eCharacterClass)player.CharacterClass.ID);

        /// <summary>
        /// Creatures the world gives no type (body type 0) can be captured by all but Hunters.
        /// Named and epic creatures stay off limits.
        /// </summary>
        public static bool CharmsUntyped(eCharacterClass characterClass) =>
            characterClass != eCharacterClass.Hunter && Collects(characterClass);

        /// <summary>Unyeilding Call of Gleipnir, the Hunter's Beastcraft 45 charm.</summary>
        public const int UnyieldingCallSpellId = 75492;

        /// <summary>
        /// Highest level a Hunter or Sorcerer can capture: the rank's limit, never above their own level, except that
        /// the Hunter's last charm reaches 52 at level 50.
        /// </summary>
        public static int RankCap(int playerLevel, int spellId, int spellValue) =>
            spellId == UnyieldingCallSpellId && playerLevel >= 50 ? 52 : Math.Min(playerLevel, spellValue);

        /// <summary>A Hunter's one charm takes beasts only.</summary>
        public static bool HunterCharms(ushort bodyType) => (NpcTemplateMgr.eBodyType)bodyType is
            NpcTemplateMgr.eBodyType.Animal or NpcTemplateMgr.eBodyType.Insect or NpcTemplateMgr.eBodyType.Reptile;

        public static bool IsMinstrel(GameLiving living) => living is GamePlayer player &&
            player.CharacterClass?.ID == (int)eCharacterClass.Minstrel;

        /// <summary>Highest level a Minstrel or Mentalist can capture, from charm skill with realm rank and item bonuses.</summary>
        public static int LevelCap(int playerLevel, int instruments) =>
            playerLevel >= 50 ? 52 + (int)Math.Floor((instruments - 51) / 2.0) : instruments;

        public static int LevelCap(GamePlayer player) =>
            LevelCap(player.Level, player.GetModifiedSpecLevel("Instruments"));

        /// <summary>
        /// Wait before the next summon after a pet is lost: long if it died, or was let go in a fight or badly hurt.
        /// Changing area or leaving the game is always the short wait.
        /// </summary>
        public static int CooldownSeconds(bool petDied, bool changedArea, bool inCombat, int petHealthPercent) =>
            petDied || !changedArea && (inCombat || petHealthPercent < 50) ? LongCooldownSeconds : ShortCooldownSeconds;

        public static DbMinstrelPet[] List(GamePlayer player) =>
            DOLDB<DbMinstrelPet>.SelectObjects(DB.Column("CharacterID").IsEqualTo(player.InternalID))
                .OrderByDescending(pet => pet.Level).ThenBy(pet => pet.Name, StringComparer.OrdinalIgnoreCase).ToArray();

        /// <summary>Null if the capture should be saved, else why not.</summary>
        public static string WhyNotSaved(IReadOnlyCollection<DbMinstrelPet> saved, string mobId, string name, int level)
        {
            if (string.IsNullOrEmpty(mobId))
                return $"{name} cannot be saved to your pet list.";
            if (saved.Any(pet => pet.Level == level && string.Equals(pet.Name, name, StringComparison.OrdinalIgnoreCase)))
                return $"{name} (level {level}) is already in your pet list.";
            return saved.Count >= ListSize
                ? $"Your pet list is full ({ListSize}). Delete a pet to save new ones."
                : null;
        }

        public static void Capture(GamePlayer player, GameNPC mob)
        {
            DbMinstrelPet[] saved = List(player);
            string message = WhyNotSaved(saved, mob.InternalID, mob.Name, mob.Level);
            if (message == null)
            {
                bool added = GameServer.Database.AddObject(new DbMinstrelPet
                {
                    CharacterID = player.InternalID, MobID = mob.InternalID, Name = mob.Name,
                    Level = mob.Level, Model = mob.Model, Size = mob.Size
                });
                message = added
                    ? $"{mob.Name} (level {mob.Level}) is saved to your pet list ({saved.Length + 1}/{ListSize})."
                    : $"{mob.Name} could not be saved to your pet list.";
            }
            player.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        /// <summary>The saved pet as a creature template: its spawn's row with the captured name, level and look.</summary>
        public static DbMob Template(DbMinstrelPet pet)
        {
            DbMob mob = GameServer.Database.FindObjectByKey<DbMob>(pet.MobID) ?? new DbMob();
            mob.Name = pet.Name;
            mob.Level = (byte)pet.Level;
            mob.Model = (ushort)pet.Model;
            mob.Size = (byte)pet.Size;
            return mob;
        }

        public static void Delete(DbMinstrelPet pet) => GameServer.Database.DeleteObject(pet);

        public static void DeleteAll(string characterId)
        {
            GameServer.Database.DeleteObject(DOLDB<DbMinstrelPet>.SelectObjects(DB.Column("CharacterID").IsEqualTo(characterId)));
            GameServer.Database.DeleteObject(DOLDB<DbMinstrelPetCooldown>.SelectObjects(DB.Column("CharacterID").IsEqualTo(characterId)));
        }

        public static int SecondsUntilSummon(GamePlayer player)
        {
            DbMinstrelPetCooldown row = Cooldown(player);
            return row == null ? 0 : Math.Max(0, (int)Math.Ceiling(TimeSpan.FromTicks(row.ReadyTicks - DateTime.UtcNow.Ticks).TotalSeconds));
        }

        /// <summary>A longer wait already running is never shortened.</summary>
        public static void StartCooldown(GamePlayer player, int seconds)
        {
            long ready = DateTime.UtcNow.AddSeconds(seconds).Ticks;
            DbMinstrelPetCooldown row = Cooldown(player);
            if (row == null)
                GameServer.Database.AddObject(new DbMinstrelPetCooldown { CharacterID = player.InternalID, ReadyTicks = ready });
            else if (ready > row.ReadyTicks)
            {
                row.ReadyTicks = ready;
                GameServer.Database.SaveObject(row);
            }
            player.Out.SendMessage($"You can summon a pet again in {seconds} seconds.",
                eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        private static DbMinstrelPetCooldown Cooldown(GamePlayer player) =>
            DOLDB<DbMinstrelPetCooldown>.SelectObject(DB.Column("CharacterID").IsEqualTo(player.InternalID));
    }
}
