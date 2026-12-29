using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Fan The Flames I and II: "Trigger the Matching Fan the Flames skill when Hitting an Ignited enemy with Supported Skills", "a fiery
/// explosion in a cone behind the target"; the second one "Spreads that enemy's Ignite to all enemies Hit".
/// <para>The client's action (class 0x14384cae8, triggered_fan_the_flames.geal): the cone's point is the target's place, it heads away from
/// the player (0x141fbf0b0) and is 60 degrees wide in all. It starts after up to 0.1 s, by the square of the player's distance over 40 cells,
/// and a wave goes through it in 0.15 s, the same as a trap's; whom it reaches is hit, the target too (0x141fbf660 leaves out nobody).</para>
/// Inferred: an ignite is passed on as every spread one is (PassIgnite). Not seen in a real client yet.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>The settings of triggered_fan_the_flames.geal.</summary>
    public const double FanDegrees = 60, FanSeconds = 0.15, FanDelaySeconds = 0.1, FanDelayCells = 40;

    internal static readonly (string Support, string Effect)[]
        FanAttacks = [("SupportFanTheFlamesPlayer", "TriggeredFanTheFlamesPlayer"), ("SupportFanTheFlamesPlayerTwo", "TriggeredFanTheFlamesPlayerTwo")],
        FanSpells = [("SupportFanTheFlamesPlayer", "TriggeredFanTheFlamesSpellPlayer"), ("SupportFanTheFlamesPlayerTwo", "TriggeredFanTheFlamesSpellPlayerTwo")];

    private IEnumerable<byte[]> FanFlames(uint skillId, SkillModifiers m, (int X, int Y) at, double now)
    {
        string? attack = OfSupport(skillId, m, FanAttacks)?.Effect.Id, spell = OfSupport(skillId, m, FanSpells)?.Effect.Id;
        if (attack is null || spell is null || Ready(skillId, Matching(m, attack, spell), at, now) is not { } fan || !Take(fan, now)) return [];
        var player = Walk.Cell(now);
        (double X, double Y) way = at == player ? (1, 0) : (at.X - player.X, at.Y - player.Y);
        double radius = fan.Radius - AreaSlack, start = now + FanDelaySeconds * Math.Min(1, (way.X * way.X + way.Y * way.Y) / (FanDelayCells * FanDelayCells));
        bool spreads = fan.Gem.Effect.Sets?.Any(s => s.Flags.Contains("triggered_fan_the_flames_spread_ignite_to_hit_enemies")) == true;
        var struck = new List<int>();
        var ignites = new List<SpellDot>();
        Schedule(start, t =>
        {
            foreach (int i in MonstersInCone(at, way, radius, FanDegrees / 2, t))
            {
                // When the wave has come as far as the monster (TrapsPoe2.WaveShare the other way round).
                double share = radius > 0 ? Math.Min(1, Distance(MonsterCell(i, t), at) / radius) : 1;
                Schedule(t + FanSeconds * (1 - Math.Cbrt(1 - share)), when => MonstersInCone(at, way, radius, FanDegrees / 2, when).Contains(i) ? Strike(i, when) : []);
            }
            return fan.Use is { } use && use.Damage(0) is var (min, max)
                ? HitStanding(use, 0, min, max, at, (cell, size) => Distance(cell, at) is var far && far <= radius + size
                    && (far <= size || ((cell.X - at.X) * way.X + (cell.Y - at.Y) * way.Y) / (far * Math.Sqrt(way.X * way.X + way.Y * way.Y)) >= Math.Cos(FanDegrees / 2 * Math.PI / 180)), projectile: false, t)
                : [];
        });
        return ShowTriggered(skillId, fan.Gem, at);

        IEnumerable<byte[]> Strike(int i, double t)
        {
            var own = spreads ? _spellDots.Where(d => d.Monster == i && d.Key is ("ignite" or ChaosIgnite) && d.Until > t).ToList() : [];
            var sent = fan.Hit(i, at, t).ToList();
            if (!spreads) return sent;
            foreach (var d in ignites) if (MonsterAlive(i)) sent.AddRange(PassIgnite(d, i, t));
            foreach (var d in own)
                foreach (int k in struck) if (MonsterAlive(k)) sent.AddRange(PassIgnite(d, k, t));
            struck.Add(i);
            ignites.AddRange(own);
            return sent;
        }
    }
}
