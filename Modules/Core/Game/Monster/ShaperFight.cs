using GameServer.Core.Protocol.Instance;
using GameServer.Core.Projectiles;
using GameServer.Core.World;
using static Game;

/// <summary>
/// The Shaper (MonsterVarieties <c>Metadata/Monsters/AtlasBosses/TheShaperBoss</c>, The Shaper's Realm, level 84; and
/// <c>TheShaperBossUberElder</c> in the Uber Elder arena). His own GrantedEffectsKeys are the kit played here: the melee
/// (481), the Celestial Beam (6093, a three-second degen), the accelerating projectiles (6106), the flicker slam (6091),
/// the retreat (6089) and the bullet hell (6111) that every life threshold opens behind his immunity shield.
/// <para>Damage comes from each effect's own stat set at the area's level (<see cref="AtlasBosses.Attack"/> and
/// <see cref="AtlasBosses.DamageOverTime"/>), so the numbers move with the fight's level instead of being written here.
/// The melee keeps the variety's own attack time and reach (1755 ms, 6-12 units); everything else uses the clip's cast
/// time, which is what keeps the fight paced like the original's.</para>
/// <para>Each skill is played as the client's own action, so the client animates it and draws its art; the server adds
/// what only it knows: where the hit lands and how much it takes. The rig's contact keyframes say when and where that
/// is (Agents/docs/game/shaper.md).</para>
/// </summary>
sealed class ShaperFight(uint id, SpawnedMonster boss, ClientState conn) : AtlasBossFight(id, boss, conn)
{
    protected override string Name => "[Shaper]";
    protected override ushort ImmunityRow => AtlasBosses.ShaperImmunityRow;
    protected override string ShieldArt => AtlasBosses.ShaperShieldArt;
    protected override string ShieldOffArt => AtlasBosses.ShaperShieldOffArt;
    // The arena's entry point is the middle of the platform the fight happens on: where the Shaper blinks back to for an
    // intermission, away from the player's corner.
    // The blink of an intermission goes to the arena's middle marker, not to the layout's spawn (the map entry, 1050
    // cells away from where he actually stands).
    (int X, int Y)? stage;
    protected override (int X, int Y) Stage(ClientState conn) => stage ??= ArenaCentre(conn, boss);

    double nextMelee, nextBeam, nextVolley, nextFlicker, nextBlink, nextChase;
    // The Celestial Beam: the line from the Shaper to the point he aimed at keeps burning for the skill's own three
    // seconds (base_skill_effect_duration 3000). The player is free to walk out of it, which is the whole mechanic.
    double beamUntil, beamNextTick;
    (int X, int Y) beamFrom, beamAt;
    // The beam damages as a degeneration, not as a hit: fire, cold and lightning at the skill's own per-minute rates,
    // each resisted by its own resistance, over each half second on the line (ShaperBurn.cs).
    DamagePacket beamDot = DamagePacket.Empty;
    // The fraction of each type's damage that a tick leaves over, so a slow tick does not lose it.
    readonly Dictionary<ClientState, double[]> burnCarry = [];
    // A skill whose hit lands later than its cast: the flicker slam's impact, on the clip's contact.
    readonly List<(double At, (int X, int Y) Where, double Radius, MonsterAttack Attack)> impacts = [];
    // A threshold's intermission: which of the three it is, and how far it has got.
    // The first threshold opens his portal and lets his summons through it; the later ones throw the player out of the
    // arena into one of his vaults and drag him back to the barrage, which is the fight's own greeting.
    enum Phase { None, Portal, Banish, Barrage }
    Phase phase;
    double phaseAt, nextSummon;
    // The banishment: his clip has to finish before the player leaves, so the throwing out waits for it.
    bool sentOut;
    double banishAt;
    uint portal;
    int summons;
    int waves;
    double waveAt;
    // Where the portal of the phase stands — the rim of the arena on the far side of the player, which is where he opens
    // it and where his summons come out — and whether the portal_hold loop has been sent.
    (int X, int Y) portalAt;
    bool held;
    // The rotation's own portal (the skill's 75 s cooldown), apart from the one an intermission opens.
    double nextReinforce;
    bool portalFromRotation;
    // The moment after a loop-driven skill ends during which the idle keeps being re-sent: the client queues animations
    // instead of cutting them off, so one forcing of the idle is not enough to stop a loop already queued behind.
    double idleUntil;

    // The dome over the middle of the arena while the barrage runs, and the object that draws it.
    uint bubble;

    // The greeting: the rig's three dialogue clips, in the order the fight plays them — phase3_dialogue1 (40, 4 s),
    // phase3_dialogue2 (41, 3 s), phase2_dialogue (38, 5 s) (the player's own list of the original, live 2026-11-19).
    // He plays it when the player first comes into the arena and again every time the player is dragged back to it out
    // of one of his memories.
    static readonly (uint Clip, double Seconds)[] Opening = [(40, 4.0), (41, 3.0), (38, 5.0)];
    bool greeting;       // whether the greeting is running
    int greetingClip;    // which of the three clips is playing
    double greetingAt;   // when the clip playing now ends
    bool greetingChants; // the barrage that greets a returning player waits for the last clip
    bool greeted;        // whether the greeting of first sight has already played

    // The Anomaly: the orb that comes in from the edge of the arena and hunts a player down, and the vortex of cold it
    // leaves where it bursts (AtlasBosses.AnomalyArt and AnomalyVortexArt). The ground stays for the rest of the fight,
    // and its burn is the skill's own cold degeneration: the cold the Celestial Beam's stat set carries per second at
    // this level, which is the only cold degen the fight's own data has. Two vortices whose circles overlap burn once,
    // not once each (the player's reading of the original, live 2026-11-19: stacking them on one spot is survivable, so
    // the counterplay is to lead the orbs away rather than to fear the second one).
    sealed class AnomalyOrb
    {
        public uint Object;
        public (int X, int Y) At;
        public double Next;
    }

    sealed class AnomalyVortex
    {
        public uint Object;
        public (int X, int Y) At;
        public double StartsAt;
        public bool Looping;
    }

    readonly List<AnomalyOrb> anomalies = [];
    readonly List<AnomalyVortex> vortices = [];
    double nextAnomaly, vortexNextTick;
    int anomalyCount;
    DamagePacket vortexDot = DamagePacket.Empty;
    readonly Dictionary<ClientState, double[]> vortexCarry = [];

    // How often the orb takes a step: a quarter of a second, one cell at its own speed.
    const double AnomalyStepSeconds = 0.25;

    protected override async Task Ticks(ClientState conn, double now)
    {
        foreach (var impact in impacts.Where(i => i.At <= now).ToArray())
        {
            impacts.Remove(impact);
            Console.WriteLine($"[gateway] {conn.Wire.Remote} [Shaper] the slam lands at ({impact.Where.X}, {impact.Where.Y}), radius {impact.Radius}");
            await Effect(conn, impact.Where, AtlasBosses.FlickerSlamArt, 2.5);
            foreach (var player in Watchers())
                if (Distance(player.Walk.Position(now), impact.Where) <= impact.Radius)
                    await Hit(player, impact.Attack, impact.Where);
        }
        // The Anomaly hunts on its own clock, and the beam below returns early whenever it is not burning, so the orb is
        // stepped first.
        await Anomaly(conn, now);
        // A skill whose clip is a loop leaves the client replaying it for as long as anything is queued behind; the idle
        // is forced again for a moment after such a skill ends, which is what stops the replay (the player's report of
        // the original, live 2026-11-19: five seconds of twitching after the barrage).
        if (idleUntil != 0)
        {
            if (now >= idleUntil) idleUntil = 0;
            else await All(InstanceProtocol.AnimationUpdate(id, 0, AtlasBosses.IdleClip, 1f));
        }
        // The portal of the rotation runs on the same clock as the one of an intermission but is not one: it neither
        // raises the shield nor closes a threshold.
        if (phase == Phase.Portal && !Phases.Active && Watchers().Length > 0) await PortalStep(conn, now);
        if (beamDot.IsZero || now >= beamUntil || now < beamNextTick) return;
        double tick = now - beamNextTick + BeamTickSeconds;
        beamNextTick = now + BeamTickSeconds;
        Console.WriteLine($"[gateway] {conn.Wire.Remote} [Shaper] the beam burns from ({beamFrom.X}, {beamFrom.Y}) to ({beamAt.X}, {beamAt.Y})");
        foreach (var player in Watchers())
        {
            var here = player.Walk.Position(now);
            var (along, across) = BeamOffsets(here, beamFrom, beamAt);
            Console.WriteLine($"[gateway] {conn.Wire.Remote} [Shaper] tick: player at ({here.X}, {here.Y}), " +
                $"line ({beamFrom.X}, {beamFrom.Y}) -> ({beamAt.X}, {beamAt.Y}), " +
                $"{along:F1} along and {across:F1} across it " +
                $"(burns to {AtlasBosses.BeamLengthCells:F0} long, {AtlasBosses.BeamWidthCells:F0} either side)");
            if (!OnBeam(here, beamFrom, beamAt)) continue;
            await ShaperBurn.Apply(player, beamDot, tick, now,
                burnCarry.TryGetValue(player, out var carry) ? carry : burnCarry[player] = new double[5]);
        }
    }

    protected override async Task Act(ClientState conn, double now)
    {
        var watchers = Watchers();
        if (watchers.Length == 0) return;
        // Before anything else, the three dialogue clips of the greeting: once for the player who just came in, and again
        // for one dragged back out of a memory. It stands above the walk gate below rather than under it, because that
        // gate exists to keep a cast from starting mid-step and it swallowed the greeting whole while he was still
        // walking the player down at the start of the fight (he then opened with melee instead — reported 2026-11-19).
        if (await Greet(conn, now)) return;
        // The client does not cut an animation off: an action it is given while it plays another waits for that one to
        // end, while the server's own clock (and every projectile it fires) starts at once. Casting while he still walked
        // put the orb volley half a second ahead of his hands and the slam's hit before he landed (the player checked both
        // against the original, live 2026-11-18). So no skill starts until he stands.
        if (boss.Walk.Moving(now) || now < boss.Walk.ArrivesAt) return;
        // The portal of the rotation: the skill's own row is a skill he can cast every seventy-five seconds (its cooldown
        // in the boss's table), not an intermission's set piece, so he opens one and lets his summons through it between
        // the other skills as well.
        if (phase == Phase.None && !Phases.Active && now >= nextReinforce)
        {
            nextReinforce = now + AtlasBosses.PortalCooldownSeconds;
            phase = Phase.Portal;
            portalFromRotation = true;
            await OpenPortal(conn, now);
            return;
        }
        var pos = boss.Walk.Position(now);
        var target = watchers.MinBy(p => Distance(pos, p.Walk.Position(now)))!;
        var player = target.Walk.Position(now);
        double distance = Distance(pos, player);

        if (distance <= Variety.AttackRange + 1 && now >= nextMelee)
        {
            nextMelee = now + Variety.AttackMs / 1000.0 + 0.4;
            Swing(conn, AtlasBosses.ShaperMeleeEffect);
            return;
        }
        // Only within the beam's reach: the skill has no range stat, and a beam cast at a player who just walked in at
        // the area's entrance drew a line across the whole map, so everyone standing on it was hit (live 2026-11-14).
        if (now >= nextBeam && distance <= AtlasBosses.BeamRange)
        {
            nextBeam = now + 15;
            await Beam(conn, player, now);
            return;
        }
        // The blink-slam covers the arena: he vanishes and comes down beside the player from anywhere short of a
        // screened-off corner. The old lower bound was 14 cells, which the melee branch (13) had already taken, so the
        // skill never fired at all (live 2026-11-18: forty minutes of Shaper without one slam).
        if (now >= nextFlicker && distance is > AtlasBosses.FlickerSlamMinRange and < AtlasBosses.FlickerSlamMaxRange)
        {
            nextFlicker = now + 19;
            await FlickerSlam(conn, player, now);
            return;
        }
        if (now >= nextVolley && distance >= AtlasBosses.OrbRange)
        {
            nextVolley = now + 8;
            await Volley(conn, player, now);
            return;
        }
        // After a slam he stands on top of the player, and a throw from there is a ball that appears on the target: he
        // blinks back out to throwing range instead.
        if (distance <= AtlasBosses.OrbRange - 4 && now >= nextBlink)
        {
            nextBlink = now + 12;
            await Retreat(conn, player, now);
            return;
        }
        if (distance > AtlasBosses.CastRange && now >= nextChase)
        {
            nextChase = now + 0.75;
            double fraction = Math.Clamp((distance - AtlasBosses.CastRange) / distance, 0, 1);
            var chase = ((int)Math.Round(pos.X + (player.X - pos.X) * fraction),
                (int)Math.Round(pos.Y + (player.Y - pos.Y) * fraction));
            await Move(conn, conn.Layout.Near(chase), now);
        }
    }

    /// <summary>The Celestial Beam: the Shaper casts his beam at the player's feet (his own action, so the client plays
    /// the cast and draws the beam), and the ground between him and that point burns for
    /// <see cref="BeamBurnSeconds"/>, its damage the skill's own fire/cold/lightning degen over each half second.</summary>
    Task Beam(ClientState conn, (int X, int Y) at, double now)
    {
        var dot = AtlasBosses.DamageOverTime(conn, AtlasBosses.CelestialBeamEffect, boss.Level);
        if (dot.MaxTotal <= 0) return Task.CompletedTask;
        // The charge is the clip the client plays (the rig's beam_start, 2500 ms at speed 1), and the server's clock has
        // to be that same number, not the row's 1 s cast time: the beam is the skill's own effect, which the client
        // creates when that clip ends and keeps for the skill's three seconds (base_skill_effect_duration 3000). Every
        // clock below comes from this one number (Agents/skills localexile-boss-skills §1).
        double charge = AtlasBosses.ClipFor(conn, Variety, AtlasBosses.CelestialBeamEffect) is { LengthMs: > 0 } beamClip
            ? beamClip.LengthMs / 1000.0
            : BeamChargeSeconds;
        beamFrom = boss.Walk.Position(now);
        beamAt = at;
        beamUntil = now + charge + BeamBurnSeconds;
        beamNextTick = now + charge;
        beamDot = dot;
        // The beam is his for the whole of it: the charge and the three seconds the ground burns. He does not start
        // another skill while his own beam is still standing (live 2026-11-14: he cast over it at once).
        lock (conn.Monsters) boss.BusyUntil = Math.Max(boss.BusyUntil, now) + charge + BeamBurnSeconds;
        lock (conn.Monsters) busyUntil = Math.Max(busyUntil, now) + charge + BeamBurnSeconds;
        // The action, not a pose: the client plays the cast (the rig's beam_start) and draws the beam itself. A 0x1b2
        // pose on its own left the Shaper standing there with nothing showing at all (live 2026-11-14). The release
        // names the clip and its fraction puts the contact on the clip's last frame, where the beam lands.
        var beam = Attack(conn, AtlasBosses.CelestialBeamEffect) with
        {
            Seconds = charge,
            Release = new MonsterRelease("beam_start", 1.0, null, false),
            NoContact = true,
        };
        SwingWith(conn, beam, AtlasBosses.CelestialBeamEffect);
        // No second animation: the action above already carries the clip (its release names beam_start and its length is
        // that clip's own 2500 ms, so the client plays it once, at its own speed). The 0x1b2 that used to name clip 18
        // here kept re-playing it, so the charge looped for as long as the Shaper was not given a new animation: the
        // charge looked longer than the 2.5 s the server's clock used, and the burn (which starts at 2.5 s) landed in the
        // middle of it (reported 2026-11-18: "damage lands during the charge", "the charge is still too long").
        return Task.CompletedTask;
    }

    /// <summary>How long the Shaper charges before the beam lands (the skill's own cast time).</summary>
    const double BeamChargeSeconds = 1.0;

    /// <summary>How long the beam's ground keeps burning after the beam itself ends (the skill's own
    /// base_skill_effect_duration).</summary>
    const double BeamBurnSeconds = 3;

    /// <summary>How often the beam's damage lands. Ten times a second: the degen is per second, so the total is the
    /// same either way, but a longer gap landed as a visible chunk (reported 2026-11-18: "0.5 s is too slow", then
    /// "every 0.1 s, the total unchanged").</summary>
    const double BeamTickSeconds = 0.1;

    /// <summary>How far a cell lies along the beam from the Shaper (cells, negative behind him) and how far it lies
    /// across the beam's line (cells, always positive): the same two numbers the hit test uses, so a log line can say
    /// why a cell did or did not burn.</summary>
    static (double Along, double Across) BeamOffsets((int X, int Y) at, (int X, int Y) from, (int X, int Y) to)
    {
        double dx = to.X - from.X, dy = to.Y - from.Y;
        double length = Math.Sqrt(dx * dx + dy * dy);
        if (length < 0.5) return (Distance(at, from), 0);
        double ux = dx / length, uy = dy / length;
        return ((at.X - from.X) * ux + (at.Y - from.Y) * uy,
            Math.Abs((at.X - from.X) * uy - (at.Y - from.Y) * ux));
    }

    /// <summary>Whether a cell lies in the beam: a long rectangle that starts at the Shaper, runs the way he aimed and
    /// reaches as far as the client draws the ray (its own geometry clamps the ray at 60 cells, sub_141A1F000), as wide
    /// as the beam. A segment that stopped at the point he aimed at left the far half of the ray harmless: the player
    /// stood in the beam and took nothing, and only the cells near him burnt (live 2026-11-18).</summary>
    static bool OnBeam((int X, int Y) at, (int X, int Y) from, (int X, int Y) to)
    {
        var (along, across) = BeamOffsets(at, from, to);
        return along >= 0 && along <= AtlasBosses.BeamLengthCells && across <= AtlasBosses.BeamWidthCells;
    }

    /// <summary>The Anomaly (MonsterVarieties 5256, the Shaper's own influence variant): an orb that comes in from the
    /// edge of the arena and hunts a player down, and the vortex of cold it leaves where it catches him. It is drawn as
    /// a server effect object rather than spawned as a monster, because its own component chain carries Render and
    /// Targetable, which the client's monster serialisation does not admit (InstanceEntities.MonsterObject.CanSerialize),
    /// so no spawn of it can be sent at all. What the player sees of the original is what is built here: the orb floats,
    /// it drifts towards whoever is nearest, and when it touches him it bursts and the ground under it turns to a ring of
    /// cold that never goes away (the player's own description, live 2026-11-19).</summary>
    // The players actually in this arena: a player thrown into a memory is still bound to the fight, and an orb must not
    // follow him there or leave its vortex on that map's floor.
    ClientState[] InArena(ClientState conn) => [.. Watchers().Where(p => p.Layout.Id == conn.Layout.Id)];

    async Task Anomaly(ClientState conn, double now)
    {
        if (vortexDot.IsZero && !Phases.Active)
        {
            // The vortex's own stat set (5834) carries no damage at all: it is chilled ground, and the damage the fight's
            // data gives it comes from the same skill's degeneration, which only the beam's row writes out in full. Its
            // cold is taken as the vortex's own, so the ground burns at the level's rate.
            var beam = AtlasBosses.DamageOverTime(conn, AtlasBosses.CelestialBeamEffect, boss.Level);
            vortexDot = beam[DamageType.Cold].IsZero
                ? DamagePacket.Empty
                : DamagePacket.Of(DamageType.Cold, beam[DamageType.Cold]);
        }
        // The vortices: the start clip hands over to the loop, and whoever stands inside one burns.
        foreach (var vortex in vortices.ToArray())
        {
            if (!vortex.Looping && now >= vortex.StartsAt)
            {
                vortex.Looping = true;
                await All(InstanceProtocol.AnimationUpdate(vortex.Object, 0, AtlasBosses.AnomalyVortexLoopClip, 1f));
            }
            if (vortexDot.IsZero || now < vortexNextTick) continue;
            foreach (var player in InArena(conn))
                if (Distance(player.Walk.Position(now), vortex.At) <= AtlasBosses.AnomalyVortexRadius)
                {
                    await ShaperBurn.Apply(player, vortexDot, AtlasBosses.AnomalyTickSeconds, now,
                        vortexCarry.TryGetValue(player, out var carry) ? carry : vortexCarry[player] = new double[5]);
                }
        }
        if (!vortexDot.IsZero) vortexNextTick = now + AtlasBosses.AnomalyTickSeconds;
        // Nothing new while the player is out of the arena or the fight is between its own set pieces.
        if (phase != Phase.None || Phases.Active) return;
        if (nextAnomaly == 0) nextAnomaly = now + AnomalyGap();
        if (now >= nextAnomaly)
        {
            nextAnomaly = now + AnomalyGap();
            if (await SpawnAnomaly(conn, now)) anomalyCount++;
            return;
        }
        foreach (var orb in anomalies.ToArray())
        {
            if (now < orb.Next) continue;
            orb.Next = now + AnomalyStepSeconds;
            var watch = InArena(conn);
            if (watch.Length == 0) return;
            var hunter = watch.MinBy(p => Distance(orb.At, p.Walk.Position(now)))!;
            var quarry = hunter.Walk.Position(now);
            double distance = Distance(orb.At, quarry);
            if (distance <= AtlasBosses.AnomalyTouchRadius)
            {
                // It bursts where it caught him and the ground there becomes the vortex's own.
                anomalies.Remove(orb);
                await RemoveEffect(orb.Object);
                await Vortex(conn, orb.At, now);
                Console.WriteLine($"[gateway] {conn.Wire.Remote} {Name} 0x{id:x} an anomaly bursts at ({orb.At.X}, {orb.At.Y})"
                    + $" on {hunter.Character}, leaving its vortex under him");
                continue;
            }
            double step = Math.Min(AtlasBosses.AnomalySpeedCells * AnomalyStepSeconds, distance);
            int x = orb.At.X + (int)Math.Round((quarry.X - orb.At.X) / distance * step);
            int y = orb.At.Y + (int)Math.Round((quarry.Y - orb.At.Y) / distance * step);
            if (x == orb.At.X && y == orb.At.Y)
            {
                // A quarry straight along one axis still has to be closed on, one cell at a time.
                if (Math.Abs(quarry.X - orb.At.X) >= Math.Abs(quarry.Y - orb.At.Y)) x += Math.Sign(quarry.X - orb.At.X);
                else y += Math.Sign(quarry.Y - orb.At.Y);
            }
            if (!conn.Layout.WalkableFor(x, y, 0)) continue;
            orb.At = (x, y);
            await All(InstanceProtocol.Teleport(orb.Object, x, y, 0x7fffffff));
        }
    }

    /// <summary>How long the fight waits for the next orb: the player's own readings of the original put it at twenty
    /// seconds in the first stage, fifteen in the second and ten in the third.</summary>
    double AnomalyGap() => Phases.Completed switch
    {
        <= 0 => AtlasBosses.AnomalyGapStageOne,
        1 => AtlasBosses.AnomalyGapStageTwo,
        _ => AtlasBosses.AnomalyGapStageThree,
    };

    /// <summary>Puts an orb down at the edge of the arena, as far from the player as the platform allows: it walks in
    /// from outside the fight, it is not dropped on top of him.</summary>
    async Task<bool> SpawnAnomaly(ClientState conn, double now)
    {
        var watch = InArena(conn);
        if (watch.Length == 0) return false;
        var centre = Stage(conn);
        var player = watch.MinBy(p => Distance(centre, p.Walk.Position(now)))!.Walk.Position(now);
        double away = Math.Atan2(centre.Y - player.Y, centre.X - player.X);
        (int X, int Y)? spot = null;
        for (int step = 40; step >= 8 && spot is null; step -= 2)
            for (int turn = 0; turn < 8 && spot is null; turn++)
            {
                double angle = away + Math.Tau * (turn + anomalyCount) / 8;
                int x = centre.X + (int)Math.Round(Math.Cos(angle) * step);
                int y = centre.Y + (int)Math.Round(Math.Sin(angle) * step);
                if (!conn.Layout.WalkableFor(x, y, 0)) continue;
                if (Distance((x, y), player) < AtlasBosses.AnomalyGapStageThree * 2) continue;
                spot = (x, y);
            }
        if (spot is not { } at) return false;
        // The rig's own clips are emerge (500 ms), idle (2000 ms loop), walk and the spellcast whose contact is the
        // burst; its .ao names no default animation at all, so the idle is sent by hand rather than left to the client.
        uint obj = await Effect(conn, at, AtlasBosses.AnomalyArt, AtlasBosses.AnomalyOrbSeconds, 1);
        await All(InstanceProtocol.AnimationUpdate(obj, 0, AtlasBosses.AnomalyIdleClip, 1f));
        anomalies.Add(new AnomalyOrb { Object = obj, At = at, Next = now + AnomalyStepSeconds });
        Console.WriteLine($"[gateway] {conn.Wire.Remote} {Name} 0x{id:x} an anomaly rises at ({at.X}, {at.Y})"
            + $" and starts hunting {player.X}, {player.Y}");
        return true;
    }

    /// <summary>The ring of cold the burst leaves: the game's own ground effect for it (GroundEffects row 169), played
    /// as its loop and closed with its end clip. It is not taken down when a stage ends — the player remembers the
    /// circles of the original standing for the whole fight.</summary>
    async Task Vortex(ClientState conn, (int X, int Y) at, double now)
    {
        uint obj = await Effect(conn, at, AtlasBosses.AnomalyVortexArt, AtlasBosses.AnomalyVortexSeconds, 1);
        await All(InstanceProtocol.AnimationUpdate(obj, 0, AtlasBosses.AnomalyVortexStartClip, 1f));
        vortices.Add(new AnomalyVortex
        {
            Object = obj,
            At = at,
            StartsAt = now + AtlasBosses.AnomalyVortexStartSeconds,
            Looping = false,
        });
    }

    /// <summary>The accelerating projectiles: the Shaper throws three orbs, one per contact of his cast (the rig's
    /// spellcast2 has three), each from the hand that throws it.</summary>
    async Task Volley(ClientState conn, (int X, int Y) player, double now)
    {
        // The action is the rig's spellcast2 (2133 ms, the clip the client plays whole): the three throws land at the
        // clip's own contacts, 433, 966 and 1533 ms in.
        var attack = Attack(conn, AtlasBosses.AcceleratingProjectilesEffect);
        // The action and its first orb: the pool's own contact (433 ms of the 2133 ms cast) and the point it carries.
        SwingWith(conn, attack, AtlasBosses.AcceleratingProjectilesEffect);
        // The other two: the rig's second and third throw (1533 and 2133 ms), each from its own hand. The native throws
        // one orb per contact; the server's single release showed one orb and two empty throws (live 2026-11-14).
        var (remote, stream, ciphers) = conn.Wire;
        var session = ProjectilesFor(remote, stream, ciphers, conn);
        session.Advance();
        int action;
        lock (conn.Monsters) action = boss.ActionGeneration;
        foreach (var (ms, point) in AtlasBosses.ShaperProjectileContacts.Skip(1))
        {
            // The contact is a moment of the cast, measured from its start, and the cast starts now.
            var shot = attack with
            {
                Release = new MonsterRelease("spellcast2", ms / (double)AtlasBosses.ShaperProjectileCastMs, point, false),
            };
            session.Schedule(session.Runtime.Now + ProjectileRuntime.Time(shot.Release!.Fraction * attack.Seconds),
                () => MonsterActionCurrent(conn, id, boss, action),
                () => MonsterProjectileUse(session, id, boss, shot, AtlasBosses.AcceleratingShot, action,
                    orderedAim: player, sequence: conn.NextActionSequence()));
        }
    }

    /// <summary>The flicker slam: the Shaper vanishes, reappears beside the player and slams the ground (a 9 unit area,
    /// its damage the monster's own hit with the skill's +200 % final skill damage).</summary>
    async Task FlickerSlam(ClientState conn, (int X, int Y) player, double now)
    {
        var to = Landing(conn, player);
        await Teleport(conn, to, now);
        var slam = Attack(conn, AtlasBosses.FlickerSlamEffect);
        // The action, so the client plays the slam itself: its vanish, its blink and its landing (the circles on the
        // ground are the skill's own effect). The server draws none of that beside it, the same lesson as the beam.
        // The action is the whole motion the client plays for this skill: the vanish clip and the arrival clip at their
        // authored lengths (1000 + 1500 ms), which is what `AtlasBosses.ActionSeconds` gives this skill, so the record
        // and the action are the same number. Its own contact carries no damage: the slam's hit is the area one below.
        double started = SwingWith(conn, slam with { Damage = DamagePacket.Empty, NoContact = true },
            AtlasBosses.FlickerSlamEffect);
        // He stands over the crack before the next skill: without this the arrival is still playing when the next
        // action arrives and the two clips overlap (reported 2026-11-18: the volley came straight after a slam).
        lock (conn.Monsters) busyUntil = Math.Max(busyUntil, now + AtlasBosses.FlickerSlamSeconds + AtlasBosses.FlickerSlamPauseSeconds);
        lock (conn.Monsters) boss.BusyUntil = Math.Max(boss.BusyUntil, now + AtlasBosses.FlickerSlamSeconds + AtlasBosses.FlickerSlamPauseSeconds);
        // The impact lands where the Shaper lands (the cell he blinked to), centred there and reaching as far as the art's
        // own ring: the client draws that ring around him, and he lands 2-5 cells from the player's old cell, so a hit
        // centred on the player's old cell (or smaller than the ring) took nothing from a player standing inside the
        // ring he could see (reported 2026-11-18: "the radius is clearly smaller than the visual", "the centre is the
        // position before the teleport").
        // The hit is the fist on the ground, 1.8 s into that motion (the vanish clip's 1.0 s, then the arrival clip's
        // 800 ms contact), not the arrival's first frame: judging it there hit while he was still in the air with his
        // arms up (the player checked it against the original, live 2026-11-18).
        // Counted from the action's own clock, not from the tick's `now`: `now` was read before the blink was written,
        // so the action - the record the client plays - starts after it. Over 100 slams the hit landed 1.803-2.264 s
        // after the action (average 1.996 s): this 1.8 s plus however long the list waits for the tick that consumes it
        // (the 250 ms player tick, `Player.Settings.cs`; observed 0 to 0.46 s). The camera caught the ring on one slam
        // and it stood at +2.29 s, i.e. 0.29 s after the hit - the frame grid and the effect's fade-in, not a clock,
        // and the same 0.35 s the ring sat after the hit before this skill's record went from 2000 to 2500 ms, which is
        // what says the ring is the `teleport_slam.ao` sent from `Ticks` below and not the clip's own contact.
        impacts.Add((started + AtlasBosses.FlickerSlamImpactSeconds, to, AtlasBosses.FlickerSlamRadius,
            slam with { Damage = slam.Damage.Scale(AtlasBosses.FlickerSlamDamageFactor) }));
    }

    /// <summary>The retreat (6089): a short blink away from a player who got too close, the clip played at both ends.</summary>
    async Task Retreat(ClientState conn, (int X, int Y) player, double now)
    {
        var pos = boss.Walk.Position(now);
        double angle = Math.Atan2(pos.Y - player.Y, pos.X - player.X);
        var to = conn.Layout.Near((pos.X + (int)(Math.Cos(angle) * 18), pos.Y + (int)(Math.Sin(angle) * 18)));
        await Effect(conn, pos, AtlasBosses.ShaperTeleportArt, 1.2);
        Swing(conn, AtlasBosses.RetreatEffect);
        await Teleport(conn, to, now);
        await Effect(conn, to, AtlasBosses.ShaperTeleportArt, 1.2);
    }

    // A walkable cell next to the player, the distance the flicker slam's clip covers.
    (int X, int Y) Landing(ClientState conn, (int X, int Y) player)
    {
        for (int radius = 2; radius <= 5; radius += 1)
            for (int step = 0; step < 8; step++)
            {
                double angle = Math.Tau * step / 8;
                int x = player.X + (int)Math.Round(Math.Cos(angle) * radius);
                int y = player.Y + (int)Math.Round(Math.Sin(angle) * radius);
                if (conn.Layout.WalkableFor(x, y, 0)) return (x, y);
            }
        return conn.Layout.Near((player.X, player.Y));
    }

    protected override async Task Intermission(ClientState conn, double now)
    {
        // The rotation's own portal is a plain skill, not a threshold: if one is standing open when the player drops the
        // boss past a threshold, it is shut and the intermission starts from the top, rather than the threshold being
        // mistaken for a phase already in progress.
        if (Phases.Active && phase == Phase.Portal)
        {
            await ClosePortal(conn, now);
            phase = Phase.None;
        }
        if (phase == Phase.None)
        {
            // Phases.Completed counts the thresholds already closed. The banishment throws the player into a memory at
            // the first and the last threshold (75 % and 25 %); the portal that lets his summons through is the middle
            // one (50 %) — the player's own reading of the original, live 2026-11-19.
            phase = Phases.Completed == 1 ? Phase.Portal : Phase.Banish;
            phaseAt = now;
            sentOut = false;
            if (phase == Phase.Banish)
            {
                // The banishment in the order the fight does it: he steps to the middle of the arena, the aura comes up
                // under him there, and only then the clip that throws the player out plays.
                await Teleport(conn, Stage(conn), now);
                await Shield(conn, true);
                await Banish(conn, now);
            }
            else
            {
                portalFromRotation = false;
                await Shield(conn, true);
                await OpenPortal(conn, now);
            }
            return;
        }
        switch (phase)
        {
            case Phase.Banish:
                // The arena waits while he is away; only his return ends the banishment.
                if (!sentOut)
                {
                    if (now < banishAt) return;
                    sentOut = true;
                    // A pool whose areas the Gateway cannot resolve would strand the player in a shield nothing lifts, so
                    // the barrage greets him instead.
                    if (await ShaperBanish.Send(conn, now, boss.Level)) return;
                    await Shield(conn, false);
                    phase = Phase.Barrage;
                    waves = 0;
                    await Chant(conn, now);
                    return;
                }
                if (!ShaperBanish.Returned(conn)) return;
                await Shield(conn, false);
                // He greets a player who was dragged back out of a memory the same way he greets one who just walked
                // in: the three dialogue clips; the barrage starts when the last one ends (the player's reading of the
                // original, live 2026-11-19).
                greeted = false;
                greetingChants = true;
                phase = Phase.None;
                EndIntermission();
                nextVolley = now + 2;
                busyUntil = now;
                return;
            case Phase.Barrage: await Barrage(conn, now); return;
            default: await PortalStep(conn, now); return;
        }
    }

    // The banishment: he is already standing in the middle with the aura up under him (the caller steps him there and
    // raises the shield first), and he plays the rig's banish (14, 1333 ms) - the length `AtlasBosses.ActionSeconds`
    // gives the skill, so the record and the action are one number; as that clip ends, the player is thrown into one of
    // his memories (ShaperBanish). The clip's own contact carries no damage — it throws, it does not hit.
    async Task Banish(ClientState conn, double now)
    {
        var clip = Attack(conn, AtlasBosses.BanishPlayerEffect) with
        {
            Damage = DamagePacket.Empty,
            NoContact = true,
        };
        // Counted from the action, not from the tick's `now`: the action is the record the client times the clip on,
        // and `now` was read before the tick's own writes (`SwingWith` returns the moment the action went out).
        double started = SwingWith(conn, clip, AtlasBosses.BanishPlayerEffect);
        banishAt = started + AtlasBosses.BanishClipSeconds;
        busyUntil = banishAt;
        Console.WriteLine($"[gateway] {conn.Wire.Remote} {Name} 0x{id:x} banishes the player out of the arena");
    }

    // The portal phase: his own portal (AtlasBossPortalWarp, 6090, whose row keeps it open for 25 s) and one summon
    // through it every five seconds, each the skill's own alternate_minion. He walks to the side of the arena first and
    // opens it there, away from the player (the player's report of the original, live 2026-11-19).
    async Task OpenPortal(ClientState conn, double now)
    {
        var here = boss.Walk.Position(now);
        var watch = Watchers();
        var player = watch.Length == 0 ? here : watch.MinBy(p => Distance(here, p.Walk.Position(now)))!.Walk.Position(now);
        var at = PortalSpot(conn, player);
        portalAt = at;
        // The phase's own clock starts with the door, whether an intermission opened it or the rotation did.
        phaseAt = now;
        await Teleport(conn, at, now);
        // The clip that opens the portal is the rig's own portal_open (44, 1500 ms), sent as an animation and not as a
        // skill: the portal skill (6090) is a client ActionType that holds a state of its own and would put a second
        // door and a second animation beside the two this phase already draws. One door, one driver (the player's
        // report of the original, live 2026-11-19: the animation did not match what he was doing).
        await All(InstanceProtocol.AnimationUpdate(id, 0, AtlasBosses.PortalOpenClip, 1f));
        portal = await Effect(conn, at, AtlasBosses.ShaperPortalArt, AtlasBosses.PortalSeconds, 1);
        // The door opens with him: the rig's own .ao plays townportal, the loop of a door already standing open, so the
        // opening clip has to be named or the door is open before the Shaper has opened it (reported 2026-11-19: the
        // portal's animation did not match what he was doing).
        if (portal != 0)
            await All(InstanceProtocol.AnimationUpdate(portal, 0, AtlasBosses.ShaperPortalOpenClip, 1f));
        nextSummon = now + 2.5;
        summons = 0;
        held = false;
        busyUntil = now + AtlasBosses.PortalSeconds;
        Console.WriteLine($"[gateway] {conn.Wire.Remote} {Name} 0x{id:x} portal opens at ({at.X}, {at.Y}) for "
            + $"{AtlasBosses.PortalSeconds:0} s");
    }

    // Shuts a portal and puts him back on his feet: the door's own explosion where it stood, the hold clip off him, and
    // the idle forced for a moment because the client queues animations instead of cutting them off.
    async Task ClosePortal(ClientState conn, double now)
    {
        // The portal's own life is the phase's, so the fight's effect table takes it down with the phase.
        portal = 0;
        portalFromRotation = false;
        await Effect(conn, portalAt, AtlasBosses.ShaperPortalCloseArt, 1.5, 1);
        await All(InstanceProtocol.AnimationUpdate(id, 0, AtlasBosses.IdleClip, 1f));
        idleUntil = now + 1;
    }

    // The rim of the arena on the far side of the player: the walk he makes before opening the portal. Falls back to the
    // stage's own cell when the layout cannot be walked that far.
    (int X, int Y) PortalSpot(ClientState conn, (int X, int Y) player)
    {
        var centre = Stage(conn);
        double angle = Math.Atan2(centre.Y - player.Y, centre.X - player.X);
        var spot = centre;
        for (int step = 2; step <= 80; step += 2)
        {
            int x = centre.X + (int)Math.Round(Math.Cos(angle) * step);
            int y = centre.Y + (int)Math.Round(Math.Sin(angle) * step);
            if (!conn.Layout.WalkableFor(x, y, 0)) break;
            spot = (x, y);
        }
        return spot;
    }

    async Task PortalStep(ClientState conn, double now)
    {
        if (now - phaseAt >= AtlasBosses.PortalSeconds)
        {
            bool rotation = portalFromRotation;
            await ClosePortal(conn, now);
            phase = Phase.None;
            await Shield(conn, false);
            // Only an intermission's portal closes its threshold. The rotation's one is a plain skill and must not spend
            // a phase on its way out.
            if (!rotation) EndIntermission();
            nextVolley = now + 2;
            busyUntil = now + 1;
            return;
        }
        if (!held && now - phaseAt >= AtlasBosses.PortalClipSeconds)
        {
            // The opening clip is 1500 ms long and the client's own state does not go on from it: drive the loop that
            // holds the portal open (portal_hold, 42), or he freezes in the opening pose for the rest of the phase.
            held = true;
            await All(InstanceProtocol.AnimationUpdate(id, 0, AtlasBosses.PortalHoldClip, 1f));
            // The door's own opening clip is a second long, so it hands over to its standing loop here, with him.
            if (portal != 0)
                await All(InstanceProtocol.AnimationUpdate(portal, 0, AtlasBosses.ShaperPortalLoopClip, 1f));
            Console.WriteLine($"[gateway] {conn.Wire.Remote} {Name} 0x{id:x} holds the portal open (clip "
                + $"{AtlasBosses.PortalHoldClip})");
        }
        if (now < nextSummon || summons >= AtlasBosses.PortalSummons) return;
        nextSummon = now + AtlasBosses.PortalSummonSeconds;
        summons++;
        if (Monsters.Find(AtlasBosses.ShaperSummonId) is not { Supported: true } variety) return;
        var at = portalAt;
        var (remote, stream, ciphers) = conn.Wire;
        // They come out of the portal towards the player, not out of the Shaper himself.
        var player = conn.Walk.Position(now);
        int x = at.X + 3 * Math.Sign(player.X - at.X), y = at.Y + 3 * Math.Sign(player.Y - at.Y);
        if (!conn.Layout.WalkableFor(x, y, 0)) { x = at.X; y = at.Y; }
        uint add = await SpawnMonster(remote, stream, ciphers, conn, variety, boss.Level, MonsterRarity.Normal, x, y);
        if (add != 0) Console.WriteLine($"[gateway] {remote} {Name} 0x{id:x} the portal lets 0x{add:x} through ({variety.Name})");
    }

    // The chant of the barrage: the skill's own cast (5000 ms). The client plays the rig's bullethell_start (3000 ms)
    // stretched to it, and its contact (2866 ms, 0.955 of the clip) releases the nova. The server draws no second cast
    // art beside it.
    // The chant that starts the barrage, and with it the dome over the middle of the arena: the barrage fills the floor,
    // so one spot stays safe and he holds it up for as long as he sprays (Zana's own super shield — see
    // AtlasBosses.SafeBubbleArt). Its rig plays start (266 ms) and then waits, so the loop is sent as soon as it is made.
    async Task Chant(ClientState conn, double now)
    {
        var chant = Attack(conn, AtlasBosses.BulletHellEffect) with
        {
            Seconds = Game.SkillsFor(conn).CastTimeMs(AtlasBosses.BulletHellEffect) / 1000.0,
            Release = new MonsterRelease("bullethell_start", 2866 / 3000.0, new ContactPoint(0, 0, -130), false),
        };
        SwingWith(conn, chant, AtlasBosses.BulletHellEffect);
        waves = 0;
        waveAt = now + chant.Seconds * chant.Release!.Fraction;
        busyUntil = waveAt + 1;
        var centre = Stage(conn);
        bubble = await Effect(conn, centre, AtlasBosses.SafeBubbleArt, AtlasBosses.SafeBubbleSeconds, 1);
        await All(InstanceProtocol.AnimationUpdate(bubble, 0, AtlasBosses.SafeBubbleLoopClip, 1f));
        ShaperBubble.Open(conn, centre, now, AtlasBosses.SafeBubbleSeconds);
        Console.WriteLine($"[gateway] {conn.Wire.Remote} {Name} 0x{id:x} raises the shield over the middle of the arena"
            + $" at ({centre.X}, {centre.Y}), {AtlasBosses.SafeBubbleRadius:0.0} cells across");
    }

    // The barrage itself: the rig's fast bullethell clip (366 ms) releases its nova at its contact (332 ms) from his own
    // centre, and the skill's own row makes it a nova (projectiles_nova) of eleven more projectiles, each for the skill's
    // own cold damage. The waves follow one another as fast as the clip can be cast again, which is what makes it a
    // bullet hell (live 2026-11-14: three waves a second and a half apart were not one). He does not stand still for it:
    // he blinks to a fresh spot of the arena between waves, so the ring never starts from the same place twice and the
    // field fills unevenly (the player's reading of the original, live 2026-11-19).
    async Task Barrage(ClientState conn, double now)
    {
        if (now < waveAt) return;
        if (waves == AtlasBosses.BulletHellWaves)
        {
            phase = Phase.None;
            ShaperBubble.Close();
            await Shield(conn, false);
            // The last wave's clip is the rig's bullethell (20), which the row marks as a loop: nothing in the clip ends
            // it, so the client keeps replaying those 366 ms over whatever comes next unless he is put back on idle. It
            // read as a minute of twitching after the barrage stopped (the player's report, live 2026-11-19), and the
            // slam that followed one second later landed in the middle of that replay.
            await All(InstanceProtocol.AnimationUpdate(id, 0, AtlasBosses.IdleClip, 1f));
            idleUntil = now + 1;
            // The barrage a returning player came back for is not a threshold of its own (the banishment's phase was
            // already closed when he came home), so only an active intermission is finished here.
            if (Phases.Active) EndIntermission();
            nextVolley = now + 2;
            nextFlicker = now + 4;
            nextMelee = now + 2;
            busyUntil = now + 1.5;
            return;
        }
        waves++;
        var watch = Watchers();
        var centre = Stage(conn);
        var player = watch.Length == 0 ? centre : watch.MinBy(p => Distance(centre, p.Walk.Position(now)))!.Walk.Position(now);
        var spot = BlinkSpot(conn, centre, player, waves);
        await Blink(conn, spot, now);
        var ring = Attack(conn, AtlasBosses.BulletHellEffect) with
        {
            Seconds = AtlasBosses.BulletHellCastSeconds,
            Release = AtlasBosses.BulletHellRelease,
        };
        SwingWith(conn, ring, AtlasBosses.BulletHellEffect);
        Console.WriteLine($"[gateway] {conn.Wire.Remote} {Name} 0x{id:x} barrage wave {waves}/{AtlasBosses.BulletHellWaves}"
            + $" ({AtlasBosses.BulletHellShot.Count} projectiles) from ({spot.X}, {spot.Y})");
        waveAt = now + AtlasBosses.BulletHellCastSeconds;
        busyUntil = now + AtlasBosses.BulletHellCastSeconds;
    }

    // The greeting: the rig's three dialogue clips, one after another, and nothing else while they run. It plays when a
    // player first comes into the arena and again every time one is dragged back out of a memory; the barrage that a
    // returning player came back for starts when the last clip ends (the player's list of the original, live
    // 2026-11-19). A clip is `once`, so the client stops at its end on its own — the next one is sent then.
    async Task<bool> Greet(ClientState conn, double now)
    {
        if (!greeting)
        {
            if (greeted) return false;
            greeted = true;
            greeting = true;
            greetingClip = 0;
            // He says them where he stands: a greeting sent while the walk is still running would be overridden the next
            // step by the walk's own animation, and the walk gate below would then let a skill through first.
            lock (conn.Monsters)
            {
                var at = boss.Walk.Position(now);
                boss.Walk.Order(at.X, at.Y, now);
            }
            // The first portal of the rotation comes a cooldown after the greeting, not the moment the fight starts.
            nextReinforce = now + AtlasBosses.PortalCooldownSeconds;
            await GreetClip(conn, now);
            return true;
        }
        if (now < greetingAt) return true;
        greetingClip++;
        if (greetingClip >= Opening.Length)
        {
            greeting = false;
            busyUntil = now;
            if (!greetingChants) return true;
            greetingChants = false;
            await Chant(conn, now);
            return true;
        }
        await GreetClip(conn, now);
        return true;
    }

    async Task GreetClip(ClientState conn, double now)
    {
        var (clip, seconds) = Opening[greetingClip];
        greetingAt = now + seconds;
        busyUntil = greetingAt;
        await All(InstanceProtocol.AnimationUpdate(id, 0, clip, 1f));
        Console.WriteLine($"[gateway] {conn.Wire.Remote} {Name} 0x{id:x} greets the player with clip {clip} for"
            + $" {seconds:0.0} s");
    }

    // His teleport mid-barrage: the art plays at both ends and the actor is moved, and no action goes out — a second
    // clip per wave would queue behind the wave's own cast in the client, which does not cut an animation off, and the
    // character then replays old casts wherever he now stands. Sirus blinks the same way (SirusFight.Blink: "No action
    // goes out").
    async Task Blink(ClientState conn, (int X, int Y) to, double now)
    {
        var from = boss.Walk.Position(now);
        if (from == to) return;
        await Effect(conn, from, AtlasBosses.ShaperTeleportArt, 1.2);
        await Teleport(conn, to, now);
        await Effect(conn, to, AtlasBosses.ShaperTeleportArt, 1.2);
    }

    // Where the next ring comes from: a ring round the middle of the arena, stepped wave by wave so no two waves share a
    // spot, biased away from where the player stands so the rings open across the field rather than onto him. It only
    // ever answers with a walkable cell, and falls back to where he already is when the arena offers none.
    (int X, int Y) BlinkSpot(ClientState conn, (int X, int Y) centre, (int X, int Y) player, int wave)
    {
        double away = Math.Atan2(centre.Y - player.Y, centre.X - player.X);
        for (int tryStep = 0; tryStep < 8; tryStep++)
        {
            double angle = away + Math.Tau * ((wave * 3 + tryStep) % 8) / 8;
            int radius = 8 + 4 * ((wave + tryStep) % 3);
            int x = centre.X + (int)Math.Round(Math.Cos(angle) * radius);
            int y = centre.Y + (int)Math.Round(Math.Sin(angle) * radius);
            if (conn.Layout.WalkableFor(x, y, 0)) return (x, y);
        }
        return boss.Walk.Position(conn.Clock.Elapsed.TotalSeconds);
    }
}
