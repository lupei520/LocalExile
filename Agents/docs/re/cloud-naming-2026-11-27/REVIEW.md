# Cloud naming, 2026-11-27: what was accepted and what was not

The ledger is [`names.jsonl`](names.jsonl) (4,307 records, 3,996 distinct addresses), from a run on
`Game.patched.exe`, sha256 `f98b0d4d…`, whose `.text` section is byte-identical to the release's
(`ba8ebaaebcff04e7…`) - so every code address in it holds for `3.29.3c`, which is the only identity
this page relies on.

**3,973 accepted**: 1,085 whose address the database already has (they became proposals), 2,863
whose address the index has never carried (they wait in `scripts/re/proposals.pending.json`).
**307 dropped** as exact copies of index names. **26 rejected** as disagreements with the index, and
this page is the record of what each one came to.

## The one the cloud was right about

`0x142150ae0`. The index named it `area generator: level byte ?: map_area_level_override …`, the cloud
named it `instance S→C dispatcher`. It is a 43,144-byte function, and the project's own static work
already records the instance dispatcher as `0x142150AE0–0x14215BA70` - the same function. So the
index row was naming one detail inside it as if it were the whole, and the cloud was right. The index
row now says what the function is.

## Where the index stands and the cloud's record is worse

| address | why the index wins |
|---|---|
| `0x1421664c0`, `0x142166660`, `0x142166800` | the cloud merged three lockstep rows into one name (`0x0192 / 0x0195 / 0x0196`) and attached that merged name to each address, so no row says one thing |
| `0x142199c20` | the cloud wrote `comp9`; the index says which slot it is and what it reads |
| `0x1421c98b0` | the cloud wrote `comp1 (stats-like)`; the index names the timer it updates |
| `0x142149550` | the cloud described the store (`stores the u32 at +0xd0`); the index says what that field means (the league category) |
| `0x1435ccac0` | the cloud described the four slots generically; the index gives their addresses |
| `0x1435ca8b0`, `0x1428f31c0` | cosmetic: one word added or dropped, no new claim |
| `0x14010bd30`, `0x14041b5d0` | the index is the more precise of the two |

## Where the cloud adds a real detail the index lacks

Kept as proposals rather than folded in, because the index's names are the ones the project cites;
these are the details worth adding when those rows are next touched: `0x1400f1180` (which slot this
no-op serves), `0x140f2c70` (that the asset-map entry is interned and loaded on first use),
`0x141f9c9d0` (the writer's field widths), `0x1422045d0` (the `row + 1` in the ClientStrings lookup),
`0x140512680` (the title row `0x1ccd` = row 7372, and that the kind comes from `panel+0x380`).

## Still open

`0x1429a6ec0` (index: `HNC key: km XOR 0x142feaed0, byte swaps`; cloud: `0x11: main cipher /
side-channel cipher`) and `0x14041b5d0` (index: `The Sovereign's C→S 0x2ca ruleset action opcodes
0-7`; cloud: `DeepwaterVoyageStart handler`) are two different claims about the same address. Neither
was accepted. Settling them means reading the body a third time with both readings in hand, which is
work for whoever next touches those two functions.

## What the run found that the project needs

* `c2s.json`'s `vtable` column is the class vtable **base**: slot 0 destructor, base+8 writer, base+0x10
  reader, base+0x18 copy factory - verified on 369 of 369 rows.
* `c2s.json`'s `fixed` column counts bytes in code order, counting each loop once and excluding
  trailing compact integers and wide strings: 63 of 68 writers agree; the six that do not, and the
  sizes read from the bodies, are in the archive's `work/NOTES_fixed_mismatch.md`.
* All 46 client-to-server messages the Gateway cannot frame now have a sender, a message-class vtable,
  a writer and the field layout that writer emits.
