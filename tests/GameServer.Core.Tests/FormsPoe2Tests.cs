using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>The animal forms (InstanceSessionPoe2.Forms.cs) with the real game data.</summary>
public class FormsPoe2Tests
{
    static InstanceSessionPoe2 Druid(string effect, params string[] others) =>
        Fight(effect, 1, [Still(212, 200)], CharacterClass.Druid, null, others);

    [Theory]
    [InlineData("BearMaulPlayer", Poe2ShapeShiftForm.Bear)]
    [InlineData("FuriousSlamPlayer", Poe2ShapeShiftForm.Bear)]
    [InlineData("WolfPouncePlayer", Poe2ShapeShiftForm.Wolf)]
    [InlineData("LunarAssaultPlayer", Poe2ShapeShiftForm.Wolf)]
    [InlineData("RollingMagmaPlayer", Poe2ShapeShiftForm.Wyvern)]
    [InlineData("WyvernRendPlayer", Poe2ShapeShiftForm.Wyvern)]
    public void A_skill_turns_the_player_into_its_animal(string effect, Poe2ShapeShiftForm form)
    {
        if (!Ready) return;
        var s = Druid(effect);
        Assert.Equal(Poe2ShapeShiftForm.Human, s.Form);
        Use(s, 1, 2.5, 12, target: 0);
        Assert.Equal(form, s.Form);
    }

    // Every skill by its table row; Stormhunt has no type that says it is a wolf's.
    [Fact]
    public void A_skill_s_form_is_its_row_s()
    {
        if (!Ready) return;
        var gems = PresetWorldPoe2.Gems.Gems.Where(g => g.Effect.Form is 1 or 2 or 4 && !g.Is("Triggered")).ToList();
        Assert.True(gems.Count > 15);
        Assert.All(gems, g => Assert.Equal((Poe2ShapeShiftForm)g.Effect.Form, Poe2ShapeShiftForms.Of(g.Effect)));
        Assert.Equal(["StormhuntPlayer"], gems.Where(g => !g.Is("Shapeshift")).Select(g => g.Effect.Id));
        Assert.DoesNotContain(PresetWorldPoe2.Gems.Gems, g => g.Is("Shapeshift") && g.Effect.Form == 0);
    }

    // The clips of the animal's own ACT, whatever is in the hands; the bear's Maul has others when it stands.
    [Fact]
    public void An_animal_s_attack_is_timed_by_the_animal_s_clip()
    {
        if (!Ready) return;
        const string druid = "Metadata/Characters/StrInt/StrIntFour";
        var clips = PresetWorldPoe2.Clips;
        var (magma, gap) = clips.Contact(druid, "RollingMagmaPlayer", null, null, 1);
        Assert.Null(gap);
        Assert.Equal(0.408, Assert.Single(magma!.Contacts), 3);
        Assert.Contains("other stance", clips.Contact(druid, "BearMaulPlayer", null, null, 1).Gap, StringComparison.Ordinal);
        Assert.True(clips.Has(druid, "StormhuntPlayer|perfect", null, null));
    }

    [Fact]
    public void A_skill_of_no_form_turns_it_back_and_a_dodge_roll_does_not()
    {
        if (!Ready) return;
        var s = Druid("BearMaulPlayer", "VolcanoPlayer");
        Use(s, 1, 3, 12, target: 0);
        s.Handle(PresetWorldPoe2.UseAt(Poe2StartingSkills.DodgeRollId, 0, 20), 3);
        Run(s, 3, 4);
        Assert.Equal(Poe2ShapeShiftForm.Bear, s.Form);
        Use(s, 4, 6, 40, hold: 0.6, slot: 1);
        Assert.Equal(Poe2ShapeShiftForm.Human, s.Form);
    }

    [Fact]
    public void Each_form_gives_its_stats_and_human_none()
    {
        if (!Ready) return;
        var bear = Druid("BearMaulPlayer");
        var before = bear.CombatStats(0.9);
        Assert.Equal(0, before.GetValueOrDefault("armour_%_applies_to_fire_cold_lightning_damage"));
        double armour = bear.PlayerArmour(0.9);
        Use(bear, 1, 2.5, 12, target: 0);
        Assert.Equal(30, bear.CombatStats(2.5).GetValueOrDefault("armour_%_applies_to_fire_cold_lightning_damage"));
        Assert.True(bear.PlayerArmour(2.5) >= armour + 900);   // 10 per level at level 90

        var wyvern = Druid("WyvernRendPlayer");
        double threshold = wyvern.PlayerAilmentThreshold(0.9);
        Use(wyvern, 1, 2.5, 12, target: 0);
        Assert.Equal(1.5, wyvern.PlayerAilmentThreshold(2.5) / threshold, 2);
        Assert.Equal(50, wyvern.CombatStats(2.5).GetValueOrDefault("energy_shield_delay_-%"));
    }

    [Theory]
    [InlineData("damage_+%_while_shapeshifted", 1.5)]
    [InlineData("damage_+%_while_wielding_two_handed_weapon_none", 1.0)]
    public void An_animals_hit_grows_by_the_damage_while_shapeshifted(string stat, double times)
    {
        if (!Ready) return;
        double Second(int value)
        {
            var s = Druid("BearMaulPlayer");
            s.BonusPlayerStats["attack_minimum_added_physical_damage"] = s.BonusPlayerStats["attack_maximum_added_physical_damage"] = 1000;
            s.BonusPlayerStats[stat] = value;
            s.CombatRandom = new ItemWorldPoe2.Always(0.5);
            WornStats.Set(s, "_random", new ItemWorldPoe2.Always(0.5));
            Use(s, 1, 3, 12, target: 0);
            double before = Lost(s, 0);
            Use(s, 3, 5, 12, target: 0);
            return Lost(s, 0) - before;
        }
        Assert.True(Second(0) > 100);
        Assert.Equal(times, Second(50) / Second(0), 2);
    }

    [Fact]
    public void The_forms_bonuses_grow_by_their_effect()
    {
        if (!Ready) return;
        double Armour(int effect)
        {
            var s = Druid("BearMaulPlayer");
            s.BonusPlayerStats["shapeshift_form_stats_effect_+%"] = effect;
            double human = s.CombatStats(0.9).GetValueOrDefault("base_physical_damage_reduction_rating");
            Use(s, 1, 2.5, 12, target: 0);
            Assert.Equal(30 * (100 + effect) / 100, s.CombatStats(2.5).GetValueOrDefault("armour_%_applies_to_fire_cold_lightning_damage"));
            return s.CombatStats(2.5).GetValueOrDefault("base_physical_damage_reduction_rating") - human;
        }
        Assert.Equal(900, Armour(0));
        Assert.Equal(1080, Armour(20));
        int Walk(int effect)
        {
            var s = Druid("WolfShredPlayer");
            s.BonusPlayerStats["shapeshift_form_stats_effect_+%"] = effect;
            Use(s, 1, 2.5, 12, target: 0);
            Assert.Equal(Poe2ShapeShiftForm.Wolf, s.Form);
            return s.Sheet.MovementPermyriad / 100;
        }
        Assert.Equal(30, Walk(0));
        Assert.Equal(36, Walk(20));
    }

    // "+0.3 seconds to use time if Shapeshift required": the first Maul only.
    [Fact]
    public void Maul_takes_longer_only_when_it_has_to_turn()
    {
        if (!Ready) return;
        double FirstHit(InstanceSessionPoe2 s, double at)
        {
            double life = s.MonsterLife(0);
            s.Handle(PresetWorldPoe2.UseOn(Slot(), s.MonsterId(0), 212, 200), at);
            for (double t = at; t < at + 4; t += 1 / 120.0) { s.Tick(t); if (s.MonsterLife(0) < life) { s.Handle(Convert.FromHexString("01AC00"), t); return t - at; } }
            return double.NaN;
        }
        var s = Fight("BearMaulPlayer", 1, [Still(205, 200)], CharacterClass.Druid);
        double turning = FirstHit(s, 1), bear = FirstHit(s, 8);
        Assert.True(turning > bear + 0.05, $"{turning} {bear}");
    }

    [Fact]
    public void Passives_that_ask_for_a_form_count_only_in_one()
    {
        if (!Ready) return;
        var s = Druid("BearMaulPlayer");
        s.BonusPlayerStats["armour_+%_while_shapeshifted"] = 50;
        s.BonusPlayerStats["hit_damage_stun_multiplier_+%_if_youve_shapeshifted_to_animal_recently"] = 20;
        Assert.Equal(0, s.CombatStats(0.9).GetValueOrDefault("physical_damage_reduction_rating_+%"));
        Use(s, 1, 2.5, 12, target: 0);
        Assert.Equal(50, s.CombatStats(2.5).GetValueOrDefault("physical_damage_reduction_rating_+%"));
        Assert.Equal(20, s.CombatStats(2.5).GetValueOrDefault("hit_damage_stun_multiplier_+%"));
        Run(s, 2.5, 7);
        Assert.Equal(0, s.CombatStats(7).GetValueOrDefault("hit_damage_stun_multiplier_+%"));
        Assert.Equal(50, s.CombatStats(7).GetValueOrDefault("physical_damage_reduction_rating_+%"));
    }

    // Poe2ShapeShiftForms is the one place for these: Poe2ConditionalStats has rows for some with the state is_shapeshifted, which
    // the player's states must not offer, or they count twice.
    [Fact]
    public void Each_stat_that_asks_for_a_form_counts_once_in_it_and_not_outside()
    {
        if (!Ready) return;
        Assert.DoesNotContain("is_shapeshifted", InstanceSessionPoe2.PlayerStates);
        foreach (var (stat, plain) in Poe2ShapeShiftForms.WhileShapeshifted)
        {
            (int Human, int Bear) With(int value)
            {
                var s = Druid("BearMaulPlayer");
                if (value != 0) s.BonusPlayerStats[stat] = value;
                int human = s.CombatStats(0.9).GetValueOrDefault(plain);
                Use(s, 1, 2.5, 12, target: 0);
                Assert.Equal(Poe2ShapeShiftForm.Bear, s.Form);
                return (human, s.CombatStats(2.5).GetValueOrDefault(plain));
            }
            var (without, with) = (With(0), With(7));
            Assert.True(with.Human == without.Human, stat);
            Assert.True(with.Bear == without.Bear + 7, $"{stat}: {without.Bear} -> {with.Bear}");
        }
    }

    [Fact]
    public void Cannot_shapeshift_refuses_the_skill()
    {
        if (!Ready) return;
        var s = Druid("BearMaulPlayer");
        s.BonusPlayerStats["cannot_shapeshift"] = 1;
        Use(s, 1, 3, 12, target: 0);
        Assert.Equal(Poe2ShapeShiftForm.Human, s.Form);
        Assert.Equal(0, Lost(s, 0));
    }

    [Fact]
    public void The_form_change_is_announced_once()
    {
        if (!Ready) return;
        var s = Druid("BearMaulPlayer");
        List<(Poe2ShapeShiftForm, Poe2ShapeShiftForm)> seen = [];
        s.FormChanged += (from, to, _) => { seen.Add((from, to)); return []; };
        Use(s, 1, 4, 12, hold: 2.5, target: 0);
        Assert.Equal([(Poe2ShapeShiftForm.Human, Poe2ShapeShiftForm.Bear)], seen);
    }

    // wolf_movement_velocity_+%_when_not_sprinting: the walk to a far cell takes less time.
    [Fact]
    public void A_wolf_has_thirty_percent_movement_speed()
    {
        if (!Ready) return;
        var s = Druid("WolfPouncePlayer");
        int before = Movement(s);
        Use(s, 1, 2.5, 12, target: 0);
        Assert.Equal(before + 3000, Movement(s));

        static int Movement(InstanceSessionPoe2 s) => s.CombatStats(s.Form == Poe2ShapeShiftForm.Human ? 0.9 : 2.5).GetValueOrDefault("base_movement_velocity_+%") * 100;
    }

    [Fact]
    public void A_bear_gets_an_endurance_charge_for_each_fifteen_rage_spent()
    {
        if (!Ready) return;
        var s = Druid("BearMaulPlayer");
        List<byte[]> sent = [.. s.GainRage(30, 0.5)];
        Assert.True(s.SpendRage(15, 0.6, sent));
        Assert.Equal(0, s.Charges(ChargeTypePoe2.Endurance, 0.6));   // in human form
        Use(s, 1, 2.5, 12, target: 0);
        sent.AddRange(s.GainRage(30, 2.5));
        Assert.True(s.SpendRage(10, 2.5, sent));
        Assert.Equal(0, s.Charges(ChargeTypePoe2.Endurance, 2.5));
        Assert.True(s.SpendRage(5, 2.6, sent));
        Assert.Equal(1, s.Charges(ChargeTypePoe2.Endurance, 2.6));
    }
}
