using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;
using East = GameServer.Core.Tests.SkillsEastWorldPoe2;
using Hits = GameServer.Core.Tests.ItemStatWeaponOnHitPoe2Tests;
using Low = GameServer.Core.Tests.ItemStatUniqueHitsPoe2Tests;

namespace GameServer.Core.Tests;

/// <summary>What single unique weapons leave on a target or give an attack (InstanceSessionPoe2.UniqueWeaponDebuffs): each with the stat
/// and without it.</summary>
[Collection(SharedState.Name)]
public class UniqueWeaponDebuffsPoe2Tests : SharedState
{
    static bool Off => !PresetWorldPoe2.Ready || !ItemWorldPoe2.Ready || !Protocol.Poe2Build.Is100;
    static readonly (string, int) NoCritical = ("critical_strike_chance_+%", -100);
    static (string, int)[] Added(string type, int amount) => [($"attack_minimum_added_{type}_damage", amount), ($"attack_maximum_added_{type}_damage", amount)];
    static void Set(InstanceSessionPoe2 s, string field, object value) =>
        typeof(InstanceSessionPoe2).GetField(field, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(s, value);

    const string Gold = "unique_goldshaper_apply_molten_gold_on_hit_if_heavy_stunned_an_enemy_in_past_10_seconds";

    [Fact]
    public void Molten_gold_slows_and_turns_half_of_a_hit_into_fire()
    {
        if (Off) return;
        (InstanceSessionPoe2 S, double At) Of(double stunned, params (string, int)[] player)
        {
            var (s, t, _) = Low.Swing([], [NoCritical, .. Added("lightning", 1000), .. player], before: s => Set(s, "_heavyStunnedEnemyAt", stunned));
            return (s, t);
        }
        var plain = Of(0.5);
        Assert.False(plain.S.MonsterMoltenGold(0, plain.At));
        var with = Of(0.5, (Gold, 1));
        Assert.True(with.S.MonsterMoltenGold(0, with.At));
        Assert.False(Of(-20, (Gold, 1)).S.MonsterMoltenGold(0, 2));
        Assert.Equal(0.8, with.S.MonsterMoveSpeed(0, with.At) / plain.S.MonsterMoveSpeed(0, plain.At), 0.001);
        // Half of the physical, cold and lightning damage is fire now.
        var parts = DamagePoe2.From(t => t == DamageType.Fire ? 0 : t == DamageType.Chaos ? 80 : 100);
        var made = (DamagePoe2)WornStats.Call(with.S, "AsGilded", 0, parts, with.At)!;
        Assert.Equal((50.0, 150.0, 50.0, 50.0, 80.0), (made.Physical, made.Fire, made.Cold, made.Lightning, made.Chaos));
        Assert.Equal(parts, (DamagePoe2)WornStats.Call(plain.S, "AsGilded", 0, parts, plain.At)!);
        Assert.False(with.S.MonsterMoltenGold(0, with.At + 12));
    }

    [Fact]
    public void Spectral_fire_takes_the_ignite_and_bursts_with_it()
    {
        if (Off) return;
        const string Stat = "ghostflame_on_hit_duration_ms";
        (int First, int Beside, double? Held, int After, int BesideAfter) Of(params (string, int)[] player)
        {
            var s = ItemWorldPoe2.World([Low.Worn(ItemWorldPoe2.Plain("One Hand Mace")) with { InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(ItemWorldPoe2.Plain("One Hand Mace"))) }],
                monsters: ItemWorldPoe2.Dummies(Hits.Level, (205, 200), (205, 214)));
            s.CombatRandom = new ItemWorldPoe2.Always(0.5);
            foreach (var (id, v) in player) s.BonusPlayerStats[id] = v;
            double t = 1 + ItemWorldPoe2.Attack(s, 1).Seconds;
            int life = s.MonsterLife(0), beside = s.MonsterLife(1);
            WornStats.Call(s, "SpellAddDot", 0, "ignite", 1000.0, t + 5, t);
            t = Bench.Play(s, t, t + 6);
            var held = s.SpectralFire(0, t);
            var burning = (life - s.MonsterLife(0), beside - s.MonsterLife(1));
            Bench.Play(s, t, t + 3);
            return (burning.Item1, burning.Item2, held, life - s.MonsterLife(0), beside - s.MonsterLife(1));
        }
        var plain = Of();
        Assert.Null(plain.Held);
        Assert.True(plain.First > 3000 && plain.Beside == 0 && plain.After == plain.First, $"{plain}");
        var with = Of((Stat, 8000));
        Assert.Equal((0, 0), (with.First, with.Beside));
        Assert.InRange(with.Held!.Value, 4900, 5100);
        Assert.Equal((double)plain.First, with.After, 100.0);
        Assert.Equal(with.After, with.BesideAfter);
    }

    static (InstanceSessionPoe2 S, double At) Harp(int arrows, params (string, int)[] player) => HarpSeen(arrows, null, player);

    // `each`: called every tick after the last arrow.
    static (InstanceSessionPoe2 S, double At) HarpSeen(int arrows, Action<InstanceSessionPoe2>? each, params (string, int)[] player)
    {
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        var type = ItemWorldPoe2.Plain("Bow");
        (int X, int Y)[] cells = [(215, 200), (225, 200), (160, 200), (200, 240), (200, 160)];
        var s = ItemWorldPoe2.World([Low.Worn(type, ("local_unique_projectile_attacks_advance_deaths_chords", 1)) with { InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(type)) }],
            monsters: ItemWorldPoe2.Dummies(Hits.Level, cells), gems: [new SavedGem(Bench.GemOf("LightningArrowPlayer").Hash, 20, 0)]);
        s.CombatRandom = new ItemWorldPoe2.Always(0.5);
        s.Arrange("mana", 0.01, "on");
        foreach (var (id, v) in player) s.BonusPlayerStats[id] = v;
        // The sixth chord culls the first two monsters; a shot at a slain one is none.
        double at = 1;
        for (int k = 0; k < arrows; k++, at += 1.5)
        {
            int live = Enumerable.Range(0, cells.Length).First(i => s.MonsterLife(i) > 0);
            s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(live), cells[live].X, cells[live].Y), at);
            s.Handle(Convert.FromHexString("01AC00"), at + 0.01);
            for (double t = at + 0.02; t < at + 1.5; t += 1 / 61.0)
            {
                s.Tick(t);
                if (k == arrows - 1) each?.Invoke(s);
            }
        }
        return (s, at);
    }

    [Fact]
    public void Projectile_attacks_play_the_seven_chords()
    {
        if (Off) return;
        for (int k = 1; k <= 8; k++) Assert.Equal(k == 8 ? 1 : k, Harp(k).S.DeathsChords.Chord);
        bool Bleeds(InstanceSessionPoe2 s) => s.MonsterDots(0).Any(d => d.Key == "bleeding");
        int Impales(InstanceSessionPoe2 s) => ((Dictionary<int, List<(double Stored, double Until, GameServer.Core.World.DamageType Type)>>)East.Field(s, "_impales")!).GetValueOrDefault(0)?.Count ?? 0;
        var first = Harp(1);
        Assert.True(Bleeds(first.S));
        Assert.Equal(0, Impales(first.S));
        Assert.Equal(1, Impales(Harp(2).S));
        // The touches of the sixth, and two more of the seventh.
        var six = Harp(6).S;
        var seven = Harp(7).S;
        Assert.True(six.DeathsChords.Touches < 2 && seven.DeathsChords.Touches <= 3, $"{six.DeathsChords} {seven.DeathsChords}");
        Assert.Equal(0, six.MonsterLife(0));                           // a touch culls a normal monster
        Assert.Equal(0, Harp(5).S.DeathsChords.Touches);
        Assert.True(Harp(5).S.MonsterLife(0) > 0);
    }

    [Fact]
    public void The_third_chord_is_critical_the_fourth_leeches_and_the_fifth_pierces()
    {
        if (Off) return;
        (string, int) never = ("critical_strike_chance_+%", -100);
        Assert.False(Harp(2, never).S.LastAttackCritical);
        Assert.True(Harp(3).S.LastAttackCritical);
        double Leeched(int arrows)
        {
            double most = 0;
            HarpSeen(arrows, s => most = Math.Max(most, s.LeechLeft.Life), ("base_maximum_life", 100_000), ("base_life_leech_does_not_stop_at_full_life", 1));
            return most;
        }
        Assert.True(Leeched(3) == 0 && Leeched(4) > 0);
    }

    // One arrow at the first of the monsters in a line, with the arrow's kind drawn as given; what each lost, and the session.
    static (int[] Lost, InstanceSessionPoe2 S) Arrow(double drawn, int[] xs, Action<InstanceSessionPoe2>? before, params (string, int)[] player)
    {
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        var type = ItemWorldPoe2.Plain("Bow");
        var s = ItemWorldPoe2.World([ItemWorldPoe2.Item(type) with { InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(type)) }],
            monsters: ItemWorldPoe2.Dummies(Hits.Level, [.. xs.Select(x => (x, 200))]), roll: drawn);
        s.CombatRandom = new ItemWorldPoe2.Always(0.5);
        foreach (var (id, v) in player) s.BonusPlayerStats[id] = v;
        before?.Invoke(s);
        double t = 1 + ItemWorldPoe2.Attack(s, 1, x: xs[0], y: 200).Seconds;
        Bench.Play(s, t, t + 6);
        return ([.. xs.Select((_, i) => 100_000_000 - s.MonsterLife(i))], s);
    }

    [Fact]
    public void Projectiles_return_by_what_they_pierced()
    {
        if (Off) return;
        const string Times = "attack_projectiles_return_after_piercing_X_times", Broken = "arrow_projectiles_return_if_they_have_pierced_a_fully_armour_broken_target";
        (string, int) one = ("base_chance_to_pierce_%", 100), three = ("base_chance_to_pierce_%", 300);
        int[] line = [220, 240, 260];
        var plain = Arrow(0.5, line, null, NoCritical, one).Lost;
        Assert.True(plain[0] > 0 && plain[1] > 0 && plain[2] == 0, string.Join(" ", plain));
        // It pierced one: enough for 1, not for 2. On its way back it has no pierce left and ends at the next it meets, not at the one it turned at.
        Assert.Equal([2 * plain[0], plain[1], 0], Arrow(0.5, line, null, NoCritical, one, (Times, 1)).Lost);
        Assert.Equal(plain, Arrow(0.5, line, null, NoCritical, one, (Times, 2)).Lost);
        // With pierces enough it goes to the end of its flight and back, which strikes the last again too.
        var all = Arrow(0.5, line, null, NoCritical, three).Lost;
        var back = Arrow(0.5, line, null, NoCritical, ("base_chance_to_pierce_%", 900), (Times, 3)).Lost;
        Assert.Equal(all.Select(x => 2 * x), back);
        void Break(InstanceSessionPoe2 s) => East.FullyBreakArmour(s, 0, 30);
        var broken = Arrow(0.5, line, Break, NoCritical, one).Lost;
        Assert.Equal([2 * broken[0], broken[1], 0], Arrow(0.5, line, Break, NoCritical, one, (Broken, 1)).Lost);
        Assert.Equal(plain, Arrow(0.5, line, null, NoCritical, one, (Broken, 1)).Lost);
    }

    [Fact]
    public void Each_arrow_is_one_of_six()
    {
        if (Off) return;
        const string Stat = "each_arrow_fired_gains_random_perdandus_prefix";
        int[] line = [220, 240, 260];
        int[] Of(int kind, params (string, int)[] more) => Arrow((kind + 0.5) / 6, line, null, [NoCritical, (Stat, 1), .. more]).Lost;
        int Plain(int kind)
        {
            var lost = Arrow((kind + 0.5) / 6, line, null, NoCritical).Lost;
            Assert.True(lost[0] > 0 && lost[1] == 0 && lost[2] == 0);
            return lost[0];
        }
        Assert.Equal([Plain(0), Plain(0), Plain(0)], Of(0));                // Crescendo: it chains to each once
        var split = Of(1);
        Assert.True(split[0] == Plain(1) && split[1] > 0, string.Join(" ", split));   // Splinter: it splits towards those near
        Assert.Equal([2 * Plain(2), 2 * Plain(2), 2 * Plain(2)], Of(2));    // Reversing: through all, and back
        for (int kind = 3; kind < 6; kind++) Assert.Equal([Plain(kind), 0, 0], Of(kind));
        // Diamond: 200 % of the damage by a critical hit are 260 with 60 more of the bonus.
        (string, int) always = ("critical_strike_chance_+%", 1_000_000);
        int[] critical = Arrow(3.5 / 6, line, null, always, (Stat, 0)).Lost, diamond = Arrow(3.5 / 6, line, null, always, (Stat, 1)).Lost;
        Assert.Equal(1.3, diamond[0] / (double)critical[0], 0.02);
        // Blunt: seven times the stun buildup.
        double Stun(double drawn, params (string, int)[] more)
        {
            var s = Arrow(drawn, line, x => x.StunBar = true, [NoCritical, .. more]).S;
            return s.MonsterStunShare(0);
        }
        // Covetous: 600 % rarity for what it kills.
        double Rarity(double drawn, params (string, int)[] more) => Arrow(drawn, line, x => x.SetMonsterLife(0, 1), [NoCritical, .. more]).S.LastDrop!.ItemRarity / 100.0 + 1;
        Assert.Equal(Poe2ItemFind.PlayerRarityFactor(600), Rarity(4.5 / 6, (Stat, 1)) / Rarity(4.5 / 6), 0.01);
        Assert.Equal(1, Rarity(3.5 / 6, (Stat, 1)) / Rarity(3.5 / 6), 0.001);
        double none = Stun(5.5 / 6);
        Assert.True(none > 0);
        Assert.Equal(7.0, Stun(5.5 / 6, (Stat, 1)) / none, 0.1);
    }

    [Fact]
    public void Exposure_on_hit_has_the_items_size()
    {
        if (Off) return;
        int Of(params (string, int)[] stats) => Bench.Strike(Bench.Scenes["plain"] with { Roll = 0.4 }, stats.ToDictionary(x => x.Item1, x => x.Item2), "FireballPlayer") is var use
            ? use.Session.MonsterExposure(0, Poe2DamageType.Cold, use.At) : 0;
        Assert.Equal((0, 55), (Of(), Of(("all_exposure_on_hit_magnitude", 55))));
    }

    [Fact]
    public void Life_is_sacrificed_for_the_last_bolt()
    {
        if (Off) return;
        const string Stat = "consume_X_life_instead_of_last_crossbow_bolt";
        (int Bolts, int Lost) Of(int bolts, int life, params (string, int)[] stats)
        {
            var (s, t) = Bench.Enter(Bench.Scenes["plain"], stats.Append(("base_maximum_life", 1000)).ToDictionary(x => x.Item1, x => x.Item2));
            ((Dictionary<uint, int>)WornStats.Get(s, "_bolts")!)[5] = bolts;
            s.SetPools(life: life);
            bool kept = (bool)WornStats.Call(s, "LifeForLastBolt", 5u, t)!;
            return (kept ? bolts : bolts - 1, life - s.PlayerLife);
        }
        Assert.Equal((0, 0), Of(1, 900));
        Assert.Equal((1, 300), Of(1, 900, (Stat, 300)));
        Assert.Equal((1, 0), Of(2, 900, (Stat, 300)));
        Assert.Equal((0, 0), Of(1, 300, (Stat, 300)));
    }

    [Fact]
    public void Dagger_projectiles_chain_from_bleeding_targets()
    {
        if (Off) return;
        const string Stat = "dagger_skill_projectiles_always_chain_from_bleeding_enemies";
        bool Chains(string gem, bool bleeds, params (string, int)[] stats)
        {
            var (s, t) = Bench.Enter(Bench.Scenes["plain"], stats.ToDictionary(x => x.Item1, x => x.Item2));
            if (bleeds) s.BleedMonster(0, 10, 50, t);
            var g = Bench.GemOf(gem);
            var use = Activator.CreateInstance(typeof(InstanceSessionPoe2).GetNestedType("AttackUse", System.Reflection.BindingFlags.NonPublic)!, 0u, g, g.Levels[0].Combat, new AttackPoe2(1, 1, 1000, 100), new SkillModifiers(), false);
            return (bool)WornStats.Call(s, "ChainsFreely", use, 0, t + 0.01)!;
        }
        string dagger = PresetWorldPoe2.Gems.Gems.First(g => g.Name == "Ethereal Knives").Effect.Id;
        Assert.Equal((true, false, false, false), (Chains(dagger, true, (Stat, 1)), Chains(dagger, true), Chains(dagger, false, (Stat, 1)), Chains("LightningArrowPlayer", true, (Stat, 1))));
        // From it the projectile goes on without spending a chain, and with no target near it stops.
        var on = ProjectileContinuationPoe2.Fixed();
        Assert.Equal((ProjectileContinuationPoe2.Step.Chain, ProjectileContinuationPoe2.Step.Chain, ProjectileContinuationPoe2.Step.Stop, ProjectileContinuationPoe2.Step.Stop),
            (on.Next(true, chainFree: true), on.Next(true, chainFree: true), on.Next(false, chainFree: true), on.Next(true)));
    }
}
