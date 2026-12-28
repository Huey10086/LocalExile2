using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;

namespace GameServer.Core.Tests;

/// <summary>Killstreak (the Assassin's Soul Collector, 29307), Reaper's Touch (12799) and Haunted.</summary>
public class KillstreakPoe2Tests
{
    static bool Ready => PresetWorldPoe2.Ready && Protocol.Poe2Build.Is100;
    const int SoulCollector = 29307, ReapersTouch = 12799;

    static (InstanceSessionPoe2 Session, double At) Enter(int[] nodes, IReadOnlyList<Bench.Target> targets, params (string Stat, int Value)[] stats)
    {
        var (s, t) = Bench.Enter(new Bench.Scene("made", stats.ToDictionary(x => x.Stat, x => x.Value), Targets: targets), null, null, [.. nodes.Select(n => (ushort)n)]);
        return (s, Bench.Play(s, t, t + 0.1));
    }

    static List<byte[]> Call(InstanceSessionPoe2 s, string method, params object?[] with) => [.. (IEnumerable<byte[]>)WornStats.Call(s, method, with)!];
    static void Kill(InstanceSessionPoe2 s, int i, double t) => Call(s, "DamageMonster", i, 1000, t, 0, true, true, false, false);
    static int Stat(InstanceSessionPoe2 s, string id, double t) => s.CombatStats(t).GetValueOrDefault(id);

    // The Killstreak so far, one short of a milestone, and a kill.
    static (InstanceSessionPoe2 Session, double At) At(int milestone, IReadOnlyList<Bench.Target>? others = null, params (string, int)[] stats)
    {
        var (s, t) = Enter([SoulCollector], [new(260, 200, 1000), .. others ?? []], stats);
        WornStats.Set(s, "_killstreak", milestone - 1);
        Kill(s, 0, t);
        Assert.Equal(milestone, s.Killstreak);
        return (s, t);
    }

    [Theory]
    [InlineData(MonsterRarity.Normal)]
    [InlineData(MonsterRarity.Magic)]
    [InlineData(MonsterRarity.Rare)]
    [InlineData(MonsterRarity.Unique)]
    public void Soul_Collector_counts_the_power_of_what_is_slain(MonsterRarity rarity)
    {
        if (!Ready) return;
        int After(params int[] nodes)
        {
            var (s, t) = Enter(nodes, [new(260, 200, 1000, rarity)]);
            Kill(s, 0, t);
            return s.Killstreak;
        }
        Assert.Equal(0, After());
        Assert.Equal((int)Poe2FlaskRules.MonsterPower(rarity), After(SoulCollector));
    }

    [Fact]
    public void Eight_seconds_without_a_kill_fall_back_to_the_milestone()
    {
        if (!Ready) return;
        var (s, t) = Enter([SoulCollector], [new(260, 200, 1000), new(270, 200, 1000)]);
        Kill(s, 0, t);
        Bench.Play(s, t, t + 7.8);
        Assert.Equal(1, s.Killstreak);
        Bench.Play(s, t + 7.8, t + 8.2);
        Assert.Equal(0, s.Killstreak);
        WornStats.Set(s, "_killstreak", 30);
        Kill(s, 1, t += 8.3);
        Assert.Equal(31, s.Killstreak);
        Bench.Play(s, t, t + 8.2);
        Assert.Equal(25, s.Killstreak);
    }

    [Fact]
    public void Twenty_five_give_more_evasion_and_energy_shield()
    {
        if (!Ready) return;
        (double Evasion, double Shield) Of(int count)
        {
            var (s, t) = At(count, null, ("base_evasion_rating", 10_000), ("base_maximum_energy_shield", 1000));
            return (s.PlayerEvasion(t), (int)typeof(InstanceSessionPoe2).GetField("_maximumEnergyShield", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(s)!);
        }
        var (before, after) = (Of(24), Of(25));
        Assert.Equal(1.15, after.Evasion / before.Evasion, 0.001);
        Assert.Equal(1.15, after.Shield / before.Shield, 0.001);
    }

    [Fact]
    public void Each_milestone_gives_its_own()
    {
        if (!Ready) return;
        var (s59, t59) = At(59);
        Assert.Equal(0, s59.ReapersTouch(t59));
        var (s60, t60) = At(60);
        Assert.Equal(20, s60.ReapersTouch(t60));
        Assert.Equal(0, s60.ReapersTouch(t60 + 10.1));

        // 100: life on an Opening Blow, not on a later one.
        int Gains(int count, int before)
        {
            var (s, t) = At(count, [new(210, 200, 1000)], ("base_maximum_life", 1000));
            s.SetPools(life: 500);
            Call(s, "KillingNodes", 1, before, t);
            return s.PlayerLife - 500;
        }
        Assert.Equal(0, Gains(99, 1000));
        Assert.Equal(5, Gains(100, 650));
        Assert.Equal(0, Gains(100, 640));

        // 150: Haunted in the presence.
        bool[] Haunts(int count)
        {
            var (s, t) = At(count, [new(210, 200), new(200, 300)]);
            t = Bench.Play(s, t, t + 0.2);
            return [s.MonsterHaunted(1, t), s.MonsterHaunted(2, t)];
        }
        Assert.Equal([false, false], Haunts(149));
        Assert.Equal([true, false], Haunts(150));

        int Differs(string stat, int milestone) { var (a, x) = At(milestone - 1); var (b, y) = At(milestone); return Stat(b, stat, y) - Stat(a, stat, x); }
        Assert.Equal(8, Differs("skill_speed_+%", 250));
        Assert.Equal(100, Differs("chance_to_intimidate_enemies_in_presence_on_killing_blow_%", 400));
        Assert.Equal(50, Differs("base_opening_strike_threshold_+%", 800));
        // 35 % that may be missing become 53.
        Assert.Equal(0, Gains(799, 480));
        Assert.Equal(5, Gains(800, 480));
        Assert.Equal(0, Gains(800, 460));
    }

    [Fact]
    public void Six_hundred_make_criticals_inevitable()
    {
        if (!Ready) return;
        const string Stat600 = "critical_strike_chance_+%";
        var (none, at) = At(599);
        Assert.Equal(0, Stat(none, Stat600, at + 5));
        var (s, t) = At(600);
        Assert.Equal(0, Stat(s, Stat600, t + 0.9));
        Assert.Equal(5, Stat(s, Stat600, t + 1.2));      // the sum of the stats is kept for a quarter of a second
        Assert.Equal(35, Stat(s, Stat600, t + 7.5));
        Assert.Equal(40, Stat(s, Stat600, t + 30));
        WornStats.Set(s, "_criticalAt", t + 30);
        Assert.Equal(0, Stat(s, Stat600, t + 30.6));
        Assert.Equal(10, Stat(s, Stat600, t + 32.2));
    }

    [Theory]
    [InlineData(999, 100, false)]
    [InlineData(1000, 100, true)]     // twice the 5 %
    [InlineData(1000, 110, false)]
    public void A_thousand_cull_uniques(int count, int life, bool culled)
    {
        if (!Ready) return;
        var (s, t) = At(count, [new(210, 200, 1000, MonsterRarity.Unique)]);
        s.SetMonsterLife(1, life);
        Call(s, "KillingNodes", 1, life, t);
        Assert.Equal(culled ? 0 : life, s.MonsterLife(1));
    }

    [Theory]
    [InlineData(MonsterRarity.Normal, 0)]
    [InlineData(MonsterRarity.Magic, 0)]
    [InlineData(MonsterRarity.Rare, 5)]
    [InlineData(MonsterRarity.Unique, 20)]
    public void Slain_rares_and_uniques_give_Reapers_Touch_which_kills_the_lesser(MonsterRarity rarity, int stacks)
    {
        if (!Ready) return;
        var (s, t) = Enter([ReapersTouch], [new(260, 200, 1000, rarity), new(210, 200, 1_000_000), new(210, 205, 1_000_000, MonsterRarity.Rare)]);
        Kill(s, 0, t);
        Assert.Equal(stacks, s.ReapersTouch(t));
        Call(s, "KillingNodes", 2, 1_000_000, t);      // a rare one takes none
        Assert.Equal((stacks, 1_000_000), (s.ReapersTouch(t), s.MonsterLife(2)));
        Call(s, "KillingNodes", 1, 1_000_000, t);
        Assert.Equal((Math.Max(0, stacks - 1), stacks > 0 ? 0 : 1_000_000), (s.ReapersTouch(t), s.MonsterLife(1)));

        var (plain, at) = Enter([], [new(260, 200, 1000, rarity)]);
        Kill(plain, 0, at);
        Assert.Equal(0, plain.ReapersTouch(at));
    }

    [Fact]
    public void Haunted_enemies_burn_for_a_tenth_more_and_see_less_far()
    {
        if (!Ready) return;
        var (s, t) = Enter([], [new(260, 200), new(270, 200)]);
        Call(s, "Haunt", 0, 5.0, t);
        foreach (int i in new[] { 0, 1 }) Call(s, "SpellAddDot", i, "ignite", 1000.0, t + 4, t, "ignited", null, null);
        Assert.Equal(1.1, s.MonsterSpellDot(0) / s.MonsterSpellDot(1), 0.0001);
        Assert.Equal(0.8, s.DetectionRadiusOf(0, t) / s.DetectionRadiusOf(1, t), 0.0001);
        Assert.False(s.MonsterHaunted(0, t + 5.1));
    }
}
