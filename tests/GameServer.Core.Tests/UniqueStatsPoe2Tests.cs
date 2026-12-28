using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;

namespace GameServer.Core.Tests;

/// <summary>What the stats of uniques, runes, soul cores and idols do, each with and without it on the common bench, by the amount
/// of its text and of the client's calculator (Data/item-stat-marks-uniques.tsv names the test of each).</summary>
public class UniqueStatsPoe2Tests
{
    static bool Ready => PresetWorldPoe2.Ready && Protocol.Poe2Build.Is100;

    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181"), Release = Convert.FromHexString("01AC00");

    static Bench.Scene With(Bench.Scene s, params (string Id, int Value)[] stats)
    {
        var d = new Dictionary<string, int>(s.Stats ?? new Dictionary<string, int>());
        foreach (var (id, v) in stats) d[id] = d.GetValueOrDefault(id) + v;
        return s with { Stats = d };
    }

    static Dictionary<string, int> One(string stat, int value) => new() { [stat] = value };

    static (double Without, double With) Measure(string probe, Bench.Scene scene, string stat, int value) =>
        (Bench.Probes[probe](scene, null), Bench.Probes[probe](scene, One(stat, value)));

    // The roll's use: no target, 30 cells east.
    static readonly byte[] Roll = Convert.FromHexString("01A500" + Poe2StartingSkills.DodgeRollId.ToString("X8") + "0400FF00" + 30.ToString("X8") + 0.ToString("X8"));

    static readonly Bench.Scene Sprint = new("sprinting", Before: (s, t) =>
    {
        s.Handle(Convert.FromHexString("00630080B400000000"), t);
        s.Handle(Roll, t + 0.05);
        for (double end = t + 3; t < end && !s.Sprinting;) t = Bench.Play(s, t, t + 1 / 30.0);
        return s.Sprinting ? t : throw new InvalidOperationException("no sprint");
    });

    static readonly Bench.Scene Rolled = new("rolled", Before: (s, t) =>
    {
        s.Handle(Roll, t);
        s.Handle(Release, t + 0.02);
        return Bench.Play(s, t, t + 1.5);
    });

    // ---- Counted by a quantity of the character ----

    [Theory]
    [InlineData("gain_armour_equal_to_strength", 1, "armour", "additional_strength", 57, 57)]
    [InlineData("base_life_regeneration_rate_per_minute_per_10_intelligence", 600, "life in a second, bare", "additional_intelligence", 100, 100)]
    public void A_stat_counts_by_an_attribute(string stat, int value, string probe, string attribute, int more, int gives)
    {
        if (!Ready) return;
        double Gain(int of) => Measure(probe, With(Bench.Plain, (attribute, of)), stat, value) is var (a, b) ? b - a : 0;
        Assert.InRange(Gain(more) - Gain(0), gives - 1.01, gives + 1.01);
        if (attribute == "additional_strength")
        {
            double strength = Bench.Probes["strength"](Bench.Plain, null);
            Assert.Equal(strength, Gain(0), 6);
        }
    }

    // Two branches each added a row for the same stat, and it counted twice.
    [Fact]
    public void No_stat_adds_twice_to_the_same_sum() =>
        Assert.Empty(Poe2ConditionalStats.Rows.GroupBy(r => (r.Stat, r.Plain, r.State)).Where(g => g.Count() > 1).Select(g => g.Key));

    [Fact]
    public void Armour_follows_the_spirit()
    {
        if (!Ready) return;
        double Gain(int spirit) => Measure("armour", With(Bench.Plain, ("base_spirit", spirit)), "armour_+_per_1_spirit", 2) is var (a, b) ? b - a : 0;
        Assert.Equal(60, Gain(30) - Gain(0), 6);
    }

    [Theory]
    [InlineData("attack_speed_+%_per_10_dex", 10)]
    [InlineData("attack_speed_+%_per_20_dex", 20)]
    public void Attack_speed_counts_whole_steps_of_dexterity(string stat, int step)
    {
        if (!Ready) return;
        double dexterity = Bench.Probes["dexterity"](Bench.Plain, null);
        foreach (int more in new[] { 0, 9, 25 })
        {
            var (plain, with) = Measure("mace seconds", With(Bench.Plain, ("additional_dexterity", more)), stat, 3);
            Assert.InRange(with, plain / (1 + 3 * Math.Floor((dexterity + more) / step) / 100) - 0.0015, plain / (1 + 3 * Math.Floor((dexterity + more) / step) / 100) + 0.0015);
        }
    }

    [Theory]
    [InlineData("gain_X_max_life_per_8_armour_on_equipped_helmet", "life", 8)]
    [InlineData("gain_X_max_mana_per_3_armour_on_equipped_helmet", "mana", 3)]
    public void The_helmets_armour_gives_life_or_mana(string stat, string probe, int step)
    {
        if (!Ready || !ItemWorldPoe2.Ready) return;
        // A helmet of the most armour, worn in play.
        var helmet = ItemWorldPoe2.Types.Values.Where(t => t.ClassName == "Helmet" && Poe2Items.IsGeneralGearBase(t) && t.Armour is { } a && a.Armour > 0 && Item.CanSerialize(t.Components))
            .MaxBy(t => t.Armour!.Armour)!;
        double Of(Dictionary<string, int>? stats, bool worn)
        {
            var (s, _) = Bench.Enter(With(Bench.Plain, ("global_no_attribute_requirements", 1)), stats);
            if (worn) s.Arrange("wear", 0.2, helmet.Id);
            return probe == "life" ? s.Sheet.MaximumLife : s.Sheet.MaximumMana;
        }
        var with = One(stat, 2);
        Assert.Equal(Of(null, false), Of(with, false));
        Assert.Equal(Of(null, true) + 2 * (helmet.Armour!.Armour / step), Of(with, true));
    }

    // "+{0} to Stun Threshold per 1 of the lower of Armour and Evasion Rating on Equipped Helmet", and boots for the Ailment Threshold.
    [Theory]
    [InlineData("stun_threshold_+_from_lowest_of_base_helmet_evasion_rating_and_armour", "stun threshold", "Helmet", true)]
    [InlineData("stun_threshold_+_from_lowest_of_base_helmet_evasion_rating_and_armour", "stun threshold", "Helmet", false)]
    [InlineData("stun_threshold_+_from_lowest_of_base_helmet_evasion_rating_and_armour", "stun threshold", "Boots", true)]
    [InlineData("ailment_threshold_+_from_lowest_of_base_boots_evasion_rating_and_armour", "ailment threshold", "Boots", true)]
    [InlineData("ailment_threshold_+_from_lowest_of_base_boots_evasion_rating_and_armour", "ailment threshold", "Boots", false)]
    [InlineData("ailment_threshold_+_from_lowest_of_base_boots_evasion_rating_and_armour", "ailment threshold", "Helmet", true)]
    public void A_threshold_rises_with_the_lower_defence_of_a_piece(string stat, string probe, string worn, bool both)
    {
        if (!Ready || !ItemWorldPoe2.Ready) return;
        var piece = ItemWorldPoe2.Types.Values.Where(t => t.ClassName == worn && Poe2Items.IsGeneralGearBase(t) && t.Armour is { Armour: > 0 } a && a.Evasion > 0 == both && Item.CanSerialize(t.Components))
            .MaxBy(t => Math.Min(t.Armour!.Armour, t.Armour.Evasion) * 10_000 + t.Armour.Armour)!;
        double Of(Dictionary<string, int>? stats)
        {
            var (s, t) = Bench.Enter(With(Bench.Plain, ("global_no_attribute_requirements", 1)), stats);
            s.Arrange("wear", t, piece.Id);
            return probe == "stun threshold" ? s.PlayerStunThreshold(t) : s.PlayerAilmentThreshold(t);
        }
        int lower = stat.Contains(worn.ToLowerInvariant()) ? Math.Min(piece.Armour!.Armour, piece.Armour.Evasion) : 0;
        if (both) Assert.True(Math.Min(piece.Armour!.Armour, piece.Armour.Evasion) > 10);
        Assert.InRange(Of(One(stat, 2)) - Of(null), 2 * lower - 1.01, 2 * lower + 1.01);
    }

    [Fact]
    public void Mana_is_gained_as_energy_shield_and_intelligence_can_give_none()
    {
        if (!Ready) return;
        double mana = Bench.Probes["mana"](Bench.Plain, null), intelligence = Bench.Probes["intelligence"](Bench.Plain, null);
        var (without, with) = Measure("energy shield", Bench.Plain, "mana_%_to_gain_as_energy_shield", 20);
        Assert.InRange(with - without, mana * 0.2 - 0.51, mana * 0.2 + 0.51);
        Assert.Equal(mana - 2 * intelligence, Bench.Probes["mana"](Bench.Plain, One("gain_no_inherent_bonus_from_intelligence", 1)));
    }

    [Theory]
    [InlineData("armour_increased_by_uncapped_fire_resistance", "armour", "base_fire_damage_resistance_%")]
    [InlineData("evasion_rating_increased_by_uncapped_lightning_resistance", "evasion", "base_lightning_damage_resistance_%")]
    public void A_defence_is_increased_by_the_uncapped_resistance(string stat, string probe, string resistance)
    {
        if (!Ready) return;
        // 200 more than any cap: the whole of it counts.
        double Factor(int more) => Measure(probe, With(Bench.Plain, (resistance, more)), stat, 1) is var (a, b) ? b / a : 0;
        Assert.Equal(2, Factor(300) - Factor(100), 3);
    }

    [Theory]
    [InlineData("additive_modifiers_to_life_regeneration_also_apply_to_mana_regeneration_rate", "life_regeneration_rate_+%", "mana in a second")]
    public void Increases_of_one_regeneration_apply_to_the_other(string stat, string increase, string probe)
    {
        if (!Ready) return;
        var (plain, with) = Measure(probe, With(Bench.Plain, (increase, 80)), stat, 1);
        Assert.InRange(with, plain * 1.8 - 1.8, plain * 1.8 + 1.8);
    }

    // ---- While a condition holds ----

    [Theory]
    [InlineData("evasion_rating_+%_when_on_low_life", 40, "evasion", "low life", "above low life", 1.4)]
    [InlineData("double_evasion_rating_if_you_havent_been_hit_recently", 1, "evasion", "plain", "just hit", 2)]
    [InlineData("movement_velocity_+%_when_on_low_life", 10, "movement", "low life", "above low life", 0)]
    [InlineData("movement_velocity_+%_when_on_full_life", 10, "movement", "plain", "above low life", 0)]
    [InlineData("life_regeneration_rate_per_minute_%_when_on_low_life", 600, "life in a second, bare", "very low life", "above low life", 0)]
    [InlineData("life_regeneration_rate_per_minute_%_while_surrounded", 600, "life in a second, bare", "five enemies near", "four enemies near", 0)]
    public void It_counts_only_while_its_condition_holds(string stat, int value, string probe, string scene, string without, double factor)
    {
        if (!Ready) return;
        var (plain, with) = Measure(probe, Bench.Scenes[scene], stat, value);
        if (factor > 0) Assert.Equal(plain * factor, with, 4);
        else if (probe == "movement") Assert.Equal(plain + value, with, 4);
        else
        {
            double life = Bench.Probes["life"](Bench.Scenes[scene], null);
            Assert.InRange(with - plain, life * 0.1 - 1.01, life * 0.1 + 1.01);
        }
        var (off, still) = Measure(probe, Bench.Scenes[without], stat, value);
        Assert.Equal(off, still);
    }

    [Fact]
    public void Fire_resistance_on_low_life()
    {
        if (!Ready) return;
        var (plain, with) = Measure("fire resistance", Bench.Scenes["low life"], "fire_damage_resistance_%_when_on_low_life", 25);
        Assert.Equal(plain + 25, with);
        (plain, with) = Measure("fire resistance", Bench.Plain, "fire_damage_resistance_%_when_on_low_life", 25);
        Assert.Equal(plain, with);
    }

    [Fact]
    public void Evasion_after_a_dodge_roll_and_doubled_in_a_sprint()
    {
        if (!Ready) return;
        var (plain, with) = Measure("evasion", Rolled, "evasion_rating_+%_if_you_dodge_rolled_recently", 30);
        Assert.Equal(plain * 1.3, with, 4);
        (plain, with) = Measure("evasion", Bench.Plain, "evasion_rating_+%_if_you_dodge_rolled_recently", 30);
        Assert.Equal(plain, with);
        (plain, with) = Measure("evasion", Sprint, "double_evasion_rating_while_sprinting", 1);
        Assert.Equal(plain * 2, with, 4);
        (plain, with) = Measure("evasion", Bench.Plain, "double_evasion_rating_while_sprinting", 1);
        Assert.Equal(plain, with);
    }

    // ---- When the player blocks ----

    static readonly string Shield = PresetWorldPoe2.Ready ? PresetWorldPoe2.Items.Values.First(t => t.ClassName == "TowerShield" && Poe2Items.IsGeneralGearBase(t) && Item.CanSerialize(t.Components)).Id : "";

    // A foe's hit of 1000 on a player who always blocks (or never), life and mana halved before; two seconds more to see what comes.
    static (InstanceSessionPoe2 Session, double At, int Life, int Mana) Block(bool blocks, Dictionary<string, int>? stats, int foeLife = 100)
    {
        var scene = With(new Bench.Scene("block", OffHand: Shield, Foe: new(1000)), ("base_maximum_life", 100_000), ("base_maximum_mana", 10_000), ("maximum_block_chance_override", 100), ("global_no_attribute_requirements", 1),
            ("block_chance_+%", blocks ? 100_000 : -100_000), ("mana_regeneration_rate_+%", -100_000), ("life_regeneration_rate_+%", -100_000));
        var (s, t) = Bench.Enter(scene, stats);
        s.SetPools(life: s.PlayerLife / 2, mana: s.PlayerMana / 2);
        int life = s.PlayerLife, mana = s.PlayerMana;
        for (double end = t + 10; t < end && s.LastDefence == InstanceSessionPoe2.DefenceOutcome.None;) t = Bench.Play(s, t, t + 1 / 30.0);
        Assert.Equal(blocks ? InstanceSessionPoe2.DefenceOutcome.Blocked : InstanceSessionPoe2.DefenceOutcome.Hit, s.LastDefence);
        return (s, t, life, mana);
    }

    [Fact]
    public void A_block_recovers_life_and_mana()
    {
        if (!Ready) return;
        var (s, _, life, mana) = Block(true, new() { ["recover_X_life_on_block"] = 15, ["mana_%_gained_on_block"] = 4 });
        Assert.Equal(life + 15, s.PlayerLife);
        Assert.Equal(mana + s.Sheet.MaximumMana * 4 / 100, s.PlayerMana);
        (s, _, life, mana) = Block(true, null);
        Assert.Equal((life, mana), (s.PlayerLife, s.PlayerMana));
        (s, _, life, mana) = Block(false, new() { ["recover_X_life_on_block"] = 15, ["mana_%_gained_on_block"] = 4 });
        Assert.True(s.PlayerLife < life);
        Assert.Equal(mana, s.PlayerMana);
    }

    [Theory]
    [InlineData("life_gained_on_block", 15, 15, 0)]
    [InlineData("mana_gained_on_block", 15, 0, 15)]
    [InlineData("recover_%_of_maximum_life_on_block", 2, -2, 0)]      // -2: 2 % of the maximum
    public void A_block_gives_life_or_mana(string stat, int value, int lifeGained, int manaGained)
    {
        if (!Ready) return;
        var (s, _, life, mana) = Block(true, One(stat, value));
        Assert.Equal(life + (lifeGained < 0 ? s.Sheet.MaximumLife * -lifeGained / 100 : lifeGained), s.PlayerLife);
        Assert.Equal(mana + manaGained, s.PlayerMana);
        (s, _, life, mana) = Block(false, One(stat, value));
        Assert.True(s.PlayerLife < life);
        Assert.Equal(mana, s.PlayerMana);
    }

    // The client's 0x14263a070 and 0x14263b4f0: (the shield's + the flat) x (1 + the increases), to nearest, at most the maximum.
    [Fact]
    public void Block_chance_follows_the_clients_calculator()
    {
        if (!Ready) return;
        var scene = With(Bench.Plain with { OffHand = Shield }, ("global_no_attribute_requirements", 1));
        int Of(Bench.Scene at, params (string, int)[] stats) => (int)Bench.Probes["block"](at, stats.ToDictionary(x => x.Item1, x => x.Item2));
        int own = PresetWorldPoe2.Items[Shield].Block!.Value;
        int Nearest(double v) => (int)Math.Round(v, MidpointRounding.AwayFromZero);
        Assert.Equal(own, Of(scene));
        Assert.Equal(own + 5, Of(scene, ("additional_block_%", 5)));
        foreach (int more in new[] { 10, 14, 26, 35 }) Assert.Equal(Nearest((own + 5) * (100 + more) / 100.0), Of(scene, ("additional_block_%", 5), ("block_chance_+%", more)));
        Assert.Equal((50, 57), (Of(scene, ("block_chance_+%", 1000)), Of(scene, ("block_chance_+%", 1000), ("additional_maximum_block_%", 7))));
        Assert.Equal((0, 5), (Of(Bench.Plain), Of(Bench.Plain, ("additional_block_%", 5))));       // no shield
        Assert.Equal(0, Of(scene, ("additional_block_%", 5), ("cannot_block", 1)));
        Assert.Equal((41, 47, 15), (Poe2CombatRules.BlockChance(30, 35, 0), Poe2CombatRules.BlockChance(31, 50, 0), Poe2CombatRules.BlockChance(29, -50, 0)));
    }

    // Of 4000 hits at 30 % the plain player blocks 30 in a hundred, the lucky one 51 (the client's effective chance).
    [Theory]
    [InlineData(0, 30)]
    [InlineData(1, 51)]
    public void Block_can_be_lucky(int luck, int percent)
    {
        if (!Ready) return;
        var (s, t) = Bench.Enter(With(Bench.Plain, ("additional_block_%", 30), ("base_evasion_rating", -1_000_000)), One("base_block_chance_luck", luck));
        s.CombatRandom = new Random(7);
        int blocked = 0;
        for (int k = 0; k < 4000; k++) if ((InstanceSessionPoe2.DefenceOutcome)WornStats.Call(s, "AvoidHit", 0, t)! == InstanceSessionPoe2.DefenceOutcome.Blocked) blocked++;
        Assert.InRange(blocked / 40.0, percent - 2.5, percent + 2.5);
        Assert.Contains((Protocol.Poe2Build.Stat(0x54ee), percent), (IEnumerable<(uint, int)>)WornStats.Call(s, "SheetDefencesLocked", t)!);
        Assert.Contains((InstanceSessionPoe2.BlockKey, 30), (IEnumerable<(uint, int)>)WornStats.Call(s, "SheetDefencesLocked", t)!);
    }

    [Fact]
    public void Blocked_damage_is_recouped_as_mana()
    {
        if (!Ready) return;
        int Gained(int percent)
        {
            // The foe's next swing comes after two seconds: what one block gives in 1.5 s of its 8 s of recoup.
            var (s, t, _, mana) = Block(true, percent == 0 ? null : One("damage_blocked_%_recouped_as_mana", percent));
            Bench.Play(s, t, t + 1.5);
            return s.PlayerMana - mana;
        }
        Assert.Equal(0, Gained(0));
        int all = Gained(100), third = Gained(30);
        Assert.InRange(all, 1000 / 8.0 * 1.5 - 6, 1000 / 8.0 * 1.5 + 6);   // the blow of 1000, all of it blocked
        Assert.InRange(third, all * 0.3 - 1.01, all * 0.3 + 1.01);
    }

    [Fact]
    public void A_block_intimidates_the_attacker()
    {
        if (!Ready) return;
        var (s, t, _, _) = Block(true, One("intimidate_enemy_on_block_for_duration_ms", 8000));
        Assert.True(s.MonsterIntimidated(1, t + 7.9));
        Assert.False(s.MonsterIntimidated(1, t + 8.1));
        (s, t, _, _) = Block(true, null);
        Assert.False(s.MonsterIntimidated(1, t));
    }

    // ---- Kills, flasks, experience ----

    [Fact]
    public void The_recharge_starts_with_a_kill_or_a_mana_flask()
    {
        if (!Ready) return;
        int Shield(Dictionary<string, int>? stats, bool kill)
        {
            var scene = With(kill ? Bench.Scenes["killed"] with { Before = null } : Bench.Plain, ("base_maximum_energy_shield", 10_000), ("mana_regeneration_rate_+%", -100_000));
            var (s, t) = Bench.Enter(scene, stats);
            s.SetPools(shield: 1000, lostAt: t);
            if (kill) Bench.Scenes["killed"].Before!(s, t);
            else
            {
                s.SetPools(mana: s.PlayerMana - 1);
                s.Handle(Convert.FromHexString("008C0000000001"), t);
            }
            Bench.Play(s, t, t + 2);
            return s.PlayerEnergyShield;
        }
        foreach (var (stat, kill) in new[] { ("energy_shield_recharges_on_kill_%", true), ("start_energy_shield_recharge_when_you_use_a_mana_flask", false) })
        {
            Assert.Equal(1000, Shield(null, kill));
            Assert.True(Shield(One(stat, 100), kill) > 1000, stat);
        }
        // The other's event starts nothing.
        Assert.Equal(1000, Shield(One("energy_shield_recharges_on_kill_%", 100), false));
        Assert.Equal(1000, Shield(One("start_energy_shield_recharge_when_you_use_a_mana_flask", 1), true));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(100, 2)]
    public void A_charge_can_come_with_another(int chance, int charges)
    {
        if (!Ready) return;
        var (s, t) = Bench.Enter(Bench.Plain, chance == 0 ? null : One("chance_to_gain_1_more_charge_%", chance));
        s.GainCharges(ChargeTypePoe2.Frenzy, 1, t);
        Assert.Equal(charges, s.PlayerState("current_frenzy_charges", t));
    }

    [Fact]
    public void Doedres_Tenure_lengthens_a_cast_after_its_speed()
    {
        if (!Ready) return;
        foreach (int speed in new[] { 0, 50 })
        {
            var (plain, with) = Measure("spell seconds", With(Bench.Plain, ("base_cast_speed_+%", speed)), "total_cast_time_+_ms", 100);
            Assert.Equal(plain + 0.1, with, 3);
        }
        var (attack, still) = Measure("mace seconds", Bench.Plain, "total_cast_time_+_ms", 100);
        Assert.Equal(attack, still);
    }

    // ---- More conditions ----

    [Fact]
    public void A_block_kills_an_attacker_in_culling_range()
    {
        if (!Ready) return;
        // A normal monster is culled from 35 % of its life: one just above it stays, and without the stat every one does.
        foreach (var (percent, stat, killed) in new[] { (34, 1, true), (36, 1, false), (34, 0, false) })
        {
            var scene = With(new Bench.Scene("block", OffHand: Shield, Foe: new(1000)), ("base_maximum_life", 100_000), ("maximum_block_chance_override", 100),
                ("global_no_attribute_requirements", 1), ("block_chance_+%", 100_000));
            var (s, t) = Bench.Enter(scene, One("culling_strike_enemies_on_block", stat));
            s.LeaveMonsterLife(1, percent * 1_000_000);
            for (double end = t + 10; t < end && s.LastDefence == InstanceSessionPoe2.DefenceOutcome.None;) t = Bench.Play(s, t, t + 1 / 30.0);
            Assert.Equal(InstanceSessionPoe2.DefenceOutcome.Blocked, s.LastDefence);
            Assert.Equal(killed ? 0 : percent * 1_000_000, s.MonsterLife(1));
        }
    }

    [Fact]
    public void Block_chance_in_a_sprint()
    {
        if (!Ready) return;
        (string, int)[] worn = [("global_no_attribute_requirements", 1)];
        var (plain, with) = Measure("block", With(Sprint with { OffHand = Shield }, worn), "block_chance_+%_while_sprinting", 40);
        Assert.True(plain > 0);
        Assert.Equal(Math.Floor(plain * 1.4), with);
        (plain, with) = Measure("block", With(Bench.Plain with { OffHand = Shield }, worn), "block_chance_+%_while_sprinting", 40);
        Assert.Equal(plain, with);
    }

    [Fact]
    public void Movement_counts_the_frenzy_charges()
    {
        if (!Ready) return;
        foreach (int charges in new[] { 0, 1, 3 })
        {
            var scene = Bench.Plain with { Before = (s, t) => { if (charges > 0) s.GainCharges(ChargeTypePoe2.Frenzy, charges, t); return t; } };
            var (plain, with) = Measure("movement", scene, "movement_velocity_+%_per_frenzy_charge", 5);
            Assert.Equal(plain + 5 * charges, with, 4);
        }
    }

    [Fact]
    public void Life_regeneration_while_ignited_and_by_the_energy_shield()
    {
        if (!Ready) return;
        double life = Bench.Probes["life"](Bench.Scenes["ignited"], null);
        double plain, with;
        foreach (int percent in new[] { 1, 3 })   // little enough not to fill the life
        {
            (plain, with) = Measure("life in a second, bare", Bench.Scenes["ignited"], "life_regeneration_per_minute_%_while_ignited", percent * 60);
            Assert.InRange(with - plain, life * percent / 100 - 1.01, life * percent / 100 + 1.01);
        }
        (plain, with) = Measure("life in a second, bare", Bench.Plain, "life_regeneration_per_minute_%_while_ignited", 600);
        Assert.Equal(plain, with);

        // 60 a minute for each point: as much a second as the energy shield is large, 200 more of it 200 more.
        double Gain(int shield) => Measure("life in a second, bare", With(Bench.Plain, ("base_maximum_energy_shield", shield)), "life_regeneration_per_minute_per_maximum_energy_shield", 6) is var (a, b) ? b - a : 0;
        double Total(int shield) => Bench.Probes["energy shield"](With(Bench.Plain, ("base_maximum_energy_shield", shield)), null);
        Assert.InRange(Gain(0), Total(0) / 10 - 1.01, Total(0) / 10 + 1.01);
        Assert.InRange(Gain(200), Total(200) / 10 - 1.01, Total(200) / 10 + 1.01);
    }

    [Fact]
    public void The_ailment_threshold_is_increased_by_uncapped_chaos_resistance()
    {
        if (!Ready) return;
        double Of(int more) => Bench.Probes["ailment threshold"](With(Bench.Plain, ("base_chaos_damage_resistance_%", more)), One("ailment_threshold_increased_by_uncapped_chaos_resistance", 1));
        double bare = Bench.Probes["ailment threshold"](Bench.Plain, null);
        Assert.Equal(bare, Of(300) - Of(200), 1);
        Assert.Equal(bare, Bench.Probes["ailment threshold"](With(Bench.Plain, ("base_chaos_damage_resistance_%", 300)), null), 4);
    }

    [Fact]
    public void Increases_of_mana_regeneration_apply_to_the_recharge()
    {
        if (!Ready) return;
        int Recharged(int stat)
        {
            var (s, t) = Bench.Enter(With(Bench.Plain, ("base_maximum_energy_shield", 100_000), ("mana_regeneration_rate_+%", 50)), One("additive_modifiers_to_mana_regeneration_also_apply_to_energy_shield_recharge_rate", stat));
            Bench.Play(s, t, t);
            s.SetPools(shield: 1000, lostAt: t - 100);
            Bench.Play(s, t, t + 1);
            return s.PlayerEnergyShield - 1000;
        }
        int plain = Recharged(0);
        Assert.True(plain > 1000);
        Assert.InRange(Recharged(1), plain * 1.5 - 3, plain * 1.5 + 3);
    }

    [Fact]
    public void Armour_applies_to_chaos_damage_at_a_full_energy_shield()
    {
        if (!Ready) return;
        // Chaos damage takes twice from the shield: what is lost of a shield that no hit empties.
        int Lost(string? stat, bool full)
        {
            var scene = With(new Bench.Scene("chaos", Foe: new(1000, Poe2DamageType.Chaos)), ("base_maximum_energy_shield", 100_000), ("base_physical_damage_reduction_rating", 5000), ("base_evasion_rating", -1_000_000));
            var (s, t) = Bench.Enter(scene, stat is null ? null : One(stat, 100));
            if (!full) s.SetPools(shield: 50_000, lostAt: t + 10);
            int before = s.PlayerEnergyShield;
            for (double end = t + 10; t < end && s.PlayerEnergyShield == before;) t = Bench.Play(s, t, t + 1 / 30.0);
            return before - s.PlayerEnergyShield;
        }
        const string stat = "armour_%_also_applies_to_chaos_damage_while_at_full_es";
        int bare = Lost(null, true);
        Assert.True(bare > 0);
        Assert.True(Lost(stat, true) < bare);
        Assert.Equal(Lost("base_armour_%_applies_to_chaos_damage", true), Lost(stat, true));
        Assert.Equal(Lost(null, false), Lost(stat, false));
    }

    [Theory]
    [InlineData("experience_gain_+%", 50, 1.5)]
    [InlineData("experience_gain_+%_per_5_levels", 10, 1.24)]   // level 12: 2.4 fives, the part of one counts
    public void A_kill_gives_more_experience(string stat, int value, double factor)
    {
        if (!Ready) return;
        uint Gained(int of)
        {
            var variety = new Poe2Monsters.Variety("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, [.. MonsterObjectPoe2.BaseComponents]);
            var zombie = new Poe2Monster(variety.Id, 1736, 12, new MonsterObjectPoe2(210, 200, 1, MonsterObjectPoe2.BaseComponents), variety, new Poe2Monsters.LevelStats(12, 1, 0, 10_000, 0, 0, 0));
            var player = new PlayerObjectPoe2(200, 200, Life: 58, Mana: 46, ClassRow: 6, Experience: 11_000_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior)));
            var s = new InstanceSessionPoe2(player, monsters: [zombie], random: new Random(1), levelStarts: [.. Enumerable.Range(0, 100).Select(l => (uint)(l * 1_000_000))]);
            s.BonusPlayerStats[stat] = of;
            s.Handle(AreaGenerated, 0);
            s.Handle(PresetWorldPoe2.UseOn(Poe2StartingSkills.PunchId, s.MonsterId(0), 210, 200), 0);
            s.Handle(Release, 0);
            s.Tick(1);
            Assert.Equal(12, s.Level);
            return s.Experience - 11_000_000;
        }
        uint plain = Gained(0);
        Assert.True(plain > 1000, "no experience");
        Assert.InRange(Gained(value), plain * factor - 1, plain * factor + 1);
    }

    [Fact]
    public void Corrupted_items_and_the_helmets_evasion_count()
    {
        if (!Ready || !ItemWorldPoe2.Ready) return;
        var ring = ItemWorldPoe2.Plain("Ring");
        var helmet = ItemWorldPoe2.Types.Values.Where(t => t.ClassName == "Helmet" && Poe2Items.IsGeneralGearBase(t) && t.Armour is { } a && a.Evasion > 0 && Item.CanSerialize(t.Components))
            .MaxBy(t => t.Armour!.Evasion)!;
        InstanceSessionPoe2 Worn(int corrupted, params (string, int)[] stats)
        {
            SavedItem Of(Poe2Items.ItemType type, byte row, bool spoiled) => ItemWorldPoe2.Item(type) with
                { InventoryId = ItemWorldPoe2.Inventory(row), Craft = new SavedCraft(Corrupted: spoiled) };
            var s = ItemWorldPoe2.World([Of(helmet, Poe2Equipment.HelmRow, corrupted > 0), Of(ring, Poe2Equipment.Ring1Row, corrupted > 1)]);
            foreach (var (id, v) in stats) s.BonusPlayerStats[id] = v;
            return s;
        }
        foreach (int n in new[] { 0, 1, 2 })
        {
            const string chaos = "base_chaos_damage_resistance_%_per_equipped_corrupted_item";
            Assert.Equal(Worn(n).PlayerResistance(Poe2DamageType.Chaos, 1) + 4 * n, Worn(n, (chaos, 4)).PlayerResistance(Poe2DamageType.Chaos, 1));
        }
        double accuracy = Worn(0).PlayerAccuracy(1), more = Worn(0, ("accuracy_rating_+_per_evasion_rating_on_helmet", 2)).PlayerAccuracy(1);
        Assert.Equal(accuracy + 2 * helmet.Armour!.Evasion, more, 4);
    }

    // ---- Served before, measured here ----

    [Fact]
    public void A_blocked_hit_still_does_its_part_of_the_damage()
    {
        if (!Ready) return;
        // Without armour: the server takes the share before it, and armour stops more of a small hit. The client's order is not known.
        int Lost(bool blocks, int percent) => Block(blocks, new() { ["physical_damage_reduction_rating_+%"] = -100_000, ["base_block_%_damage_taken"] = percent }) is var (s, _, life, _) ? life - s.PlayerLife : 0;
        int whole = Lost(false, 0);
        Assert.True(whole > 100);
        Assert.Equal(0, Lost(true, 0));
        Assert.Equal(whole * 3 / 10, Lost(true, 30));
        Assert.Equal(whole, Lost(false, 30));
    }

    [Fact]
    public void Recoup_is_faster()
    {
        if (!Ready) return;
        int Gained(int speed)
        {
            var (s, t, _, mana) = Block(true, new() { ["damage_blocked_%_recouped_as_mana"] = 100, ["recoup_speed_+%"] = speed });
            Bench.Play(s, t, t + 1.5);
            return s.PlayerMana - mana;
        }
        int plain = Gained(0);
        Assert.True(plain > 50);
        Assert.InRange(Gained(50), plain * 1.5 - 2, plain * 1.5 + 2);
    }

    [Fact]
    public void Mana_for_a_kill_and_for_a_hit()
    {
        if (!Ready) return;
        (int Gained, int Maximum) Of(string scene, string? stat, int value)
        {
            var before = Bench.Scenes[scene].Before!;
            int start = 0;
            var (s, _) = Bench.Enter(With(Bench.Scenes[scene] with { Before = (w, t) => { w.SetPools(mana: w.PlayerMana / 2); start = w.PlayerMana; return before(w, t); } },
                ("base_maximum_mana", 1000), ("mana_regeneration_rate_+%", -100_000)), stat is null ? null : One(stat, value));
            return (s.PlayerMana - start, s.Sheet.MaximumMana);
        }
        foreach (string scene in new[] { "killed", "hit an enemy" }) Assert.Equal(0, Of(scene, null, 0).Gained);
        var (gained, maximum) = Of("killed", "recover_%_maximum_mana_on_kill", 3);
        Assert.InRange(gained, maximum * 0.03 - 1, maximum * 0.03 + 1);
        Assert.Equal(0, Of("hit an enemy", "recover_%_maximum_mana_on_kill", 3).Gained);
        Assert.Equal(7, Of("hit an enemy", "mana_gain_per_target", 7).Gained);
    }

    [Theory]
    [InlineData(Poe2DamageType.Fire, "fire")]
    [InlineData(Poe2DamageType.Cold, "cold")]
    [InlineData(Poe2DamageType.Lightning, "lightning")]
    public void Armour_applies_to_an_element(Poe2DamageType type, string name)
    {
        if (!Ready) return;
        double Lost(Poe2DamageType of, int armour, string? stat, int value)
        {
            var scene = With(new Bench.Scene("hit", Foe: new(1000, of)), ("base_maximum_life", 100_000), ("base_physical_damage_reduction_rating", armour), ("base_evasion_rating", -1_000_000));
            var (s, t) = Bench.Enter(scene, stat is null ? null : One(stat, value));
            int before = s.PlayerLife;
            for (double end = t + 10; t < end && s.PlayerLife == before;) t = Bench.Play(s, t, t + 1 / 30.0);
            return before - s.PlayerLife;
        }
        string stat = $"base_armour_%_applies_to_{name}_damage";
        double bare = Lost(type, 5000, null, 0), all = Lost(type, 5000, stat, 100), half = Lost(type, 5000, stat, 50);
        Assert.True(all < half && half < bare, $"{bare} {half} {all}");
        // Half of the armour on the element is what half as much armour does with the whole of it.
        Assert.InRange(half, Lost(type, 2500, stat, 100) - 1, Lost(type, 2500, stat, 100) + 1);
        // The whole of it takes the same part as from a physical hit.
        Assert.InRange(all / bare, Lost(Poe2DamageType.Physical, 5000, null, 0) / Lost(Poe2DamageType.Physical, 0, null, 0) - 0.01,
            Lost(Poe2DamageType.Physical, 5000, null, 0) / Lost(Poe2DamageType.Physical, 0, null, 0) + 0.01);
    }

    [Fact]
    public void Mana_regeneration_counts_whole_tens_of_reserved_spirit()
    {
        if (!Ready) return;
        (int Gained, int Reserved) Of(string? gem, int stat)
        {
            var (s, t) = Bench.Enter(With(Bench.Plain, ("base_maximum_mana", 10_000)), One("mana_regeneration_rate_+%_per_10_reserved_spirit", stat), gem);
            t = Bench.Play(s, t, t + 1);
            s.SetPools(mana: s.PlayerMana / 2);
            int before = s.PlayerMana;
            Bench.Play(s, t, t + 1);
            return (s.PlayerMana - before, s.SpiritReserved);
        }
        var (plain, reserved) = Of("HeraldOfAshPlayer", 0);
        Assert.True(plain > 200 && reserved >= 10, $"{plain} {reserved}");
        double expected = plain * (1 + 10 * (reserved / 10) / 100.0);
        Assert.InRange(Of("HeraldOfAshPlayer", 10).Gained, expected - 2, expected + 2);
        Assert.Equal(Of(null, 0), Of(null, 10));
    }

    [Fact]
    public void Skill_speed_counts_the_corrupted_items()
    {
        if (!Ready || !ItemWorldPoe2.Ready) return;
        double Seconds(int corrupted, int stat)
        {
            SavedItem Of(Poe2Items.ItemType type, byte row, bool spoiled) => ItemWorldPoe2.Item(type) with
                { InventoryId = ItemWorldPoe2.Inventory(row), Craft = new SavedCraft(Corrupted: spoiled) };
            var s = ItemWorldPoe2.World([Of(ItemWorldPoe2.Plain("One Hand Mace"), Poe2Equipment.Weapon1Row, corrupted > 0), Of(ItemWorldPoe2.Plain("Ring"), Poe2Equipment.Ring1Row, corrupted > 1)],
                monsters: ItemWorldPoe2.Dummies(null, (205, 200)));
            s.BonusPlayerStats["skill_speed_+%_per_equipped_corrupted_item"] = stat;
            s.Handle(PresetWorldPoe2.UseOn(Poe2StartingSkills.WeaponAttackId, s.MonsterId(0), 205, 200), 1);
            return s.LastPlayerAction!.Value.Seconds;
        }
        double plain = Seconds(0, 0);
        foreach (int n in new[] { 0, 1, 2 }) Assert.InRange(Seconds(n, 10), plain / (1 + n / 10.0) - 0.0015, plain / (1 + n / 10.0) + 0.0015);
    }
}
