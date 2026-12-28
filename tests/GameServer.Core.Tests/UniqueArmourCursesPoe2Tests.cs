using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.UniqueArmourHitsPoe2Tests;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;

namespace GameServer.Core.Tests;

/// <summary>The curses that Shackles of the Wretched and Soul Mantle turn on their wearer, what keeps curses off, and Idle Hands' full mana
/// (InstanceSessionPoe2.UniqueArmourCurses.cs), each with its stat and without it.</summary>
[Collection(SharedState.Name)]
public class UniqueArmourCursesPoe2Tests : SharedState
{
    static List<byte[]> Now(object? messages) => [.. (IEnumerable<byte[]>)messages!];

    [Theory]
    [InlineData("EnfeeblePlayer", InstanceSessionPoe2.EnfeebleCurse)]
    [InlineData("DespairPlayer", InstanceSessionPoe2.DespairCurse)]
    [InlineData("TemporalChainsPlayer", InstanceSessionPoe2.TemporalChainsCurse)]
    public void Curses_you_inflict_are_on_you_as_well(string gem, string buff)
    {
        if (Off) return;
        (InstanceSessionPoe2 S, double At) Cast(params (string, int)[] stats)
        {
            var use = Bench.Strike(Bench.Plain, Stats(stats), gem, after: 3);
            for (double t = use.At; t < use.At + 4 && use.Session.MonsterDebuffs(0, t).Count == 0; t += 1 / 30.0) use.Session.Tick(t);
            return (use.Session, use.At);
        }
        var (without, at) = Cast();
        Assert.Empty(without.PlayerCurses(at + 0.5));
        var (with, from) = Cast(("curses_reflected_to_self", 1));
        double now = from;
        while (now < from + 4 && with.PlayerCurses(now).Count == 0) with.Tick(now += 1 / 30.0);
        Assert.Equal([gem], with.MonsterDebuffs(0, now));
        Assert.Equal([buff], with.PlayerCurses(now));
        // It ends with the enemy's.
        for (double t = now; t < now + 60 && with.PlayerCurses(t).Count > 0; t += 1 / 30.0) { with.Tick(t); now = t; }
        Assert.Empty(with.PlayerCurses(now + 0.1));
        Assert.Empty(with.MonsterDebuffs(0, now + 0.1));
        Assert.Empty(Cast(("curses_reflected_to_self", 1), ("immune_to_curses", 1)).S.PlayerCurses(from + 0.5));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void A_dead_totem_curses_you_past_the_limit(int level)
    {
        if (Off) return;
        var s = MinionCostSupportsPoe2Tests.TotemWorld(null);
        s.BonusPlayerStats["randomly_cursed_when_totems_die_curse_level"] = level;
        double at = MinionCostSupportsPoe2Tests.Place(s, 0.2);
        Now(WornStats.Call(s, "CursePlayer", InstanceSessionPoe2.EnfeebleCurse, 60.0, new (string, int)[] { ("damage_+%_final_from_enfeeble", -10) }, at));
        // Always the last of the curses by name: Vulnerability, beside the one it already has.
        WornStats.Set(s, "_random", new ItemWorldPoe2.Always(0.999999));
        Now(WornStats.Call(s, "HurtMinion", WornStats.Call(s, "FindMinion", s.MinionIds.Single()), 1_000_000, at));
        Assert.Empty(s.MinionIds);
        Assert.Equal(level == 0 ? [InstanceSessionPoe2.EnfeebleCurse] : new[] { InstanceSessionPoe2.EnfeebleCurse, InstanceSessionPoe2.VulnerabilityCurse }, s.PlayerCurses(at).Order());
    }

    [Fact]
    public void Ninety_percent_of_mana_count_as_full()
    {
        if (Off) return;
        bool Full(int percent, params (string, int)[] stats)
        {
            var (s, _) = Bench.Enter(Bench.Plain, Stats([.. stats, ("base_maximum_mana", 5000)]));
            s.SetPools(mana: (int)Math.Ceiling(s.Sheet.MaximumMana * percent / 100.0));
            return (bool)typeof(InstanceSessionPoe2).GetProperty("PlayerOnFullMana", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(s)!;
        }
        (string, int) stat = ("full_mana_threshold_%_override", 90);
        Assert.Equal((true, false, false), (Full(100), Full(99), Full(91)));
        Assert.Equal((true, true, false), (Full(100, stat), Full(91, stat), Full(89, stat)));
        // What asks for it: 12 % skill speed.
        double Seconds(int mana, params (string, int)[] stats) => Bench.Strike(Bench.Plain with { Before = (s, t) => { s.SetPools(mana: s.Sheet.MaximumMana * mana / 100); return t; } },
            Stats([.. stats, ("base_maximum_mana", 20_000), ("skill_speed_+%_while_on_full_mana", 12)]), "FireballPlayer").Seconds;
        Assert.Equal(Seconds(85) / 1.12, Seconds(95, stat), 0.01);
        Assert.Equal(Seconds(85), Seconds(95), 0.01);
    }

    [Fact]
    public void Life_from_flasks_is_there_at_once()
    {
        if (Off) return;
        (int AtOnce, int Whole) Drunk(params (string, int)[] stats)
        {
            var (s, t) = Bench.Enter(Bench.Plain, Stats([.. stats, ("base_maximum_life", 5000)]));
            s.Tick(t);
            s.SetPools(life: 1000);
            s.Handle(Convert.FromHexString("008C0000000000"), t);
            int first = s.PlayerLife - 1000;
            Bench.Play(s, t, t + 10);
            return (first, s.PlayerLife - 1000);
        }
        var (none, whole) = Drunk();
        Assert.Equal(0, none);
        Assert.True(whole > 10);
        var (all, end) = Drunk(("life_flask_recovery_is_instant", 1));
        Assert.Equal(end, all);
        Assert.InRange(all, whole - 1, whole + 1);
    }

    [Theory]
    [InlineData(200)]
    [InlineData(100)]
    public void Stun_recovery_ends_a_stun_sooner(int recovery)
    {
        if (Off) return;
        double Seconds(params (string, int)[] stats)
        {
            var (s, t) = Bench.Enter(Bench.Plain, Stats([.. stats, ("base_maximum_life", 1000)]));
            s.StunRandom = new ItemWorldPoe2.Always(0);
            Now(WornStats.Call(s, "StunPlayer", 0, s.Sheet.MaximumLife, new Poe2Monsters.Attack(100, 100, 1000, 10, 0, 0), t));
            Assert.True(s.PlayerStunned(t));
            double end = t;
            while (s.PlayerStunned(end)) end += 0.001;
            return end - t;
        }
        double whole = Seconds();
        Assert.Equal(StunPoe2.PlayerLightStunSeconds, whole, 0.002);
        Assert.Equal(whole / (1 + recovery / 100.0), Seconds(("base_stun_recovery_+%", recovery)), 0.002);
    }
}
