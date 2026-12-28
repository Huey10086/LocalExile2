using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Withered on the player: "5% increased Damage Over Time Taken" (KeywordPopups), of every type; a hit is not raised.</summary>
public class PlayerWitheredPoe2Tests
{
    static readonly Dictionary<string, int> Hardy = new() { ["base_maximum_life"] = 20_000, ["no_life_regeneration"] = 1 };

    static (InstanceSessionPoe2 Session, double At) World(PlayerStatBenchPoe2.Foe? foe = null) =>
        PlayerStatBenchPoe2.Enter(PlayerStatBenchPoe2.Plain with { Stats = Hardy, Foe = foe });

    [Theory]
    [InlineData("ignite")]
    [InlineData("bleeding")]
    [InlineData("poison")]
    [InlineData("test_chaos")]
    [InlineData("test_cold")]
    public void It_raises_damage_over_time_of_every_type(string kind)
    {
        if (!PresetWorldPoe2.Ready) return;
        double Taken(int withered) { var (s, t) = World(); return PlayerStatBenchPoe2.OverTime(s, t, kind, withered); }
        Assert.Equal([1000, 1250, 1500], new[] { 0, 5, 12 }.Select(Taken));
    }

    [Fact]
    public void It_is_one_sum_with_a_shock()
    {
        if (!PresetWorldPoe2.Ready) return;
        var (s, t) = World();
        WornStats.Set(s, "_playerShock", 0.2);
        WornStats.Set(s, "_playerShockUntil", t + 60);
        Assert.Equal(1450, PlayerStatBenchPoe2.OverTime(s, t, "ignite", 5));
    }

    [Fact]
    public void It_raises_a_grounds_damage()
    {
        if (!PresetWorldPoe2.Ready) return;
        double Taken(int withered)
        {
            var (s, t) = World();
            for (int k = 0; k < withered; k++) s.WitherPlayer(60, t).ToList();
            s.LayGround(new GroundSpecPoe2("CausticCloud", 0, (200, 200), 10, 30, Hostile: true, PerSecond: 200), t);
            t = PlayerStatBenchPoe2.Play(s, t, t + 1);
            int was = s.PlayerLife;
            PlayerStatBenchPoe2.Play(s, t, t + 10);
            return was - s.PlayerLife;
        }
        double plain = Taken(0);
        Assert.InRange(plain, 1900, 2100);
        Assert.InRange(Taken(10) / plain, 1.49, 1.51);
    }

    [Fact]
    public void It_does_not_raise_a_chaos_hit()
    {
        if (!PresetWorldPoe2.Ready) return;
        double Hit(int withered)
        {
            var (s, t) = World(new PlayerStatBenchPoe2.Foe(1000, Poe2DamageType.Chaos));
            for (int k = 0; k < withered; k++) s.WitherPlayer(60, t).ToList();
            int was = s.PlayerLife;
            for (double end = t + 60; t < end && s.PlayerLife == was;) t = PlayerStatBenchPoe2.Play(s, t, t + 1 / 30.0);
            return was - s.PlayerLife;
        }
        Assert.True(Hit(0) > 0);
        Assert.Equal(Hit(0), Hit(10));
    }
}
