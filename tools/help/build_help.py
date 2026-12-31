#!/usr/bin/env python3
"""Builds the in-game help (help.txt, shipped inside the client's data/ihf.mpk) and installs it.

daoc-divided-linux: our own text, nothing from the retail help. Topic names the client opens by itself
("help", "Tip 1".."Tip 3", "Housing01".."Housing16", "Guild Help Interface") must stay.

  build_help.py                  write help.txt beside this script and check every link
  build_help.py <client folder>  also install it (the original is kept as data/ihf.mpk.orig)
  build_help.py <client folder> --restore
"""
import re
import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE.parents[1] / "tui"))
sys.path.insert(0, str(HERE))
import classes  # noqa: E402

NAV = "[Start Here]    [Bots]    [Commands]    [Emotes]    [Help]"

TOPICS = {
    "help": """This server has player bots you can group, lead and fight beside. Click a [highlighted] word to open its page. Type /help to come back here.

[Start Here] - moving, fighting, dying
[Bots] - finding a group and giving orders
[Commands] - slash commands by subject
[Emotes]
[Stuck or Lost]""",

    "Start Here": """[Movement and Keys]
[Fighting]
[Magic]
[Death and Binding]
[Money and Items]
[Levelling]
[Stuck or Lost]""",

    "Movement and Keys": """Type /keyboard to see and change what every key does. Those settings are the true list if a key below does not match.

M turns the mouse pointer on and off.
The 1 to 0 keys use the slots of your first quickbar.
/sit rests, /stand gets up, /sprint toggles sprinting.
Shift-drag moves a window.""",

    "Fighting": """Click a monster, or target it with F8, then press F6 to start attacking. You keep attacking until one of you dies or you stop.

Drag styles, spells and abilities onto the quickbar to use them.
/assist <name> takes that player's target.
The colour of a monster's name shows how hard it is for your level.

See [Group Orders] to have your bots fight with you.""",

    "Magic": """Get new spells and songs by training at your class trainer. Drag them from your spell list onto the quickbar, then target and press the slot.

Moving or being hit can interrupt a cast.
/buff help lists the buffs you can ask for, /buffme gives you your realm's full set and /buffme group includes your group.""",

    "Death and Binding": """When you die, wait for a resurrection or type /release to return to your bind point.

/bind at a bind stone sets that point.
/pray at your gravestone returns some lost experience.
A bot healer can raise you or the group: say rez in group chat.""",

    "Money and Items": """100 copper make 1 silver, 100 silver make 1 gold and 1000 gold make 1 platinum.

/autoloot on picks up drops near you.
/autosplit sets how a group shares loot and coin.
Target a merchant to buy, or to sell with /sell.
/bank opens your vault from anywhere; /bank account, /bank house and /bank guild open the others.
Crafters can use /repair, /salvage and /craftmacro.""",

    "Levelling": """Visit your class trainer to train. /respec shows your respecs.

/mobs lists monsters at your level.
Target a named guard and type /task for a kill task, or a townsperson for a delivery. /task status shows it, /task abort drops it.
/quest lists your quests and /questguide reads a walkthrough.
/train <line> <level> trains a line to that level.
/xp off stops experience gain, /rp off stops realm points.
/level raises a new character to 20 once you have a level 50.""",

    "Stuck or Lost": """/stuck moves you back to the last safe spot.
/release returns a dead character to the bind point.
/where <name>, with a guard targeted, asks where someone is.
/gloc shows your coordinates.
/cmdhelp lists every command, and /cmdhelp <command> explains one.
/report <message> writes a bug report on this server.""",

    "Bots": """Bots are computer players. They show in /who, chat, invite you and fight as group members.

[Finding a Group]
[Leading]
[Group Orders]
[Bot Commands]
[Classes and Specs]
[Companions]
[Temporary Helpers]
[Raids and Battles]""",

    "Finding a Group": """Call for what you need: type lf healer, lf tank, lf buffer, lf speed or lf dps in say, group, /lfg or realm chat. A free bot within five levels offers to join, changing its spec if the call needs it.

You can name a class or spec: lf cleric, lf merc, lf cursing warlock.

/invite <name> reaches any free bot of your realm. It arrives in your zone after about ten seconds and walks to you.
The group search window lists ungrouped players and bots of your realm within 5 levels of you, anywhere.
/invites off stops bots from inviting you unasked.
/who <class> or /who <level> <level> shows who is on.""",

    "Leading": """When you accept a bot's invite you lead the group and the bots follow you.

/lead takes the lead back.
/lead bot [name] hands it to a bot, which then picks where to go.
/makeleader <name> passes the lead to anyone.
/disband leaves the group.""",

    "Group Orders": """Type these in group chat:

attack - attack my target
assist - follow my attacks and switch with me
hold - defend yourselves and keep healing
regroup - break off and return to me
cc - one caster holds my target; leave it alone
rez - raise fallen members, healers first
pull - bring my target to the group
run - stop fighting, sprint to me and stay close

<name> spec heal, <name> spec dps or <name> spec tank - that bot changes its build, weapons and job, if its class can. Not during a fight.

/order does the same as a command. /pull orders the pull.
More choices are in [Bot Commands].""",

    "Bot Commands": """/bots hunt - tanks and attackers find their own fights nearby
/bots attack - attack your target now
/bots camp [off] - gather here, or end the camp
/bots follow [name] - come back to you
/bots stay [name] - hold the spot
/bots stance aggressive|defensive|passive [name]
/bots assist <member|me> [name] - whose target to take
/bots role heal|fight|auto [name] - how a healer behaves
/bots adds on|off|auto [name] - kill extra monsters first
/bots status - who follows you
/bots orders - each bot's current settings
/bots why [name] - what a bot is doing and why
/bots report [name] - what each bot did last fight
/lswhy [name] - why a bot said what it said""",

    "Companions": """Companions are other characters from your own account brought into your group. They keep what they earn.

/companion - menu of your characters
/companion <name> - summon or send home
/companion <name> <class> - choose a class for a new one
/companion build <name> - choose its training build
/companion spec <name> - spend its points by hand
/companion respec <name> <line|all> - free respec
/companion list
/companion dismiss <name|all>

/aggressive and /defensive set how companions engage.""",

    "Temporary Helpers": """/spawn opens a menu of classes and creates a temporary helper.
/spawn <class> <spec> creates one directly.
/spawn specs lists the choices.
/classes lists your realm's classes and their group roles.
/grind has temporary companions pull while you stay put; /grind stop ends it.""",

    "Raids and Battles": """Raids happen only when you ask.
/raid 40 or /raid 80 opens a level 50 companion raid.

/wavestart [waves] - hold your spot against waves of enemy bots; /wavestop ends it
/defstart [realm] [keep] - call a large attack on a keep your realm holds; /defstop ends it
/battlegroup (/bg) - battle group options
/relics and /realm show the state of the war.""",

    "Commands": """[Chat Commands]
[Grouping Commands]
[Guild Commands]
[Character Commands]
[Travel Commands]
[House Commands]
[Games and Pastimes]
[Bot Commands]
[Emotes]

/cmdhelp lists everything the server accepts.""",

    "Chat Commands": """/say (/s) - people near you
/yell (/y) - a wider area
/whisper - your target, close by
/send <name> (/tell, /t) - a private message
/group (/g) - your group
/guild (/gu) - your guild; /o officers, /as alliance
/broadcast (/b) - your zone
/region - your region
/faction - your realm, players and bots
/trade and /lfg - region trade and group calls
/chat (/c), /chatgroup (/cg) - chat groups
/advice, /advisor - help channel
/friend <name>, /ignore <name>
/afk, /anonymous, /roleplay on|off""",

    "Grouping Commands": """/invite <name>
/disband
/makeleader <name> (/m)
/lead and /lead bot [name]
/autosplit
/groupsort switch <#> <#> - reorder the group
/allrelease - your dead bots release and come back
/assist <name>
/groundassist, /target <name>

See [Finding a Group].""",

    "Guild Commands": """/guild (/gu) <message> - guild chat
/o - officer chat
/as - alliance chat
/gc - guild management commands; /cmdhelp gc lists them""",

    "Character Commands": """/stats, /statsanon
/played, /rested, /xpstats on|off
/lastname <name>
/settitle <number> - choose your title
/switch 1h|2h|offhand|range <slot> - swap a weapon from your backpack
/password <old> <new> - change your account password
/hardcore on - if you die afterwards the character is deleted
/setwho class|trade
/helm, /hood, /cloak - show or hide
/combatstats on|off - detailed combat log
/cancelstyle
/backupstyle set|clear
/range, /checkconcolor - about your target
/lore - places and bosses of your realm
/ml - Master Levels
/mithril - Mithril balance and store""",

    "Travel Commands": """/stables - horse routes of your realm
/summon and /dismount - your mount
/boat <option> - boat commands
/flight - take off or land on a flying mount
/faceloc x y - turn toward a spot""",

    "House Commands": """/house - information about your house
/housefriend - invite players to it
/houseface - point toward a house
/boot <name> - remove a visitor
/bank house [1-4] - house vaults
/rent personal|guild <gold> - pay rent
/bountyrent - pay rent with bounty points
/knock""",

    "Games and Pastimes": """/fish - fish facing open water; /fish pole gives a pole, /fish stop ends, /fish spots and /fish go <number> travel
/duel - duel another player
/random <number>, /roll
/shuffle, /deal, /held, /show, /discard - cards
/vote""",

    "Emotes": """Type the word with a slash, for example /wave.

/angry /bang /beckon /beg /blush /bow /charge /cheer /clap /confuse /cry /curtsey /dance /dismiss /doh /drink /flex /hug /induct /kiss /laugh /lookfar /mememe /military /no /point /ponder /present /raise /rofl /rude /salute /shiver /shrug /slap /slit /smile /stagger /stench /surrender /sweat /taunt /victory /wave /worship /yawn /yes
/howl /diabolical /brandish /startled /talk /monty /loco /cower

/emote <text> (/em) writes your own.
/horse <emote> makes your mount act.""",

    "Guild Help Interface": "See [Guild Commands].",
    "Tip 1": "Welcome. Type /keyboard to see your keys and /help for the help pages. Start with [Start Here].",
    "Tip 2": "Need company? Type lf healer or lf tank in chat, or see [Finding a Group].",
    "Tip 3": "If you die, type /release, or wait for a resurrection. See [Death and Binding].",
}
TOPICS.update({f"Housing{n:02}": "See [House Commands]. Speak to the housing merchants in your realm's housing zone."
               for n in range(1, 17)})

ALWAYS_OPENED = {"help", "Tip 1", "Tip 2", "Tip 3", "Guild Help Interface"} | {f"Housing{n:02}" for n in range(1, 17)}


TOPICS.update(classes.topics())


def text():
    pages = []
    for name, body in TOPICS.items():
        pages.append(f"{{{name}}}\n\n{NAV}\n\n\n{body}\n\n\n")
    return "".join(pages).replace("\n", "\r\n").encode("ascii")


def check():
    names = {n.lower() for n in TOPICS}
    links = set(re.findall(r"\[([A-Z][A-Za-z ]+)\]", NAV + "".join(TOPICS.values())))
    missing = sorted(l for l in links if l.lower() not in names)
    assert not missing, f"links without a page: {missing}"
    assert ALWAYS_OPENED <= set(TOPICS), "a page the client opens by itself is gone"


def main(argv):
    check()
    data = text()
    (HERE / "help.txt").write_bytes(data)
    print(f"help.txt: {len(TOPICS)} pages, {len(data)} bytes")
    if not argv:
        return
    import client_patch
    target = Path(argv[0]) / "data" / "ihf.mpk"
    backup = target.with_name(target.name + client_patch.BACKUP)
    if "--restore" in argv:
        target.write_bytes(backup.read_bytes())
        print(f"restored {target}")
        return
    if not backup.exists():
        backup.write_bytes(target.read_bytes())
    target.write_bytes(client_patch.with_member(backup.read_bytes(), data, "help.txt"))
    print(f"installed into {target} (original: {backup.name})")


if __name__ == "__main__":
    main(sys.argv[1:])
