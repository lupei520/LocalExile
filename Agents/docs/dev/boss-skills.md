# Building a boss skill

The rules below are what the other bosses in this repo already do, and each line points at the code that proves it.
They are written down because every boss needs the same five numbers, and a boss that mixes them up looks right in the
log and wrong on screen.

## One clock

The client plays a skill's animation for exactly the duration the server sends as the action's time: it does not play
the rig clip's own length, it stretches or cuts the clip to that number. So the number the server sends *is* the
animation's length, and the server must lay out its hits with the same number — otherwise the animation and the
damage run on two different clocks.

- The duration in the skill record is the one the client uses. `AtlasBosses.ActionSeconds` computes it once
  (`Modules/Core/Game/Monster/AtlasBosses.cs`) and `AtlasBosses.SkillsFor` writes the same number into the record's
  `base_spell_cast_time_ms` / `virtual_base_spell_cast_time_ms`.
- The contact is a **fraction** of that number, never a fixed moment in the clip:
  `contact = clip contact / clip length × action seconds` (`ShaperFight.FlickerSlam`: 800 ms of 1500 ms;
  `ShaperFight.Intermission`: the `bullethell_start` clip is 3000 ms and the action is 5000 ms, so the clip is
  stretched to it).
- A skill with its own row takes the duration from the row (`the Celestial Beam's row says 1000 ms and the rig's
  `beam_start` is 2500 ms`, so the client stretches the charge to a second and the beam ends with the action — live
  2026-11-13). A skill with its own clip plays the clip whole.
- The effect's lifetime is a third number: the client reads the virtual `skill_effect_duration` (key `0x168`), not
  `base_skill_effect_duration` — [11-skills](../../docs/protocol/11-skills.md) §4, and
  `F:/LocalExile-RE-Database/scripts/re/frida/dump-effect-duration.js`. Sending only the base stat leaves the effect's lifetime unset.
- The boss is busy for the whole of it. A skill that owns the ground for three seconds holds the monster's action
  for the charge *and* the burn, or the next skill overlaps it.

## Damage: three sources, and a DoT is not a hit

| what | where it comes from | code |
|---|---|---|
| a degen | the granted effect's own stat set: `base_{physical,fire,cold,lightning,chaos}_damage_to_deal_per_minute` ÷ 60 | `AtlasBosses.DamageOverTime` (the rows are constant at every level) |
| a hit | the monster's own damage (variety) × the skill row's multiplier × (1 + `active_skill_damage_+%_final` / 100) | `KitavaActFive.cs`, `VaalOversoul.cs`, `IzaroSkills.cs` (the last also adds `active_skill_physical_damage_+%_final`) |
| the final multiplier | the skill's stat, read as `Raw("active_skill_damage_+%_final")` | `BossKits.cs`, `DepravedTrinity.cs` |

A final multiplier read out of the table beats a constant written into the code; keep the constant only as a fallback.

**A DoT is not a hit.** It has no hit, it cannot critically strike and it uses that type's resistance
([20-damage](../../docs/protocol/20-damage.md) §3). So:

- a multi-element degen is **several degen**, one per element, each with its own resistance — never one summed
  number. A hit, by contrast, is one packet with a range per type, and the mitigation is done per type
  (`Combat.MonsterHitResistance`, called per component).
- armour does not touch a degen (it reduces hits); a degen's physical part is not reduced by armour either.
- the framework's own degen carries the damage per second, the remaining seconds and a carry, and ticks without
  losing fractions (`DamageOverTime` in `src/GameServer.Core/World/DamagePacket.cs`, applied to a player through
  `PlayerAilments`). A boss that deals a burn as a row of ordinary hits gets every hit's armour, crit and damage
  number with it — that is the difference between "the ground burns you" and "six numbers appear".

## Where a hit lands

- Distances are **integer cell coordinates**; the distance between two cells is the Euclidean distance between their
  centres (`AtlasBossFight.Distance`). There is no cell-edge, no tolerance and no line of sight: one cell off is a
  miss, and height and surfaces are not consulted.
- A band (a beam) is the distance from the point to the **segment**: `t` clamped to [0, 1], the projection rounded
  back to a cell, and that distance compared with the half width (`ShaperFight.OnBeam`). A circle is
  `distance ≤ radius`; take the radius from the skill's stat when it has one, otherwise it is a development figure.
- A point that is inside the effect when it ticks takes the tick's damage; the effect is judged where the player
  stands, not where the boss was when he cast it.

## Phases and forms

A boss's phases are the object's **Transitionable** component, not a skill and not a new model id
([10-chat-and-commands](../../docs/protocol/10-chat-and-commands.md) §"Transitionable"):

- the message is `0x2bc` (component update) with a `u8` state: the low seven bits are the state, bit 7 is "transition
  in progress". The states run **1..num_states**; state 0 is not valid and the client's state-0 post-create event
  crashes.
- the client runs the object type's own `on_transition_to_N` for the state it is given, so the server only has to
  step the state: the Shaper's state 5 plays `ShaperHalfHealthA` and the `removehood` clip.
- **one state per message, and never jump**: 1 → 7 skips the half-health event and the client does not make it up.
- **never oscillate**: re-entering a state replays its line and its art.
- the form is a **stance**, not a model id: the Shaper's `ChangeToStance2` is the `removehood` stance, and every clip
  has a `_nohood` twin. Write the stance's ordinal as the client's own ACT ordinal, not the number in the name.
- do not hand a scripted boss to the generic boss-stage machine: a re-entry into a stage without stage data throws
  and stops the connection's update loop.

## Projectiles

- **One shot, one packet, one object**: a ring of twelve is twelve projectile uses, each with its own id and its own
  hit. There is no packet that carries twelve targets.
- a ring is a count and a spread that the server expands (`AtlasBosses.BulletHellShot`: count 12, spread 2π).
- `always_pierce` means pierce = -1 (unlimited) in the projectile modifiers
  (`Modules/Core/Game/Projectile/GatewayProjectileModifiers.cs`); a bounded pierce is
  `1 + projectile_base_number_of_targets_to_pierce`.
- the speed and the collision radius come from the `Projectiles.dat` row, in units per second; convert with
  `ProjectileSpeed.CellsPerSecond`. Two speeds are easy to confuse: a clip's `movement_speed` and the variety's
  `MovementSpeed` are different numbers.
- **a flight that ends before the next snapshot is never sent to the client** — a narrow, fast projectile simply
  never appears. Keep the flight longer than one snapshot interval.

## Taboos

- Only a pose (`0x1b2`) without an action (`0x1ab`) makes a boss stand still and cast nothing.
- A zero-damage hit packet makes the client print a 0 next to the real number: use `DamagePacket.Empty` and
  `NoContact` and send no contact at all.
- The duration written into the skill record changes the client's animation: write it, then live with it — the
  server's hit timing has to use the same number.
- The effect's lifetime is the virtual `0x168`, not the base stat.
- Transitionable state 0 is invalid; the client crashes on its state-0 post-create event.
- A stance written as its ordinal in the name (2 instead of the native ordinal 1) is ignored and the actor stays in
  the base stance.
- A boss created asleep stays asleep when it is not in `conn.Monsters` (buried bosses), so it never wakes.
- A projectile whose flight is shorter than one snapshot is never sent.

## Verifying a boss skill

In this order, because each step rules out the previous one's failure:

1. the server's own state, without a renderer: the action, the hit, the damage — the gateway log.
2. the real client: `scripts/dev/probe.py` (one frame), `scripts/dev/shot.py` (a filmstrip), `scripts/dev/boss_test.py`
   (a fight with the actions aligned to the frames). Frames show the action, the projectiles, the effect and the life
   bar; the log shows who sent which skill, when, and what it did.
3. the client's own idea of the skill: Frida under `F:/LocalExile-RE-Database/scripts/re/frida/` (`trace-actions.js` for the action,
   `dump-effect-duration.js` for `0x168`/`0x157`).
4. the test suites (Gateway, Core, Data) — they only keep the change from regressing.

## Sources

The rules above were collected from the implementations in this repo and their live notes; the file and line each
one names is its proof. The Shaper's own data and the numbers behind these rules are in
[shaper](../game/shaper.md).
