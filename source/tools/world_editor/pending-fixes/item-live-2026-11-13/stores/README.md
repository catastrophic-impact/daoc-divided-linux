# Item live pass 2026-11-13: STORES

Merchant lists + merchant NPCs for every live 1.130 item whose live source is a store (Herald 1.126
`ref_live_item_sources` kind `store`, 455 stores, 6,789 distinct items). Nothing is applied to the real world.

## Files

| File | What |
|---|---|
| `make_stores_edits.py` | generator (read-only on world, reference DB, navmesh; reads the other agents' `*.patch.json` + `store-items.json`) |
| `stores.edits.json` | 7,746 edits: 6,836 MerchantItem inserts, 123 Mob inserts, 787 ItemTemplate `Price` sets |
| `stores.patch.json` | planned with `cli.py --profile modern plan` against the current test world |
| `stores-lists.json` | every list: NPC(s), currency, items (Id_nb, Herald id, existing row or `lv<id>`, price) |
| `lists-table.md` | one line per list (counts per store) |
| `store-prices.json` | Price wanted on `lv<id>` rows that don't exist yet (4,105 items), for the item agents |
| `stores-report.json` | counts, skipped stores, items left out and why |
| `reconcile.py` / `reconcile.json` | check against the item agents' patches and `store-items.json` |

Run: `python -I make_stores_edits.py <world.db> <Research\Reference\reference.sqlite3> <runtime\server\navmesh> .`

## Totals

- 116 lists `lv_store_*` + 1 existing dead list attached (`KenlethMin`), 123 NPCs, 6,836 list rows, 5,677 distinct items.
- 1,572 items are existing world rows (matched loose name + realm + armour type/slot + level within 5; jewellery by
  name/realm/type), 4,105 are `lv<HeraldId>` rows. The item agents' `store-items.json` choice wins when that row
  exists or their patch creates it (39 such remaps). Reconcile now: 4,082 of the `lv` rows are created by
  the armor/weapons/accessories/other patches; **23 are not created by anyone yet** (`reconcile.json`
  `lv_not_created_yet`: Hero of Lion's Den/Hills of Claret pieces 63607-63672, BP-jewelry cloaks 62028/62033-62037,
  DF hand/fist wraps 58051/58086/58093, Demonic Turmoil 33940/33942). Until they exist the merchant just skips
  that slot.
- Families (lists): hub 27, hero (BG bounty) 27, aurulite 15, seals 9, epic 6, focus 3, ML/event 3, Hallow 3,
  Otherworldly 3, Curse 3, DF blood 3, LE/Infernal 3, BP jewelry 3, dragon 3, epic dungeons 2, myth 1,
  Darkspire 1, faction 1.

## Families, currency, placement

| Family | Live stores | Merchant | Where |
|---|---|---|---|
| aurulite | `Alb/Mid/Hib Aurulite 10..49` (+20b) | `GameAuruliteMerchant` | Catacombs cities: Inconnu Crypt 65, Kobold Undercity 243, Shar Labyrinth 93 (live: aurulite merchants were in these cities) |
| curse | `[Curse] ...`, `Curse(d) Armor Merchant`, `Curse Campaign Chapter 5 Loot` | `GameAuruliteMerchant` (1.12x notes: Curse rewards are aurulite-based) | same cities |
| hero | `<REALM> <BG> BP Store1-3`, `Lion's Den BG <REALM>` | `GameBountyMerchant` | Cathal: Cathal Valley 165 realm camp; other 1.11x BGs (Braemar, Wilton, Hills of Claret, Killaloe, Leirvik, Molvik, Thidranki, Lion's Den) are not in the Battleground table / not reachable, so beside the capital bounty merchants |
| bpjewel, epicdungeon, dfblood | `Bounty Point Jewelry *`, `Caer Sidi/Galladoria/Tuscaran Epic Store *`, `DF Blood Armor *`, `DF Blood Jewelry`, `Merch Event - DF *` | `GameBountyMerchant` | capital, second bounty merchant |
| seal_* | `<Realm> Diamond/Emerald/Sapphire <type>` | `GameDiamond/Sapphire/EmeraldSealsMerchant` (realm-locked) | Darkness Falls beside that realm's seal merchants |
| hub | 1.11x levelling-hub and tutorial stores (Hub0-8 armour + weapons + accessories merged per hub) | `GameMerchant` | capital; live names kept where the store name has them (Elvar Ironhand, Gram Ironhand, Ellard Fall, Dafyd Graham, Cilla) |
| focus, epic (Exemplar's 1.114, Illustrious 1.122, Paragon 1.122, Epic Mythirian), ml ((ME) ML10 / Summoner's / event / Astral), myth, darkspire, hallow, otherworldly, faction, le, dragon | | `GameMerchant` (gold) | capital beside a related merchant; dragon beside the merchant pass's Dragonslayer spot |
| KenlethMin (existing list, 48 Adribard Sentinel items, never sold) | | `GameMerchant` "Kenleth Min, Quartermaster" | live spot from EoD/dolpub: region 1 (517500, 372633), on navmesh |

Every NPC: Flags 16 (peace), Level 50, model taken from that realm's merchants in the same region, heading toward
the anchor merchant, PackageID `DR live items 2026-11-13 stores`. Lists over 150 slots continue on a `_2` list
with its own NPC (epic_alb/hib/mid).

## Prices (written to `ItemTemplate.Price`; live store prices are not in any source)

- gold: Herald `sell_value` x 2 (live merchants buy back at 50%); `sell_value` 0 -> `max(100, 2 x level^3)` copper.
  Existing rows that already have a gold Price keep it.
- aurulite: `max(1, round(level / 4.5))`, x1.5 torso/legs/1-hand weapons/shields, x2 two-handed (matches the
  DOL Spellbound Cobalt rows, level 45 = 10/15).
- bounty points: `round(level^2 / 2, -10)`, min 50 (level 20 = 200, 50 = 1,250).
- DF blood gear: 5 Blood Seals x 1,000 BP (`bp_exchange_values BloodSeal|1000`) = 5,000 BP, because the world has
  no `BloodSeal` item (GameBloodSealsMerchant would show "not found").
- seals: `max(5, round(level x 0.7))` (level 35 = 25, as the DOL seal lists).
- dragon gear: merchant pass prices (armour 50g, weapons 100g, rest 150g).
- One currency and one Price per item over all lists (priority gold > BP > aurulite > seals). Prices in
  `merchant-pass-2026-11-13.patch.json` are never changed.

## Left out (stores-report.json)

- 43 internal test stores (TL rooms, Tester, Mauler Test), 14 CL15 / "Merchant Blood Weapons" stores (owner custom).
- 228 dragon items already sold by the merchant pass or the world; 85 items already sold for another currency
  (e.g. 16 Hib Spellbound Cobalt rows on Tymirre, now an Atlantean Glass merchant; Tuscaran/Caer Sidi items sold
  for gold); 42 existing rows that drop as loot were kept off currency lists (their Price is their coin value);
  72 items kept only in the store of the higher-priority currency; 5 other-realm items in a realm store.
- `lv_store_epic_dungeon_galladoria` ended empty (all its items are sold elsewhere or drop).

## Aurulite does not drop

`aurulite` exists (ItemTemplate, Price 0) and `LootGeneratorAurulite` is in the server, but the world has **no
LootGenerator row** for it and no loot row: aurulite never drops. The 15 Aurulite + 3 Curse merchants are
unusable until the owner adds a source (e.g. LootGenerator rows `DOL.GS.LootGeneratorAurulite` for the Catacombs
regions, or a currency exchange). Not done here (owner decision; loot belongs to the item agents' area).

## Placement check

Applied on a scratch copy, then `cli.py audit` for regions 1, 10, 101, 201, 249, 65, 93, 243, 165: all 102 NPCs
in zones with a navmesh are **ok**; 21 (Catacombs cities 65/93/243 and Cathal Valley 165) are in zones with **no
server navmesh**, so they sit 110-230 units from an existing merchant at its height, unverified. The generator
only takes navmesh spots at least 90 units from any NPC (including the merchant pass's) and walkable from the
anchor.

## Proof

Copy of the test world: apply 7,746 edits (Mob +123, MerchantItem +6,836, ItemTemplate Prices), audit, undo,
and the Mob/MerchantItem/ItemTemplate hashes matched the original. Copy and ws-state deleted.

## Before applying (apply order: ... -> stores -> merchant pass)

1. Apply the item patches first, then **re-run the generator and re-plan** (deterministic ids): `lv` rows that
   then exist get their Price set (`store-prices.json`), and the plan's before-values are fresh.
2. `dr world lint` afterwards. The test world only reaches players through the next release's world step.

## For other agents

- 23 `lv` items above are listed but nobody creates them.
- `store-prices.json`: Price per `lv` id (currency in the file; aurulite/BP/seal counts, not copper).
- A `BloodSeal` ItemTemplate (and a source) would let the DF blood lists use GameBloodSealsMerchant instead of BP.
