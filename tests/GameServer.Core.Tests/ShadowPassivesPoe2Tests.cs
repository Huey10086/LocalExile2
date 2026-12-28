using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;

namespace GameServer.Core.Tests;

/// <summary>The passives of Darkness and the Shades (InstanceSessionPoe2.AssassinSkills.cs, .Stealth.cs, .Darkness.cs), each in play with the node and without it.</summary>
public class ShadowPassivesPoe2Tests
{
    static bool Ready => PresetWorldPoe2.Ready && Protocol.Poe2Build.Is100;

    const string Shadowcloak = "darkness_remnants_you_create_grant_X_darkguard_stacks";

    static (InstanceSessionPoe2 Session, double At) Enter(int[] nodes, string? gem = null, params (string Stat, int Value)[] stats)
    {
        var scene = new Bench.Scene("made", new Dictionary<string, int>(stats.ToDictionary(s => s.Stat, s => s.Value)) { ["critical_strike_chance_+%"] = -1000 }) { Weapon = Bench.BaseOf(5) };
        var (s, t) = Bench.Enter(scene, null, gem, [.. nodes.Select(n => (ushort)n)]);
        return (s, Bench.Play(s, t, t + 0.1));
    }

    static List<byte[]> Call(InstanceSessionPoe2 s, string method, params object?[] with) => [.. (IEnumerable<byte[]>)WornStats.Call(s, method, with)!];

    static void Struck(InstanceSessionPoe2 s, int damage, double t) =>
        Call(s, "DamagePlayer", new Poe2Monsters.Attack(damage, damage, 1000, 7, 21391, 26777), t, 0, false);

    // What one hit of the weapon's attack takes from the monster, from Stealth or not, with the Darkness gained before.
    static (int Lost, int Left) Ambush(bool hidden, int darkness, params int[] nodes)
    {
        var (s, t) = Enter(nodes, null, ("attack_minimum_added_physical_damage", 100_000), ("attack_maximum_added_physical_damage", 100_000), ("maximum_darkness", 0), ("base_darkness_regeneration_per_minute", 1));
        s.GainDarkness(darkness, t).Count();
        if (hidden) s.EnterStealth(t).Count();
        int life = s.MonsterLife(0);
        s.Handle(PresetWorldPoe2.UseOn(Poe2StartingSkills.WeaponAttackId, s.MonsterId(0), 205, 200), t);
        for (double end = t + 3; t < end && s.MonsterLife(0) == life;) t = Bench.Play(s, t, t + 0.05);
        return (life - s.MonsterLife(0), s.CurrentDarkness);
    }

    [Fact]
    public void An_ambushing_attack_spends_all_Darkness_for_two_percent_more_damage_each()
    {
        if (!Ready) return;
        var (plain, _) = Ambush(true, 0);
        Assert.True(plain > 50_000);
        Assert.Equal((1.6, 0), (Math.Round(Ambush(true, 30).Lost / (double)plain, 2), Ambush(true, 30).Left));
        Assert.Equal(1.2, Ambush(true, 10).Lost / (double)plain, 0.001);
        var (seen, kept) = Ambush(false, 30);
        Assert.Equal(30, kept);
        Assert.Equal(Ambush(false, 0).Lost, seen);
    }

    // "Skills count as having expended 8% increased amount of Darkness": 30 count as 32.
    [Fact]
    public void Darkness_Effect_counts_eight_percent_more()
    {
        if (!Ready) return;
        double plain = Ambush(true, 0, 10414).Lost;
        Assert.Equal(1.64, Ambush(true, 30, 10414).Lost / plain, 0.001);
        Assert.Equal(1.60, Ambush(true, 30).Lost / (double)Ambush(true, 0).Lost, 0.001);
    }

    [Fact]
    public void Malice_raises_the_maximum_Darkness_by_five()
    {
        if (!Ready) return;
        int Most(params int[] nodes) => Enter(nodes, null, ("base_darkness_regeneration_per_minute", 1)).Session.MaximumDarkness;
        Assert.Equal(30, Most());
        Assert.Equal(35, Most(8478));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(90)]
    public void Shade_Life_gives_the_Shades_a_fifth_more(int level)
    {
        if (!Ready) return;
        int Life(params int[] nodes)
        {
            var s = PresetWorldPoe2.WithTree(CharacterClass.Shadow, [11312, .. nodes, Poe2Passives.EncodeAscendancy(1)], level);
            s.Tick(0.1);
            Call(s, "IntoTheShadows", 1.0);
            return Assert.Single(s.Shades(1)).Life;
        }
        int plain = Life();
        Assert.True(plain > 0);
        Assert.Equal(plain * 1.2, Life(60377), 0.51);
    }

    [Fact]
    public void Dark_Fortune_regenerates_three_Darkness_a_second()
    {
        if (!Ready) return;
        int After(params int[] nodes)
        {
            var (s, t) = Enter(nodes, null, ("maximum_darkness", 0), (Shadowcloak, 1));
            Bench.Play(s, t, t + 4.02);
            return s.CurrentDarkness;
        }
        Assert.Equal(0, After());
        Assert.InRange(After(63282), 12, 13);      // the tenth of a second before it too
    }

    [Theory]
    [InlineData(0, 5)]
    [InlineData(50, 8)]     // 7.5, to the nearest whole one
    public void Dark_Fortunes_remnants_give_Shadowcloak(int effect, int stacks)
    {
        if (!Ready) return;
        (int Stacks, bool Buff) After(params int[] nodes)
        {
            var (s, t) = Enter(nodes, null, ("remnant_effect_+%", effect), ("base_darkness_regeneration_per_minute", 1));
            s.LeaveDarknessRemnant((200, 200), 8, 0, t);
            t = Bench.Play(s, t, t + 0.5);
            return (s.Shadowcloak, s.HasBuff(InstanceSessionPoe2.DefaultPlayerId, "darkguard", t));
        }
        Assert.Equal((0, false), After());
        Assert.Equal((stacks, true), After(63282));
    }

    [Fact]
    public void Shadowcloak_takes_a_point_of_each_physical_hit_and_is_used_up()
    {
        if (!Ready) return;
        int Taken(InstanceSessionPoe2 s, int damage, double t) { int life = s.PlayerLife; Struck(s, damage, t); return life - s.PlayerLife; }
        var (s, t) = Enter([], null, ("base_maximum_life", 20_000), ("base_physical_damage_reduction_rating", -1_000_000));
        Assert.Equal(100, Taken(s, 100, t));
        Call(s, "SetShadowcloak", 12, t);
        Assert.Equal((0, 5), (Taken(s, 7, t), s.Shadowcloak));
        Assert.Equal((95, 0), (Taken(s, 100, t), s.Shadowcloak));
        Assert.Equal(100, Taken(s, 100, t));
        Assert.False(s.HasBuff(InstanceSessionPoe2.DefaultPlayerId, "darkguard", t));
    }

    // Scapegoat makes the Shade at a hit, three seconds apart; the Shade takes a fifth of the next hits, as far as its life goes.
    [Theory]
    [Trait("Confirms", "ScapegoatPlayer")]
    [InlineData(1)]
    [InlineData(90)]
    public void Perfect_Crime_leaves_a_Shade_that_takes_a_fifth_of_the_hits(int level)
    {
        if (!Ready) return;
        InstanceSessionPoe2 World(params int[] nodes)
        {
            var s = PresetWorldPoe2.WithTree(CharacterClass.Shadow, [.. nodes, Poe2Passives.EncodeAscendancy(1)], level, monsters: [SkillsWestWorldPoe2.Still(210, 200)]);
            s.CombatRules = true;
            s.BonusPlayerStats["base_physical_damage_reduction_rating"] = -1_000_000;
            s.Tick(0.1);
            return s;
        }
        (int Player, int Shade) Hit(InstanceSessionPoe2 s, int damage, double t)
        {
            int pool = s.PlayerLife + s.PlayerEnergyShield, shade = s.Shades(t) is [var first, ..] ? first.Life : 0;
            Struck(s, damage, t);
            return (pool - s.PlayerLife - s.PlayerEnergyShield, shade - (s.Shades(t) is [var after, ..] ? after.Life : 0));
        }
        var without = World();
        Assert.Equal((10, 0), Hit(without, 10, 1));
        Assert.Equal((10, 0), Hit(without, 10, 1.5));
        Assert.Empty(without.Shades(1.5));

        var s = World(1226);
        Struck(s, 10, 1);
        var made = Assert.Single(s.Shades(1));
        int gem = ((ValueTuple<Poe2Gems.Gem, int, byte>)WornStats.Call(s, "GemOf", (uint)WornStats.Call(s, "SocketedSkill", "ScapegoatPlayer")!)!).Item2;
        Assert.Equal(PresetWorldPoe2.Gems.Triggered("CreateShadeScapegoatPlayer")!.At(gem)!.Combat!.Sets![0].Stats["skill_shade_base_maximum_life"], made.Life);
        Assert.Equal((8, 2), Hit(s, 10, 1.5));
        Hit(s, 10, 3.9);
        Assert.Single(s.Shades(3.9));
        Hit(s, 10, 4.1);
        Assert.Equal(2, s.Shades(4.1).Count);
    }
}
