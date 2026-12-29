using System.Collections;
using System.Reflection;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>The ailments that monsters' hits leave on minions (InstanceSessionPoe2.MinionAilments.cs), at the gem's first and last level.</summary>
public class MinionAilmentsPoe2Tests
{
    const string Warriors = "SummonSkeletalWarriorsPlayer", Burning = "MarakethUndeadPriestRollingMagma";
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    static readonly Lazy<Poe2HitTypes> Types = new(() => Poe2HitTypes.Load(PresetWorldPoe2.Table("monster-hit-types.json")));

    // Two warriors with a life of 100,000 and no resistance or armour, no monster near; every chance above 0 comes true.
    static InstanceSessionPoe2 World(int level, bool ailments = true, params Poe2Monster[] monsters)
    {
        var s = Fight(Warriors, level, monsters, CharacterClass.Witch, []);
        (s.BonusSpirit, s.CombatRules, s.PlayerAilments, s.HitTypes, s.AilmentRandom) = (2000, true, ailments, Types.Value, new ItemWorldPoe2.Always(1e-9));
        Run(s, 0.1, 1);
        foreach (object m in Minions(s))
        {
            var type = (Poe2Monster)Get(m, "Monster")!;
            Put(m, "Monster", type with { Object = type.Object with { Life = 100_000 }, Variety = type.Variety! with { Resistances = [0, 0, 0, 0], ArmourRatio = 0 } });
            Put(m, "Life", 100_000);
            Put(m, "EnergyShield", 0.0);
        }
        return s;
    }

    static IList Minions(InstanceSessionPoe2 s) => (IList)SkillsEastWorldPoe2.Field(s, "_minions")!;
    static object? Get(object of, string field) => of.GetType().GetField(field, Any)!.GetValue(of);
    static void Put(object of, string field, object? value) => of.GetType().GetField(field, Any)!.SetValue(of, value);
    static uint Id(object m) => (uint)Get(m, "Id")!;
    static int Life(object m) => (int)Get(m, "Life")!;
    static double Call(InstanceSessionPoe2 s, string method, params object[] with) => (double)typeof(InstanceSessionPoe2).GetMethod(method, Any)!.Invoke(s, with)!;
    static double Threshold(object m) => Types.Value.AilmentThreshold(((Poe2Monster)Get(m, "Monster")!).Level);

    static void Hit(InstanceSessionPoe2 s, object m, DamagePoe2 damage, double now, params (string Stat, int Value)[] stats) => Hit(s, m, damage, now, 0, stats);

    // by: the monster that hits.
    static void Hit(InstanceSessionPoe2 s, object m, DamagePoe2 damage, double now, int by, params (string Stat, int Value)[] stats) =>
        _ = ((IEnumerable<byte[]>)SkillsEastWorldPoe2.Call(s, "AilmentsOnMinion", m,
            new Poe2HitTypes.Hit(null, new Dictionary<Poe2DamageType, int>(), stats.ToDictionary(x => x.Stat, x => x.Value)), damage, damage, now, by)!).Count();

    [Theory]
    [InlineData(1, 0.4, 0.4)]
    [InlineData(20, 0.4, 0.4)]
    [InlineData(20, 0.29, 0)]     // none under 30 %
    [InlineData(20, 0.9, 0.5)]    // at most 50 %
    public void Cold_chills_a_minion(int level, double share, double chill)
    {
        if (!Ready) return;
        var s = World(level);
        object m = Minions(s)[0]!;
        double before = Call(s, "MinionSpeedMore", m, 1.0);
        Hit(s, m, new(0, 0, share * Threshold(m), 0, 0), 1, ("never_freeze", 1));
        Assert.Equal(chill, s.MinionAilments(Id(m), 1.1).Chill, 6);
        Assert.Equal(1 - chill, Call(s, "MinionSpeedMore", m, 1.1) / before, 6);
        Assert.Equal(chill, s.MinionAilments(Id(m), 8.9).Chill, 6);
        Assert.Equal(0, s.MinionAilments(Id(m), 9.1).Chill);
        Assert.Equal(0, s.MinionAilments(Id(Minions(s)[1]!), 1.1).Chill);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_frozen_minion_stands_for_four_seconds(int level)
    {
        if (!Ready) return;
        double Lost(bool frozen)
        {
            var s = World(level, true, Still(208, 200, 100_000_000, level: 1));
            foreach (object m in Minions(s))
            {
                Put(m, "Hit", null);
                Put(m, "FreeAt", 1.0);
                if (frozen) Hit(s, m, new(0, 0, 100 * Threshold(m), 0, 0), 1);
                Assert.Equal(frozen, s.MinionAilments(Id(m), 4.9).Frozen);
                Assert.False(s.MinionAilments(Id(m), 5.1).Frozen);
            }
            int before = (int)s.MonsterLife(0);
            Run(s, 1, 4.9);
            double lost = before - (int)s.MonsterLife(0);
            Run(s, 4.9, 9);
            Assert.True(before - (int)s.MonsterLife(0) > lost);
            return lost;
        }
        Assert.True(Lost(false) > 0);
        Assert.Equal(0, Lost(true));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_shocked_minion_takes_a_fifth_more(int level)
    {
        if (!Ready) return;
        var s = World(level, true, Still(300, 300, 1000, level: 1));
        (s.MonsterCriticals, s.CombatRandom) = (false, new ItemWorldPoe2.Always(0));
        object m = Minions(s)[0]!;
        int Taken(double now) => (int)typeof(InstanceSessionPoe2).GetMethod("AllyTakes", Any)!.Invoke(s, [m, 0, new Poe2Monsters.Attack(1000, 1000, 1000, 7, 21391, 26777) { Effect = Burning }, 1000, now])!;   // fire: armour is not linear
        int plain = Taken(1);
        Hit(s, m, new(0, 0, 0, Threshold(m), 0), 1);
        Assert.Equal(1.2, Taken(1.1) / (double)plain, 2);
        Assert.Equal(plain, Taken(9.1));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Fire_ignites_for_a_fifth_a_second_from_the_shield_first(int level)
    {
        if (!Ready) return;
        var s = World(level);
        object m = Minions(s)[0]!;
        Hit(s, m, new(0, 1000, 0, 0, 0), 1);
        Assert.Equal(200, s.MinionAilments(Id(m), 1.1).Dots["ignite"], 6);
        Run(s, 1, 7);
        Assert.InRange(100_000 - Life(m), 995, 1001);                  // 200 a second for five seconds
        Assert.Empty(s.MinionAilments(Id(m), 7).Dots);

        var shielded = World(level);
        object n = Minions(shielded)[0]!;
        Hit(shielded, n, new(0, 1000, 0, 0, 0), 1);
        Put(n, "EnergyShield", 10_000.0);
        foreach (var _ in (IEnumerable<byte[]>)SkillsEastWorldPoe2.Call(shielded, "MinionAilmentTick", 2.0)!) { }
        Assert.Equal(100_000, Life(n));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Each_enemy_has_one_poison_on_a_minion_and_bleeding_does_not_stack(int level)
    {
        if (!Ready) return;
        var s = World(level);
        object m = Minions(s)[0]!;
        foreach (int by in new[] { 0, 0, 1 }) Hit(s, m, new(600, 0, 0, 0, 400), 1, by, ("global_poison_on_hit", 1), ("global_bleed_on_hit", 1));
        var dots = s.MinionAilments(Id(m), 1.1).Dots;
        Assert.Equal((400, 180), ((int)Math.Round(dots["poison"]), (int)Math.Round(dots["bleeding"])));
        Run(s, 1, 10);
        Assert.InRange(100_000 - Life(m), 400 * 4 + 180 * 8 - 5, 400 * 4 + 2 * 180 * 8 + 5);      // twice the bleeding while it walks
        Assert.Empty(s.MinionAilments(Id(m), 10).Dots);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Ailments_can_kill_a_minion_and_are_gone_when_it_is_cleansed(int level)
    {
        if (!Ready) return;
        var s = World(level);
        object m = Minions(s)[0]!, other = Minions(s)[1]!;
        foreach (object each in new[] { m, other }) Hit(s, each, new(1000, 1000, 1000, 1000, 0), 1, ("global_poison_on_hit", 1), ("global_bleed_on_hit", 1));
        Assert.Contains("poison", s.BuffsOn(Id(m)));
        _ = ((IEnumerable<byte[]>)SkillsEastWorldPoe2.Call(s, "CleanseMinion", other, 1.1)!).Count();
        Assert.Empty(s.BuffsOn(Id(other)));
        Assert.Equal((0, 0, false), (s.MinionAilments(Id(other), 1.2).Chill, s.MinionAilments(Id(other), 1.2).Shock, s.MinionAilments(Id(other), 1.2).Frozen));
        Put(m, "Life", 50);
        Run(s, 1.1, 2);
        Assert.DoesNotContain(m, Minions(s).Cast<object>());
        Assert.Equal(100_000, Life(other));
    }

    internal static void Swing(InstanceSessionPoe2 s, object m, Poe2Monsters.Attack attack, double now)
    {
        var state = ((IList)SkillsEastWorldPoe2.Field(s, "_monsterStates")!)[0]!;
        state.GetType().GetField("SwingFrom", Any)!.SetValue(state, ((int, int))typeof(InstanceSessionPoe2).GetMethod("MinionCell", Any)!.Invoke(null, [m, now])!);
        _ = ((IEnumerable<byte[]>)SkillsEastWorldPoe2.Call(s, "MonsterHitMinion", 0, attack, Id(m), now)!).Count();
    }

    // A physical melee hit: the double of its damage and a third more, as a share of the threshold; none under 15 %; 500 ms.
    [Theory]
    [InlineData(1, 0.10, 0.21, true)]      // 0.10 * 2 * 1.33 = 26.6 %
    [InlineData(1, 0.10, 0.28, false)]
    [InlineData(20, 0.10, 0.21, true)]
    [InlineData(20, 0.10, 0.28, false)]
    [InlineData(20, 0.05, 0, false)]       // 13.3 %
    public void A_hit_light_stuns_a_minion_for_half_a_second(int level, double share, double roll, bool stunned)
    {
        if (!Ready) return;
        foreach (bool on in new[] { false, true })
        {
            var s = World(level, false, Still(208, 200, 100_000_000, level: 1));
            (s.MonsterCriticals, s.CombatRandom, s.StunMessages, s.StunRandom) = (false, new ItemWorldPoe2.Always(0), on, new ItemWorldPoe2.Always(roll));
            object m = Minions(s)[0]!;
            (string Field, object Value)[] free = [("Hit", 5.0), ("FreeAt", 0.0), ("NextDecision", 0.0)];
            foreach (var (field, value) in free) Put(m, field, value);
            int damage = (int)Math.Round(share * Call(s, "MinionFreezeThreshold", m));
            Swing(s, m, new Poe2Monsters.Attack(damage, damage, 1000, 7, 21391, 26777), 1.0);
            Assert.True(Life(m) < 100_000);
            Assert.Equal(on && stunned ? 1.5 : 0, (double)Get(m, "FreeAt")!, 6);
            Assert.Equal(on && stunned, Get(m, "Hit") is null);
        }
    }

    [Theory]
    [InlineData(1, 0, true)]
    [InlineData(20, 0, true)]
    [InlineData(1, 1, false)]
    [InlineData(20, 1, false)]
    public void A_hit_light_stuns_a_totem_unless_totems_cannot_be_stunned(int level, int immune, bool stunned)
    {
        if (!Ready) return;
        var s = World(level, false, Still(208, 200, 100_000_000, level: 1));
        (s.MonsterCriticals, s.CombatRandom, s.StunMessages, s.StunRandom) = (false, new ItemWorldPoe2.Always(0), true, new ItemWorldPoe2.Always(0.21));
        s.BonusPlayerStats["totems_cannot_be_stunned"] = immune;
        object m = Minions(s)[0]!;
        foreach (var (field, value) in new (string, object)[] { ("TotemRadius", 30.0), ("Hit", 5.0), ("FreeAt", 0.0), ("NextDecision", 0.0) }) Put(m, field, value);
        int damage = (int)Math.Round(0.10 * Call(s, "MinionFreezeThreshold", m));
        Swing(s, m, new Poe2Monsters.Attack(damage, damage, 1000, 7, 21391, 26777), 1.0);
        Assert.Equal(stunned ? 1.5 : 0, (double)Get(m, "FreeAt")!, 6);
        Assert.Equal(stunned, Get(m, "Hit") is null);
    }

    // A totem takes ailments as a minion does (only curses are named in its object file); chilled, its slam takes longer.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_totem_is_chilled_frozen_and_ignited(int level)
    {
        if (!Ready) return;
        var s = World(level, true, Still(208, 200, 100_000_000, level: 1));
        object m = Minions(s)[0]!;
        var never = ("never_freeze", 1);
        Put(m, "TotemRadius", 30.0);
        Put(m, "TotemRange", 80.0);
        double Slam(double now)
        {
            Put(m, "FreeAt", 0.0);
            _ = ((IEnumerable<byte[]>)SkillsEastWorldPoe2.Call(s, "DecideTotem", m, ((Poe2Monster)Get(m, "Monster")!).Attack!, (208, 200), now)!).Count();
            return (double)Get(m, "FreeAt")! - now;
        }
        double plain = Slam(1);
        Assert.True(plain > 0);
        Hit(s, m, new(0, 0, 0.4 * Threshold(m), 0, 0), 1, never);
        Assert.Equal(0.4, s.MinionAilments(Id(m), 1.1).Chill, 6);
        Assert.Equal(plain / 0.6, Slam(1.1), 6);
        Hit(s, m, new(0, Threshold(m), 0, 0, 0), 1.2);
        Assert.True(s.MinionAilments(Id(m), 1.3).Dots["ignite"] > 0);
        Hit(s, m, new(0, 0, 100 * Threshold(m), 0, 0), 1.3);
        Assert.True(s.MinionAilments(Id(m), 1.4).Frozen);
        Assert.Null(Get(m, "Hit"));
    }

    [Fact]
    public void A_pause_takes_nothing_off_a_minions_freeze_bar_and_flammability()
    {
        if (!Ready) return;
        var s = World(1);
        object m = Minions(s)[0]!;
        object Of(string field) => Get(Get(m, "Ailments")!, field)!;
        Hit(s, m, new(0, 0.01 * Threshold(m), 0.05 * Threshold(m), 0, 0), 1);
        double bar = (double)Get(Of("FreezeBar"), "Value")!, flammability = ((TimedModifiersPoe2)Of("Flammability")).Sum(1);
        Assert.True(bar > 0 && flammability > 0);
        PauseTimersPoe2Tests.Pause(s, 1.1, 61.1);
        Assert.Equal(flammability, ((TimedModifiersPoe2)Of("Flammability")).Sum(s.GameTime(61.1)), 6);
        Hit(s, m, new(0, 0, 0.05 * Threshold(m), 0, 0), s.GameTime(61.2));
        Assert.Equal(2 * bar, (double)Get(Of("FreezeBar"), "Value")!, 6);
    }

    // Through a monster's own swing, whose skill deals fire damage.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_monsters_burning_hit_ignites_the_minion(bool ailments)
    {
        if (!Ready) return;
        var s = World(20, ailments, Still(208, 200, 100_000_000, level: 40));
        (s.MonsterCriticals, s.CombatRandom) = (false, new ItemWorldPoe2.Always(0));
        object m = Minions(s)[0]!;
        var state = ((IList)SkillsEastWorldPoe2.Field(s, "_monsterStates")!)[0]!;
        var at = ((int, int))typeof(InstanceSessionPoe2).GetMethod("MinionCell", Any)!.Invoke(null, [m, 1.0])!;
        state.GetType().GetField("SwingFrom", Any)!.SetValue(state, at);
        _ = ((IEnumerable<byte[]>)SkillsEastWorldPoe2.Call(s, "MonsterHitMinion", 0, new Poe2Monsters.Attack(1000, 1000, 1000, 7, 21391, 26777) { Effect = Burning }, Id(m), 1.0)!).Count();
        Assert.True(Life(m) < 100_000);
        Assert.Equal(ailments, s.MinionAilments(Id(m), 1.1).Dots.ContainsKey("ignite"));
        if (ailments) Assert.InRange(s.MinionAilments(Id(m), 1.1).Dots["ignite"], 0.19 * (100_000 - Life(m)), 0.21 * (100_000 - Life(m)));
    }

    [Theory]
    [InlineData(null, 0)]
    [InlineData("", 0)]
    [InlineData("invalid", 0)]
    [InlineData("5.5", 5.5)]
    [InlineData("0", 0)]
    [InlineData("100", 100)]
    [InlineData("NaN", 0)]
    [InlineData("Infinity", 0)]
    [InlineData("-1", 0)]
    [InlineData("101", 0)]
    public void Rapid_recovery_requires_an_explicit_valid_rate(string? input, double expected) =>
        Assert.Equal(expected, InstanceSessionPoe2.RevivingHealRate(input));

    [Fact]
    public void A_new_summon_does_not_get_rapid_recovery_before_the_first_damage_tick()
    {
        if (!Ready) return;
        var s = World(1);
        s.UndamagedHealPercent = 10;
        object m = Minions(s)[0]!;
        Put(m, "Persistent", true);
        Put(m, "Life", 50);
        Run(s, 1.05, 2);
        Assert.Equal(50, Life(m));
    }

    [Fact]
    public void Recovery_does_not_bank_time_or_restart_on_zero_damage()
    {
        if (!Ready) return;
        var s = World(1);
        s.UndamagedHealPercent = 10;
        object m = Minions(s)[0]!;
        Put(m, "Persistent", true);
        void Hurt(int amount, double at) => _ = ((IEnumerable<byte[]>)SkillsEastWorldPoe2.Call(s, "HurtMinion", m, amount, at, true)!).Count();
        Hurt(60_000, 1);
        Run(s, 1.01, 8.5);
        Hurt(0, 8.5);
        Run(s, 8.5, 10);
        Assert.InRange(Life(m), 49_500, 50_500);
        Run(s, 10, 17);
        Assert.Equal(100_000, Life(m));
        Hurt(40_000, 17);
        Run(s, 17.01, 24.99);
        Assert.Equal(60_000, Life(m));
    }

    // The delay is known. Use a fixed local rate for these boundaries.
    [Theory]
    [InlineData(10, true, 10_000)]
    [InlineData(10, false, 0)]        // a minion that does not revive
    [InlineData(0, true, 0)]
    public void An_undamaged_reviving_minion_heals_after_eight_seconds(double percent, bool revives, int aSecond)
    {
        if (!Ready) return;
        var s = World(1);
        s.UndamagedHealPercent = percent;
        object m = Minions(s)[0]!;
        Put(m, "Persistent", revives);
        void Hurt(double at) => _ = ((IEnumerable<byte[]>)SkillsEastWorldPoe2.Call(s, "HurtMinion", m, 60_000, at, true)!).Count();
        Hurt(1);
        Run(s, 1.01, 8.95);
        Assert.Equal(40_000, Life(m));
        Run(s, 8.95, 11);
        Assert.InRange(Life(m), 40_000 + 2 * aSecond * 0.97, 40_000 + 2 * aSecond * 1.03);
        Put(m, "Life", 90_000);
        Hurt(11);
        Run(s, 11.01, 18.95);
        Assert.Equal(30_000, Life(m));
        Run(s, 18.95, 20);
        Assert.InRange(Life(m), 30_000 + aSecond * 0.95, 30_000 + aSecond * 1.05);
    }
}
