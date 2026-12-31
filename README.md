# daoc-divided-linux

A portable **Linux server build of [DividedRealms](https://github.com/rambodolphin13/DividedRealms)**: a free, offline
Dark Age of Camelot world with every modern class, Master and Champion Levels, mounts, and a world full of bots that level,
talk and fight for the frontiers on their own, and raid with you. DividedRealms is a Windows package; this project turns its server into one self-contained
folder that runs on Linux (including SteamOS / Steam Deck), with a terminal admin screen to run it.

You play with the **original retail 1.130 client**. No game files are included in this project.

> **Status: development. Based on DividedRealms DR-dev-0.1p (2026-12-18), with parts of 0.1q ported by hand.** The server builds
> and runs on Linux, with unit tests. In-game testing of this project's changes is still limited: much of the bot work below has
> only unit tests or runs without a player. The six expansion classes and the battleground bracket bots were played with the
> earlier DR-dev-0.1a build. See [Known gaps](#known-gaps).

## Highlights

Bots are where this project differs most from DividedRealms:

- **Group like you mean it:** you lead, `pull` brings a monster to the group, `run` gets everyone out, and bots train and check their gear as they level.
- **A big world on small hardware:** far-away bots are simulated instead of played, and still show in `/who`, chat and invite you.
- **Battlegrounds and frontiers that move:** parties from solo to eight, occasional keep attempts, third-realm ambushes, and keeps that change hands while you are elsewhere.
- **Raids on your terms:** they start only when a player calls one.
- **Less noise:** many of the simulated-personality features are gone.

Details, with what each change costs, are in [Our changes to bots and server load](#our-changes-to-bots-and-server-load).

## What is in this version

DividedRealms DR-dev-0.1p, plus the Linux layer and our own changes:

- **From DividedRealms (see their [changelog](CHANGELOG.md)):** fishing (own rod model, camps, cooking, `/fish`); gamebots that
  craft and trade crafted gear; guild merit and dues for bots you invite; faster power regeneration; bots with player-like armor;
  safer world-database saving with daily backups; relic carriers that keep the relic across regions; many bot AI and loot-table fixes.
- **Added here:** the terminal admin screen, portable Linux packaging, world updates on start, the client patch toggle and
  `launcher.bat`, the [battleground bracket bots](#battleground-bracket-bots-new-in-this-project), the "no players, no bots" rule,
  the load governor, merchant camps outside Castle Sauvage, Svasud Faste and Druim Ligen, and the bot changes below.

## What is different from DividedRealms on Windows

| | DividedRealms (Windows) | daoc-divided-linux |
|---|---|---|
| Server | Windows package, .NET | The same server code, built for Linux, **fully portable** (.NET bundled) |
| Control | Windows launcher (WinForms) | **Terminal admin screen** (`./daoc-admin`) and a command line, no GUI toolkit needed |
| Client | Launcher copies your install and patches the copy | **Client tab** switches two files in your client between patched and original; no copy |
| Starting the game | Launcher button | A generated **`launcher.bat`** that you run with your own Wine setup |
| Godot "new client", Passport Desk (bring a character to a friend's world), Host/Join Friend | Included | **Not included** (Windows launcher features, left out on purpose) |
| Updates | Launcher applies world updates in place | `daoc-server.sh start` applies them automatically, with a backup (see [Upgrading](#upgrading)) |

The classes, world data and navmeshes are DividedRealms' own, and so is most of the game logic. The bots and the server's load
handling have been changed a lot (next section), so newer DividedRealms versions are now ported by hand, one change at a time.
Our edits to their files are marked `daoc-divided-linux` in the source where practical; see [UPSTREAM.md](UPSTREAM.md).

## Our changes to bots and server load

**Our goal is a world that still feels reasonably alive, runs much lighter and carries less bloat.** DividedRealms aims for very
lifelike player bots. We give up some of that realism on purpose: far-away bots are approximated, several simulated-personality
features are gone, and bots share travel routes. We think the gains outweigh it, and the social side that matters when you play
is still there. Near you they are full bots: they group, fight, siege and raid with you.

The numbers below come from short test runs on one machine (a Steam Deck), mostly without a player. Switches are server
properties (Options tab or `./daoc-admin options`). **†** marks changes not yet tried in game.

### Playing with your bots

| Change | What you gain | What it costs |
|---|---|---|
| Lifetaps and Stormforged strikes capped at 25% health return in PvP † (`pvp_lifetap_return_cap`) | Lifetap casters can be worn down | Their spell descriptions still show the full percentage |
| Bots sometimes **hesitate in PvP** before a spell or ability (20%, up to 1 s; 40%, 0.5-1.5 s under attack) † | time to react, and no instant answer to everything | enemy and friendly bots alike heal and cure later at times |
| Bots **remember crowd control** instead of knowing immunity, and aim Nearsight at casters and archers † | they can be caught out as players are | a wasted cast now and then, on both sides |
| Healers **watch who is attacked**, and casters and healers **back off** from attackers in PvP † | the one being trained is healed sooner; a stun or root buys distance | your own group's casters move about too |
| Tanks defend against enemy players and bots † | Guard and Intercept work against a melee train, not only monsters | Kills on a guarded target are slower |
| **You lead**: accepting a bot's group invite makes you the leader and the bots follow (`/lead bot` hands it back) † | you decide where to go | the bots no longer pick the camp for you |
| **"pull"** (or `/pull`): ranged members shoot the monster in while melee wait; with none, one melee body pulls † | a pull brings the monster to the group | ordinary groups only; raids pull as before |
| **Pets as on live**: Bonedancer commanders hold up to three minions (two from 30, three from 45; 82% of level); healing pets heal the group's pets too, from 75% health † | fuller pet groups that keep each other up | a third minion per Bonedancer is more for the server to run (not measured) |
| **Lasting mushrooms**: an Animist keeps four turrets (plus the main pet) until leaving the area; a fifth replaces the oldest † | no more replanting every two minutes | fewer at once than before; turrets left behind stay active |
| **Honest trade channel**: bots only advertise what they have listed on the Realm Exchange, with its price † | what you read in /trade can be bought | a much quieter trade channel |
| **Loose following**: group bots stay put until you move a few steps away, each with its own short reaction time, and turn smoothly to watch you | they stop mirroring every step you take | they trail you a little |
| **Group finder** (`/cgf`): tick your roles and press Search; free bots within five levels fill your group, one every 10 seconds † | a balanced group without asking around | needs the game files set up again; you wait while it fills |
| **"run"** in group chat: bots break off, sprint to you and stay with you † | get out of a bad fight together | they do not fight back for at least 10 seconds unless you attack or give an order |
| **Group Search window** lists every ungrouped player and bot of your realm within 5 levels, wherever they are, with MSG and INVITE buttons (needs the game files set up again) | find a group without guessing names | a longer list, and a far bot takes a while to reach you |
| **"lf <class or role>"** (`lf healer`, `lf cursing warlock`; say, group, `/lfg` or realm chat): a free bot within five levels offers to join, and switches spec if the call needs it † | the group member you need, asleep or awake | bots respec for free |
| **`/invite` reaches any free bot of your realm**: after about 10 seconds it appears at a bind stone or teleporter in your zone and walks over, or beside you if there is no way † | no meeting up first | distance no longer matters |
| "any lfg?" is answered by a bot within two levels † | you can recruit from chat | none known |
| Bots in your group **train as soon as they level**, and their level-up shows on screen † | new spells and songs at once | they skip the trip to the trainer |
| Bots below 50 get a chance of **better merchant gear** at login and on level-up † (`bot_level_gear_chance_percent`, 50) | they keep up without hunting for loot | gear is partly given, not earned |
| Melee and ranged **critical hits on bots** are capped as on players † | bots are no longer easier to crit than you | crits against bots hit less hard |
| Lines about power, sitting and camps need the bot to be in that state † | no "oom" at full power | a slightly smaller pool of lines |
| The map shows only your group, battlegroup and raid † | a readable map | you no longer see where other bots are |

### Battlegrounds, frontiers and raids

| Change | What you gain | What it costs |
|---|---|---|
| **Battleground parties** (solo to eight): grind or roam; keep attempts, defence and third-realm strikes use random shares | In a 5-minute Thidranki run with 120 bots: parties formed, monsters were fought, one attack of 21 reached the keep, TPS 100% at the end | Small shares can be under the 8 needed, and those bots roam instead |
| **Keep attempts are occasional** (`bot_battleground_keep_chance_percent`, 18): each realm decides every 5-15 minutes, else its bots roam | Battlegrounds are not one endless siege | Keeps change hands much less often |
| Stealthers alone or with other stealthers stay hidden in battlegrounds and frontiers † | they travel unseen | you find fewer of them |
| **Sleeping bots take frontier keeps** (`bot_sim_keeps_enabled`) when one realm clearly outnumbers the others there | the frontier changes while you are away | a simple count, not a real siege |
| **Raids only when a player calls one** (`/raid`, or whisper "raid" to your King for 200 gold, refunded if it never forms) † | nothing runs without you | no raids happen on their own |
| **Raid loot**: players get 25% of the drops and gold each, up to 100% for four or more † | a predictable share | a lone player can get nothing from a small drop |
| A realm holding **every relic** gets a one-time realm point bonus † (`all_relics_bonus_percent`, 25) | a reason to take them all | only players online at that moment |

### A world that keeps moving

| Change | What you gain | What it costs |
|---|---|---|
| **Level spread and recycling** (`bot_recycle_enabled`, on): spare level 50 bots start again lower, with a new name and class | bots at every level, with a usable class mix | a recycled bot is gone; only a few named level 50s per realm, your friends and bots in your guild are permanent |
| **Bots gather at your level** (`bot_recycle_near_player_percent`, 25): sleeping bots are reset, one a minute, until about a quarter of your realm is within five levels of you † | there is someone to group with | the level spread bends towards you; those bots are new characters |
| **Level 50 gear and realm ranks** vary per bot | some opponents are clearly stronger than others | fights are less even |
| Bots recruited into your **guild stay for good** (up to 25) | a roster you can rely on | they are never recycled or renamed |
| Ordinary first names, small idle movements, horse speed for travelling bots (`bot_horse_enabled`, off) | a more natural world | horses are speed only; no horse is drawn |

### Fewer bots and monsters in memory

| Change | What you gain | What it costs |
|---|---|---|
| **Level of detail** (`bot_lod_enabled`, on): a bot far from every player logs out and lives on as a saved record | Large bot rosters cost little: no thinking or pathfinding for far bots | A far bot's life is approximated, not played |
| **Far-bot simulation** (`bot_sim_enabled`, on): records walk the travel network to camps and fronts, fight, rest, die, skirmish, roam battlegrounds and take keeps | The world keeps moving; a bot logs in where it would be | Simple rules; walking is by speed and distance along the network (straight where there is none), with no teleporters, horses or dungeons |
| **Sleeping bots stay social**: `/who`, friends, tells, invites, `/region` and guild chat | The world does not look empty | Short prepared lines, not the full bot chat |
| **Lazy monsters** (always): plain monsters exist only near a player or bot | 143,000 monsters at start became 24,000; idle memory 2.6 GB instead of 4.5 GB in a test with 18 bots | Monsters are recreated when someone approaches; quests and keeps with it are not play-tested |
| **Navmesh tile streaming** (always): only the map tiles near a route are loaded | Idle memory 4.5 GB instead of 7.6 GB | Long route searches get slower; in a 210-bot siege the game loop ran at 75-90% of its rate (measured before the travel changes below) |

### Bot travel

| Change | What you gain | What it costs |
|---|---|---|
| **Travel network** (built in): walks follow prepared paths joining teleporters, stables, borders, keeps and hunting camps | Cheap long walks; checked on the real map files, 21,823 of 21,826 hunting camps can be reached from teleporters and zone entrances (23 camp spots moved up to 700 units to walkable ground, 37 camps dropped) | Bots walk the same lines; the data file grew from 27,000 to 50,000 waypoints (a route lookup takes 0.11 ms instead of 0.09) |
| **No long searches by bots** (`navmesh_bot_long_search_distance`, 6000; 0 = off): in a zone with a network a bot never searches a long way, it follows the network | In a 210-bot siege, 25 of 2,909 bot searches were expensive (6,000 units, 500 map tiles or 20 ms) | A place the network does not reach is out of bounds for a long walk |
| **Approach spots searched over several turns**: picking where to stand at a gate, trainer or merchant no longer happens in one go | In a 61-bot login run the worst bot turn was 0.47 s (0.66-0.94 s in earlier traced runs) | A bot may stand still for a moment before walking |
| **Roads first** (`route_roads_first_distance`, 6000) and reuse of each road leg | Fewer wide map searches | Routes can be a little longer than the shortest one |
| **Bot search cap** (`navmesh_bot_search_pad`, 8; 0 = off): a bot's failed route check stops loading more of the map | Without a server, the worst 500-unit check fell from 879 to 94 ms in one zone and from 1,013 to 121 ms in another. | A few long routes that only a much wider load would find now count as unreachable (2 of 20 in one zone tested, none in five others) |
| **Saved camp points** (`data/camp-points.txt`): the walkable spot of each hunting camp is kept between starts | In a test with 15 bots, path searches in the first 4.5 minutes fell from 184,000 to 20,000 and the first camp list was ready in about 60-70 s instead of 113 s | The first start still does the full work. Delete the file after changing navmeshes by hand |
| **Fewer server freezes**: sleeping monster areas are read a slice at a time, and the memory cleanup runs in the background, only when memory has grown | In startup runs the worst freezes went from 4.7 s to under 2 s, and the memory-cleanup freezes of 1-2 s stopped | The first camp list is ready a little later; a rare slow route search can still pause the server for a few seconds |
| **Fewer wasted searches at zone crossings**: once one spot by a crossing is out of reach, the spots next to it are not searched | No bot turn over 1 second in the last siege test (there were turns of 1-1.4 s just before) | None known |
| **New Frontiers closed** | No bot or player ends up in zones without navmeshes | New Frontiers cannot be visited (GMs excepted) until meshes exist |

### Simpler brains, and what we removed

| Change | What you gain | What it costs |
|---|---|---|
| **Short login ramp** with level-of-detail bots: at most 2 minutes after a server start instead of 15 | bots around you are there sooner | more logins per minute right after a start; in one 61-bot test single bot turns still took up to 0.9 s |
| **Each bot picks its own next activity** from the goal percentages; no population balancing | simpler and less code | the share of bots per activity follows the percentages only on average, and can drift with few bots |
| **Camp memory and monster lessons** removed | simpler camp choice | bots can keep returning to a camp that is often empty or deadly |
| **Bot personalities** removed | simpler planning and chat | bots differ less |
| **Bot quests** removed | less code and load | bots level by hunting only; player quests are unchanged |
| **Removed**: login schedule, breaks and linkdeads, rage quits, goodbyes, bonds and grudges, nemeses, memory of you, follow-up messages, server firsts, player reputation, storylines, Leeroy, roleplayers, gold spammers, beggars | less load and less noise | much less of DividedRealms' simulated server life |
| **Companions** (`/spawn`, `/companion`) need a GM or Admin account | no private army in the frontiers | ordinary players lose them |
| `/buffme` (free full buffs) is off (`buffme_enabled`) | buffs are not free | you have to get them in the world |

### Server protection

"No players, no bots" and the load governor are described under [Keeping the server light](#keeping-the-server-light).

## Quick start

### 1. Build it (one script)

```bash
./build.sh
```

That is all you need. When it finishes, `dist/daoc-divided/` is a complete, ready-to-go server (world, navmeshes, admin screen,
everything) and you start it with one command (step 2). The script does the setup for you:

- **With distrobox installed** (preinstalled on SteamOS): it creates an Ubuntu 22.04 container named `divided-box` with its own
  home under `~/boxes/divided-box-home`, installs the build tools and the .NET 10 SDK inside it, and builds there. Your system
  stays untouched, and the result runs on any x86-64 Linux with glibc 2.34 or newer.
- **Without distrobox:** it builds on your system. It needs `cmake`, `g++`, `make`, `curl`, `python3` and `xz` (it tells you the
  install command for your distro if one is missing). If you have no .NET 10 SDK it installs a **private one inside this folder**
  (`.cache/dotnet`). Its caches stay in `.cache/` too, apart from a 205-byte default `~/.nuget/NuGet/NuGet.Config` that the .NET tools may create. Build artifacts never end up in your home.

Force one or the other with `./build.sh --box` or `./build.sh --local`. You need about 8 GB of free disk space and internet for
the first build. It downloads the world database, navmeshes and a few data files from the DividedRealms release (about 2.2 GB,
cached in `.cache/`, so later builds reuse it), plus a Python for the admin screen.

Output:

```
dist/daoc-divided/                          the portable server folder, ready to run
dist/daoc-divided-<version>-linux-x64.tar.gz   the same folder as one archive
```

### 2. Run it

```bash
cd dist/daoc-divided
./daoc-server.sh start      # starts the server and opens the admin screen
```

See [deploy/README-release.md](deploy/README-release.md) (shipped inside the folder as `README.md`) for running, the admin
screen, accounts and connecting.

## What "fully portable" means

- The server folder is **self-contained**: the .NET runtime, the native pathing library and a Python with the admin screen are all
  inside it. Nothing is installed on the system, and it does not need .NET.
- **Everything the server writes stays in that folder**: `config/`, `data/` (the world and all characters), `logs/`, `run/`. Nothing is
  written to `~/.config` or anywhere else in your home. Move or copy the folder and it keeps working.
- Config files live **next to the binary** (`config/`), not in your home.
- The build itself is contained too: the container has its own home, or the private SDK and caches live in `.cache/` (the .NET tools may still create a 205-byte default NuGet config in `~/.nuget`).
- The only time anything outside the server folder is touched is when *you* ask the Client tab to patch your client or write a
  `launcher.bat` into your client folder.

## The admin screen (TUI)

`./daoc-admin` opens a terminal screen (mouse works). It talks to the running server over a local socket (`run/admin.sock`); it
opens no network port. Tabs:

- **Server**: status, Start / Stop / Restart.
- **Bots**: list, create, delete. **Population**: bots on/off.
- **Accounts**: create accounts, set player / GM / admin.
- **Options, Server Rules**: bot and server switches; XP, RP, BP, money and regen multipliers.
- **RvR**: battlegrounds, keeps and relics. **Console**: live server output.
- **Client**: patch and launcher tools (below).

The same actions exist as single commands (`./daoc-admin help`). `--detach` starts the server in the background.

## Battleground bracket bots (new in this project)

A low-level character who walks into a battleground would otherwise find it empty, because bots level up and leave the low brackets.
**Bracket bots** fix that. While a player is inside a battleground, the server makes brand-new bots for it (random name, class and level in
that battleground's range, at most 2 of a class per realm), one per realm every couple of seconds, so a wave builds up over a few seconds. They fight
the battleground goal in waves and are **deleted** about two minutes after the last player leaves, so every visit meets different characters
and nothing piles up in the database. Ordinary bots keep behaving as before, including joining battlegrounds while they level.

**They are off by default.** Switch `bracket_bots_enabled` on (Options tab, or `./daoc-admin options set bracket_bots_enabled on`); it works at once,
without a restart. `./daoc-admin bracket` shows, per battleground, how many exist and how many are online. The other settings are on the
**Options** tab (`bracket_bots_*`): bots **per realm** (default 12, always per realm; **minimum 8 required**, the size of a wave: a lower, blank or invalid
entry is set to 8), **fill mode** (*fill* tops each realm up counting players and bots already there; *extra* always adds the full number), **keep even**
(raise every realm toward the biggest), and the delay before they are deleted. Cathal Valley (45-49) is not covered, because the bot
logic only knows the four classic battlegrounds. This is new code and only lightly tested.

## Keeping the server light

- **No players, no bots.** By default the ordinary bots log out 120 seconds after the last player leaves the world and stay out until a player arrives (server properties `bots_only_with_players`, `bots_only_with_players_grace_seconds`). Bracket bots follow their own battleground rule.
- **Load governor.** Every 10 seconds the server checks its game-loop tick rate and the free memory (Linux). Below 90% of the target rate (`load_governor_min_tps_percent`) or under 1500 MB free (`load_governor_min_free_mb`) it stops logging bots in, and if that lasts two minutes it logs a few bots out at a time, only ones that can leave safely. It resumes after a minute at 95% or better. Turn it off with `load_governor_enabled`.

These are server properties for now (no Options tab entry yet). Both are new and only lightly tested.

## The client: patching and `launcher.bat`

The server **never starts or talks to the game client**. It only helps with two things, both on the **Client** tab: switching the client between patched and original (the full DividedRealms client patch), and writing a `launcher.bat`. Point the tab at
your client folder (a Wine prefix, Lutris, Steam, Bottles... it only needs to be a path your terminal can see).

### Switching the client between patched and original (no copy)

DividedRealms needs a patched 1.130 client: the extra classes (Death Knight, the Sovereigns, Stormforged), the battleground and
Abermenai zones, the door and building files, Marfach Caverns and the new art. The six expansion classes listed
above work on the **stock** client. This server ships DividedRealms' own client patch (`tools/client-patch.json`, about 19 MB, no
retail game file in it) and applies it **in place** to your client folder, the same 40 files the Windows launcher patches:

- `game.dll` and `pregame/character_creation.xml`: the extra class slots and creation buttons; `pregame/splash.mpk`: the loading screen
- `zones/zones.mpk`: the zone table with the battleground regions (this replaces the old Battleground fix, see below)
- zone 0, 3, 100, 102, 206 and 207 data and csv archives (doors, buildings, gate walls)
- new files made from stock ones: zone 253 (Abermenai) and zone 276 (Marfach) terrain, the Tara helms, skins and the fishing rod
- `gamedata.mpk`: the new catalog rows, added by ID so any build of it works

The tab offers the patch as **two independent switches**, each with its own **Switch to patched** / **Switch to original**:

1. **Extra classes** (2 files: `game.dll` and `pregame/character_creation.xml`). Only needed to play the added classes (Death Knight,
   the Sovereigns, Stormforged and the others); the stock client's classes work without it.
2. **World and art** (the other 38 files: zone table, Abermenai, Marfach, doors and buildings, new items and skins, `gamedata.mpk`
   rows, loading screen). Needed whatever classes you play, for example to enter a battleground at all.

Each part shows its state (*ready*, *patched*, *blocked*). It only accepts stock 1.130 files (SHA-256 checked) and **writes nothing
unless all of that part's files check out**. Every replaced file is kept as `<name>.orig`; switching back restores them and removes the
files the patch added, without the original client and **without copying the multi-GB client**. A client patched the old way (only
`game.dll` and the layout, or with the Battleground fix on) is brought up to date from its `.orig` backups. Code: `tui/client_patch.py`
(a port of the launcher's algorithm, see UPSTREAM.md).
A build without `tools/client-patch.json` falls back to the old two-file patch.

### Battleground fix (only without the full client patch)

The full client patch above already includes the battleground zone table. With the full patch this switch is greyed out; it is only used by a build that has no `client-patch.json`.

The plain 1.130 client doesn't know this server's battleground regions, so walking into any battleground sends you to the login screen. The Client tab's
**Switch battleground fix on** replaces just `zones/zones.mpk` (about 10 KB) with the classic zone table, keeps the original as `zones.mpk.orig`, and **Switch ... off**
puts it back. The classic table ships with the server (`tools/zones-classic.mpk`), so no other client is needed. It only replaces the retail 1.130 file (hash-checked).

### `launcher.bat`

Optional. The retail client can't be pointed at another server by itself; `connect-local1130.exe` starts it with a server address and
login. `launcher.bat` just runs that for you. It's useful when you start the client under Wine, Lutris, Steam or Bottles, and it also runs
on Windows. If you already have your own way to start the client with a server address, you don't need it.

The **Create launcher.bat** button writes two files into the client folder (the one you entered on the Client tab, next to `game.dll`): `launcher.bat` and the small login connector
`connect-local1130.exe`. The batch file does what a hand-made one would:

```bat
@echo off
cd /d "%~dp0"
set DAOC_ACCOUNT=...
set DAOC_PASSWORD=...
connect-local1130.exe "game.dll" 127.0.0.1:10300 %DAOC_ACCOUNT% %DAOC_PASSWORD%
pause
```

Leave the account or password blank and the batch file asks for it each time, so nothing secret is stored. If you fill them in they
are written in plain text into that file (the tab says so); the admin screen itself never saves them. You then run `launcher.bat`
with whatever you use for Windows programs (for example `wine launcher.bat`, or add it to Lutris/Steam/Bottles). It works with
any Wine setup because the server is not involved.

## The World Workshop editor

DividedRealms' browser-based editor for NPCs, items, merchants, loot, spells, quests and server settings runs here too:

```bash
./daoc-server.sh stop                                   # the editor saves into the world, so the server must be stopped
./world-editor.sh --client "/path/to/Dark Age of Camelot"
```

It opens in your browser on `127.0.0.1` only. It reads the art for its 3D views **straight from your own retail client folder**; no converted or
upscaled assets are used or included (the Godot client's art pipeline is not part of this project; only its small Python readers for the
client's files are kept, about 1.5 MB). Its state (backups of every save, caches) goes to `editor-data/` inside the server folder. It runs on the
bundled Python, which carries Pillow and NumPy for the previews (about 90 MB; build with `WITH_EDITOR_DEPS=0 ./build.sh` to leave them out).

## How the build works

`build.sh` -> either `tools/setup-build-box.sh --build` (distrobox) or a local setup -> `tools/build-release.sh`, which:

1. `dotnet publish`es the server (`CoreServer`) and the command-line admin tool (`DaocAdmin`) for linux-x64, self-contained.
2. Builds the native pathing library (Detour) with CMake, linking the C++ runtime statically so it runs on older glibc systems.
3. Fetches the world data with `tools/fetch-divided-release.py` (cached in `.cache/divided/`): the world database, the navmeshes,
   quest data, the client patch list and the login connector. It first downloads this repo's own data release
   (`divided-data-<tag>`, about 525 MB, made by `tools/make-data-archive.sh`), so a build does not depend on DividedRealms keeping
   its old releases online. If that is not available it reads the same files out of the DividedRealms release zip (~1.2 GB) with
   HTTP range requests. A cache that is already complete is used as it is, without any download.
4. Bundles Python 3.12 and [Textual](https://github.com/Textualize/textual) for the admin screen (`tools/fetch-python.sh`).
5. Writes `dist/daoc-divided/` and the tarball.

Building directly with .NET also works: `cd source/server && dotnet build DOLLinux.sln -c Release` then
`dotnet test Tests/Tests.csproj -c Release --no-build` .

## Upgrading

Extract the new build **over** the old folder. The new build contains no `data/` or `config/`, so your world, characters and settings
stay where they are, and only the program files are replaced. On the next `./daoc-server.sh start` the server checks
`data/opendaoc.sqlite3.db`:

- **No world yet** (first install): a fresh one is created.
- **A world exists:** it is **backed up** to `backups/world-update-<version>-<time>/` and brought up to the new release's content
  (new items, NPC fixes and so on). Each update step runs once, in one transaction, and only changes rows that still have their released
  values, so your characters and anything play has changed are left alone. A damaged update file or a failure stops the start and
  changes nothing.

`./daoc-server.sh world-update --check` shows what is pending without changing anything; `./daoc-server.sh world-update` applies it
without starting the server. If you extract into a new folder instead, copy the old `data/` and `config/` across first. This is a port of
DividedRealms' own updater (`tools/world_update.py`).

## Known gaps

- **New in DR-dev-0.1a to 0.1g, not separately tested here:** Catacombs and Darkness Rising (they may need client files the Client tab does not install yet), bot crafting, fishing, and the new bot armor rules (`bot_crafting` and `bot_craft_orders` switch bot crafting off). Battleground bot behaviour is ours
  (parties and occasional keep attempts, above) and has had few runs with a player.
- **Not separately tested:** Master Levels, Champion Levels, the bot raids and sieges, mounts and Trials of Atlantis items are not
  independently verified here.
- **No navmeshes:** New Frontiers (closed), housing and many Catacombs zones; bots cannot find their way there.
- **Battleground exit portal has no graphic:** the exit portal in each portal keep exists, but the arch draws without the portal graphic with the 1.130 client, so you have to know where it is. Cosmetic; not fixed.
- **Battlegrounds need the Battleground fix on the client:** the plain 1.130 client maps the battlegrounds to other regions (and has no Abermenai), so the server sends you to the login screen when you enter one. The Client tab's full client patch includes the zone table and the zone files DividedRealms changes (older builds had a smaller **Battleground fix** that swapped only `zones/zones.mpk`).
- **Startup log noise:** about 45 ERR lines at startup are upstream data issues (items referring to missing spells, and so on), not
  failures of this build.
- **Gating:** flying mounts and the invented classes ship as upstream has them; switches to turn them off are planned.
- **World Workshop editor:** works on Linux through `./world-editor.sh`, except its collision-floor feature, which needs a Windows tool.
- x86-64 only.

## License

GPL-3.0, like the projects it builds on (see [LICENSE](LICENSE) and [THIRD_PARTY.md](THIRD_PARTY.md)). Dark Age of Camelot is the
property of its owners (Broadsword Online Games; originally Mythic Entertainment and Electronic Arts). This is an unofficial fan
project, not affiliated with them. No game client, art or sound is included or distributed.

## Credits

This project is a thin Linux layer over other people's work. Thank you to:

- **[rambodolphin13 / DividedRealms](https://github.com/rambodolphin13/DividedRealms)**: the server, classes, Master and Champion
  Levels, bots, world data, navmeshes and the World Workshop editor that this project packages. Almost everything good here is theirs.
- **[shadowofze / OfflineDAoC](https://github.com/shadowofze/OfflineDAoC)**: the offline DAoC server that DividedRealms grew from,
  including the autonomous and companion bots.
- **[OpenDAoC](https://github.com/OpenDAoC)** (OpenDAoC-Core, OpenDAoC-Database, OpenDAoC-BuildNav) and the original
  **Dawn of Light (DOL)** team and community: the server emulator everything here is based on.
- **[Eve of Darkness db-public](https://github.com/Eve-of-Darkness/db-public)** (MIT): the vanilla database used as the reference for the
  expansion classes.
- **[Recast & Detour](https://github.com/recastnavigation/recastnavigation)** (Mikko Mononen): the navigation mesh library.
- **[Textual](https://github.com/Textualize/textual)** (Textualize) for the terminal admin screen, and **[python-build-standalone](https://github.com/astral-sh/python-build-standalone)**
  (Astral) for the relocatable Python it runs on.
- **[.NET](https://dotnet.microsoft.com/)**, **[distrobox](https://distrobox.it)** and **[Bottles](https://usebottles.com)**, which make the
  build and testing possible on a Steam Deck.
- The historical sources DividedRealms credits in [THIRD_PARTY.md](THIRD_PARTY.md): Allakhazam, the Internet Archive, CapnBry's DAoC radar
  and the Uthgard bestiary, and the Three.js project (used by the kept World Workshop editor).
- **Claude** (Anthropic), which did much of the Linux porting work under the owner's direction.

And to everyone who keeps Dark Age of Camelot alive.
