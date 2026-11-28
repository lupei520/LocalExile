# What is still unnamed in the Kingsmarch settlement, and why

The village is 179 functions that either load a village sprite, a village UI element name, or a
village data table. 85 now have names: the 46 the project already had and the 39 named in the run of
2026-11-27. This page is about the rest - not as a to-do list, but as a record of *what evidence would
be needed*, so the next attempt does not repeat the attempt that failed.

## The one group that is left on purpose: 21 lookups into `VillageJobTypes`

Twenty-one functions load `Data/VillageJobTypes.dat`. Seventeen of them then call the same helper
(the shared table cache getter), and the second call each makes splits them into two families - one
that wraps the `VillageShippingPorts` row builder, one that wraps the `VillageJobTypes` builder. They
are 88 to 334 lines each, and they differ from one another by a constant and a field offset.

Reading one of them settles what they are, and it is not a table lookup. Each takes a window object,
checks a fixed slot on it (`+0x2e0` in the one read for this page), builds a **two-element key** from
a `VillageJobs` row and a `VillageJobTypes` row, and looks the pair up in a shared hash map with
`142264e40`, then releases the reference counts. So the village caches a value per (job, job type)
pair, and these twenty-one functions are the per-slot code that asks for it.

That makes the missing evidence the **window's field map**, not the table's columns: which slot holds
which job, and what the cached value is used for. A name today could only say "asks the cache for the
job in slot +0x2e0" - which is the shape of the code, not the meaning of the slot. The three tables'
columns are known (`Id`, `Icon`, `StateText`, `MaxWorkersStat`, `JobSpeedStat` for `VillageJobTypes`;
`JobType`, `Status`, `Stat`, `StatValue` for `VillageJobs`; fourteen for `VillageShippingPorts`), and
they are not what stands in the way.

## The rest are small UI handlers with no self-description

The remaining functions are 15 to 120 lines, most with no strings at all: button callbacks, refresh
helpers, and the per-tab show/hide toggles. Their identity would come from the control that owns
them - which is a field of a window object, not a name - or from a run that clicks the button and
watches what changes. Neither is a static reading, so they are left alone rather than given names
that describe their shape.

## What would make this tractable

1. **The row layout of the village data tables.** `Data/VillageJobTypes.dat`, `Data/VillageJobs.dat`
   and `Data/VillageShippingPorts.dat` are in `data/tables/`; what is missing is which column is
   which, which one client code reads at each offset. Once that is written down, the 21 lookups name
   themselves.
2. **The window object's field map.** Every one of these handlers takes `this` and reads a fixed
   offset. A field map per window - offset, type, what puts it there - turns "reads +0x3a0" into a
   statement about the UI.
3. **A live click.** For the toggles, one run with the panel open and one click names more than the
   rest of the static work would.

## How the 39 that were named got their names

For the next attempt to aim the same way:

* a function that requests a table by name (`FUN_1400f07f0("Loaders::VillageJobs", …)`) is the
  builder of that table's row object - the strongest evidence there is, because the function says
  what it wants;
* a function that loads `SettlersLeague_Shipping_AssignCrew` is the 'assign crew' button's
  constructor or handler - the client's own name for the control;
* a function that loads `Art/2DArt/UIImages/InGame/Village/HireFireWorkers/` belongs to the
  hire-fire-workers window - the client's own feature directory;
* the role inside that identity comes from the body: a vtable written through `param_1` is a
  constructor, a hundred calls that create and place children is a layout routine.
