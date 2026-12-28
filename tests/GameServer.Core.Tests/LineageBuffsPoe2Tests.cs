using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The lineage supports of InstanceSessionPoe2.LineageBuffs.cs: each in a fight with it and without it.</summary>
public class LineageBuffsPoe2Tests(Xunit.Abstractions.ITestOutputHelper output) : SkillSurveyKitPoe2
{

    [Theory]
    [InlineData("Mace Strike")]
    [InlineData("Ice Nova")]
    public void Voranas_Siege_strikes_the_isolated_harder(string skill)
    {
        if (!HitSupports) return;
        const string support = "Vorana's Siege";
        int edge = (int)InstanceSessionPoe2.AreaCells(InstanceSessionPoe2.IsolatedRadius);
        double Fight(string? with, int apart) => Dealt(Leveled(skill, with, 1, Still(205, 200, Many), Still(205 + apart, 200, Many)));
        Assert.Equal(1, Fight(support, edge) / Fight(null, edge), 0.01);
        Assert.Equal(1.25, Fight(support, edge + 1) / Fight(null, edge + 1), 0.01);
        Assert.Equal(Math.Floor(100 * Math.Sqrt(1.35)) / 100, SupportsPoe2.Modifiers(GemNamed(skill), [(GemNamed(support), 1)]).RadiusMultiplier, 6);
        SupportProof.Of(support, "base_skill_area_of_effect_+%", "support_voranas_siege_hit_damage_+%_final_vs_isolated_enemies");
    }

    [Fact]
    public void Uruks_Smelting_opens_the_broken_for_good()
    {
        if (!HitSupports) return;
        const string support = "Uruk's Smelting";
        double Fight(string? with, int times)
        {
            var s = WithMana(Leveled("Mace Strike", with, 1, Armoured(1_000)));
            for (int k = 0; k < times; k++)
            {
                Assert.False(s.MonsterArmourFullyBroken(0, 0.45 + 20 * k));      // the last break is over
                BreakBy(s, 1_000_000, 0.45 + 20 * k);
                Assert.True(s.MonsterArmourFullyBroken(0, 0.45 + 20 * k));
                s.Tick(20 * k + 19);
            }
            return Lost(s, 140);
        }
        double plain = Fight(null, 0);
        Assert.Equal(1, Fight(null, 3) / plain, 0.01);
        foreach (var (times, more) in new[] { (0, 1.0), (1, 1.05), (3, 1.15), (4, 1.2), (6, 1.2) }) Assert.Equal(more, Fight(support, times) / plain, 0.012);
        int Amount(string? with) { var s = Leveled("Mace Strike", with, 1, Armoured(100_000)); BreakBy(s, 1_000, 0.5); return Broken(s); }
        Assert.Equal((3000, 5100), (Amount(null), Amount(support)));     // three times as much on a normal monster
        SupportProof.Of(support, "support_demolisher_physical_damage_taken_+%_on_fully_armour_breaking_up_to_20%", "support_increased_armour_break_armour_break_amount_+%_final");
    }

    [Fact]
    public void Styrns_Ferocity_crushes_and_breaks_the_crushed()
    {
        if (!HitSupports) return;
        const string support = "Styrn's Ferocity";
        // A shield skill that hits once with physical damage alone: not Shield Charge, whose second stat set hits the one its first has crushed.
        string skill = SkillFor(support, g => g.Effect.Is("Attack") && g.Effect.Sets is { Count: 1 } && Lost(WithMana(Leveled(g.Name, null, 1, Armoured(0))), 0.5, 4) > 200);
        output.WriteLine(skill);
        double[] Fight(string? with, int armour, out int[] broken)
        {
            var s = WithMana(Leveled(skill, with, 1, Armoured(armour)));
            List<double> lost = [];
            List<int> held = [];
            foreach (double at in new[] { 0.5, 5.0, 40.0 })
            {
                s.Arrange("tp", at - 0.05, "200", "200");
                lost.Add(Lost(s, at, 4));
                Assert.Equal(with is not null, s.BuffsOn(s.MonsterId(0)).Contains("crushed"));
                held.Add(Broken(s));
            }
            broken = [.. held];
            return [.. lost];
        }
        var (plain, with) = (Fight(null, 0, out _), Fight(support, 0, out _));
        output.WriteLine(string.Join(" ", plain) + " | " + string.Join(" ", with));
        Assert.Equal([1, 1.15, 1], with.Select((l, k) => Math.Round(l / plain[k], 2)));
        // With armour, a tenth of the physical damage taken; none by the hit that crushes it.
        // What the skill breaks of itself is in both.
        Fight(null, 1_000_000, out int[] own);
        var armoured = Fight(support, 1_000_000, out int[] broken);
        output.WriteLine($"armoured {string.Join(" ", armoured)}: broken {string.Join(" ", broken)}, without {string.Join(" ", own)}");
        Assert.Equal(own[0], broken[0]);
        Assert.Equal(3 * armoured[1] / 10, broken[1] - own[1], 3.0);     // three times as much on a normal monster
        SupportProof.Of(support, "support_knights_ferocity_crush_on_hit_ms", "crushed_target_%_physical_damage_taken_as_armour_break");
    }

    // "Physical taken by Crushed targets Breaks Armour": a bleeding's too, a tenth of it, three times as much on a normal monster; no other type's.
    [Theory]
    [InlineData("bleeding", 1003, true)]
    [InlineData("bleeding", 23, true)]          // less than a point of armour a tick
    [InlineData("ignite", 1003, false)]
    [InlineData("bleeding", 1003, false, false)]
    public void Styrns_Ferocity_breaks_by_physical_damage_over_time(string dot, int perSecond, bool breaks, bool crushed = true)
    {
        if (!HitSupports) return;
        var s = Leveled("Shield Charge", "Styrn's Ferocity", 1, Armoured(1_000_000));
        if (crushed) WornStats.Call(s, "CrushMonster", First, 0, 0.5);
        int life = s.MonsterLife(0);
        WornStats.Call(s, "SpellAddDot", 0, dot, (double)perSecond, 4.5, 0.5, dot);
        To(s, 0.52, 6);
        int lost = life - s.MonsterLife(0);
        Assert.InRange(lost, perSecond * 3.9, perSecond * 9.4);       // twice while it moves
        if (breaks) Assert.InRange(Broken(s), 3 * (lost / 10.0 - 1) - 0.1, 3 * lost / 10.0 + 0.1);
        else Assert.Equal(0, Broken(s));
    }

    // The shield skill at 0.5, and a hit that is blocked while it goes on (or after it).
    static InstanceSessionPoe2 Blocking(string? support, double at)
    {
        var s = Equipped("Resonating Shield", support, ["Mace Strike"], Still(205, 200, Many));
        // A mace of one hand beside the shield.
        string mace = PresetWorldPoe2.Items.Values.Where(t => t.ClassName == "One Hand Mace" && Poe2Items.IsGearBase(t)).OrderByDescending(t => t.DropLevel).ThenBy(t => t.Row).First().Id;
        Assert.True(s.Arrange("wear", 0.2, $"{mace} + {BestFor(GemNamed("Resonating Shield"))}").Result.Ok);
        s.BonusPlayerStats["additional_block_%"] = 100;
        s.BonusPlayerStats["maximum_block_chance_override"] = 100;
        s.BonusPlayerStats["base_maximum_life"] = 100_000;
        WornStats.Call(s, "ForgetCombatStats");
        WithMana(s);
        s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 205, 200), 0.5);
        s.Handle(Release, 0.52);
        To(s, 0.53, at);
        return s;
    }

    [Fact]
    public void Styrns_Mountain_rewards_a_block_and_holds_the_poise()
    {
        if (!HitSupports) return;
        const string support = "Styrn's Mountain";
        double Strike(string? with, double blockAt, double strikeAt)
        {
            var s = Blocking(with, blockAt);
            Assert.Equal(blockAt < 1, blockAt < AttackFreeAt(s));
            WornStats.Call(s, "DamagePlayer", BlowOf(100), blockAt, 0, true);
            Assert.Equal(InstanceSessionPoe2.DefenceOutcome.Blocked, s.LastDefence);
            To(s, blockAt, strikeAt);
            s.Arrange("tp", strikeAt, "200", "200");
            int life = s.MonsterLife(0);
            s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(1), s.MonsterId(0), 205, 200), strikeAt);
            s.Handle(Release, strikeAt + 0.02);
            To(s, strikeAt + 0.03, strikeAt + 1.5);
            return life - s.MonsterLife(0);
        }
        double plain = Strike(null, 0.6, 2.5);
        Assert.True(plain > 50);
        Assert.Equal(1.2, Strike(support, 0.6, 2.5) / plain, 0.012);
        Assert.Equal(1, Strike(support, 2.4, 2.5) / Strike(null, 2.4, 2.5), 0.012);     // blocked, but not in its action
        Assert.Equal(1, Strike(support, 0.6, 5.5) / Strike(null, 0.6, 5.5), 0.012);     // no longer recently
        // How many equal hits it takes until the player is heavily stunned, in the action.
        int Hits(string? with, double at)
        {
            var s = Blocking(with, at);
            // Every hit gets through now, and builds up.
            s.BonusPlayerStats.Remove("additional_block_%");
            s.BonusPlayerStats.Remove("maximum_block_chance_override");
            WornStats.Call(s, "ForgetCombatStats");
            s.StunMessages = true;
            s.PlayerHeavyStunnableOverride = true;
            s.StunRandom = new InTurn(0.9999);
            for (int n = 1; n < 2_000; n++)
            {
                WornStats.Set(s, "_playerLife", 50_000);
                Struck(s, 10, at);
                if ((bool)((StunPoe2.Poise)Hidden(s, "_playerPoise")!).HeavyStunned(at)) return n;
            }
            return 0;
        }
        int own = Hits(null, 0.6);
        output.WriteLine($"{plain}; {own} hits, {Hits(support, 0.6)} with it, {Hits(support, 2.4)} after the action");
        Assert.True(own > 20);
        Assert.Equal(1.25, Hits(support, 0.6) / (double)own, 1.0 / own);
        Assert.Equal(Hits(null, 2.4), Hits(support, 2.4));
        SupportProof.Of(support, "knights_legacy_non_active_blocking_melee_skill_damage_+%_final_to_grant_if_active_blocked_with_supported_skills_recently",
            "support_knights_legacy_heavy_stun_threshold_+%_final_while_performing_action");
    }

    [Fact]
    public void Vruuns_Inevitability_widens_with_each_Combo()
    {
        if (!HitSupports) return;
        const string support = "Vruun's Inevitability";
        // How far from the player's own place its area reaches, in cells.
        int Reach(string skill, string? with, int combo)
        {
            var s = WithMana(Leveled(skill, with, 1, [.. Enumerable.Range(3, 60).Select(k => Still(200 + k, 200, Many))]));
            GiveCombo(s, First, combo, 0.45);
            s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 203, 200), 0.5);
            s.Handle(Release, 0.52);
            To(s, 0.53, 2.5);
            return Enumerable.Range(0, 60).Where(i => s.MonsterLife(i) < Many).Select(i => i + 3).DefaultIfEmpty().Max();
        }
        string skill = SkillFor(support, g => g.Effect.Is("Area") && !g.Effect.Is("Travel") && Reach(g.Name, null, 0) is >= 12 and < 55);
        var reached = new[] { Reach(skill, null, 0), Reach(skill, null, 10), Reach(skill, support, 0), Reach(skill, support, 10) };
        output.WriteLine($"{skill}: {string.Join(" ", reached)}");
        Assert.Equal((reached[0], reached[0]), (reached[1], reached[2]));
        Assert.True(reached[3] > reached[0]);
        int Area(string? with, int combo)
        {
            var s = Leveled(skill, with, 1, Still(205, 200, Many));
            GiveCombo(s, First, combo, 0.5);
            WornStats.Call(s, "ExpendCombo", First, 0.5);
            return (int)WornStats.Call(s, "AreaOfCombo", First, s.GemModifiers(First))!;
        }
        Assert.Equal((0, 0, 6, 60), (Area(null, 5), Area(support, 0), Area(support, 1), Area(support, 10)));
        Assert.Equal((0, 10), ((int)WornStats.Call(Leveled(skill, null, 1), "ComboMost", First)!, (int)WornStats.Call(Leveled(skill, support, 1), "ComboMost", First)!));
        SupportProof.Of(support, "area_of_effect_+%_per_combo_stack", "skill_maximum_number_of_combo_stacks");
    }

    [Theory]
    [InlineData("Lightning Arrow")]
    [InlineData("Fireball")]
    public void Innocences_Ambition_pierces_one_ignited_enemy_and_gains_fire(string skill)
    {
        if (!HitSupports) return;
        const string support = "Innocence's Ambition";
        double[] Fight(string? with, bool ignited)
        {
            var s = WithMana(Leveled(skill, with, 1, [.. Enumerable.Range(0, 3).Select(k => Still(215 + 14 * k, 200, Many))]));
            if (ignited) for (int i = 0; i < 3; i++) Run(WornStats.Call(s, "ApplyBuff", s.MonsterId(i), "ignited", 9.0, 0.45, 0u, null, null, null));
            s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 215, 200), 0.5);
            s.Handle(Release, 0.52);
            To(s, 0.53, 4);
            return [.. Enumerable.Range(0, 3).Select(i => (double)(Many - s.MonsterLife(i)))];
        }
        var (plain, off, with) = (Fight(null, true), Fight(support, false), Fight(support, true));
        output.WriteLine(string.Join(" ", plain) + " | " + string.Join(" ", off) + " | " + string.Join(" ", with));
        Assert.Equal(plain, off);                         // nobody ignited: nothing
        Assert.True(with[1] - plain[1] > 24);             // 20 to 30, times the skill's effectiveness
        if (skill == "Fireball") Assert.Equal([666, 333, 0, 666 + 25, 666 + 50, 333 + 25], [.. plain, .. with]);     // with the second's explosion on all three
        // "Cannot Ignite".
        bool Ignites(string? support)
        {
            var s = WithMana(Leveled("Fireball", support, 1, Still(205, 200, 4_000)));
            WornStats.Set(s, "_random", new Middle(0));
            Lost(s, 0.5);
            return s.BuffsOn(s.MonsterId(0)).Contains("ignited");
        }
        Assert.Equal((true, false), (Ignites(null), Ignites(support)));
        SupportProof.Of(support, "never_ignite", "flamepierce_pierce_one_ignited_enemy", "flamepierce_minimum_added_fire_damage_if_pierced_ignited_enemy", "flamepierce_maximum_added_fire_damage_if_pierced_ignited_enemy");
    }

    [Fact]
    public void The_projectiles_way_pierces_one_ignited_and_forks_from_one_frozen()
    {
        if (!HitSupports) return;
        var arrow = GemNamed("Lightning Arrow");
        ProjectileContinuationPoe2 Of(string support) => ProjectileContinuationPoe2.Of(SupportsPoe2.Modifiers(arrow, [(GemNamed(support), 1)]), _ => 0, _ => false, () => 0);
        var flame = Of("Innocence's Ambition");
        Assert.Equal(ProjectileContinuationPoe2.Step.Pierce, flame.Next(false, ignited: true));
        Assert.Contains(ProjectileContinuationPoe2.PiercedIgnited, flame.HitConditions);
        Assert.NotEqual(ProjectileContinuationPoe2.Step.Pierce, flame.Next(false, ignited: true));   // one only
        Assert.NotEqual(ProjectileContinuationPoe2.Step.Pierce, Of("Innocence's Ambition").Next(false));
        var frost = Of("Sin's Lament");
        Assert.Equal(ProjectileContinuationPoe2.Step.Fork, frost.Next(false, frozen: true));
        Assert.Contains(ProjectileContinuationPoe2.ForkedFromFrozen, frost.HitConditions);
        Assert.NotEqual(ProjectileContinuationPoe2.Step.Fork, frost.Next(false, frozen: true));
        Assert.NotEqual(ProjectileContinuationPoe2.Step.Fork, Of("Sin's Lament").Next(false));
    }

    [Fact]
    public void Sins_Lament_forks_from_one_frozen_enemy_and_gains_cold()
    {
        if (!HitSupports) return;
        const string support = "Sin's Lament";
        // Behind the first, to both sides of its line, where a fork flies.
        (double First, double[] Behind) Fight(string? with, bool frozen)
        {
            var s = WithMana(Leveled("Fireball", with, 1, [Still(215, 200, Many), .. Enumerable.Range(0, 8).SelectMany(k => new[] { Still(240, 204 + 4 * k, Many), Still(240, 196 - 4 * k, Many) })]));
            if (frozen)
            {
                object a = AilmentOf.Invoke(s, [0])!;
                (a.GetType().GetField("FrozenUntil") is { } f ? (Action<object>)(v => f.SetValue(a, v)) : v => a.GetType().GetProperty("FrozenUntil")!.SetValue(a, v))(9.0);
                Assert.True(s.IsMonsterFrozen(0, 1));
            }
            s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 215, 200), 0.5);
            s.Handle(Release, 0.52);
            To(s, 0.53, 4);
            return (Many - s.MonsterLife(0), [.. Enumerable.Range(1, 16).Select(i => (double)(Many - s.MonsterLife(i))).Where(l => l > 0)]);
        }
        var (plain, off, with) = (Fight(null, true), Fight(support, false), Fight(support, true));
        output.WriteLine($"{plain.First} {string.Join(" ", plain.Behind)} | {off.First} {string.Join(" ", off.Behind)} | {with.First} {string.Join(" ", with.Behind)}");
        Assert.Equal((0, 0), (plain.Behind.Length, off.Behind.Length));
        Assert.True(with.Behind.Length >= 2);
        // Each of the two: the bolt and its explosion, each with 40 to 60 cold more.
        Assert.Equal(plain.First + 100, with.Behind.Max(), 1.0);
        // "Cannot Freeze".
        Assert.Equal((true, false), (Inflicted("Fireball", null, Poe2DamageType.Cold).Frozen, Inflicted("Fireball", support, Poe2DamageType.Cold).Frozen));
        SupportProof.Of(support, "never_freeze", "freezefork_fork_once_on_hitting_frozen_enemy", "freezefork_minimum_added_cold_damage_if_forked_from_frozen_enemy", "freezefork_maximum_added_cold_damage_if_forked_from_frozen_enemy");
    }

    [Fact]
    public void Vilentas_Propulsion_gives_cast_speed_to_the_projectile()
    {
        if (!HitSupports) return;
        const string support = "Vilenta's Propulsion";
        double Speed(string? with, int castSpeed)
        {
            var s = Leveled("Fireball", with, 1, Still(205, 200, Many));
            if (castSpeed != 0) { s.BonusPlayerStats["base_cast_speed_+%"] = castSpeed; WornStats.Call(s, "ForgetCombatStats"); }
            return s.GemModifiers(First).ProjectileSpeedMultiplier;
        }
        output.WriteLine($"{Speed(null, 40)} {Speed(support, 0)} {Speed(support, 40)} {Speed(support, 41)}");
        Assert.Equal((1, 1, 1.3, 1.3), (Speed(null, 40), Speed(support, 0), Speed(support, 40), Speed(support, 41)));
        SupportProof.Of(support, "cast_speed_additive_modifiers_also_apply_to_projectile_speed_at_%_value");
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Siones_Temper_piles_up_wildshards_until_they_fly()
    {
        if (!HitSupports) return;
        const string support = "Sione's Temper";
        // The roll is the client's own, of the action's number: so by how often, for each count of stacks.
        var s = WithMana(Leveled("Essence Drain", support, 1, Still(212, 200, Many)));
        var tries = new int[7];
        var circles = new int[7];
        int held = 0;
        for (int k = 0; k < 1_500; k++)
        {
            Lost(s, 0.5 + 2 * k, 1.9);
            held++;                                     // the cast's own
            bool circle = s.LastRelease!.Value.Points.Length == 9;
            Assert.True(circle || s.LastRelease!.Value.Points.Length == 1);
            tries[held]++;
            if (circle) { circles[held]++; held = 0; }
            Assert.Equal(held, s.WildshardsOf(First));
        }
        output.WriteLine(string.Join(" ", tries.Zip(circles, (t, c) => $"{c}/{t}")));
        for (int n = 1; n <= 3; n++) Assert.Equal(0.2 * n, circles[n] / (double)tries[n], 0.06);
        Assert.Equal(tries[5], circles[5]);              // 100 % at five
        SupportProof.Of(support, "gain_X_wildshard_stacks_on_cast", "spell_skill_%_chance_to_fire_8_additional_projectiles_in_nova_per_wildshard_stack");
    }

    [Fact]
    public void Seraphs_Heart_makes_a_hit_meet_ninety_percent()
    {
        if (!HitSupports) return;
        const string support = "Seraph's Heart";
        int Taken(string? with, double roll)
        {
            var s = Second("Mace Strike", "Herald of Ash", with, [], Still(205, 200, Many));
            s.CombatRandom = new Middle(roll);
            s.ChargeRandom = new InTurn(roll);
            s.BonusPlayerStats["physical_damage_taken_%_as_fire"] = 100;
            s.BonusPlayerStats["base_fire_damage_resistance_%"] = -s.PlayerResistance(Poe2DamageType.Fire, 0.5);
            WornStats.Call(s, "ForgetCombatStats");
            WornStats.Call(s, "PlayerHitTaken", 0, BlowOf(1_000), 1_000, 0.5);
            return (int)WornStats.Call(s, "HitPart", Poe2DamageType.Fire)!;
        }
        Assert.Equal((1_000, 100, 1_000), (Taken(null, 0.19), Taken(support, 0.19), Taken(support, 0.21)));
        SupportProof.Of(support, "support_seraphs_heart_enemy_hits_%_chance_to_treat_all_resistances_as_90%");
    }

    [Fact]
    public void Her_Declaration_intimidates_who_comes_near()
    {
        if (!HitSupports) return;
        const string support = "Her Declaration";
        bool[] Fight(string? with)
        {
            var s = Second("Mace Strike", "Herald of Ash", with, [], Still(300, 200, Many));
            bool Now(double t) { s.Tick(t); return s.BuffsOn(s.MonsterId(0)).Contains("intimidated"); }
            bool far = Now(0.5);
            s.Arrange("tp", 1, "290", "200");
            var near = (Now(1.1), Now(4.9), Now(5.3));
            s.Arrange("tp", 6, "200", "200");
            bool away = Now(6.1);
            s.Arrange("tp", 7, "290", "200");
            return [far, near.Item1, near.Item2, near.Item3, away, Now(7.1)];
        }
        Assert.All(Fight(null), Assert.False);
        Assert.Equal([false, true, true, false, false, true], Fight(support));
        SupportProof.Of(support, "support_mothers_declaration_intimidate_enemies_when_they_enter_your_presence_base_duration_ms");
    }

    [Fact]
    public void Arbiters_Reach_guards_the_allies_every_six_seconds()
    {
        if (!HitSupports) return;
        const string support = "Arbiter's Reach";
        int[] Fight(string? with)
        {
            var s = Second("Mace Strike", "Herald of Ash", with, ["Skeletal Warrior"], Still(900, 900, Many));
            object ally = ((System.Collections.IList)Hidden(s, "_minions")!)[0]!;
            double given = 0.1;
            for (; given < 3 && (int)Read(ally, "Guard") == 0; given += Frame) s.Tick(given);
            int first = (int)Read(ally, "Guard");
            ally.GetType().GetField("Guard")!.SetValue(ally, 0);
            To(s, given, given + 5.8);
            int before = (int)Read(ally, "Guard");
            To(s, given + 5.8, given + 6.2);
            return [first, before, (int)Read(ally, "Guard"), Math.Min(s.Sheet.MaximumLife / 10, 2 * (int)Read(ally, "MaximumLife"))];
        }
        Assert.Equal([0, 0, 0], Fight(null)[..3]);
        var with = Fight(support);
        Assert.True(with[3] > 0);
        Assert.Equal([with[3], 0, with[3]], with[..3]);
        SupportProof.Of(support, "support_mothers_ward_base_duration_ms");
    }

    // A crossbow's gem only switches to its ammunition, the shot is a skill of its own (InstanceSessionPoe2.Ammunition.cs): the
    // ammunition in use at 1.5 with that many bolts, and its shot's id.
    static uint Loaded(InstanceSessionPoe2 s, int bolts)
    {
        s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 230, 200), 0.5);
        s.Handle(Release, 0.52);
        To(s, 0.53, 1.5);
        Bolts(s)[First] = bolts;
        uint shot = s.NextAmmoUse(First);
        Assert.NotEqual(First, shot);
        return shot;
    }

    [Fact]
    public void Arjuns_Medal_loads_every_crossbow_skill_on_a_killing_blow()
    {
        if (!HitSupports) return;
        const string support = "Arjun's Medal", rounds = "Armour Piercing Rounds";
        (int Own, int Other) Fight(string? with, double roll, bool kills)
        {
            var s = WithMana(Equipped(rounds, with, ["Permafrost Bolts"], Still(230, 200, kills ? 1 : Many)));
            s.ChargeRandom = new InTurn(roll);
            uint shot = Loaded(s, 5);
            Bolts(s)[InstanceGemsPoe2.GemSkillId(1)] = 0;
            s.Handle(PresetWorldPoe2.UseOn(shot, s.MonsterId(0), 230, 200), 1.5);
            s.Handle(Release, 1.52);
            To(s, 1.53, 2.5);
            return (Bolts(s)[First], Bolts(s)[InstanceGemsPoe2.GemSkillId(1)]);
        }
        Assert.Equal((4, 0), Fight(null, 0, true));
        Assert.Equal((5, 1), Fight(support, 0.249, true));
        Assert.Equal((4, 0), Fight(support, 0.251, true));
        Assert.Equal((4, 0), Fight(support, 0, false));
        SupportProof.Of(support, "chance_to_load_a_bolt_on_killing_an_enemy_%");
    }

    // The client's switch fills an ammunition without bolts only (0x14211e5be), never used before or not.
    [Fact]
    public void A_bolt_loaded_before_the_first_use_is_what_the_first_switch_finds()
    {
        if (!HitSupports) return;
        uint other = InstanceGemsPoe2.GemSkillId(1);
        (int Killed, int Switched, int Clip) Fight(string? with)
        {
            var s = WithMana(Equipped("Armour Piercing Rounds", with, ["Galvanic Rounds"], Still(230, 200, 1)));
            s.ChargeRandom = new InTurn(0);
            uint shot = Loaded(s, 5);
            s.Handle(PresetWorldPoe2.UseOn(shot, s.MonsterId(0), 230, 200), 1.5);
            s.Handle(Release, 1.52);
            To(s, 1.53, 2.5);
            int killed = s.LoadedBolts(other);
            s.Handle(PresetWorldPoe2.UseAt(other, 20, 0), 2.5);
            s.Handle(Release, 2.52);
            To(s, 2.53, 3.5);
            Assert.Equal(other, s.ActiveAmmo);
            return (killed, s.LoadedBolts(other), (int)WornStats.Call(s, "ClipOf", other, 3.5)!);
        }
        var plain = Fight(null);
        Assert.True(plain.Clip > 1);
        Assert.Equal((0, plain.Clip), (plain.Killed, plain.Switched));
        var with = Fight("Arjun's Medal");
        Assert.Equal((1, 1), (with.Killed, with.Switched));
    }

    // Full at its first switch, as Hailstorm Rounds with the same stat (0x141c7f643 and the action's flag); from then on the dodge alone loads.
    [Fact]
    public void Rathas_Assault_reloads_by_the_dodge_only()
    {
        if (!HitSupports) return;
        const string support = "Ratha's Assault", rounds = "Armour Piercing Rounds";
        int Full(string? with) { var s = Equipped(rounds, with, [], Still(230, 200, Many)); WornStats.Call(s, "LoadBolts", First, 1000, 0.5); return s.LoadedBolts(First); }
        Assert.Equal(3, Full(support) - Full(null));
        (int First, int Used, int Dodged, int Shot) Fight(string? with)
        {
            var s = WithMana(Equipped(rounds, with, [], Still(230, 200, Many)));
            s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 230, 200), 0.5);
            s.Handle(Release, 0.52);
            To(s, 0.53, 1.5);
            int first = s.LoadedBolts(First);
            Bolts(s)[First] = 0;
            s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 230, 200), 1.5);
            s.Handle(Release, 1.52);
            To(s, 1.53, 4);
            int used = s.LoadedBolts(First);
            s.Handle(PresetWorldPoe2.UseAt(Poe2StartingSkills.DodgeRollId, 0, 20), 4);
            s.Handle(Release, 4.02);
            To(s, 4.03, 4.8);
            int dodged = s.LoadedBolts(First);
            s.Handle(PresetWorldPoe2.UseOn(s.NextAmmoUse(First), s.MonsterId(0), 230, 200), 5);
            s.Handle(Release, 5.02);
            To(s, 5.03, 6);
            return (first, used, dodged, s.LoadedBolts(First));
        }
        Assert.Equal((Full(null), Full(null), Full(null), Full(null) - 1), Fight(null));
        Assert.Equal((Full(support), 0, 4, 3), Fight(support));      // what the dodge loads is shot
        SupportProof.Of(support, "active_skill_cannot_manually_reload", "crossbow_load_x_bolts_on_dodge", "support_double_barrel_number_of_crossbow_bolts_+");
    }

    [Theory]
    [InlineData("Ratha's Assault", 1.1)]
    [InlineData("Streamlined Rounds", 1.2)]
    public void A_support_of_bolts_raises_the_mana_a_shot_takes(string support, double multiplier)
    {
        if (!HitSupports) return;
        int Paid(string? with)
        {
            var s = Leveled("High Velocity Rounds", with, 1, Still(230, 200, Many));
            s.BonusPlayerStats["base_maximum_mana"] = 20_000;
            WornStats.Call(s, "ForgetCombatStats");
            s.Tick(0.49);
            uint shot = Loaded(s, 5);
            WornStats.Set(s, "_playerMana", 5000);
            s.Handle(PresetWorldPoe2.UseOn(shot, s.MonsterId(0), 230, 200), 1.5);
            int paid = 5000 - (int)WornStats.Get(s, "_playerMana")!;
            s.Handle(Release, 1.52);
            To(s, 1.53, 2.5);
            Assert.Equal(4, Bolts(s)[First]);      // it fired
            return paid;
        }
        var (plain, dear) = (Paid(null), Paid(support));
        output.WriteLine($"{plain} {dear}");
        Assert.Equal(53, plain);      // the shot's own at level 20
        if (Protocol.Poe2Build.Is101 && support == "Streamlined Rounds") multiplier = 1;      // client 1.0.1 took its cost away
        Assert.Equal((int)(plain * multiplier), dear);
        SupportProof.Of(support, SupportProof.Cost);
    }

    [Fact]
    public void Medveds_Felling_pays_life_for_speed_and_Rage()
    {
        if (!HitSupports) return;
        const string support = "Medved's Felling";
        (int Life, double Seconds, int Rage) Fight(string? with, int rage, int life = 0)
        {
            var s = Leveled("Mace Strike", with, 1, Still(205, 200, Many));
            Rage(s, rage);
            WornStats.Set(s, "_rageHeldUntil", 100.0);
            if (life > 0) WornStats.Set(s, "_playerLife", life);
            int before = s.PlayerLife;
            s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 205, 200), 0.5);
            int lost = before - s.PlayerLife;
            double seconds = AttackFreeAt(s) - 0.5;
            s.Handle(Release, 0.52);
            To(s, 0.53, 2.5);
            return (lost, seconds, s.CurrentRage - rage);
        }
        int maximum = Leveled("Mace Strike", support, 1).Sheet.MaximumLife;
        var plain = Fight(null, 12);
        var with = Fight(support, 12);
        Assert.Equal((0, 0), (plain.Life, plain.Rage));
        Assert.Equal((maximum * 2 / 100, 6), (with.Life, with.Rage));   // a fifth of 30
        Assert.Equal(1.1, plain.Seconds / with.Seconds, 0.02);
        Assert.Equal((0, 0), (Fight(support, 4).Life, Fight(support, 4).Rage));
        var poor = Fight(support, 12, maximum * 2 / 100);
        Assert.Equal((0, 0), (poor.Life, poor.Rage));
        Assert.Equal(1, plain.Seconds / poor.Seconds, 0.02);
        SupportProof.Of(support, "support_medveds_felling_gain_x%_of_maximum_rage_on_melee_hit", "support_medveds_felling_lose_x%_of_life_per_5_rage_on_skill_use", "support_medveds_felling_attack_speed_+%_per_5_rage");
    }

    [Fact]
    public void Uhtreds_Rite_overflows_for_the_cooldown_and_saves_mana()
    {
        if (!HitSupports) return;
        const string support = "Uhtred's Rite";
        string skill = SkillFor(support, g => g.Effect.Is("Spell") && g.At(20)?.Combat is { CooldownMs: > 1000, Mana: > 20 } && (g.Weapons ?? []).Count == 0);
        double cooldown = GemNamed(skill).At(20)!.Combat!.CooldownMs / 1000.0;
        (double Until, int Charges, int Recovery) Chalice(string? with)
        {
            var s = Leveled(skill, with, 1, Still(205, 200, Many));
            s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 205, 200), 0.5);
            s.Handle(Release, 0.52);
            double until = 0;
            int charges = 0, recovery = 0;
            for (double t = 0.53; t < cooldown + 3; t += Frame)
            {
                s.Tick(t);
                if (!s.BuffsOn(s.PlayerId).Contains("overflowing_chalice")) continue;
                until = t;
                var stats = s.CombatStats(t);
                (charges, recovery) = (stats.GetValueOrDefault("generate_x_charges_for_life_and_mana_flasks_per_minute"), stats.GetValueOrDefault("flask_life_and_mana_to_recover_+%"));
            }
            return (until, charges, recovery);
        }
        Assert.Equal((0, 0, 0), Chalice(null));
        var with = Chalice(support);
        Assert.Equal((120, 30), (with.Charges, with.Recovery));
        Assert.Equal(cooldown, with.Until - 0.5, 0.15);
        // An empty flask of each kind has two charges for each of its seconds, and gives 30 % more; a charm has none.
        (int Life, int Mana, int Charm, int Drunk) Filled(string? with)
        {
            var kinds = new[] { 1, 2, 3 }.Select(kind => PresetWorldPoe2.Items.Values.Where(t => t.Flask is { } f && f.Type == kind).OrderByDescending(t => t.DropLevel).ThenBy(t => t.Row).First()).ToArray();
            List<SavedGem> gems = [new(GemNamed(skill).Hash, 20, 0)];
            if (with is not null) gems.Add(new(GemNamed(with).Hash, 1, 0, 0));
            var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, ClassOf(GemNamed(skill)), gems, [Still(205, 200, Many)], new Middle(),
                items: kinds.Select((t, x) => new SavedItem(InstanceFlasksPoe2.FlaskInventoryId, (byte)x, 0, t.Hash, 1)));
            s.CombatRules = true;
            for (double t = 0.02; t < 0.5; t += Frame) s.Tick(t);
            WithMana(s);
            var bar = (Poe2Inventory)Hidden(s, "_flasks")!;
            foreach (var f in s.Flasks.ToList()) Assert.NotNull(bar.Replace(f.Id, f.Item with { Charges = 0 }));
            s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 205, 200), 0.5);
            s.Handle(Release, 0.52);
            To(s, 0.53, 1.5);
            var life = kinds[0].Flask!;
            int drunk = (int)Math.Round(Poe2FlaskRules.UseOf(life, 0, null, (Dictionary<string, int>)WornStats.Call(s, "PlayerStatBag")!).Life);      // what a use reads
            To(s, 1.5, cooldown + 3);
            int Held(int x) => s.Flasks.Single(f => f.X == x).Item.Charges;
            return (Held(0), Held(1), Held(2), drunk);
        }
        var (empty, filled) = (Filled(null), Filled(support));
        output.WriteLine($"{skill}, {cooldown} s: {empty} -> {filled}");
        Assert.Equal(2 * cooldown, filled.Life - empty.Life, 2.0);       // counted once a second
        Assert.Equal(2 * cooldown, filled.Mana - empty.Mana, 2.0);
        Assert.Equal(empty.Charm, filled.Charm);
        Assert.True(empty.Drunk > 50);
        Assert.Equal(1.3 * empty.Drunk, filled.Drunk, 1.0);
        int Cost(string? support, double since)
        {
            var s = Leveled(skill, support, 1, Still(205, 200, Many));
            WornStats.Set(s, "_manaFlaskAt", 0.5 - since);
            s.Tick(0.45);
            output.WriteLine($"{support} {since}: efficiency {s.GemModifiers(First).ManaCostEfficiency}");
            int before = s.PlayerMana;
            s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 205, 200), 0.5);
            return before - s.PlayerMana;
        }
        int own = Cost(support, 9);
        Assert.True(own > 5);
        Assert.Equal(own / 1.2, Cost(support, 2), 1.0);
        Assert.Equal(Cost(null, 9), Cost(null, 2));
        SupportProof.Of(support, "support_uhtreds_chalice_buff_on_skill_use_duration_ms_per_1000_ms_cooldown", "base_mana_cost_efficiency_+%_if_used_mana_flask_in_past_8_seconds");
    }

    [Fact]
    public void Uhtreds_Rite_deals_more_for_eight_seconds_after_a_life_flask()
    {
        if (!HitSupports) return;
        const string support = "Uhtred's Rite";
        string skill = SkillFor(support, g => g.Effect.Is("Spell") && g.At(20)?.Combat is { CooldownMs: > 1000 } && (g.Weapons ?? []).Count == 0);
        double Hit(string? with, double since)
        {
            var s = WithMana(Leveled(skill, with, 1, Still(205, 200, Many)));
            s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 205, 200), 0.5);
            s.Handle(Release, 0.52);
            for (double t = 0.53; t < 12; t += Frame)
            {
                WornStats.Set(s, "_lifeFlaskAt", t - since);
                s.Tick(t);
                if (s.MonsterLife(0) < Many) return Many - s.MonsterLife(0);
            }
            return 0;
        }
        double own = Hit(null, 2);
        Assert.True(own > 100);
        Assert.Equal(own, Hit(support, 9));
        Assert.Equal(1.2, Hit(support, 7.5) / own, 0.01);
        SupportProof.Of(support, "support_uhtreds_chalice_damage_+%_final_if_used_life_flask_in_past_8_seconds");
    }

    [Fact]
    public void Atziris_Impatience_halves_the_cooldown()
    {
        if (!HitSupports) return;
        const string support = "Atziri's Impatience";
        string skill = SkillFor(support, g => g.Effect.Is("Spell") && g.At(20)?.Combat is { CooldownMs: > 2000 } && (g.Weapons ?? []).Count == 0);
        double Back(string? with)
        {
            var s = WithMana(Leveled(skill, with, 1, Still(205, 200, Many)));
            s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 205, 200), 0.5);
            int? left = s.SkillUsesLeft(First, 0.6);
            for (double t = 0.6; t < 60; t += 0.01) if (s.SkillUsesLeft(First, t) > left) return t - 0.5;
            return double.NaN;
        }
        double own = Back(null);
        Assert.Equal(GemNamed(skill).At(20)!.Combat!.CooldownMs / 1000.0, own, 0.02);
        Assert.Equal(own / 2, Back(support), 0.02);
        SupportProof.Of(support, "support_cooldown_reduction_cooldown_recovery_+%");
    }

    [Fact]
    public void Olroths_Hubris_freezes_with_physical_damage()
    {
        if (!HitSupports) return;
        const string support = "Olroth's Hubris";
        string skill = SkillFor(support);
        Assert.False(Inflicted(skill, null, Poe2DamageType.Physical).Frozen);
        var with = Inflicted(skill, support, Poe2DamageType.Physical);
        Assert.Equal((true, 0, 0), with);
        SupportProof.Of(support, "physical_damage_can_freeze");
    }

    [Fact]
    public void Bhatairs_Vengeance_gains_cold_by_the_Rage_at_a_freeze()
    {
        if (!HitSupports) return;
        const string support = "Bhatair's Vengeance";
        InstanceSessionPoe2 After(string? with, bool froze, int rage)
        {
            var s = Equipped("Mace Strike", with, ["Skeletal Warrior"], Still(205, 200, Many));
            Rage(s, rage);
            WornStats.Set(s, "_rageHeldUntil", 100.0);
            Run(WornStats.Call(s, "AfterInflicted", First, SupportsPoe2.Modifiers(GemNamed("Mace Strike"), with is null ? [] : [(GemNamed(with), 1)]), 0, false, froze, false, false, 0.5));
            return s;
        }
        double plain = Lost(After(null, true, 21), 0.6), calm = Lost(After(null, true, 1), 0.6);
        Assert.Equal((1.1, 1.0, 1.0), (Math.Round(Lost(After(support, true, 21), 0.6) / plain, 2), Math.Round(Lost(After(support, false, 21), 0.6) / plain, 2), Math.Round(Lost(After(support, true, 1), 0.6) / calm, 2)));
        double Ally(string? with, double at)
        {
            var s = After(with, true, 20);
            object ally = ((System.Collections.IList)Hidden(s, "_minions")!)[0]!;
            return ((DamagePoe2)WornStats.Call(s, "MinionParts", ally, 1000.0, at)!).Cold;
        }
        Assert.Equal((0, 100, 100, 0), (Ally(null, 1), Ally(support, 1), Ally(support, 15.4), Ally(support, 15.6)));
        SupportProof.Of(support, "supported_skill_grants_shatter_fang_to_you_and_allies_in_presence_for_base_X_ms_on_freeze");
    }

    [Fact]
    public void Helbryms_Hide_gives_back_what_the_change_cost()
    {
        if (!HitSupports) return;
        const string support = "Helbrym's Hide";
        (int Lost, double Guard, int Rage) Fight(string? with, double at)
        {
            var s = Leveled("Maul", with, 1, Still(205, 200, Many));
            s.BonusPlayerStats["base_maximum_life"] = 100_000;
            WornStats.Call(s, "ForgetCombatStats");
            WithMana(s);
            WornStats.Set(s, "_playerLife", 50_000);
            s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 205, 200), 0.5);
            s.Handle(Release, 0.52);
            To(s, 0.53, at);
            Assert.Equal(Poe2ShapeShiftForm.Bear, s.Form);
            int before = (int)Hidden(s, "_playerLife")!;
            Struck(s, 400, at);
            Struck(s, 300, at);
            int lost = before - (int)Hidden(s, "_playerLife")!;
            double guard = 0;
            int rage = 0;
            for (double t = at; t < 4; t += Frame) { s.Tick(t); (guard, rage) = (Math.Max(guard, s.PlayerGuard(t)), Math.Max(rage, s.CurrentRage)); }
            return (lost, guard, rage);
        }
        var (plain, with, late) = (Fight(null, 1), Fight(support, 1), Fight(support, 3));
        output.WriteLine($"{plain} {with} {late}");
        Assert.True(with.Lost > 200);
        Assert.Equal(0, plain.Guard);
        Assert.Equal(with.Lost / 2, with.Guard, 1.0);
        Assert.Equal(plain.Rage + with.Lost * 3 / 100, with.Rage);
        Assert.Equal((0, plain.Rage), (late.Guard, late.Rage));       // two seconds only
        SupportProof.Of(support, "support_hide_of_helbrym_soak_duration_ms", "support_hide_of_helbrym_guard_duration_ms", "support_hide_of_helbrym_gain_guard_from_%_of_damage_taken", "support_hide_of_helbrym_gain_rage_from_%_of_damage_taken");
    }

    // Its area and its projectiles' speed: a triggered nova and a triggered bolt at both ends and the middle of each roll, each in its
    // own scene (a nova knocks back: a second one finds nobody where the first did). The damage and the cost are Fluke's tests, which
    // it takes too.
    [Fact]
    public void Ixchels_Torment_rolls_the_area_and_the_projectile_speed()
    {
        if (!HitSupports) return;
        const string support = "Ixchel's Torment";
        const double least = 0, middle = 0.5, most = 0.9999;
        double Of(string spell, string? with, double area, double speed, Poe2Monster[] monsters, Func<InstanceSessionPoe2, double> measured)
        {
            List<SavedGem> gems = [new(GemNamed("Armour Breaker").Hash, 20, 0), new(GemNamed("Cast on Critical").Hash, 20, 1), new(GemNamed(spell).Hash, 20, 1, 0)];
            if (with is not null) gems.Add(new(GemNamed(with).Hash, 1, 1, 1));
            var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Warrior, gems, monsters, new Middle());
            s.CombatRules = true;
            s.CombatRandom = new Middle(0.999);
            s.Arrange("mana", 0.01, "on");
            for (double t = 0.02; t < 1; t += Frame) s.Tick(t);
            s.DebuffRandom = new InTurn(middle, area, speed);      // the damage, the area, the speed
            WornStats.Call(s, "GainEnergy", "_gain_X_centienergy_per_monster_power_on_crit", 100_000, 0u, 0, 1.0, null);
            return measured(s);
        }
        // How far the nova reaches.
        double Nova(string? with, double area, double speed) => Of("Ice Nova", with, area, speed, [.. Enumerable.Range(5, 80).Select(k => Still(200 + k, 200, Many))], s =>
        {
            var before = Enumerable.Range(0, 80).Select(i => s.MonsterLife(i)).ToArray();
            To(s, 1, 3);
            return Enumerable.Range(0, 80).Where(i => s.MonsterLife(i) < before[i]).Select(i => i + 5).DefaultIfEmpty().Max();
        });
        double own = Nova(null, middle, middle);
        Assert.True(own >= 20);
        output.WriteLine($"nova {own}: {Nova(support, least, most)}, {Nova(support, middle, most)}, {Nova(support, most, least)}");
        // Whole cells, and the slack of a cell that no area changes.
        Assert.Equal(own * Math.Sqrt(0.6), Nova(support, least, most), 1.5);
        Assert.Equal(own * Math.Sqrt(1.05), Nova(support, middle, most), 1.5);
        Assert.Equal(own * Math.Sqrt(1.5), Nova(support, most, least), 1.5);
        // How long the bolt flies.
        double Flight(string? with, double area, double speed) => Of("Fireball", with, area, speed, [Still(250, 200, Many)], s =>
        {
            int life = s.MonsterLife(0);
            for (double t = 1; t < 5; t += 0.005) { s.Tick(t); if (s.MonsterLife(0) < life) return t - 1; }
            return double.NaN;
        });
        double time = Flight(null, middle, middle);
        output.WriteLine($"bolt {time}: {Flight(support, most, least)}, {Flight(support, most, middle)}, {Flight(support, least, most)}");
        Assert.Equal(0.6, time / Flight(support, most, least), 0.03);
        Assert.Equal(1.05, time / Flight(support, most, middle), 0.03);
        Assert.Equal(1.5, time / Flight(support, least, most), 0.05);
        SupportProof.Of(support, "support_randomise_lower_aoe_+%_final", "support_randomise_higher_aoe_+%_final", "support_randomise_lower_projectile_speed_+%_final", "support_randomise_higher_projectile_speed_+%_final");
    }

    [Fact]
    public void Atziris_Communion_reserves_life()
    {
        if (!HitSupports) return;
        const string support = "Atziri's Communion";
        (int Spirit, int Life, int Kept) Of(string? with)
        {
            var s = Second("Mace Strike", "Herald of Ash", with, []);
            object on = ((System.Collections.IDictionary)Hidden(s, "_activePersistent")!).Values.Cast<object>().Single();
            Assert.Equal((int)WornStats.Call(s, "LifeKept")!, s.PlayerLife);      // what is reserved is gone at once
            return ((int)Read(on, "Reservation"), (int)Read(on, "LifePermyriad"), (int)WornStats.Call(s, "LifeKept")!);
        }
        int maximum = Second("Mace Strike", "Herald of Ash", null, []).Sheet.MaximumLife;
        var (plain, with) = (Of(null), Of(support));
        Assert.True(plain.Spirit > 0);
        Assert.Equal((0, maximum), (plain.Life, plain.Kept));
        Assert.Equal((0, plain.Spirit * 66), (with.Spirit, with.Life));
        Assert.Equal(maximum - (int)Math.Round(maximum * (plain.Spirit * 66 / 10_000.0), MidpointRounding.AwayFromZero), with.Kept);
        SupportProof.Of(support, "skill_reserves_X_life_permyriad_per_spirit_instead_of_spirit");
    }

    [Fact]
    public void Guatelitzis_Ablation_pays_for_the_offering_and_its_death()
    {
        if (!HitSupports) return;
        const string support = "Guatelitzi's Ablation";
        (int Paid, int Before4, int After4, double Back) Fight(string? with)
        {
            var s = Equipped("Pain Offering", with, ["Skeletal Warrior"], Still(900, 900, Many));
            WornStats.Set(s, "_maximumLife", 10_000);
            WornStats.Set(s, "_playerLife", 10_000);
            To(s, 0.1, 0.45);
            s.Arrange("mana", 0.45, "off");        // with it nothing is spent, no life either
            s.Handle(PresetWorldPoe2.UseAt(First, 0, 0), 0.5);
            int paid = 10_000 - s.PlayerLife;
            s.Handle(Release, 0.52);
            var offerings = (System.Collections.IList)Hidden(s, "_offerings")!;
            double t = 0.53;
            for (; t < 3 && offerings.Count == 0; t += Frame) s.Tick(t);
            double born = t - Frame;
            Assert.Single(offerings);
            int Charges(double at) => ((SkillChargesPoe2)Hidden(s, "_charges")!).Count(ChargeTypePoe2.Power, at);
            To(s, t, born + 3.9);
            int four = Charges(born + 3.9);
            To(s, born + 3.9, born + 4.1);
            int eight = Charges(born + 4.1);
            // It dies: as long as it lived, 5 % a second.
            double end = born + 4.5;
            To(s, born + 4.1, end);
            object spike = ((System.Collections.IEnumerable)Hidden(s, "_minions")!).Cast<object>().First(m => m.GetType().GetField("Spike")!.GetValue(m) is not null);
            Run(WornStats.Call(s, "SpikeGone", spike, end));
            WornStats.Set(s, "_playerLife", 1_000);
            To(s, end, end + 6);
            return (paid, four, eight, s.PlayerLife - 1_000);
        }
        var (plain, with) = (Fight(null), Fight(support));
        Assert.Equal((0, 0), (plain.Before4, plain.After4));
        Assert.Equal((2_500, 0, 1), (with.Paid - plain.Paid, with.Before4, with.After4));
        Assert.Equal(2_250, with.Back - plain.Back, 60.0);
        SupportProof.Of(support, "sacrifice_%_life_on_skill_use", "recover_%_life_and_mana_per_minute_for_supported_offering_lifetime", "supported_offerings_grant_you_a_powercharge_every_x_ms");
    }
}
