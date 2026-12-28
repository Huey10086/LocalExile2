using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Blazing Vortex (InstanceSessionPoe2.TornadoShots.cs) at its first and last gem level.</summary>
public class BlazingVortexPoe2Tests
{
    const string Vortex = "BlazingVortexPlayer", Tornado = "TornadoShotPlayer";
    static uint Second => InstanceGemsPoe2.GemSkillId(1);

    static double Far((int X, int Y) a, (int X, int Y) b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Eight_vortices_stand_on_the_clients_spiral_and_the_next_use_takes_their_place(int level)
    {
        if (!Ready) return;
        var s = InFight([Vortex, Tornado], level, 1, Still(225, 300));
        Use(s, 1, 3, x: 25);
        Assert.Equal(8, 1 + Data(Vortex, level, 0, "number_of_additional_projectiles"));
        var first = s.Tornados;
        Assert.Equal(8, first.Count);
        Assert.All(first, t => Assert.Equal(3, t.HitsLeft));
        Assert.All(first, t => Assert.InRange(t.Until, 16, 18));     // 15 s
        // 40 * sqrt(k / 8) cells from the aim; each lands up to 200 ms late, so the order is not theirs.
        double[] expected = [0, 14.1, 20, 24.5, 28.3, 31.6, 34.6, 37.4];
        var aim = first.Select(t => t.Cell).MinBy(c => first.Max(t => Far(c, t.Cell)));
        double[] far = [.. first.Select(t => Far(aim, t.Cell)).Order()];
        for (int k = 0; k < 8; k++) Assert.InRange(far[k], expected[k] - 1, expected[k] + 1);

        Use(s, 10, 12, x: 0, y: 40);
        Assert.Equal(8, s.Tornados.Count);
        Assert.Empty(s.Tornados.Select(t => t.Until).Intersect(first.Select(t => t.Until)));
    }

    [Fact]
    public void A_tornado_shot_takes_no_vortex_away()
    {
        if (!Ready) return;
        var s = InFight([Vortex, Tornado], 1, 1, Still(225, 300));
        Use(s, 1, 3, x: 25);
        Use(s, 3, 5, x: 0, y: 60, skill: Second);
        Assert.Equal(9, s.Tornados.Count);
        Use(s, 5, 7, x: 0, y: -60, skill: Second);
        Assert.Equal(9, s.Tornados.Count);                           // the first Tornado Shot's went
    }

    // The client counts what adds projectiles among Tornado Shot's shots as well (0x141d78a10; its main set has no stat against it, and
    // 0x141d7c038 rolls the chance of one more for the type ProjectileNumber): the second lands 30 * sqrt(1 / 2) = 21 cells from the aim.
    // One tornado stays.
    [Theory]
    [InlineData("chance_to_fire_1_additional_projectile_%_with_rollover_with_bow_attacks", 0, false)]
    [InlineData("chance_to_fire_1_additional_projectile_%_with_rollover_with_bow_attacks", 100, true)]
    [InlineData("number_of_additional_projectiles", 1, true)]
    public void One_more_projectile_of_Tornado_Shot_comes_down_beside_the_aim(string stat, int value, bool beside)
    {
        if (!Ready) return;
        Poe2Monster[] ring = [.. Enumerable.Range(0, 12).Select(k => Still(240 + (int)Math.Round(21 * Math.Cos(k * Math.PI / 6)), 200 + (int)Math.Round(21 * Math.Sin(k * Math.PI / 6))))];
        var s = InFight([Tornado, Vortex], 1, 1, ring);
        s.BonusPlayerStats[stat] = value;
        var lost = Use(s, 1, 3, x: 40, monsters: ring.Length);
        Assert.Single(s.Tornados);
        Assert.Equal(beside, lost.Count > 0);
    }

    // The vortex at the aim burns the monster there: what it deals a second, and what the monster loses in three.
    static (double PerSecond, double Lost) Burn(int level, string? resisted)
    {
        Resisted = resisted;
        try
        {
            var s = InFight([Vortex, Tornado], level, 1, Still(225, 200));
            Use(s, 1, 3, x: 25);
            double rate = s.MonsterSpellDot(0), before = s.MonsterLife(0);
            Use(s, 3, 6, x: 0, y: 60, skill: Second);
            return (rate, before - s.MonsterLife(0));
        }
        finally { Resisted = null; }
    }

    [Theory]
    [InlineData(1, 259)]
    [InlineData(20, 12522)]
    public void A_vortex_deals_its_levels_fire_damage_over_time(int level, int perMinute)
    {
        if (!Ready) return;
        Assert.Equal(perMinute, Gem(Vortex).At(level)!.Combat!.Sets!.First(x => x.Set == 1).Dot["fire"]);
        var (rate, lost) = Burn(level, null);
        Assert.InRange(rate, perMinute / 60.0 * 0.99, perMinute / 60.0 * 1.01);
        Assert.InRange(lost, rate * 3 - rate * 0.1 - 1, rate * 3 + rate * 0.1 + 1);
    }

    [Fact]
    public void Fire_resistance_takes_its_part_of_a_vortexs_damage()
    {
        if (!Ready) return;
        Assert.InRange(Burn(20, "fire").Lost / Burn(20, "chaos").Lost, 0.38, 0.42);     // 60 % resisted
    }

    [Fact]
    public void The_vortex_shows_its_own_object_unless_the_switch_says_0()
    {
        Assert.Equal(Environment.GetEnvironmentVariable("Game_POE2_VORTEX_OBJECT") != "0", SkillObjectPoe2.VortexObject);
        Assert.Equal(new SkillObjectPoe2(SkillObjectPoe2.Tornado, 5, 6).Blob(), new SkillObjectPoe2(SkillObjectPoe2.FireTornado, 5, 6).Blob());
    }
}
