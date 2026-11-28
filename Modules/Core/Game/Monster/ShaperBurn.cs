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
    internal static async Task Apply(Player player, DamagePacket perSecond, double seconds, double now, double[] carry)
    {
        if (player.Immune || player.PlayerLife == 0 || InGracePeriod(player)) return;
                bool died = false, shieldChanged = false;
        await SendWorldRecord(player, player.Id, [], null, atGate: () =>
        {
            lock (player.Area.Monsters)
            {
                if (!CurrentGameWork || player.Closed || player.LeavingArea || player.Paused) return null;
                if (player.Immune || player.PlayerLife == 0 || InGracePeriod(player)) return null;
                var stats = CharacterPlayerStats(player);
                int Get(string name) => Stats.Key(name) is uint key ? stats.GetValueOrDefault(key) : 0;
                var immune = PlayerImmunities(player);
                double shieldBefore = player.EnergyShield.Current;
                uint lifeBefore = player.PlayerLife;
                int lifeDamage = 0;
                foreach (var type in DamageTypes.ConversionOrder)
                {
                    int slot = (int)type;
                    double resistance = type == DamageType.Physical
                        ? PlayerDamageReduction(player, stats).Physical
                        : Math.Min(Resistance(player, type), MaxResistance(player, type));
                    double factor = player.ElementalAilments.DamageTakenFactor(now,
                        Get("base_damage_taken_+%") + Get(type.ToString().ToLowerInvariant() + "_damage_taken_+%"));
                    double earned = (immune.Contains(type)
                            ? 0
                            : perSecond[type].Min * Math.Max(0, 1 - resistance / 100d) * seconds * factor)
                        + carry[slot];
                    int damage = (int)Math.Min(int.MaxValue, Math.Floor(earned));
                    carry[slot] = earned - damage;
                    if (damage <= 0) continue;
                    lifeDamage += type == DamageType.Chaos
                        ? player.EnergyShield.Damage(damage, false, now)
                        : IncomingResourceDefences.DamageOverTime(player.EnergyShield, damage,
                            Get("base_non_chaos_damage_bypass_energy_shield_%"), now, ref player.NonChaosDotBypassCarry);
                }
                player.PlayerLife = (uint)Math.Max(0, (long)player.PlayerLife - lifeDamage);
                shieldChanged = player.EnergyShield.Current != shieldBefore;
                if (died = lifeBefore > 0 && player.PlayerLife == 0)
                {
                    player.InvalidateIncomingHits();
                    RecordHardcoreDeath(player);
                }
                Console.WriteLine($"[gateway] {player.Connection.Remote} [Shaper] the beam burns for {lifeDamage} over {seconds:0.0} s " +
                    $"(shield {shieldBefore:0}/{player.EnergyShield.Current:0}), life {player.PlayerLife}/{player.PlayerMaxLife}");
                return lifeBefore == player.PlayerLife
                    ? null
                    : InstanceProtocol.LifeUpdate(player.Id, player.PlayerLife, player.PlayerReservedLife);
            }
        });
        if (shieldChanged) await SendPlayerEnergyShield(player);
        if (died) await PlayerDied(player, "[Shaper] celestial beam");
    }
}
