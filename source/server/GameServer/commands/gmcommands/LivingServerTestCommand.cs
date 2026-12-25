using System;
using System.Collections.Generic;
using System.Linq;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;

namespace DOL.GS.Commands;

// /lstest, the GM's tool for checking Living Server in game (owner 2026-10-28: "a GM test of Leeroy and more of the chat
// and memory"). Each subcommand makes one feature's next moment due now, so it runs through the feature's own code with
// its own lines, checks and logging; nothing is faked. It works in the GM's realm and around the GM.
[CmdAttribute(
    "&lstest",
    ePrivLevel.GM,
    "Fire a Living Server moment now, to check it in game",
    "/lstest list - every part, on or off",
    "/lstest debate - the next /faction debate starts now",
    "/lstest rumour - a rumour about a rare named in this region",
    "/lstest tale [boss] [raid] | fireside - the realm's storyteller tells a tale in /faction now (of that boss: legion, golestandt, ...; with raid: the rumour after it is the raid, when it can form); fireside: sit down in a boss's place with a gamebot in your group and a groupmate tells the short one",
    "/lstest holiday <name|off> - bots treat today as that holiday (newyear valentines stpatricks aprilfools easter midsummer halloween thanksgiving christmas)",
    "/lstest raid [dragon] [alb|mid|hib] - a realm's automatic raid opens now, sized to its free level 50s (launcher raids need 300)",
    "/lstest lore - which lore place you are in; its first-entry, area and lair lines may show again (atmosphere lines)")]
public sealed class LivingServerTestCommandHandler : AbstractCommandHandler, ICommandHandler
{
    public void OnCommand(GameClient client, string[] args)
    {
        GamePlayer gm = client.Player;
        eRealm realm = gm.Realm;
        string sub = args.Length > 1 ? args[1].ToLowerInvariant() : string.Empty;
        string arg = args.Length > 2 ? args[2].ToLowerInvariant() : string.Empty;
        string why;
        switch (sub)
        {
            case "list":
                List(client);
                return;
            case "debate":
                Scene(client, realm, "", "a debate");
                return;
            case "tale":
                if (Off(Properties.BOT_LIVING_TALES, "bot_living_tales") is string talesOff)
                    Say(client, talesOff);
                else
                {
                    // "/lstest tale golestandt raid": the rumour after it is the raid, without the roll, when the raid can form.
                    bool raid = args.Length > 3 && args[^1].Equals("raid", StringComparison.OrdinalIgnoreCase);
                    string[] words = args.Skip(2).Take(args.Length - 2 - (raid ? 1 : 0)).ToArray();
                    string about = words.Length > 0 ? string.Join(' ', words) : null;
                    string loreId = about == null ? null : AutonomousTales.RequestedLore(about,
                        LoreBible.Current.Bosses.Select(boss => (boss.Id, LoreBible.NamesOf(boss.Name, boss.Id, boss.Aliases)))
                            .Concat(AutonomousTales.Legends.Select(legend => (legend.Key, (IEnumerable<string>)legend.Value))));
                    if (!AutonomousTales.TryStart(realm, loreId, null, out string noTale))
                        Say(client, $"No tale: {noTale}.");
                    else
                    {
                        string noRaid = raid ? AutonomousTales.AskRaidRumour(realm, loreId) : null;
                        Say(client, $"The realm's storyteller is asked for a tale in /faction{(loreId != null ? " (" + loreId + ")" : "")}; it starts within a few seconds." +
                            (!raid ? "" : noRaid == null ? " The rumour after it will be the raid, if the raid can still form then."
                                : $" The rumour after it will be the raid if it can form then; right now it cannot: {noRaid}."));
                    }
                }
                return;
            case "fireside":
                if (Off(Properties.BOT_LIVING_TALES, "bot_living_tales") is string firesideOff)
                    Say(client, firesideOff);
                else
                {
                    AutonomousTales.ForgetFiresides(gm);
                    Say(client, "Fireside tales forgotten for today. Sit down out of combat, in a group with a gamebot, in a place that has a tale (a dragon's zone, an epic dungeon, Darkness Falls, Summoner's Hall): a groupmate tells it within ten seconds.");
                }
                return;
            case "rumour":
            case "rumor":
                if (Off(Properties.BOT_LIVING_RUMOURS, "bot_living_rumours") is string rumoursOff)
                    Say(client, rumoursOff);
                else
                    Say(client, AutonomousRumours.TellNow(gm, out string about) ? $"A bot tells /faction about {about}." : $"No rumour: {about}.");
                return;
            case "holiday":
                Holiday(client, arg);
                return;
            case "raid":
            {
                // In-game check 2026-10-28: Albion's level 50s were all at keep sieges, so another realm's raid may be the one to watch.
                string[] words = args.Skip(2).Select(a => a.ToLowerInvariant()).ToArray();
                eRealm raidRealm = words.Contains("mid") ? eRealm.Midgard : words.Contains("hib") ? eRealm.Hibernia
                    : words.Contains("alb") ? eRealm.Albion : realm;
                Say(client, AutonomousRealmRaid.StartAutomaticForTest(raidRealm, words.Contains("dragon"), out why)
                    ? $"{GlobalConstants.RealmToName(raidRealm)} raid opened: {why}. Watch the launcher's Realm Events tab."
                    : $"No {GlobalConstants.RealmToName(raidRealm)} raid: {why}.");
                return;
            }
            case "lore":
                Say(client, LoreAtmosphere.TestHere(gm));
                return;
            default:
                DisplaySyntax(client);
                return;
        }
    }

    private static void Scene(GameClient client, eRealm realm, string topic, string what)
    {
        if (!AutonomousBotVoices.Enabled || !AutonomousBotDebates.Enabled)
        {
            Say(client, "Bot voices or debates are off (bot_voices, bot_debates).");
            return;
        }
        // "" is any debate.
        bool started = AutonomousBotDebates.StartSoon(realm, string.IsNullOrEmpty(topic) ? null : topic, out string why);
        Say(client, started ? $"{char.ToUpper(what[0])}{what[1..]} starts in /faction within a few seconds, if enough bots of your realm are free to play it." : $"Not now: {why}.");
    }

    private static void Holiday(GameClient client, string name)
    {
        if (name is "" or "off")
        {
            AutonomousHolidays.TestDate = null;
            Say(client, $"Bots go by the real date again ({DateTime.Now:yyyy-MM-dd}).");
            return;
        }
        DateTime? day = AutonomousHolidays.DayOf(name, DateTime.Now);
        if (day == null)
        {
            Say(client, "Holidays: " + string.Join(" ", AutonomousHolidays.Names));
            return;
        }
        AutonomousHolidays.TestDate = day.Value.Date.AddHours(DateTime.Now.Hour).AddMinutes(DateTime.Now.Minute);
        Say(client, HolidayHint(name, day.Value));
        if (!AutonomousHolidays.On)
            Say(client, "Holiday chatter is off (bot_living_holidays).");
    }

    /// <summary>What /lstest holiday tells the GM to say: the holiday's own wish ("happy new year"), as bots read it. Pure.</summary>
    public static string HolidayHint(string name, DateTime day)
    {
        string wish = AutonomousHolidays.Wish(name);
        string say = wish == null ? "Wait for their own lines" : $"Say \"{wish}\" in /faction, or wait for their own lines";
        return $"Bots treat today as {day:yyyy-MM-dd} ({name}) until /lstest holiday off or a restart. {say} (about one line in five on the day).";
    }

    private static void List(GameClient client)
    {
        foreach (string line in ListLines())
            Say(client, line);
    }

    /// <summary>The /lstest list lines: every part and its switch. Pure but for the settings it reads.</summary>
    public static string[] ListLines() =>
    [
        "Living Server parts (on/off):",
        $"  voices {OnOff(AutonomousBotVoices.Enabled)}, debates {OnOff(AutonomousBotDebates.Enabled)}, tells {OnOff(Properties.BOT_VOICES_TELLS)}",
        $"  rumours {OnOff(Properties.BOT_LIVING_RUMOURS)}",
        $"  tales {OnOff(Properties.BOT_LIVING_TALES)}, tale raids {OnOff(Properties.BOT_LIVING_TALE_RAIDS)}",
        $"  atmosphere lines {OnOff(Properties.LIVING_ATMOSPHERE_LINES)}, cosmetics {OnOff(Properties.BOT_COSMETICS)}",
        $"  holidays {OnOff(AutonomousHolidays.On)} (today: {(AutonomousHolidays.TestDate is DateTime d ? d.ToString("yyyy-MM-dd") + ", test date" : DateTime.Now.ToString("yyyy-MM-dd"))})",
    ];

    private static string OnOff(bool on) => on ? "on" : "OFF";

    private static string Off(bool on, string setting) => on ? null : $"That part is off ({setting}); turn it on in the launcher's Living Server tab.";

    /// <summary>When a line asked for now really reaches /faction (live test 2026-11-08: "within a second" came 4.5 minutes later).</summary>
    private static string WhenFaction(eRealm realm) =>
        AutonomousBotDebates.IsRunning(realm) ? "once the scene playing in /faction now is over"
        : !AutonomousBotChatCoordinator.FactionRoom(realm) ? "as soon as /faction has room under its ceiling (it waits up to three minutes; LIVING_FEATURE_DROPPED in the log if it gave up)"
        : "within a few seconds";

    private static void Say(GameClient client, string text) =>
        client.Out.SendMessage(text, eChatType.CT_System, eChatLoc.CL_SystemWindow);
}
