using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>What a rare monster's modifier does for the player who stole it with Behead, beyond its stats (InstanceSessionPoe2.StolenEffects.cs).</summary>
public class StolenEffectsPoe2Tests : SkillSurveyKitPoe2
{
    const double Killed = 0.5;

    // The player has killed the rare monster at 205 and has its one modifier; the others stand where they are.
    static InstanceSessionPoe2 Thief(string mod, string[] gems, params Poe2Monster[] others)
    {
        var s = WithMana(Equipped("Mace Strike", "Behead I", gems, [Rare(205, 100, mod), .. others]));
        UseFirst(s, Killed, 2);
        Assert.Equal([mod], s.StolenModifiers.Keys);
        return s;
    }

    // Behead I lasts 30 seconds.
    static double Stolen(InstanceSessionPoe2 s) => s.StolenModifiers.Values.Single() - 30;

    static int Stat(InstanceSessionPoe2 s, string stat) => ((IReadOnlyDictionary<string, int>)WornStats.Call(s, "PassiveStatBag")!).GetValueOrDefault(stat);

    static int Taken(InstanceSessionPoe2 s, int by, double at)
    {
        int life = s.PlayerLife;
        foreach (var _ in (IEnumerable<byte[]>)WornStats.Call(s, "DamagePlayer", new Poe2Monsters.Attack(100, 100, 2000, 7, 0, 0), at, by, false, null)!) { }
        return life - s.PlayerLife;
    }

    // 2 % of its life a second.
    static Poe2Monster Regenerates(int x, int life) => Still(x, 200, life, MonsterRarity.Rare) with
        { Rolled = new(MonsterRarity.Rare, [], [], new Dictionary<string, int> { ["life_regeneration_rate_per_minute_%"] = 120 }) };

    // "You have taken a modifier from a slain Rare Monster" (BuffDefinitions executioner_stolen_mod_buff).
    [Fact]
    public void The_client_sees_that_a_modifier_was_taken()
    {
        if (!HitSupports) return;
        var s = Thief("MonsterFireResistance1", []);
        double over = Stolen(s) + 30;
        Assert.True(s.HasBuff(s.PlayerId, "executioner_stolen_mod_buff", over - 0.1));
        To(s, 2, over + 0.1);
        Assert.False(s.HasBuff(s.PlayerId, "executioner_stolen_mod_buff", over + 0.1));
        Assert.Empty(s.StolenModifiers);
        SupportProof.Of("Behead I", "support_executioner_gain_one_rare_monster_mod_on_kill_ms");
    }

    [Theory]
    [InlineData("MonsterPeriodicEnrage1", false)]
    [InlineData("MonsterPeriodicEnrage2", true)]
    public void A_stolen_enrage_gives_damage_and_speed_and_takes_a_third_less(string mod, bool always)
    {
        if (!HitSupports) return;
        (int, int, int, int) At(InstanceSessionPoe2 s, double t)
        {
            s.Tick(t);
            return (Stat(s, "damage_+%"), Stat(s, "skill_speed_+%"), Stat(s, "base_movement_velocity_+%"), Taken(s, 1, t));
        }
        var plain = At(Thief("MonsterFireResistance1", [], Still(207, 200, Many)), 3);
        Assert.True(plain.Item4 > 50);
        var enraged = (plain.Item1 + 30, plain.Item2 + 25, plain.Item3 + 25, (int)Math.Round(plain.Item4 * 0.67));
        var s = Thief(mod, [], Still(207, 200, Many));
        double from = Stolen(s);
        foreach (var (after, on) in new[] { (3.0, true), (4.9, true), (5.1, always), (9.9, always), (10.1, true), (14.9, true), (15.1, always) })
        {
            s.Arrange("heal", from + after - 0.05);
            var now = At(s, from + after);
            var want = on ? enraged : plain;
            Assert.Equal((want.Item1, want.Item2, want.Item3), (now.Item1, now.Item2, now.Item3));
            Assert.InRange(now.Item4, want.Item4 - 1, want.Item4 + 1);
        }
        Assert.Equal(plain.Item1, At(s, from + 30.1).Item1);
    }

    [Fact]
    public void A_stolen_Hinder_aura_slows_the_walk_of_enemies_within_3_6_metres()
    {
        if (!HitSupports) return;
        var s = Thief("MonsterHinderAura1", [], Still(200 + 30, 200, Many), Still(200 + 45, 200, Many));
        double over = Stolen(s) + 32;
        To(s, 2, 10);
        Assert.Equal((0.7, 1), (s.MonsterHindered(1, 10), s.MonsterHindered(2, 10)));
        To(s, 10, over);
        Assert.Equal(1, s.MonsterHindered(1, over));
    }

    [Fact]
    public void A_stolen_temporal_aura_slows_enemies_within_3_2_metres_and_what_is_on_them_lasts_longer()
    {
        if (!HitSupports) return;
        var s = Thief("MonsterTemporalAura1", [], Still(200 + 25, 200, Many), Still(200 + 40, 200, Many));
        Assert.Equal((0.75, 1), (s.MonsterActionSpeed(1, 3), s.MonsterActionSpeed(2, 3)));
        var maimed = (Dictionary<int, double>)WornStats.Get(s, "_maimedUntil")!;
        s.Tick(3);
        (maimed[1], maimed[2]) = (20, 20);
        To(s, 3 + Frame, 13);
        Assert.Equal(20 + 0.4 * 10, maimed[1], 0.05);
        Assert.Equal(20, maimed[2], 0.001);
    }

    [Fact]
    public void Enemies_within_4_2_metres_of_the_stolen_recovery_aura_do_not_recover_past_half()
    {
        if (!HitSupports) return;
        var s = Thief("MonsterPreventRecoveryAura1", [], Regenerates(200 + 35, 10_000), Regenerates(200 + 50, 10_000));
        foreach (int i in new[] { 1, 2 }) WornStats.Call(s, "DamageMonsterQuietly", i, 6000, 2.0);
        To(s, 2, 22);      // 2 % a second
        Assert.Equal(5000, s.MonsterLife(1));
        Assert.InRange(s.MonsterLife(2), 7900, 8100);
    }

    [Fact]
    public void With_stolen_proximal_tangibility_only_enemies_within_3_metres_hurt_the_player()
    {
        if (!HitSupports) return;
        var s = Thief("MonsterProximalTangibility1", [], Still(200 + 25, 200, Many), Still(200 + 38, 200, Many));
        double over = Stolen(s) + 31;
        s.Arrange("heal", 2.9);
        Assert.True(Taken(s, 1, 3) > 0);
        s.Arrange("heal", 3.1);
        Assert.Equal(0, Taken(s, 2, 3.2));
        To(s, 3.3, over);
        s.Arrange("heal", over);
        Assert.True(Taken(s, 2, over + 0.1) > 0);
    }

    static int Beaten(InstanceSessionPoe2 s, double at)
    {
        uint id = s.MinionIds[0];
        var minion = ((System.Collections.IList)WornStats.Get(s, "_minions")!)[0]!;
        var state = ((Array)WornStats.Get(s, "_monsterStates")!).GetValue(1)!;      // it swings from beside the minion
        state.GetType().GetField("SwingFrom")!.SetValue(state, typeof(InstanceSessionPoe2).GetMethod("MinionCell", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!.Invoke(null, [minion, at]));
        int before = s.MinionLife(id)!.Value;
        foreach (var _ in (IEnumerable<byte[]>)WornStats.Call(s, "MonsterHitMinion", 1, new Poe2Monsters.Attack(200, 200, 1000, 10, 0, 0), id, at)!) { }
        return before - s.MinionLife(id)!.Value;
    }

    [Theory]
    [InlineData("MonsterImmuneAura1")]
    [InlineData("MonsterImmuneAura2")]
    public void The_stolen_nova_makes_minions_invulnerable_for_5_of_12_seconds(string mod)
    {
        if (!HitSupports) return;
        var s = Thief(mod, ["Skeletal Warrior"], Still(207, 200, Many));
        double from = Stolen(s);
        Assert.NotEmpty(s.MinionIds);
        foreach (var (after, hurt) in new[] { (3.0, false), (4.9, false), (5.1, true), (11.9, true), (12.1, false), (16.9, false), (17.1, true) })
        {
            To(s, from + after - 0.1, from + after);
            Assert.Equal(hurt, Beaten(s, from + after) > 0);
        }
    }

    [Fact]
    public void The_stolen_healing_nova_heals_minions_and_slows_the_enemies_recovery()
    {
        if (!HitSupports) return;
        const int Beast = 10_000_000;       // the warrior's blows are nothing to it
        var s = Thief("MonsterHealingNova1", ["Skeletal Warrior"], Regenerates(210, Beast));
        s.MonsterHeals = Poe2MonsterHeals.Load(PresetWorldPoe2.Table("monster-heals.json"));
        const double next = 2 + 9;       // the first comes with the table
        To(s, 2, next - 0.1);
        uint id = s.MinionIds[0];
        int most = s.MinionLife(id)!.Value;
        WornStats.Call(s, "DamageMonsterQuietly", 1, 6_000_000, next - 0.1);
        foreach (var minion in (System.Collections.IEnumerable)WornStats.Get(s, "_minions")!) minion.GetType().GetField("Life")!.SetValue(minion, most / 2);
        (int Minion, int Monster) Life() => (s.MinionLife(id)!.Value, s.MonsterLife(1));
        To(s, next, next + 0.1);
        var before = Life();
        To(s, next + 0.1, next + 3.1);
        var after = Life();
        Assert.Equal(most * 0.055 * 3, after.Minion - before.Minion, most * 0.055 * 0.15);
        Assert.Equal(Beast * 0.02 * 0.4 * 3, after.Monster - before.Monster, Beast * 0.02 * 0.4 * InstanceSessionPoe2.ModTickSeconds);
        To(s, next + 3.1, next + 5);
        before = Life();
        To(s, next + 5, next + 8);
        after = Life();
        Assert.Equal(before.Minion, after.Minion);
        Assert.Equal(Beast * 0.02 * 3, after.Monster - before.Monster, Beast * 0.02 * InstanceSessionPoe2.ModTickSeconds);
    }
}
