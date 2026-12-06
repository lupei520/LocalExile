using System.Runtime.CompilerServices;
using GameServer.Core.Projectiles;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static Game;
using static Program;

static partial class Sirus
{
    static readonly Store<Player, Exposure> Exposures = new();
    sealed class Exposure
    {
        public double Dps, BeamUntil, NextBeam;
        public int BeamStacks;
        public ushort BeamBuff;
        public readonly double[] DotCarry = new double[5];
    }
    static ushort[] ClearExposure(Player c)
    {
        if (!Exposures.TryGetValue(c, out var e)) return [];
        ClearCorruptedBlood(c);
        c.Degens[e] = 0;
        e.Dps = 0; e.BeamStacks = 0; e.BeamUntil = 0;
        // The beam's buff ends.
        c.Area.Buffs.ClearRow(c.Id, 1525);
        bool had = e.BeamBuff != 0; e.BeamBuff = 0;
        Array.Clear(e.DotCarry); return had ? [1] : [];
    }
    static async Task RemoveExposure(Player c)
    {
        ushort[] buffs = ClearExposure(c);
        if (buffs.Length == 0 || c.Closed || c.LeavingArea) return;
        await RefreshPlayerStats(c);
    }
    static async Task RefreshPlayerStats(Player c)
    {
        c.Pools = PoolsFor(c, c.Pools.Level); c.ApplyMovementSpeed();
        await SendPlayerStatSnapshot(c, () => PlayerStatsOffFrames(c), null);
    }
    internal static Dictionary<uint, int> PlayerStats(Player c, Dictionary<uint, int> stats)
    {
        if (Exposures.TryGetValue(c, out var e) && e.BeamUntil > AreaTime(c))
        {
            foreach (var (name, value) in new[] { (global::Stat.ActionSpeedMinusPct, e.BeamStacks * 6), (global::Stat.BaseDamageTakenPlusPct, e.BeamStacks * 10) })
                if (name is var key) stats[key] = stats.GetValueOrDefault(key) + value;
        }
        return stats;
    }
    sealed record Deferred(double At, int Generation, (int X, int Y) From, (int X, int Y) Aim);
    /// <summary>A child skill the parent action spawns at its own contact time (the Die volley's three
    /// GeometrySpell beams). Sent as its own 0x1ab so the client plays that child's clip and draws its art.
    /// It carries no action generation: the parent action has already been sent, so its blasts still play
    /// when the controller starts the next action.</summary>
    sealed record TimedAnimation(double At, int Generation, byte Animation, float Seconds);
    sealed record Hit(double At, int Generation, int Group, int Effect, (int X, int Y) From, (int X, int Y) To,
        double Radius, bool Beam = false, Player? Track = null, bool ApparitionHit = false, bool ServerVisual = false,
        double Scale = 1);
    sealed class Visual(uint id, (int X, int Y) at, string model, uint? clip, double until, float rotation,
        bool blocking, bool temporary, float scale = 1)
    {
        public readonly uint Id = id;
        public readonly (int X, int Y) At = at;
        public readonly string Model = model;
        public readonly uint? Clip = clip;
        public readonly double Until = until;
        public readonly float Rotation = rotation;
        public readonly bool Blocking = blocking;
        public readonly bool Temporary = temporary;
        /// <summary>The object's scale: `deathzone.ao` is authored for the whole arena's death zone and has to be
        /// shrunk to one burning pit.</summary>
        public readonly float Scale = scale;
        /// <summary>Set for a real object type (a wall) instead of a plain effect: its `0x2bb` blob.</summary>
        public Func<byte[]>? Blob;
        public uint BlobType;
        /// <summary>The cells the object's own hull covers, as the server's walk map holds them while it stands.</summary>
        public HashSet<(int X, int Y)>? Barrier;
    }
    sealed class StormState(uint id, SpawnedMonster monster, double born, double angle)
    {
        public readonly uint Id = id; public readonly SpawnedMonster Monster = monster;
        public readonly double Born = born, Angle = angle;
        public double Next;
        public bool Mobile => Monster.Variety?.Id == Storm;
    }
    sealed record Patch((int X, int Y) At, double Until, double Radius, int Effect);
    sealed class Quad((int X, int Y) at, double from, double until, double angle, int arms = 4)
    {
        public readonly (int X, int Y) At = at;
        public readonly double From = from, Until = until, Angle = angle;
        public readonly int Arms = arms;
    }
    internal sealed partial class Fight
    {
        readonly List<Hit> hits = [];
        readonly List<Deferred> deferred = [];
        readonly List<TimedAnimation> animations = [];
        readonly List<Visual> visuals = [];
        readonly List<StormState> storms = [];
        readonly List<Patch> patches = [];
        readonly List<Quad> quads = [];
        readonly HashSet<(int, Player, uint)> struck = [];
        readonly Dictionary<(Player, uint), ArenaHazards.GroundCarry> carry = [];
        int group, special, apparitionRotation;
        /// <summary>`Sirus_Trace=1` logs every decision and every gate that holds (the splitter lives here, in the
        /// server, not in the client: the client only plays the action it is sent).</summary>
        internal static readonly bool Trace = Environment.GetEnvironmentVariable("Sirus_Trace") == "1";
        double gateLogged;
        (int X, int Y) mazeCentre;
        /// <summary>The maze's gate and where it puts the player: the original's way out of the maze is the gate
        /// (`maze_warp.ao`), and walking into it takes the player back out to where the maze caught them.</summary>
        (int X, int Y) mazeExit;
        bool mazeOpen;
        readonly Dictionary<uint, (int X, int Y)> mazeReturn = new();
        uint ringFx;
        (int X, int Y) ringAt;
        double specialUntil, lastGround;
        void CancelCombat() { hits.Clear(); deferred.Clear(); animations.Clear(); struck.Clear(); special = 0; mazeOpen = false; mazeReturn.Clear(); if (body is not null) { body.ActionGeneration++; body.SwingGeneration = null; } }
        void RegisterStorm(uint key, SpawnedMonster m, double now)
        {
            if (storms.Any(s => s.Id == key)) return;
            var at = m.Walk.Position(now);
            double a = Math.Atan2(at.Y - scene.Centre.Y, at.X - scene.Centre.X);
            if (Distance(at, scene.Centre) < 10) a = Math.PI * -.3 + Round * .7;
            storms.Add(new(key, m, now, a));
        }
        async Task Retire(Player c, uint actor)
        {
            if (actor == 0) return;
            if (c.Area.Monsters.Remove(actor, out var m)) { m.NoRewards = true; m.Life = 0; m.Dead = true; m.ActionGeneration++; }
            c.Instance.World.MonsterOrigins.TryRemove(actor, out _);
            await Remove(actor);
        }
        /// <summary>The formation knockback. A storm charges for its first 3 s and pulses, shoving everyone
        /// inside the new storm's footprint outward (the wiki's "a pulsating knockback pushes players away
        /// until it reaches full size"); after that it drifts instead. Client side this is the eight
        /// `AtlasOrionDeathZoneShockwave` rows 7074-7081, one step of `active_skill_area_of_effect_radius_+%_final`
        /// per pulse, so the ring grows as it goes.</summary>
        async Task StormPulses(Player c, double now)
        {
            if (now < stormPulseAt) return;
            stormPulseAt = now + .6;
            foreach (var s in storms.Where(s => s.Mobile && now <= s.Born + 3).ToArray())
            {
                var at = s.Monster.Walk.Position(now);
                int step = (int)Math.Clamp((now - s.Born) / 3d * 7, 0, 7);
                double radius = 14 + step * 3;
                foreach (var p in Present.Where(p => p.PlayerLife > 0 && !p.Paused && !InGracePeriod(p)).ToArray())
                {
                    var pa = p.Walk.Position(now);
                    double d = Distance(pa, at);
                    if (d >= radius) continue;
                    double a = d < .001 ? AreaRng(c).NextDouble() * Math.Tau : Math.Atan2(pa.Y - at.Y, pa.X - at.X);
                    var to = p.Layout.Near((at.X + (int)(Math.Cos(a) * radius), at.Y + (int)(Math.Sin(a) * radius)));
                    p.Walk.Teleport(to.X, to.Y, now);
                    await SendWorldRecord(p, p.Id, InstanceProtocol.Teleport(p.Id, to.X, to.Y), "[Sirus] storm formation knockback");
                }
            }
        }
        /// <summary>The safe zone does not delete the arena's storms: the wiki's ring pushes them out and
        /// holds them outside, so a storm that a descend finds inside is walked outwards instead of retired
        /// (which used to eat one of the six stationary storms the layout places for good).</summary>
        async Task PushStormsOut(Player c, (int X, int Y) at, double radius)
        {
            foreach (var s in storms.ToArray())
            {
                var stormAt = s.Monster.Walk.Position(AreaTime(c));
                double d = Distance(stormAt, at);
                if (d >= radius || d < .001) continue;
                double a = Math.Atan2(stormAt.Y - at.Y, stormAt.X - at.X);
                var to = (X: at.X + (int)(Math.Cos(a) * radius), Y: at.Y + (int)(Math.Sin(a) * radius));
                if (!c.Layout.WalkableFor(to.X, to.Y, 1)) continue;
                await Teleport(c, s.Id, to, AreaTime(c));
            }
        }
        async Task ClearWalls(Player c)
        {
            foreach (var fx in visuals.Where(v => v.Blocking).ToArray())
            { visuals.Remove(fx); foreach (var p in players) await DropVisual(p, fx); }
        }
        async Task ClearTemporary(Player c)
        {
            hits.Clear(); patches.Clear(); quads.Clear();
            foreach (var v in visuals.Where(v => v.Temporary).ToArray())
            { visuals.Remove(v); foreach (var p in players) await DropVisual(p, v); }
        }
        async Task ClearHazards()
        {
            ClearAllExposure();
            foreach (var p in players) foreach (var fx in visuals) await DropVisual(p, fx);
            visuals.Clear();
            foreach (var s in storms.ToArray()) await Retire(players[0], s.Id);
            storms.Clear(); patches.Clear(); quads.Clear();
        }
        /// <summary>The fight's safe zone: the arena band (`Orion_Arena.ao`) stood where he is, in every phase but the
        /// last. The band hangs off the arena's middle marker in the client, which this arena does not place, so it is
        /// re-stood whenever he moves (a blink, an emerge) and taken down for the final phase.</summary>
        async Task KeepRing(Player c, double now)
        {
            if (Round >= 3)
            {
                if (ringFx == 0) return;
                if (visuals.FirstOrDefault(v => v.Id == ringFx) is { } gone)
                { visuals.Remove(gone); foreach (var p in players) await DropVisual(p, gone); }
                ringFx = 0;
                return;
            }
            var at = Position(now);
            if (ringFx != 0 && Distance(at, ringAt) <= 6) return;
            if (ringFx != 0 && visuals.FirstOrDefault(v => v.Id == ringFx) is { } old)
            { visuals.Remove(old); foreach (var p in players) await DropVisual(p, old); }
            ringAt = at;
            ringFx = await Fx(c, at, AtlasBosses.SirusArenaArt, now + 600, clip: 0, temporary: false);
        }
        async Task<double> Cast(Player c, uint actor, int effect, (int X, int Y) aim, double now)
        {
            var m = c.Area.Monsters[actor]; var from = m.Walk.Position(now);
            var attack = Attack(c, m.Variety!, m.Level, effect);
            int generation = ++m.ActionGeneration; m.SwingGeneration = null; m.BusyUntil = now + attack.Seconds;
            // `ActionStarted` and `ActionEnded` in one packet cancel the action before the client has played
            // any of it: `0x1ab` makes the client look up `GrantedEffects.Animation`, pick the `.act` entry and
            // start the clip, so the clip needs the action to stay open for its cast time. The Die volley is
            // the case that shows it — `8098` is `EmptyActionSpell` and draws nothing itself; its beams are
            // `beam_03`'s `on_act/beam_03/on_act_beam_03.ao` effect clause, which never plays if the action
            // ends immediately. `Monsters.MonsterSwingCore` ends actions the same way, with `SendAfter`.
            await All(actor, [InstanceProtocol.ActionStarted(actor, from.X, from.Y, aim.X, aim.Y, attack.SkillId,
                c.NextActionSequence(), 0x0408)], true);
            // The client starts the clip when the packet above arrives, which is later than `now`. Return that
            // later moment: a caller that schedules contacts off the clip's own event times has to measure them
            // from the client's start, or every blast lands a little early and the beam leaves the hand before
            // the cast pose reaches it.
            double started = Math.Max(now, AreaTime(c));
            SendAfter(c, attack.Seconds, async () =>
            {
                if (body is null || body.ActionGeneration != generation) return;
                await All(actor, [InstanceProtocol.ActionEnded(actor)], true);
            });
            return started;
        }
        async Task Combat(Player c, double now)
        {
            if (special == 1 && Distance(c.Walk.Position(now), Position(now)) < 10)
            {
                CancelCombat(); body!.LifePhases!.DamageTakenPercent = BaselineDamage(c);
                await Basic(c, id, "ChangeToStance" + (Round == 3 ? "2Immediate" : "1Immediate"), now, .1);
                await ClearWalls(c); ready = now + 1; return;
            }
            if (special != 0 && now >= specialUntil)
            { special = 0; mazeOpen = false; body!.LifePhases!.DamageTakenPercent = BaselineDamage(c); }
            if (now < ready || special != 0 || InGracePeriod(c))
            {
                // `Sirus_Trace=1`: the gate is why a skill can be missing for minutes (a phase that never ends, or a
                // grace period), so it is reported while it holds, at most every 2 s.
                if (Trace && now >= gateLogged + 2)
                {
                    gateLogged = now;
                    Console.WriteLine($"[Sirus] gate: ready in {ready - now:F1}s, special={special}"
                        + $" ({specialUntil - now:F1}s left), grace={InGracePeriod(c)}");
                }
                return;
            }
            int[] cycle = Round == 3 ? [0, 1, 4, 0, 5, 1, 2, 0, 3, 1] : [0, 1, 0, 2, 0, 3, 1];
            int slot = rotation++ % cycle.Length;
            int kind = cycle[slot];
            // `Sirus_TestSkill=<kind>` pins the rotation to one skill while its animation is being fixed:
            // 0 beam, 1 teleport / DIE, 2 meteor maze, 3 corridor, 4 rotating beams, 5 clone circle.
            if (TestSkill >= 0) kind = TestSkill;
            // A pinned skill is the one to watch: the storm rule below would otherwise reroute a pinned corridor
            // or maze to DIE for good, because the arena's six stationary storms sit near every cast point.
            bool stormRerouted = TestSkill < 0 && kind is 2 or 3
                && storms.Any(s => Distance(Position(now), s.Monster.Walk.Position(now)) < 90);
            if (stormRerouted) kind = 1;
            if (Trace)
                Console.WriteLine($"[Sirus] pick: round {Round + 1} slot {slot}/{cycle.Length} -> kind {kind}"
                    + $"{(stormRerouted ? " (storm reroute)" : "")}{(TestSkill >= 0 ? $" (pinned {TestSkill})" : "")}"
                    + $", storms {storms.Count}");
            var from = Position(now); var aim = c.Walk.Position(now);
            body!.LifePhases!.DamageTakenPercent = BaselineDamage(c);
            if (kind == 0)
            {
                // The client's own level-85 twins: `7013` is `AtlasExileOrionSpammableBeamBlastUber` and
                // `7014` its final-phase form, +50% final AoE radius and one stack of Corrupted Blood.
                int effect = Pick(c, Round == 3 ? 7012 : 7008, Round == 3 ? 7014 : 7013);
                await Cast(c, id, effect, aim, now);
                hits.Add(new(now + .672 * Attack(c, body.Variety!, body.Level, effect).Seconds / 1.5, body.ActionGeneration, ++group,
                    effect, from, Extend(from, aim, 150), 3, Beam: true));
                ready = now + Attack(c, body.Variety!, body.Level, effect).Seconds + .3;
            }
            else if (kind == 1)
            {
                var at = RingPoint(c, aim, 30 + AreaRng(c).Next(20), now);
                double blinkStarted = await Cast(c, id, 6809, at, now);
                await Teleport(c, id, at, now);
                // `6809` is a 1000 ms action. Sending the volley 0.5 s into it queues the new action behind the
                // teleport, so the client starts `beam_03` only when the teleport finishes — later than this
                // controller's clock. Start the volley from the end of the teleport action instead.
                double blinkSeconds = Attack(c, body.Variety!, body.Level, 6809).Seconds;
                deferred.Add(new(blinkStarted + blinkSeconds, body.ActionGeneration, at, aim));
                // Uber's Die Beam tracks in every phase and the final phase runs six shots instead of
                // three; both are the client's `8099` (`EmptyActionSpellOrionMultiBeam2`, 2.5 s).
                ready = blinkStarted + blinkSeconds + (Round == 3 || Uber(c) ? 2.5 : 2) + 1;
            }
            else if (kind == 2) await Maze(c, now);
            else if (kind == 3) await Corridor(c, now);
            else if (kind == 4) await QuadBeam(c, now);
            else await Clones(c, now);
            // Pin one skill while testing but leave enough time for its full cast and scheduled contacts.
            // In particular, DIE's last hit is at 1.370 s (1.516 s on the six-shot form); a 1.2 s test
            // cadence starts a new generation before the last hit and its visual can be emitted.
            if (TestSkill >= 0) ready = Math.Max(ready, now + 4.0);
            Console.WriteLine($"[Sirus] phase {Round + 1}: {new[] { "beam", "teleport / DIE", "meteor maze", "corridor", "rotating beams", "clone circle" }[kind]}");
        }
        static (int X, int Y) Extend((int X, int Y) from, (int X, int Y) to, double length)
        {
            double a = Math.Atan2(to.Y - from.Y, to.X - from.X);
            return (from.X + (int)(Math.Cos(a) * length), from.Y + (int)(Math.Sin(a) * length));
        }
        (int X, int Y) RingPoint(Player c, (int X, int Y) origin, int radius, double now)
        {
            for (int i = 0; i < 16; i++)
            {
                double a = AreaRng(c).NextDouble() * Math.Tau;
                var at = (X: origin.X + (int)(Math.Cos(a) * radius), Y: origin.Y + (int)(Math.Sin(a) * radius));
                if (c.Layout.WalkableFor(at.X, at.Y, 2) && Distance(at, scene.Centre) < 110
                    && storms.All(s => Distance(at, s.Monster.Walk.Position(now)) > 50)) return at;
            }
            return Position(now);
        }
        /// <summary>The wall's own `Transitionable` states (`OrionBlockingWall1/2.ot`, num_states 3): 1 is the created
        /// state and draws nothing, 2 plays `start` then queues `loop`, 3 plays `end` and `Animated.on_end_end` deletes
        /// the object. `blocking_slams/rig.amd`'s clips are detonate(0), end(1), loop(2), start(3), wait(4).</summary>
        const byte WallCreated = 1, WallLoop = 2, WallEnd = 3;
        /// <summary>The wall object's components in the client's order: a labyrinth door's, because those are the ones
        /// the `0x2bb` blob already writes, with `TriggerableBlockage` among them. The model is what makes it our wall:
        /// the client closes the cells of the model it is handed, so this blocks with the original `blocking_0x.ao` art
        /// instead of an effect object, which blocks nothing.</summary>
        static readonly string[] WallComponents =
            ["Positioned", "Pathfinding", "Stats", "Buffs", "Life", "Animated", "Transitionable", "StateMachine", "TriggerableBlockage", "Render"];
        const byte WallTransition = 6;
        /// <summary>The wall object types the corridor and the maze use (the ones the action's collector preloads,
        /// `MiscObjects` 352/353). They are the only wall types the client's own object-type register holds, because
        /// the register is built from its dat tables; a labyrinth door's path is not registered and the create throws
        /// "Unknown object type".</summary>
        const string CorridorWallType = "Metadata/Monsters/AtlasExiles/OrionArenaObjects/OrionBlockingWall2";
        const string MazeWallType = "Metadata/Monsters/AtlasExiles/OrionArenaObjects/OrionBlockingWall1";
        static readonly Dictionary<string, StateMachineData?> WallStates = new(StringComparer.Ordinal);
        /// <summary>The wall type's shared states. The client compares their count and throws "Number of shared states is
        /// different on client and server!" when the create does not carry the type's own list.</summary>
        static StateMachineData? StatesFor(string type)
        {
            lock (WallStates)
            {
                if (WallStates.TryGetValue(type, out var known)) return known;
                global::GameServer.Core.ClientRow? row = null;
                foreach (var (name, candidate) in ObjectTypes.All())
                    if (name == type) { row = candidate; break; }
                if (row is null) return WallStates[type] = null;
                return WallStates[type] = ObjectTypes.StateMachine(row.Value, ObjectTypes.SharedStates());
            }
        }
        async Task<uint> Wall(Player c, (int X, int Y) at, string art, double until, float rotation, string? type = null)
        {
            string kind = type ?? CorridorWallType;
            var fx = new Visual(c.Instance.World.NewMonsterId(), at, art, null, until, rotation, blocking: true, temporary: true)
            {
                Blob = () => LabyrinthTrials.Blob(WallComponents, art, at.X, at.Y, rotation, 1, WallCreated, null,
                    blockage: true, blocked: true, states: StatesFor(kind)),
                BlobType = InstanceEntities.ObjectTypeHash(kind),
                Barrier = ServerLevels.ModelWalkCells(art, at.X, at.Y, rotation),
            };
            visuals.Add(fx);
            foreach (var p in Present.ToArray()) await CreateFx(p, fx);
            // The wall's own `.ot` (`OrionBlockingWall1/2.ot`) is what draws it: `on_transition_to_2` plays `start` and
            // queues `loop`, and the rig (`blocking_slams/rig.amd`: detonate(0), end(1), loop(2), start(3), wait(4))
            // holds the rock and lava in `loop`. But `start` is the collapse — the wall comes up through a burst of
            // debris, which the original does not show (the original's walls simply stand and later vanish, live
            // 2026-12-05). So the object is created at 1 (which plays nothing) and its animation is set to `loop`
            // directly, skipping the `start` step.
            Animate(c, fx.Id, WallLoop, AreaTime(c));
            return fx.Id;
        }
        /// <summary>Steps a created object's Transitionable at a later moment (a wall's rise, its settle, its end).</summary>
        void Transition(Player c, uint id, byte state, double at)
        {
            double delay = Math.Max(0, at - AreaTime(c));
            SendAfter(c, delay, async () =>
            {
                if (body is null || stopped || c.Closed || c.LeavingArea) return;
                foreach (var p in Present.ToArray())
                    await SendWorldRecord(p, id, () => InstanceEntities.TransitionableUpdate(id, WallTransition, state));
            });
        }
        /// <summary>The maze's rings, by their count: `MiscAnimated` 3779/3780/3781 `meteor_100/150/200.ao`. The ring
        /// art carries its own radius (the `.pet` names are `meteor_head_100`/`150`/`200`, so 10/15/20 cells), and the
        /// wall rank stands just outside it.</summary>
        static readonly string[] MazeRingArt =
            ["meteor/meteor_100.ao", "meteor/meteor_150.ao", "meteor/meteor_200.ao"];
        /// <summary>The ring's wall radius in cells. The ring art's own shockwave (`meteor_wind_100/150/200.pet`)
        /// scales to 163/258/470 units, so 16, 26 and 47 cells: one ring every 15 cells.</summary>
        static readonly double[] MazeRingRadius = [16, 26, 47];
        async Task Maze(Player c, double now)
        {
            // The client's `OrionCircleMazeBlast` runs a six-state machine (`+0x328`, 0 → 5) and this follows it
            // (`game/sirus-client.md`): the preparation reads the circle count (client stat 10845) and the duration
            // (stat 360 + N × stat 3250), the centre is the apparition's cell, the rings are built one every 0.2 s,
            // the warning object is raised with radius 20 × N, the action clones itself for one more ring, and the
            // last thing that happens is the release.
            //
            // The circle count is the skill's own stat: the three maze skills (10949/10950/10951) carry it as 1, 2 and 3
            // (`GrantedEffectStatSets` 10910/10911/10912, `ConstantStats` 10844 → 1/2/3), so the phase picks the skill
            // and the skill carries the number.
            int effect = Round == 3 ? 10951 : Round == 2 ? 10950 : 10949;
            int rings = Math.Clamp(Stat(c, effect, body!.Level, global::Stat.OrionCircleMazeNumberOfCircles), 1, 3);
            double duration = (Stat(c, effect, body.Level, global::Stat.BaseSkillEffectDuration)
                + rings * Stat(c, effect, body.Level, global::Stat.BaseSecondarySkillEffectDuration)) / 1000d;
            // The phase holds for the clip's own length: `meteor_maze_01` is 3500 ms, and the skill's stat duration
            // (stat 360 + N × stat 3250, the virtual pair the client reads) is only N seconds, which ended the maze
            // before the clip did.
            special = 2; specialUntil = ready = now + Math.Max(duration, 3.5);
            // The centre is the apparition's cell (the global `AtlasExile5ApparitionDetached.ot` sets it), or his own
            // position when there is none.
            mazeCentre = c.Area.Monsters.TryGetValue(apparition, out var app) && app is not null
                ? app.Walk.Position(now) : Position(now);
            // The action, not a pose: the client's `OrionCircleMazeBlast` class runs the maze — it plays
            // `meteor_maze_01` (3500 ms, `create_maze` at 461 ms) and builds the ring, the warning and the meteor
            // itself. Sending only the pose left him standing while the server drew everything, which doubled the
            // descent (the server's warning plus the client's meteor) and left fire everywhere (live 2026-12-05).
            await Voice(5677);
            await Cast(c, id, effect, mazeCentre, now);
            // The teleport in: `MiscAnimated` 3777 `warp_down.ao` at his cell and 3778 `maze_warp.ao` where they land.
            await Fx(c, Position(now), Art + "warp_down.ao", now + 1, clip: 0);
            foreach (var p in Present.Where(p => p.PlayerLife > 0 && Distance(p.Walk.Position(now), mazeCentre) < 180).ToArray())
            {
                var at = p.Layout.Near((mazeCentre.X + 3, mazeCentre.Y + 3));
                mazeReturn[p.Id] = p.Walk.Position(now);
                _ = AreaFrames.Start(() => FadeTeleportPlayer(p, at, "Sirus meteor maze", freeze: false));
            }
            // The wall ranks: the client's rings are visual, the walls are the server's (`OrionBlockingWall1` is a
            // real object with `TriggerableBlockage`). Each ring stands on the ring art's own circle, whose
            // shockwave scales to 163/258/470 units — 16, 26 and 47 cells.
            //
            // Every ring's gap is at the **same** angle: with the gaps spread around the circle, a ring's gap opened
            // into the next ring's wall and the way out was walled off (the gap was there to look at and could not be
            // walked through; live 2026-12-05).
            double gap = .7;
            for (int ring = 0; ring < rings; ring++)
            {
                double radius = MazeRingRadius[Math.Min(ring, MazeRingRadius.Length - 1)];
                for (double a = 0; a < Math.Tau; a += .15)
                {
                    if (Math.Abs(Math.IEEERemainder(a - gap, Math.Tau)) < .5) continue;
                    var spot = (X: mazeCentre.X + (int)(Math.Cos(a) * radius), Y: mazeCentre.Y + (int)(Math.Sin(a) * radius));
                    // The walls go when the meteor lands: the clip's own contact is 2006 ms of `meteor_maze_01`'s
                    // 3500 ms, and the maze ends with it (the walls used to linger, because their life was the
                    // skill's effect duration rather than the landing; live 2026-12-05).
                    await Wall(c, spot, Art + "blocking_01.ao", now + 2.0, (float)(a + Math.PI / 2), MazeWallType);
                }
                // The gap: the way out. `ExitHere.ao` (`MiscAnimated` 3733 `AtlasExileOrionCircleMazeGateway`) has no
                // skin mesh at all — only an `axisboxes.pet`, so it is a marker, not the flare the player sees. The
                // visible gate is `maze_warp.ao` (`MiscAnimated` 3778 `AtlasExileOrionCircleMazeTeleportTo`, the
                // `teleport.amd` rig), so it is the one that stands at the gap.
                var exit = (mazeCentre.X + (int)(Math.Cos(gap) * radius), mazeCentre.Y + (int)(Math.Sin(gap) * radius));
                mazeExit = exit;
                await Fx(c, exit, Art + "maze_warp.ao", now + 2.5, clip: 0, scale: 1.5f);
                await Fx(c, exit, AtlasBosses.SirusMazeExitArt, now + 2.5, clip: 0, scale: 1.5f);
            }
            mazeOpen = true;
            // The meteor lands at the clip's own contact (`meteor_maze_01`, 2006 ms of 3500 ms), and the damage is the
            // warning's radius (20 × N cells) at the centre.
            hits.Add(new(now + 2.0, body.ActionGeneration, ++group, effect,
                mazeCentre, mazeCentre, 20 * rings));
            // Uber's Desolation of the Awakener (`10945`, the same ground the apparition's meteors leave)
            // is not cleared by the maze: it keeps burning under the arena for the rest of the phase
            // (a phase cannot outlast this, and Ascend's ClearTemporary is what ends it).
            if (Uber(c)) patches.Add(new(mazeCentre, now + duration + 600, 8, 10945));
        }
        async Task Corridor(Player c, double now)
        {
            // The client's own `OrionCorridorBlast` action builds this fight: its collector preloads the wall
            // objects (`MiscObjects` 352/353), the projectile (`Metadata/Projectiles/AtlasOrionCorridorBlast`)
            // and the burst (`MiscAnimated` 3814 `maze_meteor_impact.ao`), and its clip `beam_barrage_01`
            // drives everything through animation events — `create_corridor` (slot 158 derives the direction
            // and the length), the eight `beam_right`/`beam_left` (slot 161, a segment query that clones the
            // action at the corridor origin) and `finish`. Hand-spawning walls, or pushing orbs with `MoveTo`,
            // therefore drew a second copy on top of the client's own.
            //
            // Geometry, from slots 31 and 158 (`game/sirus-client.md`): the action's own position (`+0x130`,
            // the aim sent below) is the corridor origin. Slot 31 picks the cell he teleports to (`+0x318`,
            // within 60 cells of the origin and room-checked) and slot 158 teleports him there, sets the
            // direction to `origin - him` and the length to `|direction| + 75`. He therefore stands at the
            // corridor's mouth and the corridor runs from him, through the origin, 75 cells past it: the
            // player starts at that far end and has to run the corridor to reach him.
            var origin = c.Layout.Near(c.Walk.Position(now));
            // The landing cell cannot be sent: `0x1ab`'s reader (`0x141fe4290`) stops after the skill id and sequence
            // and never consumes a payload, so appending one tore the packet stream and crashed the client
            // (live 2026-12-05). The action class's own serialiser (`0x141d1ec20`) is only read for an action the client
            // builds itself (`+0x11e == 0`). Slot 31 therefore picks the cell and slot 158 teleports him to it.
            //
            // So the server picks its own cell and **overrides** the client's: the cast goes out first, the client moves
            // him on its `create_corridor` contact (461 ms), and the server teleports him to its own cell right after,
            // so the last position the client has is the one the walls and the orbs are built on.
            double start = AreaRng(c).NextDouble() * Math.Tau;
            // His cell: the first cell with body room (a 3 cell clearance) 20 to 40 cells from the player, clear of
            // the storms and inside the arena. The client's own cell is within 60 of the player and room-checked too
            // (slot 31), so this is the same kind of choice; the band starts at 20 because a mouth right next to the
            // player left the corridor only 15 cells long, the orbs reached him almost at once and burst on the wall
            // beside him (live 2026-12-05).
            var mouth = origin;
            for (double radius = 20; radius <= 40 && mouth == origin; radius += 4)
                for (int step = 0; step < 36; step++)
                {
                    double a = start + step * Math.PI / 18;
                    var at = (X: origin.X - (int)Math.Round(Math.Cos(a) * radius),
                        Y: origin.Y - (int)Math.Round(Math.Sin(a) * radius));
                    if (!c.Layout.WalkableFor(at.X, at.Y, 3) || Distance(at, scene.Centre) > 110) continue;
                    if (storms.Any(s => Distance(at, s.Monster.Walk.Position(now)) < 20)) continue;
                    mouth = at;
                    break;
                }
            double angle = Math.Atan2(origin.Y - mouth.Y, origin.X - mouth.X);
            double sideX = Math.Cos(angle + Math.PI / 2), sideY = Math.Sin(angle + Math.PI / 2);
            // Slot 158: `length = |direction| + 75`, so the corridor ends 75 cells past the origin, from the mouth. The
            // end is pulled back until it is inside the arena and off the storms: a corridor whose far end left the
            // arena put its walls (and the orbs that run the whole length) into the boundary, where the terrain stopped
            // them and they burst (live 2026-12-05).
            double span = Math.Sqrt(Math.Pow(origin.X - mouth.X, 2) + Math.Pow(origin.Y - mouth.Y, 2)) + 75;
            var end = origin;
            while (span > 40)
            {
                var at = c.Layout.Near((origin.X + (int)Math.Round(Math.Cos(angle) * span),
                    origin.Y + (int)Math.Round(Math.Sin(angle) * span)));
                if (c.Layout.WalkableFor(at.X, at.Y, 2) && Distance(at, scene.Centre) < 105
                    && storms.All(s => Distance(at, s.Monster.Walk.Position(now)) > 16)) { end = at; break; }
                span -= 5;
                end = c.Layout.Near((origin.X + (int)Math.Round(Math.Cos(angle) * span),
                    origin.Y + (int)Math.Round(Math.Sin(angle) * span)));
            }
            // The cast is held open for its own 7.5 s and the corridor's special flag keeps him from starting another
            // action while it runs; `specialUntil` is tightened below once the orbs' flight is known.
            special = 1;
            specialUntil = ready = now + 60;
            body!.LifePhases!.DamageTakenPercent = 20;
            double started = await Cast(c, id, 10948, origin, now);
            await Voice(5678);
            int generation = body.ActionGeneration;
            // Wait for the client's own teleport (the clip's 461 ms `create_corridor` contact), then put him on the
            // server's cell. The server's teleport is the last one the client sees.
            await Task.Delay(TimeSpan.FromSeconds(Math.Max(0, started + .62 - AreaTime(c))));
            await Teleport(c, id, mouth, AreaTime(c));
            // He faces the players down the corridor: the client turns him with its own `create_corridor` handling,
            // but the server's teleport arrives after it, so the server sets the facing again (`atan2(dx, -dy)` is the
            // angle the protocol uses).
            foreach (var p in Present.Where(p => p.PlayerLife > 0).ToArray())
            {
                float facing = (float)Math.Atan2(p.Walk.Position(AreaTime(c)).X - mouth.X,
                    mouth.Y - p.Walk.Position(AreaTime(c)).Y);
                await All(id, [InstanceProtocol.Orientation(id, facing)], true);
            }
            // Players are put in the corridor's middle, which is where the client's own geometry leaves them once both
            // ends are open (corrected live 2026-12-05).
            var middle = c.Layout.Near((mouth.X + (int)Math.Round(Math.Cos(angle) * Distance(mouth, end) / 2),
                mouth.Y + (int)Math.Round(Math.Sin(angle) * Distance(mouth, end) / 2)));
            foreach (var p in Present.Where(p => p.PlayerLife > 0).ToArray())
                _ = AreaFrames.Start(() => FadeTeleportPlayer(p, middle, "Sirus corridor", freeze: false));
            // The corridor's walls: `OrionBlockingWall1/2` are `server_only` and the action class creates no
            // object, so the two ranks of `blocking_02.ao` are the server's (its `TriggerableBlockage` closes the
            // cells under the model and the beam is 7 cells wide, so they stand 8 out on each side).
            // The corridor's walls. `blocking_0x.ao`'s long axis is its local X, so along a corridor the wall has to be
            // turned to the corridor's own direction (`angle`): the maze's rings use `a + PI/2` because there the
            // tangent is the circumference, and using that here stood every wall across the channel, its rock face
            // eating into the walkable width. The hull is about 1.8 cells wide, so they stand every 2 cells. The lane is
            // 16 cells out on each side: the corridor's own orb is a big ball (its row's collision radius is 4) and a
            // narrower channel left no room to step around it (live 2026-12-05).
            for (double along = 5; along < Distance(mouth, end) - 1; along += 2)
                foreach (int flank in new[] { -1, 1 })
                {
                    var wall = c.Layout.Near((mouth.X + (int)(Math.Cos(angle) * along + sideX * flank * 16),
                        mouth.Y + (int)(Math.Sin(angle) * along + sideY * flank * 16)));
                    await Wall(c, wall, Art + "blocking_02.ao", specialUntil, (float)angle);
                }
            // `beam_barrage_01`'s eight contacts, one orb thrown from the mouth on each. This is the Shaper's
            // celestial-orb shape of problem and takes the same answer (`AtlasBosses.AcceleratingShot`): a
            // `Projectiles.dat` row handed to the projectile runtime, which owns the flight, the object the client
            // draws and the contact. The row is the corridor's own (`Projectiles` 857, 800 units/s); the hit is a
            // half share of the corridor's damage, so standing still eats all eight and running out is the answer.
            var orbAttack = Attack(c, body!.Variety!, body.Level, 10948);
            // The row's own collision radius (4 cells). At 2.5 a player who stood a little to the side was never hit
            // (live 2026-12-05); the ball's look comes from the AO, not from this number.
            var shot = new SkillCatalog.MonsterProjectileInfo("Metadata/Projectiles/AtlasOrionCorridorBlast", 800, false, 4);
            // The corridor's own length bounds every shot: `Range` is one leg's travel and the runtime caps it at
            // `ProjectileMaximumRangeCells` (15 cells), so a shot aimed 60 cells down the corridor used to burst at 15
            // and read as exploding in place. Same `Math.Max(default, distance + margin)` the golem and minion
            // projectiles use for their long shots.
            double length = Distance(mouth, end);
            double orbRange = Math.Max(SystemSettings.Default.ProjectileMaximumRangeCells, length + 10);
            // Each orb runs a **fixed route parallel to the walls**, down the corridor's own axis, and the routes
            // alternate between the two lanes: that is what the original's `beam_right`/`beam_left` events are, and
            // aiming at the player instead is not what the original does (live 2026-12-05). The route is the lane's own
            // line, so a shot never crosses a wall; the player has to leave that line to be safe.
            double lane = 6;
            for (int i = 0; i < 8; i++)
            {
                double contact = new[] { 1.173, 1.825, 2.485, 3.156, 3.818, 4.497, 5.167, 5.812 }[i];
                double launched = started + contact;
                int flank = i % 2 == 0 ? -1 : 1;
                // The orb leaves the hand from where he stands, and its route is the lane's line: the start is the
                // corridor's centre (never inside a wall) and the far end is the lane offset, so the shot runs along a
                // fixed line parallel to the walls. The lanes alternate: that is the original's `beam_right`/
                // `beam_left` (live 2026-12-05).
                var from = mouth;
                var to = (X: mouth.X + (int)Math.Round(Math.Cos(angle) * length + sideX * flank * lane),
                    Y: mouth.Y + (int)Math.Round(Math.Sin(angle) * length + sideY * flank * lane));
                foreach (var p in Present.Where(p => p.PlayerLife > 0).ToArray())
                {
                    var session = ProjectilesFor(p);
                    session.Advance();
                    session.Schedule(ProjectileRuntime.Time(launched),
                        () => !stopped && stage == 4 && body is { } live && live.ActionGeneration == generation,
                        () =>
                        {
                            double flight = Math.Max(SystemSettings.Default.ProjectileMaximumRangeCells,
                                Distance(from, to) + 8);
                            var use = MonsterProjectileUse(session, id, body!, orbAttack with
                                { Projectile = shot, Damage = orbAttack.Damage.Scale(.5) }, shot with { Count = 1 },
                                generation, orderedAim: to, releasedFrom: from);
                            return use with { Profile = use.Profile with
                            {
                                Pierce = 0, Range = flight,
                                Lifetime = ProjectileRuntime.Time(flight / 80d + 1.0),
                            } };
                        });
                }
                // His next cast must not start while one of these is still in the air: a new action advances the
                // generation, and the still-test above then drops every shot scheduled under the old one.
                specialUntil = ready = Math.Max(specialUntil, launched + orbRange / 80d + 1.2);
            }
            // The ground fire is the lava carpet: `death_carpeting_wave.ao`'s `wave` is the dark red sheet with the glow
            // through its cracks that the corridor shows (`Tools/re/out/sirus/HANDOFF.md`, frame-checked).
            // `death_carpeting.ao` is the carpet *bomb's* impact (one-shot), `doom_geyser.ao` the apparition's erupting
            // column, and `deathzone.ao` the arena-wide collapse storm — each of those was tried here and drew the
            // wrong thing (live 2026-12-05).
            for (int i = 0; i < 12; i++)
            {
                double along = AreaRng(c).NextDouble() * (Math.Max(8, Distance(mouth, end)) - 8) + 4;
                double across = AreaRng(c).Next(-7, 8);
                var spot = c.Layout.Near((mouth.X + (int)(Math.Cos(angle) * along + sideX * across),
                    mouth.Y + (int)(Math.Sin(angle) * along + sideY * across)));
                double erupt = started + .9 + AreaRng(c).NextDouble() * 4.5;
                await Fx(c, spot, Art + "death_carpeting_wave.ao", specialUntil, clip: 0);
                hits.Add(new(erupt, generation, ++group, 10948, spot, spot, 7, Scale: .35));
            }
        }
        async Task QuadBeam(Player c, double now)
        {
            // `10974` is `AtlasExileOrionBeamBombUber`: same cast and duration, six arms instead of four.
            bool uber = Uber(c); int effect = uber ? 10974 : 10973;
            await Voice(5667); var at = Position(now); await Cast(c, id, effect, at, now);
            double start = now + Attack(c, body!.Variety!, body.Level, effect).Seconds;
            double until = start + Stat(c, effect, body.Level, global::Stat.BaseSkillEffectDuration) / 1000d;
            // The OrionBeamBomb action class creates `OrionBeamBomb.ot`, its clones and SleepableBeamEffect
            // beams client-side. Keep only the server-side rotating hit geometry here; manually spawning the
            // same beam_core/clone/beam objects made the laser appear doubled and detached from the hands.
            quads.Add(new(at, start, until, AreaRng(c).NextDouble() * Math.Tau, uber ? 6 : 4));
            ready = start + .8;
        }
        async Task Clones(Player c, double now)
        {
            special = 3; specialUntil = ready = now + 5.33; var aim = c.Walk.Position(now);
            int real = AreaRng(c).Next(12);
            double angle = Math.Tau * real / 12;
            var at = c.Layout.Near((aim.X + (int)(Math.Cos(angle) * 35), aim.Y + (int)(Math.Sin(angle) * 35)));
            await Teleport(c, id, at, now);
            await Cast(c, id, 8100, aim, now); await Voice(5688);
            for (int i = 0; i < 12; i++)
            {
                if (i == real) continue;
                double a = Math.Tau * i / 12;
                var clone = (aim.X + (int)(Math.Cos(a) * 35), aim.Y + (int)(Math.Sin(a) * 35));
                if (!c.Layout.WalkableFor(clone.Item1, clone.Item2, 1)) continue;
                await Fx(c, clone, Root + "AtlasExile5_BeamClone.ao", specialUntil, clip: 14,
                    rotation: (float)(Math.Atan2(aim.Y - clone.Item2, aim.X - clone.Item1) + Math.PI / 2));
            }
            hits.Add(new(now + 4.7, body!.ActionGeneration, ++group, 7031, at, Extend(at, aim, 180), 6, Beam: true, Track: c));
        }
        async Task ApparitionAttack(Player c, double now)
        {
            if (!c.Area.Monsters.ContainsKey(apparition)) return;
            var aim = c.Walk.Position(now); var from = Position(now);
            await Teleport(c, apparition, from, now);
            int kind = apparitionRotation++ % 3;
            if (TestApparition >= 0) kind = TestApparition;
            // The Uber twins of the sweep are `10970`-`10972` (`AtlasOrionBeamSweepNoFinalExplosion*Uber`);
            // the geyser and meteor casters have no Uber row of their own.
            int effect = kind == 0 ? Pick(c, 10967, 10970) : kind == 1 ? 10954 : 10956;
            double started = await Cast(c, apparition, effect, aim, now);
            await Voice(kind == 0 ? (ushort)5665 : kind == 1 ? (ushort)5663 : (ushort)5664);
            if (kind == 0)
            {
                for (int i = -2; i <= 2; i++)
                {
                    var to = (aim.X + i * 12, aim.Y);
                    hits.Add(new(started + 1 + (i + 2) * .35, c.Area.Monsters[apparition].ActionGeneration, ++group, effect, from, Extend(from, to, 150), 9, Beam: true, ApparitionHit: true));
                }
                // The five arms all run through the aim point, so the explosion belongs there — not at the
                // caster's own cell, where the class's collection box sits. It also has to appear when the
                // last arm arrives: `Fx` creates its object immediately and only treats `until` as the
                // removal time, so passing a future `until` still shows the blast at once, before any beam.
                // `nuke_beam_blast.ao`'s default animation is `blast` (clip 0).
                double boom = started + 1 + 4 * .35;
                FxAt(c, aim, Art + "nuke_beam_blast.ao", boom, 1.2);
                hits.Add(new(boom, c.Area.Monsters[apparition].ActionGeneration, ++group, effect, aim, aim,
                    35, ApparitionHit: true));
            }
            else
            {
                // `10954` is `SpellAreaOfEffectFire` -> `Geyser_small_01` (contact 1146 ms, length 3500);
                // `10956` is `SpellAreaOfEffectLightning` -> `meteor_shower_small_01` (contact 240 ms,
                // length 2166). The meteors land almost at once; the geysers erupt just over a second in.
                int clip = kind == 1 ? 1146 : 240;
                int count = kind == 1 ? 5 : 9;
                // The art each skill really uses: the geyser object's `doom_geyser.ao`
                // (`OrionGeyserObject.ot`, states geyser_unstable -> geyser_explode -> geyser_idle) and the
                // meteor rain's `meteors/meteor_rain.ao`. `maze_meteor_incoming.ao` belongs to the maze's
                // blocking slam, and reusing it here dropped a huge slam sphere on every spot.
                string art = kind == 1 ? Art + "doom_geyser.ao" : Art + "destruction_assets/meteors/meteor_rain.ao";
                for (int i = 0; i < count; i++)
                {
                    var at = c.Layout.Near((aim.X + AreaRng(c).Next(-24, 25), aim.Y + AreaRng(c).Next(-24, 25)));
                    double contact = started + clip / 1000d + i * .28;
                    if (kind == 1)
                    {
                        // `OrionGeyserObject.ot` is a 5-state Transitionable and `doom_geyser.ao`'s default
                        // animation is only `geyser_start`. `death_geysers/rig.amd` lists six clips:
                        // geyser_area_wave(0), geyser_end(1), geyser_explode(2), geyser_idle(3, loop),
                        // geyser_start(4), geyser_unstable(5, loop). The two `crack`/`cyl_grd` clips are the
                        // red ground marks; the column is `geyser_explode` -> `geyser_idle`'s
                        // `geyser_beam_idle.pet` on the `line` group.
                        uint geyser = await Fx(c, at, art, contact + 6, clip: 5);
                        Animate(c, geyser, 2, contact);
                        Animate(c, geyser, 3, contact + .5);
                        Animate(c, geyser, 1, contact + 4.5);
                    }
                    // `meteor_rain/rig.amd` lists impact_large(0), impact_med(1), impact_small(2),
                    // meteor_01(3); the AO's default animation is `meteor_01` but PermanentServerEffect does
                    // not start it, so the clip has to be named or nothing is drawn.
                    else await Fx(c, at, art, contact + 1.6, clip: 3);
                    hits.Add(new(contact, c.Area.Monsters[apparition].ActionGeneration, ++group,
                        kind == 1 ? 7032 : 10956, at, at, kind == 1 ? 9 : 12, ApparitionHit: true));
                    patches.Add(new(at, contact + 8, 8, 10945));
                }
            }
        }
        async Task Maintenance(Player c, double now)
        {
            foreach (var fx in visuals.Where(v => v.Until <= now).ToArray())
            { visuals.Remove(fx); foreach (var p in players) await DropVisual(p, fx); }
            patches.RemoveAll(p => p.Until <= now); quads.RemoveAll(q => q.Until <= now);
            if (stage is 7 or 8) return;
            // The maze's way out: the gate takes whoever walks into it back out to where the maze caught them.
            if (mazeOpen)
            {
                foreach (var p in Present.Where(p => p.PlayerLife > 0 && mazeReturn.ContainsKey(p.Id)).ToArray())
                {
                    if (Distance(p.Walk.Position(now), mazeExit) > 3) continue;
                    var back = mazeReturn[p.Id];
                    mazeReturn.Remove(p.Id);
                    await Game.FadeTeleportPlayer(p, back, "Sirus meteor maze exit", freeze: false);
                }
            }
            await KeepRing(c, now);
            foreach (var animation in animations.Where(a => a.At <= now).ToArray())
            {
                animations.Remove(animation);
                if (stage == 4 && body?.ActionGeneration == animation.Generation)
                    await All(id, InstanceProtocol.ActorAnimation(id, animation.Seconds, animation.Animation), true);
            }
            // A mobile storm drifts toward whoever is nearest once it has finished forming (the wiki's
            // "the storms chase the player"; Uber Sirus is the one that chases hardest, and the 3 s grace
            // is the formation window during which the pulsating knockback holds instead).
            foreach (var s in storms.Where(s => s.Mobile && now > s.Born + 3 && now >= s.Next).ToArray())
            {
                var at = s.Monster.Walk.Position(now);
                var prey = Present.Where(p => p.PlayerLife > 0 && !p.Paused && !InGracePeriod(p))
                    .Select(p => p.Walk.Position(now)).DefaultIfEmpty(at)
                    .MinBy(p => Distance(at, p));
                double a = Distance(at, prey) < .001 ? s.Angle : Math.Atan2(prey.Y - at.Y, prey.X - at.X);
                var to = (at.X + (int)(Math.Cos(a) * 2), at.Y + (int)(Math.Sin(a) * 2));
                if (c.Layout.WalkableFor(to.Item1, to.Item2, 1)) await Teleport(c, s.Id, to, now);
                s.Next = now + .75;
            }
            foreach (var cast in deferred.Where(d => now >= d.At).ToArray())
            {
                deferred.Remove(cast);
                if (body is null || stage != 4 || body.ActionGeneration != cast.Generation) continue;
                // Uber uses the six-shot form in every phase, not only the final one. Aim is sampled once
                // for this cast: the client fires the beam_03 clip along Sirus's facing/hand direction, so
                // subsequent player movement must not rotate the already-started beam toward the player.
                bool six = Round == 3 || Uber(c);
                double started = await Cast(c, id, six ? 8099 : 8098, cast.Aim, now);
                await Voice(Round == 3 ? (ushort)5673 : (ushort)5670);
                // The clip's own event times, measured from the client's start (`started`), not from the
                // controller's `now`: `beam_03` is 2000 ms in `monster_contact_clips` profile 1690 and equals
                // the 2000 ms cast time, so the client plays it unscaled and these are its real blast times.
                double[] contacts = six ? [.841, .991, 1.098, 1.241, 1.370, 1.516] : [.841, 1.098, 1.370];
                var beamEnd = Extend(cast.From, cast.Aim, 180);
                int beamGeneration = body.ActionGeneration;
                for (int i = 0; i < contacts.Length; i++)
                {
                    // One server-drawn beam body per blast. `8098`'s actor clip supplies the four hand trails,
                    // while these elemental AO objects supply the solid beam mesh. The AO must start its own
                    // rig clip (index 4 = `tripleBeam_03`) or the `beam_length` particle group stays in its
                    // static pose and only a broken segment is visible.
                    int child = 7024 + (i % 3) * 3;
                    hits.Add(new(started + contacts[i], beamGeneration, ++group, child,
                        cast.From, beamEnd, 4, Beam: true, ServerVisual: true));
                }
            }
            foreach (var hit in hits.Where(h => h.At <= now).ToArray())
            {
                hits.Remove(hit);
                if (body is null || stage != 4 || !c.Area.Monsters.TryGetValue(hit.ApparitionHit ? apparition : id, out var caster)
                    || hit.Generation != caster.ActionGeneration) continue;
                // Client-owned beam visuals are emitted by the GeometrySpell / Orion action classes and must
                // not be duplicated here. The DIE volley is the exception: EmptyActionSpell only plays the
                // actor's beam_03 trails, so its solid elemental AO body is emitted by ServerVisual below.
                // Track remains only on the clone-circle hit so its server-side hit test can follow the player.
                var beamTo = hit.Track is { Closed: false, LeavingArea: false } tracked
                    ? Extend(hit.From, tracked.Walk.Position(now), 180) : hit.To;
                if (hit.ServerVisual) await Beam(c, hit, beamTo, now);
                // No generic burst here: the maze's slam brings `maze_meteor_impact.ao` itself (`FxAt` below the
                // maze), the apparition's geyser and meteors bring their own impact, and reusing that same big slam
                // blast for every other hit planted a screen-filling explosion that nothing had thrown.
                foreach (var player in Present.ToArray()) await Damage(player, hit with { To = beamTo });
            }
            // The rotating arms continue while Sirus performs other final-phase attacks (four normal,
            // six on Uber — `AtlasExileOrionBeamBombUber`).
            foreach (var q in quads.Where(q => now >= q.From).ToArray())
            {
                if (now - lastGround < .25) continue;
                double angle = q.Angle + (now - q.From) * .32;
                for (int i = 0; i < q.Arms; i++)
                {
                    double a = angle + i * Math.Tau / q.Arms;
                    var end = (q.At.X + (int)(Math.Cos(a) * 80), q.At.Y + (int)(Math.Sin(a) * 80));
                    foreach (var p in Present.Where(p => p.PlayerLife > 0 && !p.Paused && !InGracePeriod(p)
                        && KitavaActTen.LineDistance(p.Walk.Position(now), q.At, end) < 3))
                    {
                        var e = Exposures.GetValue(p, _ => new());
                        if (e.NextBeam > now) continue;
                        int duration = Stat(c, 10973, body!.Level, global::Stat.BaseSecondarySkillEffectDuration);
                        e.BeamStacks = e.BeamUntil > now ? Math.Min(8, e.BeamStacks + 1) : 1; e.BeamUntil = now + duration / 1000d; e.NextBeam = now + .5;
                        e.BeamBuff = 1;
                        p.Area.Buffs.Set(p.Id, new(1525, id, Values: [0, 0], U68: Buff.Seconds(duration / 1000d), Stacks: (ushort)e.BeamStacks));
                        await RefreshPlayerStats(p);
                    }
                }
            }
            foreach (var p in Present.ToArray())
                if (Exposures.TryGetValue(p, out var e) && e.BeamStacks > 0 && now >= e.BeamUntil)
                { e.BeamStacks = 0; if (e.BeamBuff != 0) { p.Area.Buffs.ClearRow(p.Id, 1525); e.BeamBuff = 0; } await RefreshPlayerStats(p); }
            await StormPulses(c, now);
            if (now - lastGround < .25) return;
            double seconds = Math.Clamp(now - lastGround, 0, 1); lastGround = now;
            foreach (var p in Present.ToArray()) await GroundDamage(p, now, seconds);
        }
        async Task Damage(Player p, Hit hit)
        {
            uint actor = hit.ApparitionHit ? apparition : id;
            if (body is null || !p.Area.Monsters.TryGetValue(actor, out var caster)) return;
            MonsterHitOutcome? outcome = null;
            var attack = Attack(p, caster.Variety!, caster.Level, hit.Effect);
            // A corridor orb, a geyser or a storm tick hits for part of the skill's row rather than all of it.
            if (hit.Scale != 1) attack = attack with { Damage = attack.Damage.Scale(hit.Scale) };
            bool Inside((int X, int Y) at) => hit.Beam ? KitavaActTen.LineDistance(at, hit.From, hit.To) <= hit.Radius : Distance(at, hit.To) <= hit.Radius;
            await SendWorldRecord(p, actor, [], null, atGate: () =>
            {
                double now = Math.Max(AreaTime(p), ProjectileWorldTime(p));
                if (stopped || !CurrentGameWork || stage != 4 || p.Closed || p.LeavingArea || p.Paused || InGracePeriod(p)) return null;
                var ma = attack with { Damage = attack.Damage.Scale(Math.Max(0, 1 + Stat(p, hit.Effect, body.Level,
                    global::Stat.MonsterPenaltyAgainstMinionsDamagePlusPctFinalVsPlayerMinions) / 100d)) };
                foreach (var g in p.Golems.All.Values.Concat(p.Reservations.Fighters.Values).Concat(p.Summons.Fighters.Values).ToArray())
                    if (!g.Monster.Dead && Inside(g.Monster.Walk.Position(now)) && struck.Add((hit.Group, p, g.Id)))
                        GolemTakeHitLocked(p, g, actor, caster, ma, now, area: true);
                if (p.PlayerLife == 0 || !Inside(p.Walk.Position(now)) || !struck.Add((hit.Group, p, p.Id))) return null;
                outcome = CommitMonsterHitLocked(p, actor, caster, attack, now, p.Walk.Position(now), hit.To, false, p.NextActionSequence());
                return outcome?.HitPacket;
            });
            if (outcome is not null) await PresentMonsterHit(p, actor, outcome);
        }
        static string BeamArt(int effect) => effect switch
        {
            7024 => "TripleBeam/triple_beam_03_ice.ao",
            7027 => "TripleBeam/triple_beam_03_fire.ao",
            7030 => "TripleBeam/triple_beam_03_lightning.ao",
            _ => throw new ArgumentOutOfRangeException(nameof(effect), effect, "Unsupported Sirus DIE beam row"),
        };
        async Task Beam(Player c, Hit hit, (int X, int Y) aim, double now)
        {
            double angle = Math.Atan2(aim.Y - hit.From.Y, aim.X - hit.From.X);
            // Each elemental AO shares impact_beams/rig.amd. Its clip order is
            // beam_strike(0), final_beam_strike(1), tripleBeam_01(2), tripleBeam_02(3), tripleBeam_03(4).
            // PermanentServerEffect does not start the AO's default animation, so explicitly play clip 4.
            await Fx(c, hit.From, Art + BeamArt(hit.Effect), now + 1.0, clip: 4,
                rotation: (float)(angle + Math.PI / 2));
        }
        /// <summary>Play one of a server effect object's clips at a later moment. `OrionGeyserObject.ot` is a
        /// 5-state Transitionable whose states swap the object's animation (`geyser_start` -> `geyser_explode`
        /// -> `geyser_idle` -> `geyser_end`); a single `Fx` only starts the AO's default clip, so each state is
        /// sent as its own `0x1b2` at its own time. Scheduled with `SendAfter` rather than awaited: sleeping
        /// here blocks the controller's own loop, which stalls every other hit and beam for that long.</summary>
        void Animate(Player c, uint id, uint clip, double at)
        {
            double delay = Math.Max(0, at - AreaTime(c));
            SendAfter(c, delay, async () =>
            {
                if (body is null || stopped || c.Closed || c.LeavingArea) return;
                foreach (var p in Present.ToArray())
                    await SendWorldRecord(p, id, () => InstanceProtocol.AnimationUpdate(id, 0, clip, 1));
            });
        }
        /// <summary>Create an effect object at `at` and keep it for `seconds`. `Fx` builds its object as soon as
        /// it is called, so an effect that must appear later needs this: the delay is the spawn, and the
        /// lifetime is measured from it.</summary>
        void FxAt(Player c, (int X, int Y) at, string model, double when, double seconds,
            uint? clip = null, float rotation = 0, float scale = 1)
        {
            double delay = Math.Max(0, when - AreaTime(c));
            SendAfter(c, delay, async () =>
            {
                if (body is null || stopped || c.Closed || c.LeavingArea) return;
                await Fx(c, at, model, AreaTime(c) + seconds, clip, rotation, scale: scale);
            });
        }
        async Task<uint> Fx(Player c, (int X, int Y) at, string model, double until, uint? clip = null, float rotation = 0, bool blocking = false, bool temporary = true, float scale = 1)
        {
            var fx = new Visual(c.Instance.World.NewMonsterId(), at, model, clip, until, rotation, blocking, temporary, scale); visuals.Add(fx);
            foreach (var p in Present.ToArray()) await CreateFx(p, fx);
            return fx.Id;
        }
        static async Task CreateFx(Player p, Visual fx)
        {
            if (fx.Blob is { } blob)
            {
                // A real object type: the client reads its own components (the wall's `TriggerableBlockage` closes the
                // cells under the model it was given) and stamps nothing static.
                await SendWorldCreate(p, fx.Id,
                    () => InstanceEntities.CreateObject(fx.Id, fx.BlobType, blob()),
                    $"0x02bb {fx.Model} wall 0x{fx.Id:x} at ({fx.At.X}, {fx.At.Y})", wake: true, awaitBirth: false);
                if (fx.Barrier is { Count: > 0 } cells)
                {
                    p.RemoveBlocker(fx.Id);
                    p.DoorBarriers[fx.Id] = cells;
                    // The wall stops a walker but not a shot: `SightBarrier` is what the projectile runtime tests
                    // (`Player.SightBarrier.Contains(cell)`), and `UpdateBarrier` fills it from the same cells unless the
                    // object has its own sight set. An empty one keeps the wall out of the projectile's way, so the
                    // corridor's orbs fly their line instead of bursting on the rock they pass (live 2026-12-05).
                    p.SightDoorBarriers[fx.Id] = new HashSet<(int X, int Y)>();
                    p.UpdateBarrier();
                }
                else p.SetBlocker(fx.Id, fx.At.X, fx.At.Y, 2);
                return;
            }
            if (fx.Blocking) p.SetBlocker(fx.Id, fx.At.X, fx.At.Y, 2);
            var obj = new EffectObject(fx.At.X, fx.At.Y, fx.Model) { Rotation = fx.Rotation, Scale = fx.Scale };
            await SendWorldCreate(p, fx.Id, () => InstanceEntities.CreateObject(fx.Id, InstanceEntities.ObjectTypeHash(EffectObject.TypePath), obj.Blob()));
            await SendWorldRecord(p, fx.Id, () => InstanceProtocol.EnterWakeZone(fx.Id));
            if (fx.Clip is uint clip) await SendWorldRecord(p, fx.Id, () => InstanceProtocol.AnimationUpdate(fx.Id, 0, clip, 1));
        }
        /// <summary>Takes one effect or wall off the field, with whatever it blocked.</summary>
        async Task DropVisual(Player p, Visual fx)
        {
            p.RemoveBlocker(fx.Id);
            if (p.DoorBarriers.Remove(fx.Id)) p.UpdateBarrier();
            await Remove(fx.Id);
        }
    }
}
