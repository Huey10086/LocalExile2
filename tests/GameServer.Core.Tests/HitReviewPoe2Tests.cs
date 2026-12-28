using System.Collections;
using System.Reflection;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;
using East = GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>What a review of the hit code found (27 December 2026): the critical outcome a mitigation goes by, the better roll of a lucky
/// critical spell, which queued hits are melee, shocks and damage over time of which one outdoes another, and poisons on the player.</summary>
[Collection(SharedState.Name)]
public class HitReviewPoe2Tests : SharedState
{
    static bool Off => !PresetWorldPoe2.Ready || !ItemWorldPoe2.Ready || !Protocol.Poe2Build.Is100;
    static Dictionary<string, int> Stats(params (string, int)[] stats) => stats.ToDictionary(s => s.Item1, s => s.Item2);

    static object? Of(object of, string name) => of.GetType().GetField(name) is { } f ? f.GetValue(of) : of.GetType().GetProperty(name)!.GetValue(of);

    // Fractions in this order, then 0.
    sealed class Rolls(params double[] rolls) : Random(1)
    {
        int _next;
        public override double NextDouble() => _next < rolls.Length ? rolls[_next++] : 0;
    }

    // ---- 1: the critical outcome ----

    // A first roll that fails, made critical by the Oracle's "will re-roll until they succeed"; the target resists 60 % of fire.
    [Fact]
    public void Ignoring_resistance_goes_by_the_attacks_own_outcome()
    {
        if (Off) return;
        (double Own, double Next) Taken(string ignores, bool critical)
        {
            var (s, t) = Bench.Enter(Bench.Plain with { Weapon = Bench.BaseOf(5) }, Stats((ignores, 1), ("critical_strike_chance_+%", critical ? 0 : -100),
                ("oracle_hits_eventually_crit_with_critical_strike_multiplier_+%_final_per_failed_roll", -50)));
            var monsters = ((IReadOnlyList<Poe2Monster>)WornStats.Get(s, "_monsters")!).ToArray();
            monsters[0] = monsters[0] with { Rolled = new(MonsterRarity.Normal, [], [], new Dictionary<string, int> { ["base_fire_damage_resistance_%"] = 60 }) };
            WornStats.Set(s, "_monsters", monsters);
            object? Roll() => WornStats.Call(s, "PlayerAttackRoll", 0, Poe2StartingSkills.WeaponAttackId, (200, 200), t, 1000);
            s.CombatRandom = new ItemWorldPoe2.Always(0.5);
            Assert.NotNull(Roll());   // the first one begins the evasion's count
            s.CombatRandom = new Rolls(0.9999);
            object roll = Roll()!;
            Assert.Equal(critical, s.LastAttackCritical);
            double Fire(object of) => ((DamagePoe2)WornStats.Call(s, "MitigateAttack", 0, Poe2StartingSkills.WeaponAttackId, of, new DamagePoe2 { Fire = 1000 }, t)!).Fire;
            // What brings a roll of its own next (a flask's burst, a reflection) is no critical hit.
            return (Fire(roll), Fire(Activator.CreateInstance(roll.GetType())!));
        }
        foreach (string ignores in new[] { "critical_strikes_ignore_elemental_resistances", "critical_strikes_ignore_positive_elemental_resistances" })
        {
            Assert.Equal((1000.0, 400.0), Taken(ignores, true));
            Assert.Equal((400.0, 400.0), Taken(ignores, false));
        }
    }

    // ---- 2: the lucky critical spell ----

    // A range gives its lowest value at the first roll and its highest from then on.
    sealed class LowThenHigh(bool high) : SteadyRandom(1)
    {
        readonly HashSet<(int, int)> _seen = [];
        public override int Next(int a, int b) => _seen.Add((a, b)) && !high ? a : Math.Max(a, b - 1);
        public override int Next(int b) => 0;
        public override double NextDouble() => 0.999999;
    }

    // Overchannel's 50 % more of the next use.
    [Fact]
    public void A_lucky_criticals_better_roll_has_what_the_use_gives()
    {
        if (Off) return;
        double Hit(bool over, bool high, params (string, int)[] stats) => Bench.Strike(Bench.Plain with
        {
            Stats = Stats(("critical_strike_chance_+%", 1_000_000)),
            Before = (s, t) =>
            {
                WornStats.Set(s, "_random", new LowThenHigh(high));
                if (over) WornStats.Set(s, "_overchannel", (999u, 50));
                return t;
            },
        }, Stats(stats), "IceNovaPlayer").Hit;
        (string, int) lucky = ("spell_critical_hit_chance_%_for_lucky_damage", 100);
        double low = Hit(false, false), most = Hit(false, true);
        Assert.True(most > 1.1 * low);
        Assert.Equal(1.5, Hit(true, false) / low, 2);
        Assert.Equal(1.5, Hit(true, false, lucky) / most, 2);
    }

    // ---- 3: melee by the skill ----

    [Fact]
    public void A_grenade_is_no_melee_hit_and_a_slam_is()
    {
        if (Off) return;
        int Rage(string gem, int x)
        {
            var s = East.InFight(gem, 1, 1, East.Still(200 + x, 200));
            s.BonusPlayerStats["gain_x_rage_on_melee_hit"] = 5;
            int most = 0;
            var lost = East.Use(s, 1, 6, x: x, monsters: 1, each: _ => most = Math.Max(most, s.CurrentRage));
            Assert.NotEmpty(lost);
            return most;
        }
        Assert.Equal(0, Rage("ExplosiveGrenadePlayer", 25));
        Assert.Equal(5, Rage("LeapSlamPlayer", 15));
    }

    // Its burst comes when the player has long begun something else: the hit names the throw, as a clone's (kind 0x31), not the later action.
    [Fact]
    public void A_grenades_hit_names_its_own_throw()
    {
        if (Off) return;
        const int kind = 15, sequence = 16;
        var s = East.InFight(["ExplosiveGrenadePlayer", "FlashGrenadePlayer"], 1, 1, East.Still(225, 200));
        ushort Sequence() => (ushort)East.Field(s, "_clientSequence")!;
        List<byte[]> hits = [];
        double Play(double from, double to)
        {
            for (double t = from; t < to; t += 0.01) hits.AddRange(s.Tick(t).Where(m => m.Length > sequence + 2 && (m[0] << 8 | m[1]) == InstanceSkillsPoe2.ActionHitId));
            return to;
        }
        s.Handle(PresetWorldPoe2.UseAt(s.NextAmmoUse(InstanceGemsPoe2.GemSkillId(0)), 25, 0), 1);
        s.Handle(East.Release, 1.02);
        double at = Play(1.03, 1.1);
        ushort thrown = Sequence();
        at = Play(at, 2.2);
        Assert.Empty(hits);
        s.Handle(PresetWorldPoe2.UseAt(s.NextAmmoUse(InstanceGemsPoe2.GemSkillId(1)), 0, 60), at);
        s.Handle(East.Release, at + 0.02);
        Play(at + 0.03, 7);
        Assert.NotEqual(thrown, Sequence());
        Assert.NotEmpty(hits);
        Assert.Equal((0x31, thrown), (hits[0][kind], (ushort)(hits[0][sequence] << 8 | hits[0][sequence + 1])));
    }

    // ---- 4 to 7: what lies on a target ----

    static readonly Poe2Buffs Buffs = new([.. new[] { "chilled", "shocked", "ignited", "poison", "bleeding", "frozen" }
        .Select((id, i) => new Poe2Buffs.Buff(id, 500 + i, false, null, 0, false, []))]);
    const string Brute = "Metadata/Monsters/Test/Brute";
    const int Life = 1_000_000;

    // Two monsters out of reach whose hits poison; no combat rules, so that nothing is taken off.
    static InstanceSessionPoe2 World(params (string, int)[] hit)
    {
        Poe2Monster Made(int x) => new(Brute, 1736, 1, new MonsterObjectPoe2(x, 200, Life, MonsterObjectPoe2.BaseComponents), null, null, new Poe2Monsters.Attack(100, 100, 1000, 7, 21391, 26777));
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: Life), monsters: [Made(500), Made(520)], random: new Random(1))
        {
            PlayerAilments = true, Buffs = Buffs, AilmentRandom = new Rolls(),
            HitTypes = new([(30, 15)], new Dictionary<string, Poe2HitTypes.VarietyHits>
                { [Brute] = new(new Poe2HitTypes.Hit("Test", new Dictionary<Poe2DamageType, int> { [Poe2DamageType.Physical] = 100 }, Stats(hit)), null) }),
        };
        s.Handle(WornStats.AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        return s;
    }

    static double Play(InstanceSessionPoe2 s, double from, double to)
    {
        for (int k = 1; from + k * 0.01 < to; k++) s.Tick(from + k * 0.01);
        s.Tick(to);
        return to;
    }

    // A lightning hit that certainly shocks: 20 % and 8 s, more and longer by the skill's own.
    static void Shock(InstanceSessionPoe2 s, int more, int longer, double now) => WornStats.Call(s, "ApplyHitAilments", 0u,
        (Func<string, int>)(id => id switch { "active_skill_shock_effect_+%_final" => more, "active_skill_shock_duration_+%_final" => longer, _ => 0 }),
        (Func<string, bool>)(_ => false), new SkillModifiers(), 0, new List<(Poe2DamageType, int)> { (Poe2DamageType.Lightning, 100 * Life) }, now, false);

    static int BuffStacks(InstanceSessionPoe2 s, int row) =>
        Convert.ToInt32(Of(((IDictionary)WornStats.Get(s, "_buffs")!).Values.Cast<object>().Single(b => Convert.ToInt32(Of(b, "Row")) == row), "Stacks"));

    [Fact]
    public void A_weak_long_shock_does_not_prolong_a_strong_short_one()
    {
        var s = World();
        Shock(s, 0, -75, 1);        // 20 % until 3
        Shock(s, -50, 0, 2);        // 10 % until 10
        Assert.Equal(1.2, s.MonsterShockFactor(0, 2.9), 6);
        Assert.Equal(1.1, s.MonsterShockFactor(0, 3.1), 6);
        Assert.Equal(1.1, s.MonsterShockFactor(0, 9.9), 6);
        Assert.Equal(1.0, s.MonsterShockFactor(0, 10.1), 6);
    }

    [Fact]
    public void A_short_shock_does_not_end_a_long_one()
    {
        var s = World();
        Shock(s, -50, 0, 1);        // 10 % until 9
        Shock(s, 0, -75, 2);        // 20 % until 4
        Assert.Equal(1.2, s.MonsterShockFactor(0, 3.9), 6);
        Assert.Equal(1.1, s.MonsterShockFactor(0, 4.1), 6);
        Assert.Equal(1.1, s.MonsterShockFactor(0, 8.9), 6);
        Assert.Equal(1.0, s.MonsterShockFactor(0, 9.1), 6);
    }

    // 1000 a second for 0.9 s; the ticks are at 1.25, 1.5 and 1.75, and the last 150 are still unpaid when the weak one comes.
    [Fact]
    public void An_ended_damage_over_time_leaves_its_rate_to_none_and_is_paid_to_the_end()
    {
        var s = World();
        s.BleedMonster(0, 1000, 0.9, 1);
        Play(s, 1, 1.8);
        s.BleedMonster(0, 10, 4, 1.95);
        Play(s, 1.95, 2.05);
        Assert.Equal(10, s.MonsterSpellDot(0), 6);
        Play(s, 2.05, 7);
        Assert.InRange(Life - s.MonsterLife(0), 938, 941);
    }

    static void OnPlayer(InstanceSessionPoe2 s, string kind, double perSecond, double seconds, double now) =>
        WornStats.Call(s, "AddPlayerDot", kind, perSecond, seconds, false, kind, now);

    // The ticks run since 1 for the small ones; the big ones begin at 1.2, and the tick at 1.25 is theirs for 0.05 s only.
    [Theory]
    [InlineData("poison", 50 + 1)]
    [InlineData("bleeding", 50 + 20)]     // 100 a second until the raise
    public void Damage_over_time_on_a_monster_counts_from_its_beginning(string first, int lost)
    {
        var s = World();
        if (first == "poison") s.PoisonMonster(0, 4, 8, 1);
        else s.BleedMonster(0, 100, 8, 1);
        Play(s, 1, 1.19);
        s.BleedMonster(0, 1000, 8, 1.2);
        Play(s, 1.2, 1.3);
        Assert.InRange(Life - s.MonsterLife(0), lost - 2, lost + 1);
    }

    [Theory]
    [InlineData("ignite", 4, 1)]
    [InlineData("bleeding", 100, 20)]
    public void Damage_over_time_on_the_player_counts_from_its_beginning(string first, double perSecond, int before)
    {
        var s = World();
        OnPlayer(s, first, perSecond, 5, 1);
        Play(s, 1, 1.19);
        OnPlayer(s, "bleeding", 1000, 5, 1.2);
        s.Tick(1.25);
        s.Tick(1.26);
        // The tick comes at 1.25 or at 1.26.
        Assert.InRange(Life - s.PlayerLife, 50 + before - 2, 60 + before + 1);
    }

    // Beside the review's list: a weak bleeding or ignite runs its own time under a strong one, and does not prolong it.
    [Fact]
    public void A_weak_bleeding_does_not_prolong_a_strong_one()
    {
        var s = World();
        s.BleedMonster(0, 1000, 2, 1);
        OnPlayer(s, "bleeding", 1000, 2, 1);
        OnPlayer(s, "ignite", 1000, 2, 1);
        Play(s, 1, 2);
        s.BleedMonster(0, 10, 4, 2);
        OnPlayer(s, "bleeding", 10, 4, 2);
        OnPlayer(s, "ignite", 10, 4, 2);
        Assert.Equal((1000, 1000), (s.PlayerDots(2.5)["bleeding"], s.PlayerDots(2.5)["ignite"]));
        Play(s, 2, 4);
        Assert.Equal((10, 10, 10), (s.MonsterSpellDot(0), s.PlayerDots(4)["bleeding"], s.PlayerDots(4)["ignite"]));
        Play(s, 4, 7);
        Assert.InRange(Life - s.MonsterLife(0), 2000 + 30 - 2, 2000 + 30 + 1);
        Assert.InRange(Life - s.PlayerLife, 2 * (2000 + 30) - 3, 2 * (2000 + 30) + 1);
        Assert.Empty(s.PlayerDots(7));
    }

    // A poison is 20 % of the hit a second: 20 and 10 of the first monster, 8 of the second.
    [Theory]
    [InlineData(0, 28, 2)]
    [InlineData(1, 38, 3)]
    public void Each_monster_has_one_poison_on_the_player_and_its_additional_ones(int additional, double perSecond, int stacks)
    {
        var s = World(("global_poison_on_hit", 1), ("number_of_additional_poison_stacks", additional));
        void Hit(int monster, int damage, double now)
        {
            var attack = ((IReadOnlyList<Poe2Monster>)WornStats.Get(s, "_monsters")!)[monster].Attack!;
            Assert.Equal(damage, (int)WornStats.Call(s, "PlayerHitTaken", monster, attack, damage, now)!);
            WornStats.Call(s, "AilmentsOnPlayer", now, monster);
        }
        Hit(0, 100, 1);
        Hit(0, 50, 1.1);
        Hit(1, 40, 1.2);
        Assert.Equal(perSecond, s.PlayerDots(1.3)["poison"], 6);
        Assert.Equal(stacks, BuffStacks(s, 503));
    }
}
