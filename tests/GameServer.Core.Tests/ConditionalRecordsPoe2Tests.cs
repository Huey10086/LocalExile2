using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;

namespace GameServer.Core.Tests;

/// <summary>Speeds and costs under a condition that gear, uniques and runes give: in the skill's record while the condition holds only.</summary>
public class ConditionalRecordsPoe2Tests
{
    static readonly byte[] Release = Convert.FromHexString("01AC00"), Roll = Convert.FromHexString("01A500" + Poe2StartingSkills.DodgeRollId.ToString("X8") + "0400FF00" + 30.ToString("X8") + 0.ToString("X8"));

    static Bench.Scene Ward(int left) => new("ward", new Dictionary<string, int> { ["base_maximum_ward"] = 1000, ["ward_regeneration_rate_+%"] = -100_000 }, Bench.BaseOf(5),
        Before: (s, t) => { s.SetPools(ward: left); return Bench.Play(s, t, t + 0.1); });

    static Bench.Scene Struck(bool blocks) => new("struck", new Dictionary<string, int>
        {
            ["base_maximum_life"] = 100_000, ["maximum_block_chance_override"] = 100, ["block_chance_+%"] = blocks ? 100_000 : -100_000, ["global_no_attribute_requirements"] = 1,
        }, OffHand: Bench.BaseOf("TowerShield"), Foe: new(1),
        Before: (s, t) =>
        {
            for (double end = t + 10; t < end && s.LastDefence == InstanceSessionPoe2.DefenceOutcome.None;) t = Bench.Play(s, t, t + 1 / 30.0);
            Assert.Equal(blocks ? InstanceSessionPoe2.DefenceOutcome.Blocked : InstanceSessionPoe2.DefenceOutcome.Hit, s.LastDefence);
            return t;
        });

    static Bench.Scene Rolled(double ago) => new("rolled", Before: (s, t) => { s.Handle(Roll, t); s.Handle(Release, t + 0.02); return Bench.Play(s, t, t + ago); });

    static Bench.Scene Scene(string name) => name switch
    {
        "part of the ward" => Ward(500), "all of the ward" => Ward(1000),
        "blocked" => Struck(true), "hit" => Struck(false),
        "rolled" => Rolled(1.5), "rolled five seconds ago" => Rolled(5.1),
        "a mana flask at work" => new(name, Before: (s, t) => { s.SetPools(mana: 1); s.Handle(Convert.FromHexString("008C0000000001"), t); return Bench.Play(s, t, t + 0.1); }),
        _ => Bench.Scenes[name],
    };

    [Theory]
    [InlineData("attack_speed_+%_while_missing_ward", "attack seconds", "part of the ward", "all of the ward")]
    [InlineData("attack_speed_+%_if_have_blocked_recently", "attack seconds", "blocked", "hit")]
    [InlineData("cast_speed_+%_during_mana_flask_effect", "spell seconds", "a mana flask at work", "mana flask used")]   // used at almost full mana, it has ended
    [InlineData("skill_speed_+%_while_on_full_mana", "spell seconds", "plain", "low mana")]
    [InlineData("skill_speed_+%_if_consumed_frenzy_charge_recently", "spell seconds", "frenzy charge consumed", "plain")]
    [InlineData("mana_cost_efficiency_+%_if_dodge_rolled_recently", "fireball cost", "rolled", "rolled five seconds ago")]
    [InlineData("mana_cost_efficiency_+%_if_not_dodge_rolled_recently", "fireball cost", "rolled five seconds ago", "rolled")]
    [InlineData("base_mana_cost_efficiency_+%_while_on_low_mana", "fireball cost", "low mana", "plain")]
    [InlineData("attack_mana_cost_efficiency_+%_if_used_mana_flask_in_past_8_seconds", "lightning arrow cost", "mana flask used", "life flask used")]
    public void It_changes_the_record_only_while_its_condition_holds(string stat, string probe, string scene, string without)
    {
        if (!PresetWorldPoe2.Ready) return;
        var one = new Dictionary<string, int> { [stat] = 100 };
        double plain = Bench.Probes[probe](Scene(scene), null), with = Bench.Probes[probe](Scene(scene), one);
        Assert.True(plain > 0);
        Assert.InRange(with, plain / 2 - (probe.EndsWith("cost") ? 0.51 : 0.002), plain / 2 + (probe.EndsWith("cost") ? 0.51 : 0.002));
        Assert.Equal(Bench.Probes[probe](Scene(without), null), Bench.Probes[probe](Scene(without), one), 6);
    }

    [Fact]
    public void Attacks_do_not_take_the_efficiency_of_attacks_from_a_spell()
    {
        if (!PresetWorldPoe2.Ready) return;
        const string stat = "attack_mana_cost_efficiency_+%_if_used_mana_flask_in_past_8_seconds";
        var scene = Scene("mana flask used");
        Assert.Equal(Bench.Probes["fireball cost"](scene, null), Bench.Probes["fireball cost"](scene, new Dictionary<string, int> { [stat] = 100 }));
    }

    [Fact]
    public void Costs_rise_with_each_whole_200_of_mana_spent_recently()
    {
        if (!PresetWorldPoe2.Ready) return;
        var (s, t) = Bench.Enter(Bench.Plain with { Stats = new Dictionary<string, int> { ["base_maximum_mana"] = 50_000, ["base_cast_speed_+%"] = 1000 } },
            new Dictionary<string, int> { ["mana_cost_+%_per_200_mana_spent_recently"] = 10 }, "FireballPlayer");
        s.Arrange("mana", t, "off");
        t = Bench.Play(s, t, t + 0.1);
        int first = 0, spent = 0;
        for (int k = 0; k < 14; k++)
        {
            int before = s.PlayerMana, expected = first + first * (spent / 200 * 10) / 100;   // the increase is cut (0x1427d1690)
            s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 205, 200), t);
            s.Handle(Release, t);
            int cost = before - s.PlayerMana;
            if (k == 0) first = cost;
            else Assert.Equal(expected, cost);
            spent += cost;
            Assert.Equal(spent, s.PlayerState("total_mana_spent_recently", t));
            t = Bench.Play(s, t, t + 0.2);
        }
        Assert.True(spent > 400, $"{spent} spent");
        t = Bench.Play(s, t, t + 5);
        int full = s.PlayerMana;
        s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 205, 200), t);
        Assert.Equal(first, full - s.PlayerMana);
    }

    [Fact]
    public void Each_different_spell_of_the_last_four_seconds_counts()
    {
        if (!PresetWorldPoe2.Ready) return;
        const string stat = "cast_speed_+%_per_num_unique_spells_cast_recently";
        var scene = Scene("two spells cast");   // the second was used 2.1 seconds ago, the first 1.5 before it
        double plain = Bench.Probes["spell seconds"](scene, null);
        Assert.InRange(Bench.Probes["spell seconds"](scene, new Dictionary<string, int> { [stat] = 25 }), plain / 1.5 - 0.002, plain / 1.5 + 0.002);
    }

    [Fact]
    public void The_area_of_attacks_grows_with_intelligence_and_loses_its_fraction()
    {
        if (!PresetWorldPoe2.Ready) return;
        const string stat = "attack_area_of_effect_+%_per_10_int";
        foreach (int value in new[] { 3, 7 })
        {
            var s = Bench.World(Bench.Plain with { Weapon = Bench.BaseOf(6), Also = "FireballPlayer", Stats = new Dictionary<string, int> { ["additional_intelligence"] = 38 } },
                new Dictionary<string, int> { [stat] = value }, "LightningArrowPlayer");
            int area = value * s.Sheet.Intelligence / 10;
            Assert.True(area > value);
            Assert.Equal(Math.Floor(Math.Sqrt(1 + area / 100.0) * 100) / 100, s.GemModifiers(InstanceGemsPoe2.GemSkillId(0)).RadiusMultiplier, 6);
            Assert.Equal(1, s.GemModifiers(InstanceGemsPoe2.GemSkillId(1)).RadiusMultiplier, 6);   // a spell
        }
    }

    [Fact]
    public void Ward_regenerates_faster_after_a_critical_hit()
    {
        if (!PresetWorldPoe2.Ready) return;
        double Gained(string scene, int increase)
        {
            var sceneWith = Bench.Scenes[scene];
            var (s, t) = Bench.Enter(sceneWith with { Stats = new Dictionary<string, int>(sceneWith.Stats ?? new Dictionary<string, int>()) { ["base_maximum_ward"] = 100_000 } },
                new Dictionary<string, int> { ["ward_regeneration_rate_+%_if_have_crit_recently"] = increase });
            s.SetPools(ward: 1000);
            t = Bench.Play(s, t, t + 0.1);
            int before = s.PlayerWard;
            Bench.Play(s, t, t + 1);
            return s.PlayerWard - before;
        }
        double plain = Gained("hit an enemy critically", 0);
        Assert.True(plain > 1000);
        Assert.InRange(Gained("hit an enemy critically", 50), plain * 1.5 - 4, plain * 1.5 + 4);
        Assert.Equal(Gained("an attack made", 0), Gained("an attack made", 50));   // no critical hit
    }

    [Fact]
    public void Energy_shield_recharges_faster_after_a_block()
    {
        if (!PresetWorldPoe2.Ready) return;
        double Gained(bool blocks, int increase)
        {
            var scene = Struck(blocks);
            var (s, t) = Bench.Enter(scene with { Foe = scene.Foe! with { SwingMs = 4000 }, Stats = new Dictionary<string, int>(scene.Stats!) { ["base_maximum_energy_shield"] = 100_000 } },
                new Dictionary<string, int> { ["energy_shield_recharge_rate_+%_if_blocked_recently"] = increase });
            s.SetPools(shield: 1000, lostAt: t - 100);
            t = Bench.Play(s, t, t + 0.1);
            int before = s.PlayerEnergyShield;
            Bench.Play(s, t, t + 1);
            return s.PlayerEnergyShield - before;
        }
        double plain = Gained(true, 0);
        Assert.True(plain > 1000);
        Assert.InRange(Gained(true, 50), plain * 1.5 - 4, plain * 1.5 + 4);
        Assert.Equal(Gained(false, 0), Gained(false, 50));
    }
}
