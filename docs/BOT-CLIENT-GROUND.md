# Bots and the client's ground

**Symptom (owner, 2026-11-12):** on a hill, companions standing still next to the player jump over and over, and bots running
downhill seem to float.

**Cause (measured, fix not yet seen in game):** 1.130 clients get bots as player characters (`BotPlayerPresentation`). The
client drops a player to its own ground. A bot stands on the server's navmesh floor, which sits above the client's ground.
Ground height in the client is `scalefactor * terrain.pcx + offsetfactor * offset.pcx` per grid cell (`sector.dat` gives both
factors; cells are zone width / 256 units).

| Zone sample (navmesh floor minus client ground) | median | 10th..90th percentile |
|---|---|---|
| Salisbury Plain (3,722 points) | 4.2 | 1.1 .. 7.2 (up to 6.6 median on grades over 60%) |
| Albion: Black Mtns. South, Dartmoor, Campacorentin, Snowdonia, Hadrian's Wall | 4.8 .. 5.6 | 1.6 .. 9.2 |
| Midgard: Vale of Mularn, W. Svealand, Muspelheim, Skona Ravine | 4.3 .. 6.0 | 1.6 .. 10.1 |
| Hibernia: Lough Derg, Shannon Estuary, Bog of Cullen, Connacht | 3.2 .. 4.7 | 1.6 .. 7.1 |

One real player (Camelot Hills, saved Z 2229) stood 5.8 below the navmesh floor. Outdoor ground only; dungeons and city floors are
not in the heightmap and are unchecked.

**Fix:** `BotClientGround.ZForClient` lowers only the Z in the bot's player position packet by `bot_client_ground_offset`
(default 4, 0 = off, 0 to 16, on the Options tab, read live). Server position, pathing and combat are untouched.
Not done: a slope-dependent extra offset and a fall speed in the packet (the client may play a falling animation for it).

**If upstream (DividedRealms) fixes this** differently after a sync: drop our hook. If not: re-apply the one marked line in
`PacketLib168.SendBotPlayerPosition`; `bots/clientground/` is ours and does not conflict. See UPSTREAM.md.
