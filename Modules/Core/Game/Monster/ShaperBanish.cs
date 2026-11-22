using GameServer.Core;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using GameServer.Modding;
using static Game;
using static Program;

/// <summary>
/// The threshold banishment: the Shaper throws the player out of his arena into his memory of an old place
/// (<see cref="AtlasBosses.BanishAreas"/>, the Path of Endurance in his own starry environments) and a way back opens once
/// the memory's boss is beaten. The arena itself only waits — it keeps its shield up and plays no skill
/// (<see cref="ShaperFight"/>'s banish phase) — so this is the only thing that runs for the player while he is away, and
/// it runs off the connection, not the arena.
/// <para>It is held here rather than in the fight because the fight belongs to the arena's instance: the player's
/// connection outlives the area change, and the tick hook keeps firing for it wherever it is. The way back is opened by
/// <see cref="Killed"/> — the monster kill hook — as a portal at the beaten boss, like the original's: the player leaves
/// when he walks into it, not on a timer (the player's report of the original, live 2026-11-19). The timer only covers a
/// memory whose boss could not be placed.</para>
/// </summary>
static class ShaperBanish
{
    sealed class Trip
    {
        public ushort Arena, Vault;
        public byte Level;
        // The memory's boss, from WorldAreas, and the monster the server placed for it.
        public string Boss = "";
        public uint Placed;
        public double BackAt;
        // The boss is placed once, and the way back is taken once.
        public bool Placing, Back;
        // The portal the beaten memory leaves behind: where it stands, the object drawing it, and whether it is up. The
        // player walks into it to leave, as in the original, rather than being pulled out the moment the boss dies.
        public (int X, int Y) DoorAt;
        public uint Door;
        public bool DoorOpen;
    }

    static readonly Dictionary<string, Trip> trips = [];

    /// <summary>Throws the player into one of the memories and remembers where to bring him back to. False when no area
    /// of the pool is known: the caller then keeps the barrage instead, which is worse than the mechanic but never
    /// strands anybody in an area with no way out of it.</summary>
    internal static async Task<bool> Send(ClientState conn, double now, byte level)
    {
        var pool = AtlasBosses.BanishAreas
            .Where(a => AreaTransitionCatalog.HashOf(a) is not null && BossOf(a) is not null)
            .ToArray();
        // An area the Gateway cannot resolve, or one whose own table names no boss, would leave the player with nothing
        // to beat, so only areas with both a hash and a memory's boss can end the banishment.
        if (pool.Length == 0) return false;
        string area = pool[Random.Shared.Next(pool.Length)];
        ushort vault = AreaTransitionCatalog.HashOf(area)!.Value;
        var trip = new Trip
        {
            Arena = conn.Layout.Hash,
            Vault = vault,
            Level = level,
            Boss = BossOf(area) ?? "",
            BackAt = now + AtlasBosses.BanishTimeoutSeconds,
        };
        lock (trips) trips[CharacterName(conn)] = trip;
        var (remote, stream, ciphers) = conn.Wire;
        await ChangeArea(remote, stream, ciphers, conn, new PendingTransfer(vault, 0, false, AtSpawn: true),
            "the Shaper's banishment");
        Console.WriteLine($"[gateway] {remote} [Shaper] banished {CharacterName(conn)} to {area}"
            + $"{(trip.Boss.Length > 0 ? $" (the memory of {trip.Boss})" : "")}");
        return true;
    }

    /// <summary>True once, on the step after the player is dragged back: the fight then drops the shield and starts the
    /// barrage.</summary>
    internal static bool Returned(ClientState conn)
    {
        string who = CharacterName(conn);
        lock (trips)
        {
            if (!trips.TryGetValue(who, out var trip) || !trip.Back || conn.Layout.Hash != trip.Arena) return false;
            trips.Remove(who);
            return true;
        }
    }

    /// <summary>The memory's boss was beaten: the way back opens as a portal where it fell. Anything else the player kills
    /// in there is ignored, so the four corners of the area cannot be used to leave early.</summary>
    internal static async Task Killed(MonsterKill kill)
    {
        var conn = kill.Conn;
        if (conn.Closed || !conn.PlayerSent) return;
        string who = CharacterName(conn);
        Trip? trip;
        lock (trips) trips.TryGetValue(who, out trip);
        if (trip is null || trip.Back || trip.DoorOpen || trip.Boss.Length == 0) return;
        if (conn.Layout.Hash != trip.Vault) return;
        if (!string.Equals(kill.Monster.VarietyId, trip.Boss, StringComparison.OrdinalIgnoreCase)) return;
        await Open(conn, trip, (kill.Monster.X, kill.Monster.Y));
    }

    /// <summary>Opens the portal back at the boss's corpse: <c>shaper_portal/rig.ao</c>, whose default clip is the looping
    /// <c>townportal</c>, so the effect is a door that is already open and needs no animation packet of its own. The
    /// player is not moved; <see cref="Tick"/> takes him out once he walks into it.</summary>
    static async Task Open(ClientState conn, Trip trip, (int X, int Y) at)
    {
        trip.DoorOpen = true;
        trip.DoorAt = conn.Layout.WalkableFor(at.X, at.Y, 0) ? at : Around(conn, at, 2);
        lock (conn.Monsters) trip.Door = conn.TakeObjectId();
        var door = new EffectObject(trip.DoorAt.X, trip.DoorAt.Y, AtlasBosses.ShaperPortalArt)
        {
            Flags0 = EffectObject.FixedRotation,
        };
        var (remote, stream, ciphers) = conn.Wire;
        await Program.Send(remote, stream, ciphers,
            InstanceEntities.CreateObject(trip.Door, InstanceEntities.ObjectTypeHash(EffectObject.TypePath), door.Blob()),
            null);
        await Program.Send(remote, stream, ciphers, InstanceProtocol.EnterWakeZone(trip.Door), null);
        Console.WriteLine($"[gateway] {remote} [Shaper] the way back to the arena opens at ({trip.DoorAt.X}, {trip.DoorAt.Y})"
            + $" for {CharacterName(conn)}");
    }

    /// <summary>Places the memory's boss, then holds the player until he walks through the way back.</summary>
    internal static async Task Tick(ClientState conn)
    {
        if (conn.Closed || !conn.PlayerSent || conn.LeavingArea) return;
        string who = CharacterName(conn);
        Trip? trip;
        lock (trips) trips.TryGetValue(who, out trip);
        if (trip is null || conn.Layout.Hash != trip.Vault || trip.Back) return;
        if (!trip.Placing)
        {
            trip.Placing = true;
            await Place(conn, trip);
        }
        if (trip.DoorOpen)
        {
            var here = conn.Walk.Position(conn.Clock.Elapsed.TotalSeconds);
            int dx = here.X - trip.DoorAt.X, dy = here.Y - trip.DoorAt.Y;
            if (dx * dx + dy * dy <= (int)(AtlasBosses.ReturnPortalRadius * AtlasBosses.ReturnPortalRadius))
            {
                await Back(conn, trip);
                return;
            }
        }
        if (conn.Clock.Elapsed.TotalSeconds < trip.BackAt) return;
        await Back(conn, trip);
    }

    static async Task Back(ClientState conn, Trip trip)
    {
        trip.Back = true;
        var (remote, stream, ciphers) = conn.Wire;
        await ChangeArea(remote, stream, ciphers, conn, new PendingTransfer(trip.Arena, 0, false, AtSpawn: true),
            "the Shaper drags him back to the fight");
        Console.WriteLine($"[gateway] {remote} [Shaper] {CharacterName(conn)} takes the way back to the arena"
            + $"{(trip.DoorOpen ? " through the portal" : " (the timer)")}");
    }

    // The memory's own boss, the monster WorldAreas names for the area, a dozen cells off the player's spawn.
    static async Task Place(ClientState conn, Trip trip)
    {
        if (trip.Boss.Length == 0 || Monsters.Find(trip.Boss) is not { Supported: true } variety)
        {
            Console.WriteLine($"[gateway] {conn.Wire.Remote} [Shaper] the memory has no boss to place ({trip.Boss})");
            return;
        }
        double now = conn.Clock.Elapsed.TotalSeconds;
        var at = conn.Walk.Position(now);
        var spot = Around(conn, at, 12);
        var (remote, stream, ciphers) = conn.Wire;
        trip.Placed = await SpawnMonster(remote, stream, ciphers, conn, variety, trip.Level, MonsterRarity.Unique,
            spot.X, spot.Y);
        Console.WriteLine($"[gateway] {remote} [Shaper] the memory of {variety.Name} wakes at ({spot.X}, {spot.Y})"
            + $" as 0x{trip.Placed:x}");
    }

    // A walkable cell roughly that far from the player, so the boss is met rather than landed on.
    static (int X, int Y) Around(ClientState conn, (int X, int Y) from, int cells)
    {
        for (int radius = cells; radius <= cells + 6; radius += 2)
            for (int step = 0; step < 8; step++)
            {
                double angle = Math.Tau * step / 8;
                int x = from.X + (int)Math.Round(Math.Cos(angle) * radius);
                int y = from.Y + (int)Math.Round(Math.Sin(angle) * radius);
                if (conn.Layout.WalkableFor(x, y, 0)) return (x, y);
            }
        return conn.Layout.Near((from.X, from.Y));
    }

    // The memory's boss as WorldAreas names it: Bosses_MonsterVarietiesKeys indexes MonsterVarieties.
    static string? BossOf(string areaId)
    {
        if (!ClientTables.Has("WorldAreas") || !ClientTables.Has("MonsterVarieties")) return null;
        List<string> varieties = [];
        foreach (var v in ClientTables.Table("MonsterVarieties")) varieties.Add(v.Text("Id") ?? "");
        foreach (var area in ClientTables.Table("WorldAreas"))
        {
            if (!string.Equals(area.Text("Id"), areaId, StringComparison.OrdinalIgnoreCase)) continue;
            foreach (int row in area.Ints("Bosses_MonsterVarietiesKeys"))
                if (row >= 0 && row < varieties.Count && varieties[row].Length > 0) return varieties[row];
        }
        return null;
    }
}