# Kingsmarch window field map

Object = the village/settlement window ("panel") the kingsmarch shard functions operate on.
Evidence class for every row: read-in-disassembler (anchors cite exact instructions); where a
writer is outside the shard scope we say so instead of guessing. Offsets are hex, width bytes.

## Settlement object linkage

| offset | width | written by | read by | holds |
|---|---|---|---|---|
| +0x2d8 | 8 | (layout owner, not in shard scope) | 0x1404da1c0 (`mov rdx,[window+0x2d8]` before back-link store @0x1404da393) | the settlement-side object the window back-links |
| +0x2e0 | 8 | 0x1404da1c0 — `window+0x2e0 = settlement object` setter (`mov QWORD PTR [rbp+0x2e0],r14` @0x1404da385); 0x140529970 stores the current job row here during refresh | 0x14054d9a0 (panel populate needs +0x2e0/+0x300/+0x371), 0x14057c2b0 (Harbour panel ctor sends from panel+0x2e0), 0x140529de0/0x140529fe0 (passed through vtable slot +0x3a0), 0x140546d20/0x14054d480/0x140541300/0x140543dd0/0x1405687b0 (guard `cmp [rcx+0x2e0],rdi`; value → 0x141773d20) | the settlement (village snapshot) object pointer; later readers use it as the current VillageJobs job row |
| +0x2e0 (settlement side) | 8 | 0x1404da1c0 (`mov [rdx+0x2a0],r14` @0x1404da393, rdx=[window+0x2d8]) | — | back-link the settlement keeps to its window |
| +0x340/+0x348 | 8/8 | 0x1404da1c0 rotates the pair (`mov rax,[rbp+0x340]` then `mov [rbp+0x348],rax`) | 0x1404da1c0 prologue guard | two-slot handle pair the settlement setter rotates |
| +0x408 | 4 | (written with the job's VillageJobTypes id at row creation; not in shard scope) | 0x140529de0/0x140529fe0 (`movsxd rdx,[r14+0x408]`); 0x140529650 filters list elements `[rdx+0x408]==6` via 0x14052a1a0 | VillageJobTypes row id of the current job |

## Shared child-element template (town-upgrade 0x140533550 and Shipping gamepad 0x140581fe0)

| offset | width | written by | read by | holds |
|---|---|---|---|---|
| +0x44 / +0x45 | 8/8 | 0x140581fe0 ctor (@0x14058206e/0x14058207c), 0x140533550 ctor (param_1[0x44]/[0x45]) | 0x140581fe0 passes +0x45 to 0x141906d60 with the Shipping/GamepadResourceWindow sprite @0x1405821a8 | child element handles 1/2 (decomp index units) |
| +0x220 | 8 | 0x140533550 (@0x1405335b0), 0x140581fe0 (@0x14058206e) — both construct class 0x143030048 | dispatch via [slot+0x10]/[slot+0x18] (e.g. 0x140582154-0x14058217d) | child element handle #1 (shared class across both windows) |
| +0x228 | 8 | 0x140533550 (@0x1405335be), 0x140581fe0 (@0x14058207c) — class 0x1430315d0; 0x1405046f0 (`lea rdi,[rcx+0x228]`, image applied via [rdi]+0x50) | sprite setter 0x141906d60; worker pop-out hover/default image pick 0x1405046f0 (`cmp BYTE PTR [rcx+0x2cc],0x0` selects WorkerPopOutSlotHover vs Default) | child element handle #2 — the sprite-bearing child |
| +0x298 | 8 | 0x140533550 (class 0x1430e0bc0 @0x1405335cc), 0x140581fe0 (class 0x1430ec098 @0x14058208a), 0x14056eff0 (creates KalguurShipRiskPopup info label via widget factory, stores through vtable slot +0x10) | 0x140581fe0 links +0x298 into +0x2b0 via 0x14012b200; 0x14056eff0 (`mov rdi,[rcx+0x298]`, null-check → SetInfoLabel vtable call, bug-report on missing label) | child element handle #3 (per-window class differs) |
| +0x2a0 | 8 | 0x140533550 (→ class 0x1430d99c8, body = shared default empty-message reader 0x1400f1180), 0x140581fe0 (→ class 0x1430f2cb0, code 0x1405cefd8) | indirect calls | child element handle #4 |

## Window state block

| offset | width | written by | read by | holds |
|---|---|---|---|---|
| +0x2b0..+0x318 | 8 each | 0x140533550 zeroes the run @0x1405335e1-0x14053363c; 0x140581fe0 links +0x2b0 (0x14012b200) and zeroes +0x2a8/+0x2b8/+0x2c0/+0x2c8/+0x2cc | — | per-window state block; at +0x2d0 the Shipping window keeps a 21×0x10 table (0x15-iteration clear loop @0x140582130) |
| +0x2cc | 1 | (hover state owner, not in shard scope) | 0x1405046f0 (`cmp BYTE PTR [rcx+0x2cc],0x0`) | worker pop-out slot hover flag |
| +0x2d0 | 8 | (village stats owner, not in shard scope) | 0x140529de0/0x140529fe0 (tail `call 0x141fba210` with [rax+0x2d0] → +0xc810/+0xc40c reads); 0x140529970 (`cmp r8d,[rcx+0x344]` → 0x1418d4bd0) | gameplay stats object used by the job window |
| +0x30c/+0x314 | 1/1 | 0x1404fe140 (`mov BYTE PTR [rsi+0x30c],r12b` @0x1404fe269, `mov BYTE PTR [rsi+0x314],r15b` @0x1404fe27d) | same function's cost-row build branches | hire/fire window flag bytes (args 2 and 3) |
| +0x320 | 4/8 | 0x140533550: = ctor arg2 (r15) @0x140533643; vtable-called (`call [rdx+0x320]` @0x140533c40) | read @0x140535aa0; 0x140543dd0 (`mov ecx,[rsi+0x320]`) as job-type-4 cache key | town-upgrade window: selected-upgrade row handle; job window: job-type-4 toggle key |
| +0x324 | 1 | (job-type-3 state owner, not in shard scope) | 0x140546d20 (`cmp BYTE PTR [rcx+0x324],dil` ×2: entry guard + re-check before broadcast) | job-type-3 toggle-clear gate |
| +0x328 | 8 | 0x140533550: = ctor arg3 (rbx) @0x14053364a | — | ctor arg3 handle |
| +0x330 | 8+ | 0x140533550 builds the list root (`lea r12,[r14+0x330]` @0x140533698) | reads @0x140533c92/0x140534327/0x14053567b; passed &+0x330 @0x140535b48/0x140535b9c | in-window list of upgrade entries |
| +0x370/+0x371 | 1/1 | (job-type-5 state owner, not in shard scope) | 0x14054d480 (`movzx` BYTE [r14+0x370] as type-5 cache key; `cmp BYTE PTR [rcx+0x371],dil` ×2 as gate) | job-type-5 toggle key + gate |
| +0x371 | 1 | (panel populate owner) | 0x14054d9a0 (panel populate needs +0x2e0/+0x300/+0x371) | populate precondition byte |

## Cost-row children (hire/fire 0x1404fe140)

| offset | width | written by | read by | holds |
|---|---|---|---|---|
| +0x5a/+0x5c | 8/8 | 0x1404fe140 (`param_1[0x5a]`/`[0x5c]` = new VillageGoldSlot child) | 0x1404fe140: label setter 0x1418b91c0 on child+0x298 with "XXXX"; vtable +0x18 with 5, +0x68 with args | gold-cost child slots #1/#2 (VillageGoldSlot sprite) |

Contributors: lead (kingsmarch-1), km567 (kingsmarch-5/6/7), km234 (kingsmarch-2/3/4 — appended below when their rows land).

## Rows added from kingsmarch-2/3/4 (lead, pass 1)

| offset | width | written by | read by | holds |
|---|---|---|---|---|
| +0x59 | 4 | 0x140503950 ctor (10 when job row param_4+0xa8 empty, else row value via 0x142252050) | pop-out slot rendering | slot count for the worker pop-out |
| +0x2cc | 1 | 0x140503950 ctor (=0), 0x1405046f0 tests `cmp BYTE PTR [rcx+0x2cc],0x0` | 0x1405046f0 | hover flag picking WorkerPopOutSlotHover vs Default art |
| +0x160/+0x168 (settlement) | 8/8 | settlement update path | 0x1405414a0 label refresh (stride 0xb8 walk, entries keyed at +0xa8) | assigned-worker list begin/end |
| +0x2f8 | 8 | window build | 0x1405414a0/0x140568950 (guard + label via +0x298 slot) | worker pop-out panel pointer |
| +0x310/+0x318 | 8/8 | window build | 0x1405414a0 tail walk (entries: +0x30 → +0x2c gate, +0x48) | job entry list begin/end |
| +0x540/+0x544 | 1/1 | dispatcher 0x14176a8e0 emits them as byte payloads | notification consumers | npc_notification_triggered flag bytes (2nd requires +0x538==1) |
| +0x538 | 4 | window state | 0x14176a8e0 (`cmp *(int*)(param_1+0x538),1`) | gate for the second notification id 0x1c |
| +0x550 | 8 | window state | 0x14176a8e0 hash fetches via 0x1401aff80 (0xbfe765cb, 0xb94aa425) | notification-id store |

## Rows added from km234's own pass (work/pass1/km234/fields.md, 26 rows across 4 objects)

Town window object: +0x2e0 jobs state (filled by 0x14057fcb0 rebuild), +0x2a0 jobsChanged token (vtable 0x142296a20, stamp 0x143a6b028), +0x160 jobs vector (stride 0xb8), +0x2f8 rebuild guard, +0x308/+0x309 dirty flags (callers 0x140541010 → 0x1405414a0 / 0x140541a70), +0x310 row child list, +0x268/+0x324/+0x328 slider floats (0x1404fd0e0), +0x390 slider sound names (SettlersLeague_Shipping_AdjustLoop), +0x298 name text widget, +0x2e8 worker pop-out widget slot (0x140522d50/0x140523150; handler 0x1405033b0 show/hide bit 11), +0x2b8 gold widget, +0x370 tab hide element, +0x1e8 bit 11 tab-shown, shipping subwindow +0x308/+0x310/+0x318.
Jobs state object: +0x6e0 type byte, +0xa21 dirty flag, +0xa2c pending count.
Tilemap component: +0x18/+0x20 dimensions, +0x28 sector map ('Sector' key), +0x98 glide position (0x141e34540).
Job action dispatcher: +0x538 reroll gate (==1), +0x540/+0x544 notification flags, +0x550 NPC name source (hash 0xbfe765cb).
Note: km234's late batches (779/780) duplicated some VAs lead had already recorded in batch 777/778 mid-run — ledger kept first records, no conflicts, all 36 verified candidate; gate re-run OK (4393 records, 14608 anchors).
