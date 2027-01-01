# Offline DAoC quick commands

These are the everyday Offline DAoC commands, not the exhaustive list of every
inherited game/server command. They are registered for normal players in this
release; some still have level, target, party or state requirements.

## Launcher bot generation

Click **+ Lv.1**, **+ Lv.20** or **+ Lv.50** under a faction to create bots for that faction.
**+ Lv.20** makes bots at a random level from 20 to 24, the Thidranki battleground bracket; they go
there for the **Battlegrounds %** share set for Levels 20–49 on the Bot Goals Setting tab. At their first
login the server gives them plain merchant armour and weapons for their level, free; **+ Lv.1** bots still earn theirs.
Hold **Ctrl** for **+100 bots** per click, or **Shift** for **+10**. Without a
modifier, create one bot. Start small and increase population for your PC's capacity.

## Travel and finding mobs

| Command | What it does |
|---|---|
| `/tele X` | Teleport to a gamebot; replace X with its name. You can also right-click bot names in the launcher to teleport. |
| `/mobs X` | List mob names at a level; replace X with the level number. |
| `/tele mob X` | Teleport to a mob spawn; use the mob's exact name for X. Dungeon targets use the configured entrance approach where applicable. |
| `/tc` | Teleport to your realm's Realm Exchange NPC. |
| `/stables` | List every stablemaster horse route in your realm, one page at a time, including the neutral dragonfly, gryphon and wyvern routes. `/stables X` shows page X. |
| `/stables classic` | Jump to your realm's Classic stable routes. |
| `/stables si` | Jump to your realm's Shrouded Isles stable routes. |

## Companion groups, grinding, and raids

To pull back to camp, stand where you want the party and type `/bots camp`. Draw the enemy back yourself. Companions defend the area within 700 units and can also defend themselves or a groupmate there against a more distant attacker. Explicit orders such as `/order attack` or `/pull` can send them out. A personal `/bots stay` holds each bot's own position instead. Camp ends when you regroup, start hunting or grinding, change groups or regions, mount up or die.

| Command | What it does |
|---|---|
| `/fish` | Face open water with a fishing pole and cast your line; you keep casting after each catch until you move or type `/fish stop`. `/fish active` makes you reel in each bite yourself (type `/fish` within 4 seconds), `/fish stats` shows your skill and best catch, `/fish pole` gives you a pole if you have none. `/fish craft` lists the better poles and camp kits you can make and `/fish craft <number>` makes one; use a camp kit from your backpack to make camp, and `/fish camp` / `/fish camp break` show or pack it up. `/fish spots` lists fishing spots and `/fish go <number>` travels to one in your realm; `/fish mark <name>` saves the shore you stand on (facing water) as a new spot and `/fish unmark <number>` removes one you marked. |
| `/grind` | Start automated grinding with a companion-bot group, including for AFK use. |
| `/bots camp` or `/order camp` | Gather available companions around your current position. Repeat to move camp. Camping stops hunt and grind. |
| `/bots camp off` or `/order follow` | Break camp and preserve individual stays. Use `/bots follow <name>` to release just one bot. |
| `/bots status` | See which bots are at camp, staying put, following or catching up. |
| `/bots order` or `/order` | List temporary fight orders for your own grouped companions. Passive companions and those on `/bots stay` keep their orders. |
| `/order attack` | Focus the selected enemy. Changing your selection leaves the focus in place. |
| `/order assist` | Follow your attacks as you switch enemies. Your saved `/bots assist <member>` preference resumes afterward. |
| `/order hold` | Allow self-defense and healing. Use `/bots stay` to hold a position. |
| `/order regroup` | Break off and come back. A companion in danger can defend itself. |
| `/order cc` | Select an enemy. One caster tries to mesmerize, stun or root it. Other companions leave that target alone. |
| `/order rez` | Raise nearby fallen group members, starting with healers. |
| `/order cancel` | End the temporary order early. Use `/bots orders` for status and `/bots follow` to call everyone back. |
| `/pull` | Order your companion group and pets to engage your selected enemy. When possible, a tank makes first contact before the rest of the group joins the fight. |
| `/train <line> <level>` | Train a specialization to the chosen level using your available specialization points. Select a valid trainer for your class first. |
| `/spawn` | Open the menu of valid companion bots to summon. |
| `/spawn X` | Summon a companion by class name instead of using the menu; useful for macros. Its build (spec) is random. |
| `/spawn specs` | Open a menu of every class of your realm with its builds, for example Healer (Mending), Healer (Augmentation), Healer (Pacification). Each build is named after the spec line it trains highest. |
| `/spawn X Y` | Summon class X with spec Y, written in full as `/spawn specs` shows it, for example `/spawn healer augmentation`; useful for macros (`/macro aug /spawn healer augmentation`). |
| `/raid 40` | Admin only. Enable a 40-member companion raid. Use **before** `/spawn`. Requires level 50; the total includes you. |
| `/raid 80` | Admin only. Enable an 80-member companion raid. Use **before** `/spawn`. Requires level 50; the total includes you. |
| `/aggressive` | Companions automatically engage what you attack, while retaining defensive reactions. |
| `/defensive` | Companions stay near you and engage nearby threats, letting you pull mobs back to the group; useful for harder content. |
| `/buffme` | A full set of your realm's buffs for 60 minutes (stats, armor, acuity, haste, regeneration), free. `/buffme group` also buffs your companions and pets. |
| `/wavestart` | Admin only. Hold your spot against waves of enemy-realm bots (4, 8, 12... at your level, 25 waves). `/wavestart 10 mid` sets the waves and the realm; `/wavestart status`; `/wavestop` ends it and removes the bots. Needs a place where enemy realms can fight you (frontier, battleground). |
| `/defstart` | Admin only. 200 level 50 enemy bots with siege engines attack the nearest keep your realm holds, in waves of 40, for up to 60 minutes. `/defstart hib Caer Benowyc` picks the attacker and the keep; `/defstart status`; `/defstop` calls it off and removes the bots and engines. One at a time. |

`/spawn 40` and `/spawn 80` are **not** the raid-size commands. Use `/raid` first.
The aggressive/defensive commands control your companions, not autonomous gamebots.
The `/raid` command does not implement Darkness Falls raid AI. In the v0.32/
v0.32b Darkness Falls Beta, Legion, the hardest level-70+ encounters,
unreachable flying targets, and unverified routes are excluded from ordinary
autonomous bot goals.

For the complete advanced reference, see **ALL SERVER COMMANDS.txt** inside the
download. That file separates normal-player, GM and administrator registrations.
