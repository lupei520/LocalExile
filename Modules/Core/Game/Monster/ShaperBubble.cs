using GameServer.Core.World;
using static Game;

/// <summary>
/// The bubble over the middle of the arena: while his barrage sprays the floor, one spot in the centre stays safe and
/// whoever stands in it takes nothing. The original keeps that dome up for the whole barrage, and its art is the
/// fight's own immune shield, so the safe spot reads as the same thing the Shaper hides behind (the player's own
/// description of the fight, live 2026-11-19).
/// <para>It is held here rather than in <see cref="ShaperFight"/> because the check has to happen in the damage funnel,
/// which only knows the connection: every monster hit passes <c>GameEvents.AdjustIncomingDamage</c>, and a hit that
/// reaches a player the bubble covers is turned into nothing there. The fight opens and closes the bubble; this file
/// only answers "is this player under it right now".</para>
/// </summary>
static class ShaperBubble
{
    // One bubble at a time: one arena, one fight.
    static (int X, int Y) centre;
    static ushort arena;
    static double until = double.NegativeInfinity;

    /// <summary>Raises the bubble over <paramref name="at"/> in the area the fight is in.</summary>
    internal static void Open(Player player, (int X, int Y) at, double now, double seconds)
    {
        centre = at;
        arena = player.Layout.Hash;
        until = now + seconds;
    }

    internal static void Close() => until = double.NegativeInfinity;

    /// <summary>The damage funnel: what a hit would take from a player under the bubble is nothing.</summary>
    internal static int Absorb(Player player, int damage)
    {
        if (damage <= 0 || player.Closed || player.LeavingArea || player.PlayerLife == 0) return damage;
        double now = player.Clock.Elapsed.TotalSeconds;
        if (now >= until || player.Layout.Hash != arena) return damage;
        var here = player.Walk.Position(now);
        double dx = here.X - centre.X, dy = here.Y - centre.Y;
        return dx * dx + dy * dy <= AtlasBosses.SafeBubbleRadius * AtlasBosses.SafeBubbleRadius ? 0 : damage;
    }
}