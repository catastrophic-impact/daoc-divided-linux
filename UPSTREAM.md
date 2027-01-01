# Upstream

Merged-upstream: 67280e9bd69f474c182c8f03b8c1ab1c594c87e2
Removed on purpose (2026-12-22, owner): `AutonomousRaidLeeroy.cs`, `AutonomousBotStorylines.cs`, `AutonomousGoldSpammers.cs`, `data/chat/storylines.lines`, `AutonomousBotBonds.cs`, `AutonomousPlayerDeeds.cs`, `AutonomousBeggars.cs` (its charity-ask reader moved to `AutonomousCharityAsk.cs`), `data/chat/deeds.lines`, `data/chat/beggars.lines`, `data/chat/bonds.lines`, `data/chat/spammers.lines` (corpus.json is rebuilt with `tools/bot-voices/build_corpus.py`), plus their hooks in `AutonomousRealmRaid.cs`, `RealmRaidDungeonRoute.cs`, `AutonomousBotDebates.cs`, `AutonomousBotChatCoordinator.cs`, `AutonomousLivingWorld.cs`, `send.cs`. Server firsts and linkdead are cut out of `AutonomousLivingServer*.cs` and `AutonomousBotSchedule.cs`; `LivingServerTable` has a `persist` flag (memory and nemesis tables are memory-only). On a port, skip upstream edits to these.
Ported-from-bot-ai-trips (by hand, 2026-12-25, unreleased branch): DR-454 721 724 726 761 762 763. Not taken: DR-571 champion weapon class lock (owner).
Ported-from-0.1q (by hand, no full merge, 2026-12-22): DR-686 709 710 603 700 699 698 670 693 674 675 676 701 703 704 705 706 708 702 687 688. Not ported: the Windows launcher (707), World Workshop and world-editor files (689, 658, 690), which we do not use. Full merges are retired: read upstream and port.

- DividedRealms: https://github.com/rambodolphin13/DividedRealms, snapshot `e7155da` (2026-10-30, 0.38-dev7), merged up to `67280e9` (2026-12-18, DR-dev-0.1p).
  Upstream history is squashed, so ours is separate from theirs and `git merge` does not work; use `tools/sync-upstream.sh` (below).
- Removed from the snapshot: `source/new-client/` only (World Workshop editor kept).
- Lineage: OpenDAoC -> OfflineDAoC (shadowofze) -> DividedRealms.
- Left out of the merges on purpose: the Passport Desk (bringing a character to a friend's world; Windows launcher feature),
  `OfflineDaoc.TestClient`, the Windows launcher changes, and `source/new-client`. `PASSPORT_DESK_PORT_OFFSET` stays in
  BaseServer because a test uses it.
- Our own bot death-pose change was dropped: upstream's `ShowDeadToViewers` / `ShowStandingToViewers` cover it.

## Syncing a new upstream

    git checkout -b sync-<date>
    tools/sync-upstream.sh --check      # what changed upstream since Merged-upstream
    tools/sync-upstream.sh              # apply it (3-way, minus tools/upstream-exclude.txt)

Then resolve conflicts, build (`./build.sh`), run the tests, update `Merged-upstream:` above and the line in
`changes.txt`, the version label `OfflineDaocVersion` in `source/server/Admin.Host/AdminService.cs` (shown by `daoc-admin status`), the
status lines in `README.md` and the `RELEASE_TAG` default in `tools/build-release.sh`. If upstream's `GameServer.csproj` or `Tests.csproj` changed, hand-merge them (they are excluded because they
link the Passport and TestClient sources). Do not skip this: without upstream's new `EmbeddedResource` lines (lore, epic chains,
zone water, test fixtures) the build still succeeds but about 1,500 tests fail with `epic_chains_data.json is not built into
GameServer.dll` and a `GameObject` type-initializer error. Check `git diff <old> <new> -- <the two csproj>` and add the lines. Pre-sync checklist: `git status` clean, `dist/` not needed.

## The world data release (made once per upstream tag)

The world database, navmeshes and a few data files are not in upstream's git, only in its release zip, and upstream can delete old
releases. So this repo carries its own copy as a release asset: tag `divided-data-<upstream tag>`, file `divided-data-<tag>.tar.xz`
(about 525 MB; world.sqlite, navmesh/, server-data/, tools/connect-local1130.exe, client-patch.json; no client files, no
`world-updates`, which come from git). `tools/fetch-divided-release.py` tries it first and falls back to upstream's zip. After a sync to a
new upstream tag, once `RELEASE_TAG` in `tools/build-release.sh` points at it:

    python3 -I tools/fetch-divided-release.py <tag> .cache/divided   # fills .cache/divided/<tag> from upstream
    tools/make-data-archive.sh <tag>                                 # -> .cache/data-archive/divided-data-<tag>.tar.xz
    # upload that file as an asset of a GitHub release tagged divided-data-<tag> (the archive must stay under 2 GB)

Test a build against a local copy with `DAOC_DATA_ARCHIVE=<file or URL> ./build.sh`.

## Our edits to upstream files (all marked `daoc-divided-linux:` in the code)

Find them with `grep -rn "daoc-divided-linux:" source`. Everything else we added is in new files and cannot conflict:
`Admin.Host`, `Admin.Protocol`, `DaocAdmin`, `bots/bracket`, `bots/governor`, `bots/clientground`, `tui/`, `deploy/`, `build.sh`, `tools/*.sh`.

| Upstream file | Our hook |
|---|---|
| `GameBot.cs` | bracket bots stop at their cap; `EquipBracketKit()` (runs first at login) |
| `AutonomousObjectiveAssignments.cs` | bracket bots only take the battleground goal |
| `AutonomousPopulationController.cs` | load governor holds logins; bracket bots are not ramped in; `QueueLogin` |
| `LoginRequestHandler.cs` | `NewAccountPrivLevelProvider` (admin roles from `config/admins.json`) |
| `LoginRequestHandler.cs` (2nd edit) | login takeover: a new login for an account ends its old session at once (`GameClient.LinkDeathQuit()`) instead of denying with "already logged in" / "in logout procedure" for up to 60 s.|
| `LocalPathfindingMgr.cs`, `BotReleaseBindPoints.cs`, `DetourInterface.cpp/.hpp` | navmesh tile streaming (always; the whole-zone loader `LoadNavMesh` and `navmesh_lazy_load` are removed): `LocalPathfindingMgr.ReadMesh` uses the streaming loader, every native query export takes a `NavStreamGuard` first, New files: `NavStream.cpp/.hpp`, `NavmeshProperties.cs`. Large edits in `LocalPathfindingMgr.cs`: after a sync re-apply from branch `feature/navmesh-streaming` (3-way diff) and keep the CRLF/LF mix of `DetourInterface.cpp` |
| `AutonomousBotQuests.cs` | `bot_quests` defaults to OFF (bots do not quest; the code stays, gated) |
| `ConsoleStart.cs`, `CoreServer.csproj`, `DOLLinux.sln` | admin host and Linux build |
| `AutonomousBotGoalPolicy.cs` | exposes `FilePath` and adds `Apply()` for the admin goals editor |
| `governor/BotOnline.cs` (was upstream `AutonomousBotSchedule.cs`; schedules, breaks and rage quits removed) | "no players, no bots" (`BotPresence`) and level-of-detail bots (`BotLod`: `Active`, `Pulse`, `WantsOnline`) |
| `CharacterCreateRequestHandler.cs` | one call before the character is saved: `BotNameRelease.Release` retires and deletes a bot with that name |
| `BotRecycle.cs` (new, ours) | level recycling of sleeping level 50 bots (`bot_recycle_*`), no upstream file touched |
| `invite.cs` | a bot further than 6,000 units or asleep comes over (`BotSummons`, `BotLod.TrySummonForInvite`) instead of "too far away"; upstream's too-far tell (`OnInviteTooFar`, `WithWhere`) is removed |
| `group.cs`, `AutonomousBotChatCoordinator.cs`, `AutonomousLivingServer.Tells.cs` | "lf <class or role>" goes to `TryAnswerCall` first; `JoinReply` no longer says "meet up first" |
| `PlayerLedStragglers.cs`, `AutonomousBotGuilds.cs` | a summoned bot is not teleported while it walks closer; `Rename` keeps a recycled bot in its bot guild |
| `BotBrain.cs` (formation destination) | the slot's Z is the floor under it (`FormationGround.SlotZ`), not the leader's height: companions on a hill never counted as arrived and jittered. One line after `leader.Z);`; re-apply after a sync unless upstream fixed it |
| `PacketLib168.cs` (`SendBotPlayerPosition`) | bots are drawn on the client's ground: the Z goes through `BotClientGround.ZForClient` (setting `bot_client_ground_offset`), a bot with no horizontal speed is sent at its real position (`PositionForPacket`: upstream's 3D "slightly ahead" estimate threw Z 28 units off on hills), and `Trace` (file switch `logs/bot-ground-trace.on`, testing only). **After a sync, check whether upstream fixed bot hover/jumping on slopes; if not, re-apply that one line** (`grep -rn "daoc-divided-linux:" source`). Measurements: `docs/BOT-CLIENT-GROUND.md` |
| `ProcECSGameEffect`, `ProcSpellHandler.cs` | proc buffs compared by the triggered spell (OpenDAoC 0e81760, by hand) |
| `AttackComponent.cs`, `BaseClient.cs`, `NpcMovementComponent.cs`, `keeps/Gameobjects/Guards/` (`GameKeepGuard`, `FighterRK`, `Lord`), `Zone.cs` | OpenDAoC fixes by hand or patch: 1dca6ce (penetrating arrow), dda859f (keepalive only; 150 s timeout kept), 658afe6 (pet teleport range, gamebot-pet null check added), 6449cb2 (keep guard death on the reaper), aeeb337 (subzone relocation). Also DR-716 text in `PlayerCommands.txt` |
| `GameLiving.cs` (`ChangeHealth`) | one call: a spell heal on a gamebot is noted so it can thank its healer (`GroupMoments.NoteHeal`) |
| `GameServiceUtils.cs` | a client that hit a service error stays in the store; disconnected if not in the world |
| `GameKeepDoor.cs` (`LoadFromDatabase`) | keep doors load at full health, as walls do; a door saved broken is repaired and saved |
| `guildchat.cs`, `AutonomousBotChatCoordinator.cs` (`FollowUpReply`) | sleeping guild bots answer `/gu`; "why?" picks a line about what was said (`about_*` topics in `followups.lines`) |
| `ECSGameEffect.cs`, `CCSpellHandler.cs`, `ImmunityEffectSpellHandler.cs`, `SpellHandler.cs` | gamebots follow player crowd control rules: full immunity timers, no "enraged" mez resist, resists shorten durations, area falloff |
| `GameBot.cs` (`DealDamage`), `StormSovereignAbilities.cs` | sovereign bots siphon like players; spell and DoT siphon is under `pvp_lifetap_return_cap`, melee is not |
| `region.cs`, `BotSleepRegionChat.cs`, chat coordinator and `data/chat` | bots answer /region; group questions have their own answers; hunting lines are tagged `grp_hunted` (keyword filter `IsHuntTalk` removed); common tells; lines for the newer classes |
| `CharmSpellHandler.cs`, `CharmECSEffect.cs`, `CharacterCreateRequestHandler.cs` | pet collection for Minstrel, Sorcerer, Mentalist and Hunter players (`CharmPets`): permanent capture, saved list, Summon Pet, one pet, summon wait; the list is deleted with the character; world data in `fixes-5` and `fixes-6` |

## The client patch (our own port, not an upstream file)

Upstream's Windows launcher applies `runtime/client-patch.json` to a copy of the player's client (`ModernClientSetup.cs`). We ship the
same JSON from the release zip (`tools/fetch-divided-release.py` caches it, `build-release.sh` copies it to `tools/`) and apply it in
place with `tui/client_patch.py`. The JSON is the release's, so it follows every sync for free; what can break is the code that reads it:
- after a sync, compare `source/tools/OfflineDaoc.Launcher/ModernClientSetup.cs` (in upstream's repo only, not here; also `make_client_patch.py`) with
  `tui/client_patch.py`: new entry kinds, a new `Format`, or changes to the MPAK handling or `Adapt`. `client_patch.load` refuses a Format other than 1.
- re-run `tui/test_client_patch.py <client folder>` and `tui/test_tui_client.py <client folder>` (read-only on the client).
- the class-slot patch (`classslots/patch_class_slots.py`) is also inside the JSON now; the old two-file path is only a fallback.

## Merge resolutions (the files that conflicted at the DR-dev-0.1g sync; expect them again)

| File | How it was resolved |
|---|---|
| `GameBot.cs` | the XP cap line is `Level >= ExperienceStopLevel \|\| BracketBotService.IsAtCap(this)` (upstream's stop level plus our bracket cap). `EquipBracketKit()` stays; upstream's comment on the next method wins. |
| `AutonomousBotGoalPolicy.cs` | keep both: our `Apply()` and upstream's level scaling (`ScaleForLevel`, `WeightsFor`). |
| `ConsoleStart.cs` | ours (`HandleConsoleLine`); take upstream's `ConsoleCommandClient.Create()` where it builds the command client. The file has CRLF line endings. |
| `StartupLocations.cs` | keep the fallback for classes with no start rows (marked `daoc-divided-linux:`). |
| `GroupFinderHandlers.cs` | keep the role bit mask (six roles) and GroupFinderSearch (Search / Stop, status text); if DividedRealms changes its game.dll patch, `tools/cgf-patch` stops the build: re-check its hooks. |
| `TeleportToBotCommand.cs`, `TeleportToExchangeCommand.cs`, `MobNavigationCommands.cs` | keep `/tele` and `/tc` GM-only and `/mobs` not mentioning `/tele`. |
| `.gitignore` | keep both sets of lines. |
| `README.md` | ours always (upstream's README is their Windows one, kept as `README-DividedRealms.md`). |
| `GameServer.csproj`, `Tests.csproj` | not synced (they link Passport and TestClient): hand-merge upstream's new `EmbeddedResource` lines each time. |

Not conflicts but ours, to re-check on every sync: `source/server/Admin.Host/OptionsAdmin.cs` lists the server settings the Options tab
may change (marked `daoc-divided-linux:`); new upstream settings are added there by hand. 0.1g added 57; 24 are on the tab.

## Changes that came from other people's forks

Kept in our own files (so they cannot conflict with upstream) and credited in `changes.txt`:
- ThatFontGuy (GitHub fork of this repo): admin screen reads big replies, `tui/daoc_admin_tui.py` (8 MiB line limit). Their fork also has a
  `build.sh --cross` mode, and moves Stormforged for a custom class (Drengr); we did not take those (see `changes.txt`).

Passport hooks removed from upstream files (re-check after each sync; `sync-upstream.sh` greps for them):
`GameServer.cs` (`PassportDesk.Start`), `BaseServer.cs` (UPnP port line), `LotMarker.cs`, `CharacterCreateRequestHandler.cs`,
`WorldInitRequestHandler.cs`, `Account.cs` (`PassportLock` checks).

Also removed (Windows download and install scripts for old Offline DAoC releases, no use in a Linux build): the root
`GET-OFFLINE-DAOC-*.cmd`, `Get-OfflineDAoC.ps1`, `older-versions/`, `package-files*/`, `READ ME FIRST.txt`,
`RELEASE VERIFICATION.txt`, `START WORLD EDITOR.cmd` and `DEVELOPMENT - START HERE.md`. They are in `tools/upstream-exclude.txt`.

- BotGoalSettings.cs / BotLevelSpread.Defaults: Enabled true (upstream false). Tests UT_BotLevelSpread, UT_AutonomousBotQuestsCrafting adjusted (spread off and bot_quests on inside that fixture).
