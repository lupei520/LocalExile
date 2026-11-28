# The Kingsmarch window field map: what is established tonight

The village's 21 per-job lookups all read a slot on their window object and ask the shared cache for
the (job, job type) pair behind it. Without knowing which slot holds what, none of them can be named.
This page is the map as far as tonight's reading established it - a handful of rows cited to
instructions, and the open offsets listed for whoever picks this up next. It lives with the shard
notes in [`../protocol/31-unread-client-messages.md`](../protocol/31-unread-client-messages.md) and
the shard's functions in the address index's Kingsmarch section.

## Established rows

Scan method: every function in the village's address range (`0x140500000`-`0x1405b0000`, the windows
and their handlers all live there) whose body reads one of these offsets on `param_1`, after deleting
the vtable-slot form `*param_1 + 0xNN` - which is a call through the object's vtable, not a field.
The count is the number of functions that read it; the meaning is read from what the readers do with
it, and is only stated where a reader's behaviour pins it down.

| offset | readers | established meaning | evidence |
|---|---|---|---|
| `+0x2e0` | 55 | the current job: the per-job lookups gate on it and pass the (job, job type) pair it anchors to the shared cache | `0x140541300`: `if (*(longlong *)(param_1 + 0x2e0) != 0)` then two table rows and a two-key lookup |
| `+0x3a0` | 12 | a cached object the window holds: readers check it for null, take it, and pass it on; one pairs it with `+0x3a8` | `0x14052b7e0`: `if (*(longlong *)(param_1 + 0x3a0) == 0)` then it builds one |
| `+0x3a8` | 13 | read together with `+0x3a0` in six functions - the second half of a pair, or the object `+0x3a0` points into | `0x140510470`, `0x14052b7e0`, `0x140530bb0`, `0x140531060`, `0x1405317d0`, `0x1405af5b0` all touch both |
| `+0x3ac` | 3 | a flag or small field beside the pair | `0x14052afc0` reads `+0x2e0` and `+0x3ac` together |
| `+0x3b4` | 3 | a small field, read with `+0x2e0` once | `0x14057ee80` reads both |
| `+0x408` | 11 | a count: one reader tests `1 < *(int *)(param_1 + 0x408) - 1U` | `0x14051ffc0` |
| `+0x410` | 10 | tested against zero in the same expression as `+0x408` - the pair is a count and an "is there any" flag | `0x14051ffc0`: `if ((*(longlong *)(param_1 + 0x410) == 0) || (1 < *(int *)(param_1 + 0x408) - 1U))` |

The village window also has a **byte flag at `+0x3d`** written four times by the ctor and read by the
layout routine - an initialization or visibility flag, exact meaning open.

## What the map does not say yet

* Which slot holds the **selected worker**, the **gold amount**, or the **job list** - the three a
  reader of the UI would expect first. The ctor's fields go in through child constructors, so the
  offsets have to be collected from each child's `this` usage, not from the ctor's own body.
* The **cached value's** meaning: the pair (job, job type) resolves to something the window then
  shows, and what that something is has not been read.
* Everything on the other two windows (shipping, town upgrade) - their ctors and layouts are named,
  their fields are not.

## The field map as the overnight run left it

The 2026-11-28 run carried the map much further - the settlement object's linkage (`+0x2d8` the
back-link, `+0x2e0` the settlement pointer that later readers use as the current job row, the
`+0x340/+0x348` pair the setter rotates), the shared child-element template both big windows follow
(`+0x220/+0x228/+0x298/+0x2a0` child handles, `+0x228` the sprite-bearing one), the per-window state
block, the cost-row children, and the job-type cache keys (`+0x320` type 4, `+0x370/+0x371` type 5,
`+0x324` type 3). The full table, with the writing and reading instruction for every row, is
[`cloud-naming-2026-11-28/window-fields.md`](cloud-naming-2026-11-28/window-fields.md); this page's
rows above are the subset established before that run and keep their own citations.

Two rows from the run change what the per-job lookups should be called: `+0x2e0` holds **the
settlement pointer**, which later readers use *as* the current job row, and `+0x408` is the
**VillageJobTypes row id** of the current job - the second half of the cache key, read directly off
the job row rather than from the window.

## How to finish it

Read a child constructor - `0x14050b800` calls about 283 of them - and list the offsets each child
reads on its own `this`. A child that reads `+0x160` of the window is a child bound to that field;
pair it with the sprite or label the child carries and the field gets its meaning from the UI it
feeds. That is mechanical, it is exactly what the cloud shards are set up to do, and each resolved
row names another function.

## The functions named from what they load, tonight

`0x140533550` (town-upgrade window layout), `0x1416a2a40` (rowboat ctor), `0x141626070` (the village
NPC roster: mayor, farmer, recruiter and the two truncated names), `0x1404fe140` (the gold display
ctor), `0x140581fe0` (the gamepad resource window). Two of the twelve the shard held turned out not
to be village functions at all - `0x14191cb90` is a settings panel that mentions Kalguur in one option
name, `0x1409ffe90` a payment window - and they were left unnamed rather than filed under the wrong
topic. Two more went the same way on a second look: `0x140fd6500` reads effect-parameter names
(`CurrentMovementSpeed`, `SpecificObjectFading`, `BlackHoleSkillPosition`) and `0x141794b00` reads
`specific_object_position` - the effect system, not the settlement; the word `kalguuran` in one
string is not a topic.
