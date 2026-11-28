# 014. What an Atlas map pays out: the client's part and the server's

A normal Atlas map asks five numbers of the client — item quantity, item rarity, monster pack size, monster level and the
reward content — and the client answers **the first three, for the map item only**, from a table it ships and arithmetic it
runs. The other two are the area's, and an area's numbers reach the client already computed.

| Number | Who produces it | Anchor | Grade |
|---|---|---|---|
| Quantity / rarity / pack size of a map **item** | the client, summing the item's own mods | `0x1421E7500` / `0x1421E75B0` / `0x1421E76E0` | `read-in-disassembler` |
| the same three for an **area** that is being played | the server; the client only renders the stat set it was handed | `map_stat_descriptions.txt` via `0x142430CC0` in `0x1406B25F0` | `read-in-disassembler` |
| Monster level | an `0x1d` byte; defaults to `WorldAreas.AreaLevel`, overridable by `map_area_level_override` | `0x142150AE0` | `read-in-disassembler` |
| What actually drops | the server. No client code rolls an item. | [13](../protocol/13-items.md) §5 | `read-in-build` + `read-in-disassembler` |
| The reward content (which packs, which cards) | the tables are shipped; the deciding is not | `AdditionalMonsterPacksFromStats`, `AtlasNode.DivCards` | `read-in-build` |

Runtime stat ids below are the `Stats` row **+ 1** ([30](../protocol/30-kalguur-mapping.md) §9); `Stats.json` row *i*
(zero-based) is runtime key *i+1*. `MapMods` is not a table of its own — the 3.29 map affixes are `Mods` rows with
`Domain` 5 and `GenerationType` 1 (prefix) or 2 (suffix).

## 1. The map item's tooltip is the client's only reward sum

The item tooltip builder `0x142401E00` has one block for maps. It is entered at `0x142403A52` when the item class is not
47 (`0x2F`) and not 74 (`0x4A`), and it reads **eight** values off the object `0x14013FB60(item)` returns, once each, at
`0x142403A78`..`0x142403B1F`. Each non-zero value becomes one `{:+d}%` line, appended with an ordinal and a caption from
`ClientStrings`, fetched by `0x1422045D0(dst, id)`:

| Value | Helper | Caption (`ClientStrings`) | Ordinal |
|---|---|---|---|
| quantity | `0x1421E7500` | 248 `ItemDisplayMapQuantityIncrease` "Item Quantity" | 2 |
| map drop chance | `0x1421E7680` | 6655 `ItemDisplayMapMapItemDropChanceIncrease` "Map Drop Chance" | 66 |
| rarity | `0x1421E75B0` | 1760 `ItemDisplayMapRarityIncrease` "Item Rarity" | 3 |
| pack size | `0x1421E76E0` | 1761 `ItemDisplayMapPackSizeIncrease` "Monster Pack Size" | 4 |
| more maps | `0x1421E7790` | 7296 `ItemDisplayMapMapDropBonus` "More Maps" | 88 |
| more scarabs | `0x1421E78D0` | 7297 `ItemDisplayMapScarabDropBonus` "More Scarabs" | 89 |
| (currency) | `0x1421E77A0` | not read | 90 |
| (cards) | `0x1421E7840` | not read | 91 |

**The arithmetic.** `stat(k)` is `0x1421E73C0(item, k)`: it sums stat *k* over the item's **implicit** mod list
(`item+192`) and **explicit** mod list (`item+240`), each entry being a parallel array of values and stat ids; when
`byte [item+176]` is set it instead reads the built stat set at `item+56` through its vtable at `item+376`.
`bundle` is `0x1421E72C0(item)`: a map of (stat → `value * int [item+520] / 100`), where the row it scales carries one
list of stats and one value between them.

```
Item Quantity      = stat(19951 map_implicit_item_drop_quantity_+%)
                   + stat(1041  map_item_drop_quantity_+%)
                   + bundle[1041]
Item Rarity        = stat(19952 map_implicit_item_drop_rarity_+%)
                   + stat(1246  map_item_drop_rarity_+%)
                   + bundle[1246]
                   + ( stat(3965 modifiers_to_map_item_drop_quantity_also_apply_to_map_item_drop_rarity) != 0
                       ? Item Quantity : 0 )
Monster Pack Size  = stat(19953 map_implicit_pack_size_+%)
                   + stat(1026  map_pack_size_+%)
                   + bundle[1026]
```

Three things follow, and each of them is the opposite of what a server usually assumes:

- **`map_implicit_*` is the corruption implicit, not a base value.** Exactly three rows of `Mods` grant those three stats
  in the whole table: 6228 `MapCorruptionItemQuantity` (10..20), 6229 `MapCorruptionItemRarity` (8..12), 6230
  `MapCorruptionPackSize` (5..10) — all `Domain` 5, `GenerationType` 5 (corrupted). So a Vaal-orbed map gains
  10–20 quantity, 8–12 rarity and 5–10 pack size on top of its affixes, and an uncorrupted map has none of them.
  `[read-in-disassembler for the sum; read-in-build for the Mods rows]`
- **Rarity can be folded into quantity.** Stat 3965 makes the whole quantity total count again as rarity (that is the
  "modifiers to map item quantity also apply to map item rarity" keystone-style mod).
- **The quality term is a bundle, not a stat.** `int [item+520]` is the item's own number (the only per-item int the
  bundle scale reads) and the bundle's value divides by 100, which is the shape of quality: 20 % quality contributes
  20 × value/100 to each stat the bundle names. What the bundle's row *is* — and therefore whether 1 % of quality is one
  point of quantity — is `not-established`: the row is not one of the extracted tables, and the 0x208-offset writer was
  not chased. A server should treat `+1 quantity per 1 % quality` as a **documented stand-in** and keep it in one place.
- **There is no atlas term here.** The item's own mods are all this sums. The four "more maps / more scarabs / currency /
  cards" lines come from `_final_from_uber_mod` and `_final_from_quality` stats (20609, 20610, 20611, 20775) that only an
  uber/voidstone-era map carries, plus 6655 "Map Drop Chance", which `0x1421E7680` computes as **2 × quantity** and only
  when `byte [item+8] + 56` is non-zero and `0x1421F3310()` returns 98 — a special case whose condition is
  `not-established`.

**A second, smaller section agrees.** `0x142413DA0` is a tooltip section that `0x142401E00` calls three times
(`0x14240471A`, `0x14240537E`, `0x14240578B`) and it prints the same two lines from the built stat set only:
`stat(19951)+stat(1041)` and `stat(19952)+stat(1246)`, no quality bundle, rarity gated on `byte [obj+3885] == 0`. Two
sections printing the same two numbers is worth knowing before one of them looks authoritative.

**The area's numbers are not computed at all.** The Atlas map-node tooltip `0x1406B25F0` takes the **instance's** stat set
(`[[instance+328]+49784]+288`), copies stats 1365 `map_is_unidentified`, 2572 `map_is_corrupted`, 1041, 1246 and 1026
into a fresh map (`0x14242E150`), and hands it to the stat-description renderer `0x142430CC0` with
`Metadata/StatDescriptions/mirage_stat_descriptions.txt` when stat 22366 `map_is_djinn_recreated_area` is set, else
`Metadata/StatDescriptions/map_stat_descriptions.txt`. The quantity the player sees on a map node — atlas passives,
voidstones, sextants and all — is a value the server put in the area's stat set; the client's contribution is the text.
`[read-in-disassembler]`

## 2. Monster level

`MapTiers` is 17 rows and its `Level` column is `Tier + 67`: 68 at tier 1 … 83 at tier 16, 84 at tier 17 (`Level2` is the
same on every row). `WorldAreas.AreaLevel` of the map's `Regular_WorldAreasKey` agrees for ordinary maps (tier 1 →
68 … tier 16 → 83, tier 17 → 84) and differs for a handful of legacy and unique areas. `[read-in-build]`

The area generator `0x142150AE0` then decides the number that actually applies:

```
level = instance level byte (0 when unset)          // 0x1d field 10, mirrored at instance +0xD7CC
     ?: stat(12314 map_area_level_override)          // read off the area's stat set
     ?: WorldAreas.AreaLevel of the area
level = clamp(level, 1, 100)                        // 0x14013CFC0
```

proved by its own log line `"Generating level <N> area \"<name>\" with seed <S>"` right after the clamp.
`0x142189AA0` reads the same stat from a stat set for a query. `[read-in-disassembler]`

So a map's monster level is **`tier + 67` unless something overrides it**, and the two override hooks the client knows are
`map_area_level_override` (12314, no `Mods` row grants it — it is set by code) and `map_unique_area_level_+` (13764, whose
only grantor is 25283 `WatchstoneUniqueMapAreaLevel1`, `Domain` 25, +1). The item tooltip reads 13764 at `0x14240309D`,
which is the one place a *watchstone* is seen to move a level in the client. `[read-in-disassembler]`

There is **no per-voidstone level arithmetic in the client**: voidstones change the Atlas read (tier masks,
[RE 013](013-atlas-progress.md) §6) and gate which maps can be run, not a level formula. Any further "voidstones raise the
area level by N" rule is `not-established` and belongs to the server. `MapDeviceRecipes` (90 rows) carries a fixed
`AreaLevel` on 35 of them, which is where a map-device craft's own level comes from. `[read-in-build]`

## 3. What a map's mod pool actually carries

800 `Mods` rows are `Domain` 5 with `GenerationType` 1 or 2, using 213 distinct stats. The quantity / rarity / pack-size
trio is on 539 of them and, keeping only rows with a non-zero spawn weight, on 372, in four shapes:

| quantity | rarity | pack size | mods |
|---|---|---|---|
| 10 | 6 | 4 | 103 |
| 13 | 8 | 5 | 175 |
| 16 | 9 | 6 | 71 |
| 19 | 11 | 7 | 23 |

Every one of them grants all three at once, so a map's reward is **~13.6 quantity, ~8.2 rarity and ~5.1 pack size per
affix** — an affix count times a flat multiplier is the wrong shape, and so is a quantity-only model.
[30](../protocol/30-kalguur-mapping.md) §9 quotes 33/58/26/8 = 125 for the same four shapes; that is a narrower subset of
these same rows and its filter is not recorded, so take the shape from §9 and the incidence from here. `[read-in-build]`

Beyond the trio, what a map mod can move (occurrences among the 800):

| Class | Stats | Are they the map's or the area's? |
|---|---|---|
| quantity / rarity / pack | 1041 (779), 1246 (664), 1026 (541) | the map item's own, summed by §1 |
| corrupted drops | `map_items_drop_corrupted_%` (35) | area stat, server applies it |
| uber-era reward multipliers | 20609 more maps (8), 20610 more scarabs (13), 20611 currency (12) | map item, tooltip lines 5–7 |
| pack count | `map_number_of_rare_packs_+%` (5), `map_number_of_magic_packs_+%` (4), `map_additional_number_of_packs_to_choose` (3) | area stats |
| pack identity | `map_packs_are_*` (totems, skeletons, goatmen, undead_and_necromancers, animals, demons, humanoids, ghosts, vaal, kitava, solaris, lunaris, abomination_monsters…), `map_packs_fire_projectiles` | area stats; they rename what spawns, they do not add reward |
| extra content | `map_contains_additional_packs_of_vaal_monsters`, `map_area_contains_x_additional_clusters_of_volatile_barrels`, `map_contains_x_labyrinth_hazards`, the twelve `map_vaal_vessel_drop_*` | area stats |
| difficulty | `map_monsters_life_+%`, `_damage_+%`, resistances, charges, `map_monsters_always_crit`, … | area stats |

**The tables that turn an area stat into content are shipped in full.** `AdditionalMonsterPacksFromStats` (46 rows) keys
on `StatsKey` and names `MonsterPacksKeys`, an `AdditionalMonsterPacksStatMode`, a `PackCountStatsKey`, a
`PackSizeStatsKey` and a `T17SpawnChanceStatsKey`; `AdditionalMonstersFromMapStats` (14) keys a stat to a monster variety
list; `MapInhabitants` (25) keys a stat to its packs; `PlayerBuffsFromMapStats` (8) gives a map stat a buff template;
`Maps.MonsterPacksKeys` is the base pack list of each map and `Maps.Unique_WorldAreasKey` its unique variant. That is the
whole "this stat means these packs" mapping, in the client. `[read-in-build]`

## 4. The Atlas side: shipped, not computed

The client holds the tree and the node graph: `PassiveSkills` (5706 rows, with `AtlasGroup`, `IsAtlasWormhole`, `Stats` +
`Stat1Value`… so atlas passive nodes and their numbers are *in* it), `AtlasTrees`, `LeagueCustomAtlasTrees`,
`AtlasPassiveSkillTreeGroupType`, `AtlasNode` (182 rows: `Tier`, `Region`, `VoidstoneSlot`, `IsNormalMap` 113,
`IsUniqueMap` 23, `NotOnAtlas`, `DivCards`, `Area1`/`Area2`), `AtlasNodeDefinition`, `AtlasRegions` (4),
`AtlasVoidstoneSlots` (4), `AtlasMods` (141: a `Mods` row and an `AtlasModTiers`). `[read-in-build]`

The **state** is the server's, and the client is told it: the completed-node sets arrive as `0x1a3` / `0x1a4`
([RE 013](013-atlas-progress.md) §4), the voidstone sockets as the mask at instance `+0x70` / `+0x71`, and a socket click
is C→S `0xf6`. Atlas passive points are one of the unread bits of `0x1a3` ([RE 013](013-atlas-progress.md) §6).
`[read-in-disassembler, one reader per field]`

Numeric effects never arrive as a formula. An entity's stats are replicated as pairs — component 1 of the player blob
(`0x1421C98B0`) is a compact count followed by (key, value) pairs into `0x1424D65C0`, and the network stats provider
stores them without deriving anything ([04](../protocol/04-player-entity.md) §4.1). So **the client can name, draw and
describe an atlas passive; it cannot compute what one does to a map.** Which is why the map-node tooltip of §1 has to
read the area's stat set: there is no other way for it to know. `[read-in-disassembler]`

`AtlasProgressBarHover1` (2405, "Map Item Quantity Bonus: +{1}%") is filled from a value passed in; where that value is
computed is `not-established` — I did not find the site that produces it, and it is not in the tooltip path above.

## 5. The drop engine: what is shipped, what is run, what cannot be recovered

**(a) Tables the client ships.** `Mods` (40355), `Stats` (23362), `BaseItemTypes`, `CurrencyItems` (1962),
`Scarabs` (28), `ItemClasses`, `Maps`, `MapTiers`, `MapSeriesTiers` (162, one column per league series),
`AtlasNode.DivCards`, the `Additional*FromMapStats` family, `MonsterMapBossDifficulty` (90) and
`MonsterMapDifficulty`. Divination cards are **keyed per atlas area**: `AtlasNode.DivCards` is a list of `BaseItemTypes`
rows under `Metadata/Items/DivinationCards/…`, and there is no card-weight and no card-rarity table anywhere in
`data/tables`. `[read-in-build]`

**(b) Code the client runs.** Exactly the §1 aggregation and the §2 clamp: display arithmetic over the item's own mods and
over a stat set it was handed. No client function examines a monster, a rarity, a level and a drop table together — the
`0x1421E7xxx` family is reached only from tooltip builders, and the atlas hover only from the node tooltip.
`[read-in-disassembler for the callers; not-established as a negative over 104k functions]`

**(c) Only the server can do it.** Everything that decides *an item*: how many items a kill yields, which base, which
rarity, which mods, which card, which scarab, which currency, a boss's extra drops, and the map's own payout. The proof is
the protocol rather than a search: a dropped item reaches the client already finished, as a `WorldItem` object created by
`0x2bb` + wake `0x1a9` with the item's data inside ([13](../protocol/13-items.md) §5), and the ground store is the
Gateway's ([13](../protocol/13-items.md) §5). The client never asks what to drop and is never told a roll.

**What a server cannot recover:** the counts and weights of anything. The client carries no drop-weight table, no card
weight, no scarab weight, no currency weight, no boss extra-drop table, and `MonsterMapBossDifficulty`'s
`BossIncItemQuantity` / `BossIncItemRarity` are **0 on all 90 rows** ([30](../protocol/30-kalguur-mapping.md) §9). The
quantity / rarity / pack-size *inputs* are recoverable to the digit; the *payout function* they feed is not in the client
at all.

## 6. Unique and boss maps

`UniqueMaps` is 33 rows (`Name`, `WorldAreasKey`, `IsDropDisabled`), `WorldAreas.IsUniqueMapArea` marks the area, and
`Maps.Unique_WorldAreasKey` links a base to its unique area. `[read-in-build]`

Nothing in the Atlas path refuses a unique map: the map item tooltip's map block does not test for one, and the item class
flag `UsedInMapDevice` is what admits a map to the device. The refusal recorded in
[30](../protocol/30-kalguur-mapping.md) §9 (`+0x180 == 3` fails validity) belongs to the **Kingsmarch** device, not to the
Atlas; do not carry it over. A unique map's own level adjust is `map_unique_area_level_+` (§2), and
`ElderMapBossOverride` plus `MonsterMapBossDifficulty` are the boss-side tables — the latter carrying no reward numbers at
all. What a unique map pays out is `not-established` on the client side, i.e. server-side.

## 7. What the server should do

Each line is the number, its source, and how far to trust it.

1. **Item quantity** = Σ(`Mods` rows on the map, `map_item_drop_quantity_+%`) + corruption implicit + quality.
   Take the affix sum from `Mods` (`Domain` 5) — that is the client's own sum and a server must match it.
   `read-in-disassembler` for the shape, `read-in-build` for the values, **stand-in** for quality (one constant:
   +1 quantity per 1 % quality, §1).
2. **Item rarity** = the same with `map_item_drop_rarity_+%` / `map_implicit_item_drop_rarity_+%`, **plus the whole
   quantity total when stat 3965 is on the item**. That fold is real and cheap to forget: `read-in-disassembler`.
3. **Monster pack size** = Σ(`map_pack_size_+%`) + corruption implicit + quality. `read-in-disassembler`.
4. **Monster level** = `tier + 67`, clamped 1..100, then `map_area_level_override` if set, then
   `map_unique_area_level_+` for a unique. Send that number in `0x1d`; the client will draw it and use it for nothing
   else. `read-in-disassembler` + `read-in-build`.
5. **Extra content** = the map's `map_contains_*` / `map_number_of_*_packs_+%` / `map_packs_are_*` stats resolved through
   `AdditionalMonsterPacksFromStats` (`PackCountStatsKey`, `PackSizeStatsKey`) and `AdditionalMonstersFromMapStats`.
   `read-in-build` for the mapping; **the arithmetic that turns `PackCountStatsKey` into a count is `not-established`**,
   so a stand-in must be named as one.
6. **Atlas passives, voidstones, sextants:** do not try to read them out of the client. Keep them server-side as stat
   modifiers on the area's stat set — the same place GGG puts them, per §4 — and let the client's tooltip read them back.
   There is no client formula to match here, so this is not a stand-in: it is the only correct place.
7. **The payout itself** (how many items, which, at what rarity) **must** be a documented stand-in: the client carries no
   evidence for it (§5c). The `ItemDrops` class already says so in its own words; keep that statement and cite this page.

**Do not make a stand-in of:** the three §1 sums, the 1:1 rarity fold, the corruption implicits, `tier + 67`, the
clamp, or the shipped pack tables. Those are the client's, and a server that invents them will disagree with what the
player's own tooltip says about the same map.
