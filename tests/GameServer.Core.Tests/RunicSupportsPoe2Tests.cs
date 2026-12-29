using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The Kalguuran supports that take Runic Ward, Olroth's Conviction, and the supports that steal a rare monster's modifiers.</summary>
public class RunicSupportsPoe2Tests(Xunit.Abstractions.ITestOutputHelper output) : SkillSurveyKitPoe2
{
    // With so much ward and mana, no regeneration of either, and costs that are paid.
    static InstanceSessionPoe2 Warded(InstanceSessionPoe2 s, int ward)
    {
        s.Arrange("mana", 0.3, "off");
        foreach (var (stat, value) in new[] { ("base_maximum_ward", Math.Max(1, ward)), ("ward_regeneration_rate_+%", -100_000), ("base_maximum_mana", 20_000) }) s.BonusPlayerStats[stat] = value;
        WornStats.Call(s, "ForgetCombatStats");
        s.Arrange("heal", 0.31);
        s.Tick(0.32);
        WornStats.Set(s, "_playerWard", ward);
        WornStats.Set(s, "_playerMana", 20_000);
        return s;
    }

    [Fact]
    public void Concussive_Runes_strike_round_a_heavily_stunned_enemy_for_their_ward()
    {
        if (!HitSupports) return;
        var wave = Effect("ConcussiveRunesPlayer");
        int cost = wave.At(20)!.Combat!.Ward;
        Assert.True(cost > 7);
        // The struck one at 205, one inside of 2 metres (20 units, 18.4 cells), one outside.
        (double Struck, double Near, double Far, int Ward) Blow(string? support, bool heavy, int ward)
        {
            var s = Warded(Armed("Mace Strike", support, others: [(205, 214), (205, 230)]), ward);
            if (heavy) NearlyStunned(s);
            Assert.False(double.IsNaN(Strike(s, 0.5, 3)));
            To(s, 3, 4);
            return (Many - s.MonsterLife(0), Many - s.MonsterLife(1), Many - s.MonsterLife(2), s.PlayerWard);
        }
        const string support = "Concussive Runes";
        var plain = Blow(null, true, 500);
        var with = Blow(support, true, 500);
        output.WriteLine($"{plain} {with} cost {cost}");
        double expected = plain.Struck * Share(wave, 20) / Share(GemNamed("Mace Strike"), 20);
        Assert.Equal(0, plain.Near);
        Assert.Equal(1, with.Near / expected, 0.05);
        Assert.Equal(1, (with.Struck - plain.Struck) / expected, 0.05);     // it erupts under the enemy
        Assert.Equal((0, 500 - cost), (with.Far, with.Ward));
        Assert.Equal((0, 500), (Blow(support, false, 500).Near, Blow(support, false, 500).Ward));
        Assert.Equal((0, cost - 1), (Blow(support, true, cost - 1).Near, Blow(support, true, cost - 1).Ward));
        Assert.True(Blow(support, true, cost).Near > 0);
        SupportProof.Of(support, "support_trigger_pummel_on_heavy_stun");
    }

    [Fact]
    public void Runeforged_Blades_take_the_broken_armour_for_a_nova_that_spares_its_enemy()
    {
        if (!HitSupports) return;
        var blades = Effect("TriggeredRuneforgedBladesPlayer");
        int cost = blades.At(20)!.Combat!.Ward;
        (int[] Lost, bool Broken, int Ward) Blow(string? support, bool broken, int ward)
        {
            // Seven blades all round, the first away from the player: one on its line, one beside, on none's line.
            var s = Warded(Equipped("Mace Strike", support, [], Still(205, 200, Many), Still(220, 200, Many), Still(190, 200, Many)), ward);
            if (broken) BreakFully(s, 0, 0.45);
            UseFirst(s, 0.5, 4);
            return (Losses(s, 3), s.MonsterArmourFullyBroken(0, 3), s.PlayerWard);
        }
        const string support = "Runeforged Blades";
        var (plain, with) = (Blow(null, true, 500), Blow(support, true, 500));
        output.WriteLine($"{string.Join(",", plain.Lost)} {string.Join(",", with.Lost)} ward {with.Ward} cost {cost}");
        Assert.Equal(plain.Lost[0], with.Lost[0]);
        Assert.Equal(1, with.Lost[1] / (Blow(null, false, 500).Lost[0] * Share(blades, 20) / Share(GemNamed("Mace Strike"), 20)), 0.05);
        Assert.Equal((0, 0), (plain.Lost[1], with.Lost[2]));
        Assert.Equal((true, false, 500 - cost), (plain.Broken, with.Broken, with.Ward));
        Assert.Equal((0, 500), (Blow(support, false, 500).Lost[1], Blow(support, false, 500).Ward));
        var poor = Blow(support, true, cost - 1);
        Assert.Equal((0, true, cost - 1), (poor.Lost[1], poor.Broken, poor.Ward));
        SupportProof.Of(support, "consume_armour_break_to_trigger_rune_forged_blades");
    }

    [Fact]
    public void Runeforged_Blades_keep_their_skill_from_breaking_armour()
    {
        if (!HitSupports) return;
        int Left(string? support)
        {
            var s = WithMana(Leveled("Armour Breaker", support, 1, Armoured(1_000_000)));
            UseFirst(s, 0.5, 2);
            return s.MonsterArmour(0, 2);
        }
        Assert.True(Left(null) < 1_000_000);
        Assert.Equal(1_000_000, Left("Runeforged Blades"));
        SupportProof.Of("Runeforged Blades", "cannot_break_armour");
    }

    [Theory]
    [InlineData("Earthquake")]
    [InlineData("Rolling Slam")]
    public void Fist_Of_Kalguur_boosts_a_slam_for_ward_and_leaves_a_rune(string slam)
    {
        if (!HitSupports) return;
        const string support = "Fist Of Kalguur";
        var rune = Effect("TriggeredFistOfKalguurPlayer");
        (double First, int Ward, int Runes, List<(double At, double Lost)> Later) Blow(string? with, int ward, int uses = 1)
        {
            var s = Warded(Equipped(slam, with, [], Still(207, 200, Many)), ward);
            double first = 0, last = 0;
            int runes = 0;
            var later = new List<(double, double)>();
            for (int u = 0; u < uses; u++) s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 207, 200), 0.5 + 2 * u);
            for (double t = 0.51; t < 9; t += 0.01)
            {
                if (Math.Abs(t - 0.6) < 0.001) s.Handle(Release, t);
                s.Tick(t);
                runes = Math.Max(runes, s.KalguurRunes.Count);
                double lost = Many - s.MonsterLife(0);
                if (lost == last) continue;
                if (first == 0) first = lost;
                later.Add((t, lost - last));
                last = lost;
            }
            return (first, s.PlayerWard, runes, later);
        }
        var (plain, with, poor) = (Blow(null, 5000), Blow(support, 5000), Blow(support, 1));
        output.WriteLine($"{plain.First} {string.Join(" ", plain.Later)}\n{with.First} {with.Ward} {string.Join(" ", with.Later)}");
        Assert.Equal(1.2, with.First / plain.First, 0.01);
        int cost = (int)Math.Round(GemNamed(slam).At(20)!.Combat!.Mana * 1.5, MidpointRounding.AwayFromZero);
        Assert.Equal((5000, 5000 - cost), (plain.Ward, with.Ward));
        Assert.Equal((plain.First, 1, 0), (poor.First, poor.Ward, poor.Runes));
        // One rune, four seconds after the first hit.
        Assert.Equal((0, 1), (plain.Runes, with.Runes));
        double at = with.Later[0].At;
        var erupted = Assert.Single(with.Later, l => l.At > at + 3.9);
        Assert.Equal(at + 4, erupted.At, 0.03);
        // The quake's own aftershock falls in the same moment, boosted as its slam.
        double own = plain.Later.Where(l => Math.Abs(l.At - erupted.At) < 0.011).Sum(l => l.Lost) * 1.2;
        Assert.Equal(1, (erupted.Lost - own) / (plain.First * Share(rune, 20) / Share(GemNamed(slam), 20)), 0.06);
        SupportProof.Of(support, "base_number_of_runic_aftershocks_allowed", RunicPhysical, "support_slam_spend_%_supported_skill_cost_as_ward_for_runic_boost");
    }

    const string RunicPhysical = "runic_boosted_attack_damage_%_gained_as_physical";

    [Fact]
    public void Fist_Of_Kalguurs_second_rune_takes_the_place_of_the_first()
    {
        if (!HitSupports) return;
        var s = Warded(Equipped("Rolling Slam", "Fist Of Kalguur", [], Still(207, 200, Many)), 5000);
        UseFirst(s, 0.5, 3.4);
        Assert.Single(s.KalguurRunes);
        UseFirst(s, 3.5, 5);
        Assert.Single(s.KalguurRunes);
        To(s, 5, 6);
        Assert.Single(s.KalguurRunes);      // the first would be gone by now
        To(s, 6, 9);
        Assert.Empty(s.KalguurRunes);
    }

    [Fact]
    public void Runic_Extraction_leaves_a_verisium_infusion_and_costs_ward()
    {
        if (!HitSupports) return;
        const string support = "Runic Extraction";
        (int Remnants, int Infusions, int Ward, int Left) Kill(string? with, double roll)
        {
            var s = Warded(Equipped("Fireball", with, [], Still(212, 200, 1)), 5000);
            s.ChargeRandom = new InTurn(roll);
            UseFirst(s, 0.5, 4);
            int lies = s.Remnants.Count;
            if (lies > 0) s.Arrange("tp", 4, $"{s.Remnants[0].X}", $"{s.Remnants[0].Y}");
            int ward = s.PlayerWard;
            To(s, 4, 5);
            var other = Warded(Equipped("Fireball", with, [], Still(212, 200, 1)), 5000);
            other.ChargeRandom = new InTurn(roll);
            UseFirst(other, 0.5, 9.8);
            return (lies, s.Infusions(InfusionPoe2.Verisium), ward, other.Remnants.Count);
        }
        int mana = GemNamed("Fireball").At(20)!.Combat!.Mana;
        Assert.Equal((0, 0, 5000, 0), Kill(null, 0));
        Assert.Equal((1, 1, 5000 - (int)Math.Round(mana * 0.2, MidpointRounding.AwayFromZero), 0), Kill(support, 0.34));      // gone after 8 seconds
        Assert.Equal(0, Kill(support, 0.35).Remnants);
        SupportProof.Of(support, "create_verisium_remmant_on_kill_enemy_%", "base_remnant_duration_ms", "base_skill_ward_cost_as_%_of_life_and_mana_cost");
    }

    [Theory]
    [InlineData("Behead I", 1, 30)]
    [InlineData("Behead II", 2, 20)]
    [InlineData("Einhar's Beastrite", 2, 300)]
    public void A_killing_blow_on_a_rare_monster_takes_its_modifiers(string support, int count, int seconds)
    {
        if (!HitSupports) return;
        string[] mods = ["MonsterDamageGainedAsFire1", "MonsterFireResistance1", "MonsterChaosResistance1"];
        InstanceSessionPoe2 Fight(string? with, Poe2Monster first)
        {
            var s = WithMana(Equipped("Mace Strike", with, [], first, Still(207, 200, Many)));
            s.TriggerRandom = new InTurn(0);
            if (support.StartsWith('E')) WornStats.Call(s, "DamageMonsterQuietly", 0, (int)(first.Object.Life * 0.7), 0.4);
            UseFirst(s, 0.5, 2);
            Assert.True(s.MonsterLife(0) <= 0);
            return s;
        }
        Assert.Empty(Fight(null, Rare(205, 100, mods)).StolenModifiers);
        Assert.Empty(Fight(support, Still(205, 200, 100)).StolenModifiers);
        var s = Fight(support, Rare(205, 100, mods));
        Assert.Equal([.. mods.Take(count).Order(StringComparer.Ordinal)], s.StolenModifiers.Keys);
        double until = s.StolenModifiers.Values.First();
        Assert.InRange(until, 0.5 + seconds, 2 + seconds);
        double With() { int life = s.MonsterLife(1); s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(1), 207, 200), 3); s.Handle(Release, 3.02); To(s, 3.03, 5); return life - s.MonsterLife(1); }
        var bare = WithMana(Equipped("Mace Strike", support.StartsWith('E') ? null : support, [], Still(205, 200, Many)));
        double plain = Lost(bare, 0.5);
        static int Fire(InstanceSessionPoe2 s) => ((IReadOnlyDictionary<string, int>)WornStats.Call(s, "PassiveStatBag")!).GetValueOrDefault("base_fire_damage_resistance_%");
        if (!support.StartsWith('E')) Assert.Equal(1.4, With() / plain, 0.02);     // 40 % of the damage as extra fire
        if (count == 2) Assert.Equal(50, Fire(s) - Fire(bare));
        s.Tick(until - 0.01);
        Assert.Equal(count, s.StolenModifiers.Count);
        s.Tick(until + 0.01);
        Assert.Empty(s.StolenModifiers);
        SupportProof.Of(support, count == 1 ? "support_executioner_gain_one_rare_monster_mod_on_kill_ms" : "support_executioner_gain_two_rare_monster_mod_on_kill_ms");
    }

    [Theory]
    [InlineData(0.34, 1)]
    [InlineData(0.36, 0)]
    public void Einhars_Beastrite_damages_only_enemies_on_low_life(double left, double share)
    {
        if (!HitSupports) return;
        double Blow(string? with)
        {
            var s = WithMana(Equipped("Mace Strike", with, [], Still(205, 200, Many)));
            WornStats.Call(s, "DamageMonsterQuietly", 0, (int)(Many * (1 - left)), 0.4);
            int life = s.MonsterLife(0);
            UseFirst(s, 0.5, 2);
            return life - s.MonsterLife(0);
        }
        Assert.Equal(share, Blow("Einhar's Beastrite") / Blow(null), 0.001);
        SupportProof.Of("Einhar's Beastrite", "can_only_damage_low_life_enemies");
    }

    [Fact]
    public void Olroths_Conviction_empowers_two_more_for_500_ward()
    {
        if (!HitSupports) return;
        (int Attacks, int Ward) Cry(string? support)
        {
            var s = Warded(Equipped("Infernal Cry", support, [], Still(205, 200, Many, MonsterRarity.Unique)), 2000);
            s.Handle(PresetWorldPoe2.UseAt(First, 5, 0), 0.5);
            s.Handle(Release, 0.52);
            To(s, 0.53, 3);
            return (s.EmpoweredAttacks, s.PlayerWard);
        }
        const string support = "Olroth's Conviction";
        var (plain, with) = (Cry(null), Cry(support));
        Assert.True(plain.Attacks > 0);
        Assert.Equal((plain.Attacks + 2, 2000, 1500), (with.Attacks, plain.Ward, with.Ward));
        SupportProof.Of(support, "base_ward_cost_+", "support_empowers_x_additional_other_skills");
    }

    [Theory]
    [InlineData(null, 4, 2000)]
    [InlineData("Olroth's Conviction", 6, 1500)]
    public void Ice_tipped_arrows_spend_one_empowerment_per_eligible_attack(string? support, int attacks, int ward)
    {
        if (!HitSupports || !Protocol.Poe2Build.Is101) return;
        var s = Equipped("Ice-Tipped Arrows", support, ["Lightning Arrow", "Lightning Rod"], Still(230, 200, Many));
        s.Arrange("wear", 0.2, BestFor(GemNamed("Lightning Arrow"))!);
        Warded(s, 2000);
        void Use(int slot, double at)
        {
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(slot), 30, 0), at);
            s.Handle(Release, at + 0.02);
            To(s, at + 0.03, at + 1.45);
        }
        Use(0, 0.5);
        Assert.Equal((attacks, ward), (s.IceTippedAttacks(2), s.PlayerWard));
        Use(2, 2);   // sustained, so it cannot consume a use
        Assert.Equal(attacks, s.IceTippedAttacks(3.5));
        for (int k = 0; k < attacks; k++)
        {
            Use(1, 3.5 + k * 1.5);
            Assert.Equal(attacks - k - 1, s.IceTippedAttacks(5 + k * 1.5));
        }
        Assert.Equal(ward, s.PlayerWard);
    }

    [Theory]
    [InlineData(null, 1)]
    [InlineData("Olroth's Conviction", 3)]
    public void Barrage_readies_two_more_attacks_with_Olroths_Conviction(string? support, int attacks)
    {
        if (!HitSupports) return;
        var s = Equipped("Barrage", support, ["Lightning Arrow"], Still(230, 200, Many));
        s.Arrange("wear", 0.49, BestFor(GemNamed("Lightning Arrow"))!);      // Barrage takes a spear too
        s.SetPools(ward: 5000);      // the support's cost
        s.Handle(PresetWorldPoe2.UseAt(First, 15, 0), 0.5);
        s.Handle(Release, 0.52);
        To(s, 0.53, 2);
        for (int k = 0; k < attacks; k++)
        {
            Assert.Equal(2, s.ReadiedAttackRepeats(2 + 2 * k));
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(1), 30, 0), 2 + 2 * k);
            s.Handle(Release, 2.02 + 2 * k);
            To(s, 2.03 + 2 * k, 3.95 + 2 * k);
        }
        Assert.Equal(0, s.ReadiedAttackRepeats(2 + 2 * attacks));
    }
}
