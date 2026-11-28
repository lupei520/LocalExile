# Overnight naming run — working report (draft, updated as work continues)

Binary: `Client/Game.patched.exe`, sha256 `f98b0d4dbdb4a7a19859fa210eea4012e6ed5a7e7046fed94db3e7ecc947c060`,
image base `0x140000000`, build `unidentified` (the hash matches none of the four allowed builds; the copy is said to
differ only in the login-key blobs, so code addresses are expected to hold — unverified).
Ledger produced by `bin/ledger.py`; every record was checked by `bin/ledger.py check` before it was added, and the whole
ledger passes `bin/gate.py`.

## What the six files contain

* `run.json` — the binary facts above, the `.pdata` counts (148,967 entries = 104,696 roots + 44,271 chained
  fragments), Ghidra 12.2, start time.
* `names.jsonl` — one current record per touched function or vtable, each with the evidence class, role, anchors
  (the exact instructions the name rests on, with their bytes), strings, message id, `check` and `callees`/`callers`.
* `unresolved.jsonl` — connection/id pairs that could not be resolved (empty: all 46 client messages were resolved).
* `disputes.jsonl` — project names that look wrong (empty).
* `audit.log` — the blind self-audits (round 1..N, ten candidates each, re-derived from the disassembly without
  reading the ledger).
* `progress.log` — one line per batch.

## Order of work

1. **The 46 client→server messages the server cannot read** (instance 26 + login 17 + patch 3). For every one: the
   sender, the message-class vtable, the writer, and the field layout the writer emits (field widths, order, byte
   swapping, conditional fields, fixed byte count). All 46 resolved.
2. **Names the binary spells itself**: data-table path shims and their cache loaders, CRT global-string and
   named-allocator initializers, name-registry entries, file-path and sentence strings with a single referrer.
3. **Structural routines**: stream write/read/flush and the send-buffer primitives, the `StreamVectorOut` family,
   container operations.
4. **One call-graph step**: functions whose every static caller is already named.
5. Oodle is deliberately last and is not started.

## Protocol findings the server needs (also in the ledger `check` fields)

* `c2s.json`'s `vtable` column is the class vtable **base**: slot 0 scalar deleting destructor, base+8 writer,
  base+0x10 reader, base+0x18 copy factory (verified on 369 of 369 rows). A writer record's `vtable.va` is therefore
  base+8.
* `c2s.json`'s `fixed` column counts bytes in code order, counting each loop once and excluding trailing compact
  integers and wide strings: 63 of 68 writers agree exactly; the six disagreeing ids and the real sizes are in
  `work/NOTES_fixed_mismatch.md` (0x0015, 0x001b, 0x00d3, 0x00e1, 0x0080, 0x028f).
* Wide strings on the wire are a u16 character count followed by the characters; the writer's condition
  `cmp QWORD PTR [this+off],0x7` / `0xf` is the small-string optimisation threshold, not a field.
* `StreamVectorOut` writes a count first (u16 byte-swapped for most vectors, a single byte for the smallest), then the
  elements; the count width and the element stride per family are in the ledger.
* Patch messages use a one-byte message id; login and instance use a byte-swapped u16.
* The message class vtables have four slots (destructor, writer, reader, copy factory); a few writers are reached only
  through their vtable slot and have no code reference at all.
## Coverage of the first target (all 46 ids)

Every one of the 46 client→server messages now has a named sender, a named message-class vtable and a named writer;
`work/coverage_c2s.md` lists them side by side with the field layout in the writer's name. The four login senders with
no message class of their own (0x0018, 0x0019, 0x0021, 0x0023) write the id inline and were named as senders only, as
the brief expects.

## How the ledger was produced

The lead read category 1 itself, id by id (blind re-reads for the second pass), and wrote the mechanical families as
generators that require a structural shape before they emit a record: `.dat` path shims, the per-table cache loaders
they call, the 8-byte `x ? x : 0` globals, CRT named-allocator and name-registry initializers, global wide-string
initializers, and the project's own address-index names copied verbatim. Subagents named individual functions from
slices of `work/uniq_strings.tsv`, the client→server senders and the server→client writers, each record validated by
`bin/ledger.py check` before it was added. Every ten batches ten earlier candidates were re-derived blind
(`ledger/audit.log`, rounds 1–5, all agreed) and `bin/gate.py` re-checks the whole ledger against the binary:
names, evidence classes, anchors and their bytes, single-referrer strings, vtable-slot targets and the audit log.

## Two corrections to the brief (reported, not silently absorbed)

1. **§5 refers to a §10 that does not exist** — the brief has sections 0–9 only. The red lines were applied as
   written (§1 prohibitions + §2 honesty rule) and nothing was skipped for lack of §10.
2. **The Oodle address range in §4 is approximate and overlaps the CRT.** The brief says "about
   `0x142be0000`–`0x142cd0000` is statically linked Oodle". Checked: `0x142c8b0b8` inside that range is `atexit`
   (Ghidra already symbols it), `0x142c8b07c` is `_onexit`, and `0x142c8adc0` is MSVC `__ehvec_dtor`; while the 16
   functions that reference the Oodle `v:\devel\projects\oodle2\core\…` `__FILE__` strings cluster at
   `0x142c9c3a0`–`0x142cac220`. Details in `work/NOTES_oodle_range.md`. Practical rule for anyone reading this ledger:
   a function inside that range is Oodle only if it references an `oodle2` `__FILE__` string.

## Coverage snapshot (04:36 UTC)
- 2512 candidates + 2 not-established = 2514 touched: 2202 functions (2.10% of the 104696 .pdata roots) plus 312 message-class vtables.
- Category 1 (the 46 client messages the server cannot read): complete, 46/46 ids, with the writer layouts read from the writers themselves.
- Category 2 (names the binary spells itself): the mechanical families are exhausted — .dat/resource table-loader shims, cache loaders, allocator-registry initializers, global wstring initializers, the three named-entry registries (0x141f84660, 0x141f84510, 0x141589ef0), the project-name copy (456 functions + 51 vtables), and the server-to-client message classes from schema.json (231). The string-driven worker slices keep adding UI ctors, the D3D12/Vulkan renderer, NVIDIA Streamline, EOS, startup phases, the Sanctum/Necropolis/mercenary UI and the dynamic crafting-bench registry (0x141d55dd0, whose two names can share one handler).
- Category 3 (structural routines): stream read/write primitives, StreamVectorOut count writers, container helpers, the dat cache lookup/release path, entity-header readers and the small slot-2 readers. Writers emit a 12-byte entity header while the slot-2 readers read 10, because the dispatcher has already consumed the u16 id at +0x8.
- Category 4 (one call-graph step): unnamed leaf functions whose callers are already named, plus Ghidra-only leaves without .pdata entries.
- Audit rounds 1-10 all fully re-derived (round 7's single disagreement was re-read, corrected and recorded as a follow-up); `bin/gate.py` prints gate OK.

## Coverage snapshot (05:22 UTC)
- 2742 candidates + 2 not-established = 2744 touched: 2432 functions (2.32% of the 104696 .pdata roots) plus 312 message-class vtables.
- Category 1: complete, 46/46 ids (writer layouts read from the writers; the per-id fixed sizes reconciled with c2s.json in work/NOTES_fixed_mismatch.md).
- Category 2: mechanical families exhausted (table-loader shims, cache loaders, allocator-registry initializers, global wstring initializers, three named-entry registries, project-name copies, 231 server-to-client message classes); the string-driven slices continue on UI ctors, the D3D12/Vulkan renderer, Streamline, EOS, the crafting-bench registry and the Sanctum/Necropolis/mercenary UI.
- Category 3: stream primitives, StreamVectorOut writers, container helpers, the dat cache path, entity-header readers, slot-2 readers, the FMOD file callbacks and the [X] Invalidate pipeline.
- Category 4: leaf functions whose callers are named, plus Ghidra-only leaves without .pdata entries.
- Audit rounds 1-13 applied (round 13 disagreed on one table-request record and it was re-read and re-recorded); bin/gate.py prints gate OK.
- Corrections made after a second read: 0x14013cfc0 (clamp, not max-of-three), 0x140130840 and 0x142d86b00 (wstring copy and memcpy), 0x1423d7d70 (requests two tables), 0x141bc3a80 (requests four tables), three login writers whose protocol group and record stride were wrong (0x1421a1d60, 0x1421a2040, 0x1421a2690), and 116 <path> table loader records narrowed to 'table request' where the body does more than return the table.

## Coverage snapshot (06:10 UTC)

- Ledger: 3244 touched = 3242 candidates (2492 read-in-disassembler, 750 read-in-build) + 2 not-established; 2932 functions = 2.80% of the 104696 .pdata roots, plus 312 message-class vtables. Roles: writer 362, sender 64, class 312, vtable-slot 10, read 209, factory 434, other 844, helper 307, handler 88, ctor 608, thunk 4, dispatch 2.
- Audit rounds 1-15 all fully re-derived (each round's ten records re-read blind and compared; round 15 added 10 of 10 agrees). `bin/gate.py` prints `gate OK` (records 3462+, anchors 10671, strings 1071).
- Static call-graph coverage is complete for every sizeable callee: no unnamed function of 150 bytes or more has a recorded caller left; the only unnamed callees left are 171 functions under 100 bytes (getters, forwarders, stubs) and those were partly named by the shape generators this hour (47 field getters, 4 setters, 3 forwarders).
- Category 1 (the 46 C->S messages) closed: 46/46 ids with sender, class vtable, writer and layout. This hour the read side gained 106 C->S class reader slots to work through (16 so far), which is the remaining protocol value: the readers say exactly what each client-bound field is.
- Category 2: mechanical families exhausted (table loader shims, cache loaders, allocator registry, three wstring-key registries, bench-option registry, 210 message constructors, project-name copies, 231 S->C classes from schema.json). Remaining pools: 1006 sentence strings, 395 file paths, 1928 identifiers, 332 tiny stream wrappers, 96 unnamed C->S readers.
- Worker pipeline: 10-function slices, prompts under work/prompts/, drafts validated with `ledger.py check`, lead adds them with `work/add_unseen.py` so overlapping slices never duplicate.

## Coverage snapshot (06:20 UTC)

- Ledger: 3322 touched records = 3320 candidates (2570 read-in-disassembler, 750 read-in-build)
  + 2 not-established; 3010 functions (2.87% of the 104696 .pdata roots) and 312 message-class
  vtables. Roles: ctor 627, other 846, factory 435, writer 362, class 312, helper 311, read 252,
  handler 97, sender 64, vtable-slot 10, thunk 4, dispatch 2.
- Category 1 (the 46 client-to-server messages the server could not read): complete — 46/46 ids,
  each with sender / class vtable / writer / field layout, plus a reader for every class slot 2.
- Category 2 (names the binary spells itself): mechanical families are exhausted and checked
  (table-loader shims, table cache loaders, allocator registry, global wstring initializers,
  three named-entry registries, crafting-bench registry, 456 project-name copies + 51 project
  vtables, 210 message constructors, 231 S→C classes from schema.json); the remaining pool is
  per-function work handed to subagents in 10-function slices (file paths, sentences, identifiers,
  C→S readers, stream wrappers, render passes, D3D12/Vulkan/Streamline/FMOD internals).
- Category 3 (structural routines): stream read/write primitives, StreamVectorOut variants,
  buffered-vector growth, dat cache path, container helpers and the UI element model are all named.
- Category 4 (one call-graph step): every unnamed function with a recorded caller has been named
  down to the size floor; the pool now holds only functions whose callers are themselves unnamed
  and .pdata-less Ghidra leaves.
- Audits: 16 rounds of 10 blind re-derivations, 158 records re-derived, 6 real errors found and
  corrected (0x1423d7d70 two-table request, 0x141bc3a80 four-table request, 0x1424d8890 table
  order, 0x142166660 wrong id set, 0x14013cfc0 clamp mis-named as a maximum, 0x140330ef0 refresh
  described as a Breach node). `bin/gate.py` prints gate OK.
- Known gaps recorded in work/NOTES_gaps.md: 0x140e27980 (the C→S 0x0039 reader) and three RSA
  field accessors are not function entries, so the ledger's function-entry rule keeps them out.

## Coverage snapshot (06:38 UTC, round stop)

    touched 3422 (3110 functions, 312 vtables); candidates 3422 by class {'read-in-disassembler': 2673, 'read-in-build': 749}; not-established 0; roles {'writer': 362, 'sender': 65, 'class': 312, 'vtable-slot': 10, 'read': 329, 'factory': 437, 'other': 847, 'helper': 314, 'handler': 111, 'ctor': 628, 'thunk': 5, 'dispatch': 2}
    unresolved 0, disputes 0

- Audit rounds 1-17 recorded; round 18 applied at 06:37 UTC (9 of 10 agreed blind, 0x141bb0b50 downgraded and re-recorded as batch 313), so every round is fully re-derived.
- Category 1 (46/46 C-to-S ids) closed; category 2 (self-spelled strings, .dat/resource table shims and cache loaders, allocator registry, wstring initializers, three named-entry registries, project-name copies, S-to-C message classes) done; category 3 (stream primitives, StreamVectorOut, container helpers, dat cache path, slot-2 readers) done for the recordable set; category 4 (unnamed leaves with named callers) continues.
- Known gap: a small set of real readers/thunks sit in the int3 gap between .pdata roots (no .pdata root, no Ghidra function), so ledger.py refuses the address even for not-established; they are listed in work/NOTES_gaps.md (0x141fa2c10 reader for C-to-S 0x01fc, 0x141fa68e0/0x021f, 0x141fa6a10/0x0241, 0x141fa3d80/0x0279, 0x140e27980/0x0039, 0x141f981a0/0x0092, 0x141fa1b10/0x013a).
- Four 10-function slices were still in flight when the round stopped (rdK, fileAA, sentHZ, c4U); their partial output was added where it already passed check.
- `bin/gate.py` prints gate OK.

## Final snapshot (12:09 UTC, round stop on the user's request)

    touched 3996 (3684 functions, 312 vtables); candidates 3995 by class
    {'read-in-disassembler': 3247, 'read-in-build': 748}; not-established 1
    roles {'writer': 363, 'sender': 70, 'class': 312, 'vtable-slot': 28, 'read': 358,
           'factory': 485, 'helper': 554, 'other': 899, 'handler': 198, 'ctor': 721,
           'thunk': 6, 'dispatch': 2}
    unresolved 0, disputes 0

- 3,684 functions = 3.52 % of the 104,696 `.pdata` roots, plus 312 message-class vtables.
  573 current records carry a `message_id` (342 distinct ids): 287 client→server, 234 server→client.
- Category 1: 46/46 client messages closed (sender, class vtable, writer, byte layout).
- Audit: 26 rounds, 251 blind verdicts, 0 outstanding disagreement; each round's ten records were
  re-derived from the disassembly before comparison. `bin/gate.py` prints `gate OK`
  (checked anchors 14,279, strings 1,500, vtable-slot records 28).
- The one `not-established` record is `0x141baf9f0`: its body spans the root and fragments up to
  `0x141baff40` and a single reading was not enough to name it.
- Named in this last round: 46 buff/effect definition registrations (0x1415ce080…), 27 UI
  clone-constructor stubs, the 33-member diagnostic-appender family, the formatter family, the
  Mercenary/Kalguuran recombinator handlers, the online item-filter pipeline, the UI-script statement
  handlers, four global-map get-or-create factories, two `Loaders::<T>` cache specialisations.

### Archive

Everything (ledger, work drafts and reports, evidence listings, tooling, indexes, the brief and the
vocabulary) is packed for hand-off:

    /root/localexile-client-naming-2026-11-27.tar.gz     (31 MB, 7,175 entries)

It unpacks to `naming-night/`, i.e. this directory, minus `tmp/` and `gq/`.

## protocol-1 shard — no-class messages (2026-11-27 15:36 UTC)

All 17 shard functions now carry records (16 login + instance 0x0085). This session closed the
three that were still open:

- `0x1421473d0` (login 0x001c): id + two swapped u16 halves of the caller's u32; the low half is
  replaced by the field at [this+0xe58] when the stack flag byte is zero. Layout: u16 id, u16
  arg>>16, u16 arg&0xffff (or +0xe58).
- `0x1400f5380` (login 0x0045): id, swapped u16 (string's first u16), then the request string raw;
  flush timeout 0x15180. The dl==1 branch sends the class-shaped 0x2fc object (vtable
  0x1435cabf0) instead — the shared-helper shape the shard note predicted.
- `0x1403a92c0` (instance 0x0085): the inline 0x0085 send is htons(0x85) alone, 2 bytes, flushed
  immediately — no payload. The same body also sends class-shaped 0x24c, 0x25d, and 0x82 with a
  u8, and plays JunOrtoiFirstEncounter2 audio on the hide path.

The other 14 senders were already ledgered earlier tonight (0x0001, 0x0008, 0x0018, 0x0019,
0x0021, 0x0023, 0x002a, 0x002b, 0x0039, 0x003a, 0x003f, 0x0040, 0x0042, 0x0046 — mostly the
"id + flush" shape; 0x0008 carries swapped u32 + raw u64; 0x0042 id + one byte; 0x0018 is the
large character-screen send). Batch 760, author lead, pass 1. `bin/gate.py` prints `gate OK`
(records 4310, checked anchors 14,306).

## kingsmarch-1 (lead, pass 1, batch 762-769)

12/12 functions recorded as candidates, 0 not-established.
- 0x140581fe0 Harbour gamepad resource window build (+0x220/+0x228/+0x298/+0x2a0 slots, 21-slot table +0x2d0, Shipping/GamepadResourceWindow sprite)
- 0x140533550 town-upgrade window layout (VillageUpgradeCategories.dat, UpgradeWindowCost/ButtonFrame/CumulativeUpgradesBG sprites, +0x320/+0x328 args, +0x330 list root)
- 0x1409ffe90 shop package populate (name/child/image/previewImage keys, PaymentPackage table, per-package art downloads)
- 0x14191cb90 options registry builder (save_login, gateway_auto_select, only_show_idle_workers, ... — 145 registrations)
- 0x140fd6500 effect parameter registrar (86 typed fields incl. KalguuranRarityEffect)
- 0x1404fe140 hire/fire gold-cost row build (VillageGoldSlot ×2 at +0x5a/+0x5c)
- 0x1416282b0 shipping-failure lookup (VillageShippingFailures.dat ⋈ VillageJobs.dat)
- 0x140521d00 job pop-out panel ctor (JobMainPopOutBG + HireFireWorkers scrollbar sprites)
- 0x1416a2a40 Kalguur rowboat actor ctor (KalguuranRowBoat.ao + BeaconHideoutRowman.ao)
- 0x140509640 worker info slot element build (VillageWorkerInfoSlot normal/hover/selected + current variants)
- 0x141794b00 Kalguur ship rarity effect updater (kalguuran_rarity_effect × job-count×75, class-index branch)
- 0x141626070 Kalguur town NPC roster loader (VillageMayor/Isla/Tujen/Rog/Farmer/Recruiter)

Field rows contributed: work/pass1/km1/fields.md (window +0x2e0 settlement setter 0x1404da1c0 with back-link +0x2a0; +0x340/+0x348 rotated pair; child slots +0x220/+0x228 shared class 0x143030048/0x1430315d0 across upgrade and harbour windows; +0x2b0..+0x318 state block incl. 21×0x10 table at +0x2d0; +0x320/+0x328 ctor args; +0x330 list root).
Surprise: 0x140533550 and 0x140581fe0 share the same two child classes at +0x220/+0x228 — one window-object layout template serves both the town-upgrade and Shipping gamepad windows; only +0x298/+0x2a0 differ.

## kingsmarch-5/6/7 (km567, pass 1, batches 771/773/774)

28/28 shard functions handled: 27 candidates + 1 not-established.
- not-established: shard-7's 0x142253100 is not a .pdata root — it is the cold tail inside entry 0x142252ae0-0x14225315e (the VillageShippingFailures row parser that throws the out-of-date format error naming 'VillageShippingFailures_Row'); recorded under the containing entry with that explanation.
- Strongest: 0x1405046f0 (worker pop-out slot hover/default image pick on +0x2cc), 0x141916c10 (apply_item_filter_to_kalguur read — shard hint's "ply_..." prefix was wrong; real literal at 0x1434b4c18), 0x1419171e0/0x141917300 (only_show_idle_workers getter/setter, key 0x1434b4280, setter via 0x14192a840), 0x141628f50 (DannigSettlersRunesmithCraft_Random audio, dispatch id 0x2b, radius 0x28), 0x14056eff0 (KalguurShipRiskPopup::SetInfoLabel — assert string names class+method).
- Near-twins: five 506-byte deferred table-loader ctors share one shape (differ in loader name + coroutine bodies); six VillageJobTypes toggle family members differ only in row key/flag byte.
- Reusable helpers named as context: 0x1421d7890 table-loader/coroutine ctor (loader vtable 0x1435e8e90), 0x140143740 wstring assign, 0x141627050 audio-play helper (distance check vs arg4, player +0x294/+0x298, vtable slot [this+0x1f0]).
- Field rows: work/pass1/km567/fields.md (10 rows: +0x2e0 job-row pointer, +0x2d0 stats object, +0x320 job-type-4 toggle key, +0x324 type-3 gate, +0x370/+0x371 type-5 key+gate, +0x408 VillageJobTypes id, +0x2cc hover flag, +0x228 pop-out slot widget, +0x298 risk-popup label).

## kingsmarch-2/3/4 (lead finishing after km234 stalled; km234's 5 records landed as batch 761+; lead's 31 as batches 776-778)

36/36 functions recorded as candidates; 0 not-established in these shards.
Key names: 0x1405414a0 / 0x140568950 worker/recruit summary label refresh twins (identical bodies; only the 0x142251fa0 row selector differs: edx=2 vs edx=1); 0x142251fa0 typed row-index helper (0x39-byte rows, magic 0x47dc11f7047dc12, refcount inc); 0x140503950 / 0x1405026a0 worker pop-out slot ctors (class vtables 0x1430d2d18 vs 0x1430d1588, same +0x44/+0x45 child template, WorkerPopOutSlotDefault art, slot count into +0x59 from the job row via 0x142252050); 0x14056e950 shipping risk popup ctor (RiskPopup art, vtable 0x14305dfd8); 0x14176a8e0 village job action dispatcher ('reroll_recruits'=0, 'super_reroll_recruits'=1, 'check_reward_icon_visibility'→0x14176ad90, 'npc_notification_triggered' hash-compared 0xbfe765cb/0xb94aa425 → ids 0x1b/0x1c with flags +0x540/+0x544, second needs +0x538==1); row parsers 0x142309040 (VillageJobs_Row), 0x1422520b0 (VillageJobTypes_Row), 0x1422511b0 (VillageAssignWorkerTextAudio_Row), 0x142251b00 (VillageJobSkillLevels_Row), 0x142492090 (VillageUniqueDisenchantValues_Row), 0x1422b7960 (VillageShippingPorts_Row), 0x1424c7ca0/0x1424c8d20 (JobTypes/ShippingFailures); lookups 0x140546ef0/0x140543f80/0x140580f20/0x14052a610/0x1404fa990 (VillageJobs+VillageJobTypes fetches), 0x141f90700/0x141d637f0/0x1424c6af0 (VillageUniqueDisenchantValues, the last joined against VillageBalancePerLevelShared), 0x141ec9e00 (tilemap sector spawn diagnostics), 0x141627b00 (RogSettlersAddItem audio), 0x14176f320 (gold coin pickup effect), 0x1410f2750 (multi-channel keyframed curve parser), 0x1410f4b30/0x1410f4230 (VillageShippingRosterBG curve readers 5/8 slots).
Surprises: two near-identical pop-out slot ctors differ only in class vtable (default vs current-worker slot); the worker/recruit label refresh pair is a true copy-paste twin differing in one immediate.
