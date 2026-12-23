using System;
using System.Linq;
using System.Reflection;
using DOL.Database;
using DOL.Logging;

namespace DOL.GS
{
    /// <summary>
    /// A player may have any character name: when a player creates a character whose name a bot already has, the bot is retired and
    /// queued for deletion (the same Delete command the launcher and bracket bots use, which removes it from the world safely), so the
    /// name is free. Bots are never real accounts, so nothing a player owns is touched (daoc-divided-linux addition).
    /// </summary>
    public static class BotNameRelease
    {
        private static Logger _log; // created on first use: LoggerManager hands out a NullLogger before it is initialized
        private static Logger Log => _log ??= LoggerManager.Create(typeof(BotNameRelease));

        /// <summary>Returns how many bots were released.</summary>
        public static int Release(string name, string requestedBy)
        {
            if (string.IsNullOrWhiteSpace(name))
                return 0;
            int released = 0;
            string now = DateTime.UtcNow.ToString("O");
            lock (AutonomousBotStatusPersistence.DatabaseWriteLock)
            {
                foreach (OfflineWorldBotRecord record in DOLDB<OfflineWorldBotRecord>.SelectObjects(DB.Column("Name").IsEqualTo(name)).ToList())
                {
                    if (!record.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (AutonomousBotRegistry.TryGet(record.BotId, out GameBot live) && live.PersistentRecord != null)
                        Retire(live.PersistentRecord, now);
                    Retire(record, now);
                    GameServer.Database.SaveObject(record);

                    bool queued = DOLDB<OfflineBotCommandRecord>.SelectObjects(DB.Column("BotId").IsEqualTo(record.BotId))
                        .Any(c => c.CommandType == "Delete" && (c.State == "Pending" || c.State == "Processing"));
                    if (!queued)
                        GameServer.Database.AddObject(new OfflineBotCommandRecord
                        {
                            BotId = record.BotId,
                            CommandType = "Delete",
                            RequestedUtc = now,
                            State = "Pending",
                            RequestedByAccount = requestedBy ?? "name-release",
                        });
                    released++;
                    Log.Info($"NAME_RELEASED bot={record.BotId} name={record.Name} for a new player character");
                }
            }
            return released;
        }

        private static void Retire(OfflineWorldBotRecord record, string now)
        {
            record.IsRetired = true;
            record.Activity = "Deletion requested";
            record.CurrentGoal = string.Empty;
            record.LastUpdateUtc = now;
            record.Dirty = true;
        }
    }
}
