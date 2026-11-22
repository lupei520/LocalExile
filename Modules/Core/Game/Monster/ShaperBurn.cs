using System.Net.Sockets;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static Game;
using static Program;

/// <summary>
/// The Celestial Beam's damage: a degeneration of fire, cold and lightning over the seconds of one tick, each type
/// resisted by its own resistance, with no hit — no critical strike, no armour, no evasion, one number at a time
/// (Agents/docs/protocol/20-damage.md: a DoT is one damage type and has no hit).
/// <para>The fight used to make this a hit every half second (a <c>MonsterAttack</c> carrying the degen's packet), which
/// rolled critical strikes and fed the physical share through armour. The framework already has the right arithmetic for
/// a ground degeneration in <c>Modules/Core/Game/Monster/Sirus.Damage.cs</c>, so this copies it: the same per-type
/// resistance, the same fractional carry, the same life and energy-shield packets.</para>
/// </summary>
static partial class ShaperBurn
{
    internal static async Task Apply(ClientState conn, DamagePacket perSecond, double seconds, double now, double[] carry)
    {
        if (conn.Immune || conn.PlayerLife == 0 || InGracePeriod(conn)) return;
        var (remote, stream, ciphers) = conn.Wire;
        bool died = false, shieldChanged = false;
        await SendWorldRecord(remote, stream, ciphers, conn, PlayerId, [], null, atGate: () =>
        {
            lock (conn.Monsters)
            {
                if (!CurrentGameWork || conn.Closed || conn.LeavingArea || conn.Paused) return null;
                if (conn.Immune || conn.PlayerLife == 0 || InGracePeriod(conn)) return null;
                var stats = CharacterPlayerStats(conn);
                int Get(string name) => Stats.Key(name) is uint key ? stats.GetValueOrDefault(key) : 0;
                var immune = PlayerImmunities(conn);
                double shieldBefore = conn.EnergyShield.Current;
                uint lifeBefore = conn.PlayerLife;
                int lifeDamage = 0;
                foreach (var type in DamageTypes.ConversionOrder)
                {
                    int slot = (int)type;
                    double resistance = type == DamageType.Physical
                        ? PlayerDamageReduction(conn, stats).Physical
                        : Math.Min(Resistance(conn, type), MaxResistance(conn, type));
                    double factor = conn.ElementalAilments.DamageTakenFactor(now,
                        Get("base_damage_taken_+%") + Get(type.ToString().ToLowerInvariant() + "_damage_taken_+%"));
                    double earned = (immune.Contains(type)
                            ? 0
                            : perSecond[type].Min * Math.Max(0, 1 - resistance / 100d) * seconds * factor)
                        + carry[slot];
                    int damage = (int)Math.Min(int.MaxValue, Math.Floor(earned));
                    carry[slot] = earned - damage;
                    if (damage <= 0) continue;
                    lifeDamage += type == DamageType.Chaos
                        ? conn.EnergyShield.Damage(damage, false, now)
                        : IncomingResourceDefences.DamageOverTime(conn.EnergyShield, damage,
                            Get(IncomingResourceDefences.BypassStat), now, ref conn.NonChaosDotBypassCarry);
                }
                conn.PlayerLife = (uint)Math.Max(0, (long)conn.PlayerLife - lifeDamage);
                shieldChanged = conn.EnergyShield.Current != shieldBefore;
                if (died = lifeBefore > 0 && conn.PlayerLife == 0)
                {
                    conn.InvalidateIncomingHits();
                    RecordHardcoreDeath(conn);
                }
                Console.WriteLine($"[gateway] {remote} [Shaper] the beam burns for {lifeDamage} over {seconds:0.0} s " +
                    $"(shield {shieldBefore:0}/{conn.EnergyShield.Current:0}), life {conn.PlayerLife}/{conn.PlayerMaxLife}");
                return lifeBefore == conn.PlayerLife
                    ? null
                    : InstanceProtocol.LifeUpdate(PlayerId, conn.PlayerLife, conn.PlayerReservedLife);
            }
        });
        if (shieldChanged) await SendPlayerEnergyShield(remote, stream, ciphers, conn);
        if (died) await PlayerDied(remote, stream, ciphers, conn, "[Shaper] celestial beam");
    }
}
