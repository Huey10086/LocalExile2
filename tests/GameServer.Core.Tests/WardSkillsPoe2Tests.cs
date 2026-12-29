using System.Collections;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using GameServer.TestSupport;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;

namespace GameServer.Core.Tests;

/// <summary>The skills that use up Runic Ward beyond their cost, or give it (InstanceSessionPoe2.WardSkills.cs), by the values of their texts.</summary>
[Collection(SharedState.Name)]
public class WardSkillsPoe2Tests : SharedState
{
    const string Wolf = "SummonAzmerianWolfPlayer", Warriors = "SummonSkeletalWarriorsPlayer";

    public WardSkillsPoe2Tests() => MonsterObjectPoe2.AllowNoDataExtras = true;   // the wolf's type has a Preload

    static bool Ready => PresetWorldPoe2.Ready;
    static uint Skill => InstanceGemsPoe2.GemSkillId(0);

    // Its ward does not regenerate, so what is gone was spent.
    static (InstanceSessionPoe2 Session, double At) World(string gem, int level, int maximum = 5000, string? also = null, bool target = true, params (string Stat, int Value)[] more)
    {
        var (s, _) = Bench.Enter(Bench.Plain with { Weapon = Bench.BaseOf(6), GemLevel = level, Also = also, Targets = target ? null : [],
            Stats = new Dictionary<string, int> { ["base_maximum_ward"] = maximum, ["ward_regeneration_rate_+%"] = -100, ["base_maximum_life"] = 20_000 } }, more.ToDictionary(m => m.Stat, m => m.Value), gem);
        s.Arrange("mana", 0.1, "off");
        return (s, Bench.Play(s, 0.1, 3));
    }

    // One use, and the time its contact is over (no cast here is longer than a second).
    static double Use(InstanceSessionPoe2 s, double t, int? ward = null)
    {
        if (ward is { } w) s.SetPools(ward: w);
        s.Handle(PresetWorldPoe2.UseAt(Skill, 5, 0), t);
        return Bench.Play(s, t, t + 1);
    }

    static object Minion(InstanceSessionPoe2 s, int k = 0) => ((IList)SkillsEastWorldPoe2.Field(s, "_minions")!)[k]!;
    static T Of<T>(object minion, string field) => (T)minion.GetType().GetField(field)!.GetValue(minion)!;
    static Poe2Monsters.Attack Blow(int damage) => new(damage, damage, 1000, 7, 21391, 26777);

    // ---- Hollow Shell ----

    [Theory]
    [InlineData(1, 45)]
    [InlineData(20, 64)]
    public void Hollow_Shell_spends_all_ward_and_guards_the_allies(int level, int percent)
    {
        if (!Ready) return;
        var (s, t) = World("HollowShellPlayer", level, also: Wolf);
        Assert.Equal(0, Of<int>(Minion(s), "Guard"));
        t = Use(s, t, 200);
        Assert.Equal((0, 200 * percent / 100, 0), (s.PlayerWard, Of<int>(Minion(s), "Guard"), s.PlayerGuard(t)));
    }

    [Fact]
    public void Its_Guard_takes_a_hit_on_the_ally_before_its_life_for_six_seconds()
    {
        if (!Ready) return;
        var (s, t) = World("HollowShellPlayer", 20, also: Wolf);
        int Hit(double at) => (int)SkillsEastWorldPoe2.Call(s, "AllyTakes", Minion(s), 0, Blow(40), 40, at)!;
        s.CombatRandom = new Lowest();
        int plain = Hit(t);
        Assert.True(plain > 0);
        double used = Use(s, t, 200);
        int guard = Of<int>(Minion(s), "Guard");
        Assert.Equal(0, Hit(used));
        Assert.Equal(plain, guard - Of<int>(Minion(s), "Guard"));
        Assert.Equal(plain, Hit(used + 6.1));
    }

    sealed class Lowest() : Random(1) { public override double NextDouble() => 0; }

    [Fact]
    public void Hollow_Shell_reaches_the_same_ally_every_six_seconds()
    {
        if (!Ready) return;
        var (s, t) = World("HollowShellPlayer", 20, also: Wolf);
        t = Use(s, t, 100);
        int first = Of<int>(Minion(s), "Guard");
        t = Use(s, t + 1, 1000);
        Assert.Equal((first, 0), (Of<int>(Minion(s), "Guard"), s.PlayerWard));
        t = Use(s, t + 5, 200);
        Assert.Equal(200 * 64 / 100, Of<int>(Minion(s), "Guard"));
    }

    // ---- Refutation ----

    [Theory]
    [InlineData(1, 2)]
    [InlineData(20, 3.9)]
    public void Refutation_blocks_every_hit_and_parries_whom_it_blocks(int level, double parried)
    {
        if (!Ready) return;
        var (s, t) = World("RefutationPlayer", level);
        s.CombatRandom = new Lowest();
        int life = s.PlayerLife;
        WornStats.Call(s, "DamagePlayer", Blow(500), t, 0, true);
        Assert.True(s.PlayerLife < life);
        life = s.PlayerLife;
        t = Use(s, t, 300);
        Assert.Equal(0, s.PlayerWard);
        Assert.False(s.MonsterParried(0, t));
        WornStats.Call(s, "DamagePlayer", Blow(500), t, 0, true);
        Assert.Equal(life, s.PlayerLife);
        Assert.Equal((true, false), (s.MonsterParried(0, t + parried - 0.01), s.MonsterParried(0, t + parried + 0.01)));
        t = Bench.Play(s, t, t + 4);
        WornStats.Call(s, "DamagePlayer", Blow(500), t, 0, true);
        Assert.True(s.PlayerLife < life);
    }

    // Half of it, and 5 % more for each 10 ward spent.
    [Theory]
    [InlineData(20, 0.6)]
    [InlineData(109, 1)]
    [InlineData(300, 2)]
    public void Refutation_changes_the_stun_threshold_by_the_ward_spent(int ward, double factor)
    {
        if (!Ready) return;
        var (s, t) = World("RefutationPlayer", 20);
        double plain = (double)SkillsEastWorldPoe2.Call(s, "PlayerStunThreshold", t)!;
        t = Use(s, t, ward);
        Assert.Equal(factor, (double)SkillsEastWorldPoe2.Call(s, "PlayerStunThreshold", t)! / plain, 6);
    }

    [Fact]
    public void Refutation_ends_with_a_heavy_stun_and_its_cooldown_waits_for_its_end()
    {
        if (!Ready) return;
        var (s, start) = World("RefutationPlayer", 20);
        double t = Use(s, start, 100);
        Assert.Equal(start + 14, s.CooldownEnds(Skill)!.Value, 1.0);   // 10 seconds, and the 4 of the buff
        double ends = s.CooldownEnds(Skill)!.Value;
        s.StunRandom = new Lowest();
        SkillsEastWorldPoe2.Call(s, "StunPlayer", -1, 1, Blow(1), t);
        Assert.False(s.PlayerStunned(t));                              // no light stun
        WornStats.Call(s, "DamagePlayer", Blow(1_000_000), t, 0, true);
        Assert.True(s.PlayerHeavyStunned(t));
        Assert.False((bool)SkillsEastWorldPoe2.Call(s, "Refuting", t)!);
        Assert.InRange(ends - s.CooldownEnds(Skill)!.Value, 2.5, 4);
    }

    // ---- Wardbound Minions ----

    [Theory]
    [InlineData(1, 11, 1)]
    [InlineData(1, 32, 2)]
    [InlineData(1, 33, 3)]
    [InlineData(1, 1000, 15)]
    [InlineData(20, 59, 1)]
    [InlineData(20, 177, 3)]
    [InlineData(20, 5000, 24)]
    public void Wardbound_Minions_come_by_the_ward_spent(int level, int ward, int minions)
    {
        if (!Ready || PresetWorldPoe2.Minion(InstanceSessionPoe2.WardboundCaster, 60) is null) return;
        var (s, t) = World("WardboundMinionsPlayer", level);
        t = Use(s, t, ward);
        Assert.Equal((0, minions), (s.PlayerWard, s.MinionIds.Count));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void A_wardbound_minion_disperses_after_six_spells(bool target, bool there)
    {
        if (!Ready || PresetWorldPoe2.Minion(InstanceSessionPoe2.WardboundCaster, 60) is null) return;
        var (s, t) = World("WardboundMinionsPlayer", 20, target: target);
        t = Use(s, t, 59);
        var minion = Minion(s);
        Assert.Equal(6, Of<int>(minion, "CastsLeft"));
        t = Bench.Play(s, t, t + 13);
        Assert.Equal((there, there ? 6 : 0), (s.MinionIds.Count == 1, Of<int>(minion, "CastsLeft")));
        Bench.Play(s, t, t + 2.5);     // 15 seconds in all
        Assert.Empty(s.MinionIds);
    }

    // Its last strike falls at the very end of its action: it strikes, and with the next tick it is gone, no time of ours between.
    [Fact]
    public void A_wardbound_minion_strikes_a_last_time_before_it_goes()
    {
        if (!Ready || PresetWorldPoe2.Minion(InstanceSessionPoe2.WardboundCaster, 60) is null) return;
        var (s, t) = World("WardboundMinionsPlayer", 20);
        t = Use(s, t, 59);
        var minion = Minion(s);
        double strikes = t + 0.2;
        foreach (var (field, value) in new (string, object)[] { ("CastsLeft", 1), ("Hit", strikes), ("HitTarget", 0), ("FreeAt", strikes) })
            minion.GetType().GetField(field)!.SetValue(minion, value);
        typeof(InstanceSessionPoe2).GetMethod("CountCast", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!.Invoke(null, [minion]);
        double? struck = null, gone = null;
        for (; t < strikes + 1 && gone is null; t += 1 / 30.0)
        {
            s.Tick(t);
            if (Of<double?>(minion, "Hit") is null) struck ??= t;
            if (s.MinionIds.Count == 0) gone = t;
        }
        Assert.InRange((struck ?? 0) - strikes, 0, 1 / 30.0 + 1e-6);
        Assert.Equal(struck!.Value + 1 / 30.0, gone ?? 0, 6);
    }

    // ---- Eternal March ----

    [Theory]
    [InlineData(1, 3, 19)]
    [InlineData(20, 20, 853)]
    public void Eternal_March_revives_for_ward(int level, int lifePerWard, int most)
    {
        if (!Ready) return;
        (int Ward, int Minions, int Life) After(bool use, int ward)
        {
            var (s, t) = World("EternalMarchPlayer", level, also: Wolf);
            var m = Minion(s);
            int life = (int)m.GetType().GetProperty("MaximumLife")!.GetValue(m)!;
            m.GetType().GetField("Life")!.SetValue(m, 0);
            t = Bench.Play(s, t, t + 0.1);
            Assert.Empty(s.MinionIds);
            s.SetPools(ward: ward);
            if (use) s.Handle(PresetWorldPoe2.UseAt(Skill, 5, 0), t);
            Bench.Play(s, t, t + 0.2);
            return (ward - s.PlayerWard, s.MinionIds.Count, life);
        }
        var used = After(true, 5000);
        int cost = (int)Math.Ceiling(used.Life / (double)lifePerWard);
        Assert.Equal(cost <= most ? (cost, 1) : (0, 0), (used.Ward, used.Minions));
        Assert.Equal((0, 0), (After(false, 5000).Ward, After(false, 5000).Minions));
        if (cost > most) return;
        Assert.Equal((0, 0), (After(true, cost - 1).Ward, After(true, cost - 1).Minions));
        Assert.Equal((cost, 1), (After(true, cost).Ward, After(true, cost).Minions));
    }

    // ---- Skyfall ----

    static double Glory(InstanceSessionPoe2 s) => ((IDictionary)SkillsEastWorldPoe2.Field(s, "_glory")!)["SkyfallPlayer"] is { } held ? (double)held.GetType().GetField("Amount")!.GetValue(held)! : 0;

    [Theory]
    [InlineData(1, 50)]
    [InlineData(20, 270)]
    public void Skyfall_needs_the_Glory_of_so_much_ward_spent(int level, int needed)
    {
        if (!Ready || PresetWorldPoe2.Minion(InstanceSessionPoe2.VerisiumCometSpawn, 60) is null) return;
        var (s, t) = World("SkyfallPlayer", level);
        int life = s.MonsterLife(0);
        SkillsEastWorldPoe2.Call(s, "SpendWard", needed - 1, 0u, new List<byte[]>());
        Assert.Equal(needed - 1, Glory(s), 6);
        t = Fall(s, t);
        Assert.Equal((life, 0), (s.MonsterLife(0), s.MinionIds.Count));     // refused
        SkillsEastWorldPoe2.Call(s, "SpendWard", 1, 0u, new List<byte[]>());
        Assert.Equal(needed, Glory(s), 6);
        t = Fall(s, t);
        Assert.True(s.MonsterLife(0) < life);
        Assert.Equal(3, s.MinionIds.Count);
        Assert.True(Glory(s) < needed);
        Bench.Play(s, t, t + 20);
        Assert.Empty(s.MinionIds);
    }

    [Fact]
    public void A_Verisium_Infusion_brings_three_more_of_its_spawn()
    {
        if (!Ready || PresetWorldPoe2.Minion(InstanceSessionPoe2.VerisiumCometSpawn, 60) is null) return;
        var (s, t) = World("SkyfallPlayer", 20);
        s.FillGlory(t);
        SkillsEastWorldPoe2.Call(s, "GainInfusion", InfusionPoe2.Verisium, 1, t);
        Fall(s, t);
        Assert.Equal(6, s.MinionIds.Count);
    }

    static double Fall(InstanceSessionPoe2 s, double t)
    {
        s.Handle(PresetWorldPoe2.UseAt(Skill, 5, 0), t);
        return Bench.Play(s, t, t + 3.2);
    }

    // ---- Animus Exchange ----

    [Theory]
    [InlineData(1, 25)]
    [InlineData(20, 800)]
    public void Animus_Exchange_gives_seven_tenths_of_the_life_as_ward(int level, int life)
    {
        if (!Ready) return;
        var (s, t) = World("AnimusExchangePlayer", level);
        s.SetPools(life: 10_000);
        int regenerated = Bare(level, t);
        t = Use(s, t, 1000);
        Assert.Equal(1000 + life * 70 / 100, s.PlayerWard);
        Assert.Equal(10_000 - life + regenerated, s.PlayerLife, 2.0);

        static int Bare(int level, double t)
        {
            var (s, _) = World("AnimusExchangePlayer", level);
            s.SetPools(life: 10_000);
            Bench.Play(s, t, t + 1);
            return s.PlayerLife - 10_000;
        }
    }

    [Fact]
    public void Its_ward_overflows_and_a_point_of_life_stays()
    {
        if (!Ready) return;
        var (s, t) = World("AnimusExchangePlayer", 20, maximum: 600);
        Use(s, t, 600);
        Assert.Equal(900, s.PlayerWard);
        (s, t) = World("AnimusExchangePlayer", 20);
        s.SetPools(life: 101);
        SkillsEastWorldPoe2.Call(s, "ExchangeAnimus", CastOf(s, t), t);
        Assert.Equal(1, s.PlayerLife);
    }

    static object? CastOf(InstanceSessionPoe2 s, double t) =>
        SkillsEastWorldPoe2.Call(s, "CastOf", s.PlayerSkills.First(x => x.Id == Skill), "AnimusExchangePlayer", (ushort)0, null, (5, 0), t, false, null);
}
