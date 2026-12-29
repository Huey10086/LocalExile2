using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;

namespace GameServer.Core.Tests;

/// <summary>Nodes whose effect hangs on what a hit, a kill or a skill meets (InstanceSessionPoe2.ConditionNodes.cs).</summary>
[Collection(SharedState.Name)]
public class ConditionNodesPoe2Tests : SharedState
{
    static bool Off => !PresetWorldPoe2.Ready;
    static Dictionary<string, int> Stats(params (string, int)[] s) => s.ToDictionary(x => x.Item1, x => x.Item2);
    static uint First => InstanceGemsPoe2.GemSkillId(0);
    static int Total(IEnumerable<byte[]> m) => m.Count();
    static int Shock(InstanceSessionPoe2 s, double t) => Total(s.LayGround(new GroundSpecPoe2("ShockedGround", 0, (205, 200), 30, 60, false), t));

    // ---- Rhythm of Ice, Specialty Sapper ----

    [Theory]
    [InlineData(MonsterRarity.Normal, 0, 0)]
    [InlineData(MonsterRarity.Normal, 100, 1)]
    [InlineData(MonsterRarity.Rare, 5, null)]
    [InlineData(MonsterRarity.Rare, 100, null)]
    public void A_freeze_can_be_consumed_more_often_by_the_monsters_power(MonsterRarity rarity, int chance, int? more)
    {
        if (Off) return;
        var (s, t) = Bench.Enter(Bench.Plain with { Targets = [new(Rarity: rarity, Life: 1_000_000_000)] }, Stats(("surpassing_chance_%_per_monster_power_for_freeze_consumptions_+", chance), ("damage_+%", 5_000_000)), "IceNovaPlayer");
        double power = (double)WornStats.Call(s, "PowerOf", 0)!;
        int sure = (int)(chance * power) / 100;
        s.ChargeRandom = new ItemWorldPoe2.Always(0.999);
        Bench.UseGem(s, t);
        for (double end = t + 3; t < end && !s.IsMonsterFrozen(0, t);) t = Bench.Play(s, t, t + 0.05);
        Assert.True(s.IsMonsterFrozen(0, t));
        Assert.Equal(InstanceSessionPoe2.ConsumptionsOf(rarity) + (more ?? sure), s.FreezeConsumptionsLeft(0, t));
        if (rarity == MonsterRarity.Rare && chance == 100) Assert.True(sure > 1);
    }

    [Theory]
    [InlineData("FreezingTrapThrowPlayer", "freeze_applied_by_hazards_can_be_consumed_an_additional_time")]
    [InlineData("ElectrocutionTrapThrowPlayer", "electrocute_applied_by_hazards_can_be_consumed_an_additional_time")]
    public void What_a_hazard_froze_or_electrocuted_can_be_consumed_once_more(string trap, string node)
    {
        if (Off) return;
        int Left(string? stat)
        {
            var (s, t) = Bench.Enter(Bench.Plain with { Weapon = Bench.BaseOf(Bench.GemOf(trap).Weapons![0]), Targets = [new(Life: 1_000_000_000)] },
                Stats(("damage_+%", 5_000_000), ("skills_treat_electrocuted_targets_as_frozen", 1), (stat ?? "dummy", 1)), trap);
            Bench.UseGem(s, t);
            bool Held() => s.IsMonsterFrozen(0, t) || (bool)WornStats.Call(s, "MonsterElectrocuted", 0, t)!;
            for (double end = t + 5; t < end && !Held();) t = Bench.Play(s, t, t + 0.05);
            Assert.True(Held());
            return s.FreezeConsumptionsLeft(0, t);
        }
        int plain = Left(null);
        Assert.Equal(1, plain);
        Assert.Equal(2, Left(node));
    }

    // ---- One with the Storm ----

    [Theory]
    [InlineData(0, 1, 0)]
    [InlineData(1, 0, 3)]
    [InlineData(1, 1, 6)]
    [InlineData(3, 1, 12)]
    public void A_quarterstaff_skill_counts_an_additional_power_charge(int charges, int more, int shots)
    {
        if (Off) return;
        var (s, t) = Bench.Enter(Bench.Plain with { Weapon = Bench.BaseOf(16), Targets = [new(208), new(260)] },
            Stats(("quarterstaff_skills_that_consume_power_charges_count_as_consuming_x_additional_power_charges", more), ("base_maximum_power_charges", 5)), "FallingThunderPlayer");
        if (charges > 0) Total(s.GainCharges(ChargeTypePoe2.Power, charges, t));
        int volley = 0;
        var flying = (System.Collections.ICollection)WornStats.Get(s, "_skillProjectiles")!;
        Bench.UseGem(s, t);
        for (double end = t + 2; t < end;) { t = Bench.Play(s, t, t + 0.01); volley = Math.Max(volley, flying.Count); }
        Assert.Equal((shots, 0), (volley, s.Charges(ChargeTypePoe2.Power, t)));
    }

    // ---- Sniper ----

    [Fact]
    public void An_arrows_critical_bonus_grows_with_its_way()
    {
        if (Off) return;
        const string Node = "arrow_critical_strike_damage_+%_max_as_distance_travelled_increases";
        int At(double metres)
        {
            var (s, _) = Bench.Enter(Bench.Plain with { Weapon = Bench.BaseOf(6) }, Stats((Node, 50)));
            WornStats.Set(s, "_hitFlown", metres * InstanceSessionPoe2.AreaCells(10));
            return (int)WornStats.Call(s, "ArrowFlownCritical")!;
        }
        Assert.Equal((0, 25, 50, 50), (At(0), At(3.501), At(7.001), At(20)));
        // In a fight: a base bonus of 100 % is 150 % at 7 metres.
        double Hit(string weapon, int x, int value) => Bench.Strike(Bench.Plain with { Weapon = weapon, Targets = [new(X: x)] },
            Stats(("critical_strike_chance_+%", 1_000_000), ("attack_minimum_added_physical_damage", 10_000), ("attack_maximum_added_physical_damage", 10_000), (Node, value)), weapon == Bench.BaseOf(6) ? "LightningArrowPlayer" : null).Hit;
        string bow = Bench.BaseOf(6);
        double far = Hit(bow, 290, 50) / Hit(bow, 290, 0), near = Hit(bow, 215, 50) / Hit(bow, 215, 0);
        Assert.Equal(1.25, far, 0.01);
        Assert.InRange(near, 1, 1.1);
    }

    // ---- Coursing Energy, Touch of the Grave ----

    [Theory]
    [InlineData(true, 1, true)]
    [InlineData(false, 1, false)]
    [InlineData(true, 0, false)]
    public void Lightning_electrocutes_who_stands_on_shocked_ground(bool ground, int node, bool held)
    {
        if (Off) return;
        var (s, t) = Bench.Enter(Bench.Plain, Stats(("all_lightning_damage_to_enemies_on_shocked_ground_can_electrocute", node), ("damage_+%", 5_000_000)), "SparkPlayer");
        if (ground) Shock(s, t);
        Bench.UseGem(s, t);
        bool was = false;
        for (double end = t + 2; t < end;) { t = Bench.Play(s, t, t + 0.05); was |= (bool)WornStats.Call(s, "MonsterElectrocuted", 0, t)!; }
        Assert.Equal(held, was);
    }

    [Theory]
    [InlineData(1, true, true)]
    [InlineData(1, false, false)]
    [InlineData(0, true, false)]
    public void Physical_critical_hits_of_spells_build_pin(int node, bool critical, bool builds)
    {
        if (Off) return;
        var use = Bench.Strike(Bench.Plain, Stats(("physical_spell_damage_can_pin_on_critical_hit", node), ("non_skill_base_all_damage_%_to_gain_as_physical", 100),
            ("critical_strike_chance_+%", critical ? 1_000_000 : -1000)), "SparkPlayer");
        Assert.True(use.Hit > 0);
        Assert.Equal(builds, use.Session.MonsterPinShare(0) > 0);
    }

    // ---- Fragments ----

    static (InstanceSessionPoe2 S, double At) Escape(int x, params (string, int)[] stats) =>
        Bench.Enter(Bench.Plain with { Weapon = Bench.BaseOf(6), Targets = [new(230), .. x > 0 ? [new Bench.Target(230, 200 + x)] : Array.Empty<Bench.Target>()] }, Stats(stats), "EscapeShotPlayer");

    static int Fired(InstanceSessionPoe2 s, ref double t)
    {
        int most = 0;
        Bench.UseGem(s, t);
        for (double end = t + 2; t < end;) { t = Bench.Play(s, t, t + 0.02); most = Math.Max(most, s.WaitingFragments); }
        return most;
    }

    [Fact]
    public void Three_more_fragments_when_none_were_triggered_lately()
    {
        if (Off) return;
        var (plain, a) = Escape(0);
        var (with, b) = Escape(0, ("fragment_skill_fires_X_additional_projectiles_if_no_fragments_triggered_recently", 3));
        int usual = Fired(plain, ref a);
        Assert.True(usual > 0);
        Assert.Equal(usual + 3, Fired(with, ref b));
        var gem = PresetWorldPoe2.Gems.Triggered("EscapeShotIceFragmentPlayer")!;
        int Count(double at) => (int)WornStats.Call(with, "FragmentsFired", gem, 7, at)!;
        Assert.Equal(7, Count(b + 1));
        Assert.Equal((7, 10), (Count(b + 4.9), Count(b + 9)));
    }

    // Detonation Time 2.5 seconds: two whole ones, so 20 % for 10 % a second.
    [Fact]
    public void Fragments_reach_farther_by_their_detonation_time()
    {
        if (Off) return;
        double Wider(params (string, int)[] stats)
        {
            var (s, t) = Escape(0, stats);
            Bench.UseGem(s, t);
            for (double end = t + 2; t < end && s.WaitingFragments == 0;) t = Bench.Play(s, t, t + 0.02);
            var group = ((System.Collections.IEnumerable)WornStats.Get(s, "_fragments")!).Cast<object>().First();
            return (double)group.GetType().GetProperty("Wider")!.GetValue(group)!;
        }
        const string Node = "fragment_skill_area_of_effect_+%_per_second_of_detonation_time";
        Assert.Equal(1, Wider());
        Assert.Equal(1.09, Wider((Node, 10)), 6);        // the client's radius goes by whole percents
        Assert.Equal(1.04, Wider((Node, 10), ("fragment_skill_detonation_time_+%", -30)), 6);
        // In a fight: what the wider blast reaches, all in all, over many places.
        int Reached(int value) => Enumerable.Range(1, 45).Count(x =>
        {
            var (s, t) = Escape(x, (Node, value));
            int life = s.MonsterLife(1);
            Bench.UseGem(s, t);
            t = Bench.Play(s, t, t + 1.5);
            life = s.MonsterLife(1);          // after the arrow's own blast
            Bench.Play(s, t, t + 3);
            return s.MonsterLife(1) < life;
        });
        Assert.True(Reached(300) > Reached(0));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(100, 2)]
    public void An_ice_fragment_detonates_a_second_time(int chance, int blasts)
    {
        if (Off) return;
        var (s, t) = Escape(0, ("ice_fragment_%_chance_to_explode_twice", chance));
        Bench.UseGem(s, t);
        for (double end = t + 2; t < end && s.WaitingFragments == 0;) t = Bench.Play(s, t, t + 0.02);
        t = Bench.Play(s, t, t + 1);
        int life = s.MonsterLife(0);
        var at = new List<double>();
        for (double end = t + 4; t < end;)
        {
            t = Bench.Play(s, t, t + 0.02);
            if (s.MonsterLife(0) < life) at.Add(t);
            life = s.MonsterLife(0);
        }
        Assert.Equal(blasts, at.Count);
        if (blasts == 2) Assert.Equal(0.5, at[1] - at[0], 0.05);
    }

    // ---- Melting Flames ----

    [Theory]
    [InlineData(1, 3.05, 1.03)]
    [InlineData(1, 20, 1.10)]
    [InlineData(0, 20, 1)]
    public void An_enemy_takes_more_fire_for_every_second_it_was_ignited(int each, double seconds, double more)
    {
        if (Off) return;
        const string Node = "permanent_fire_damage_+%_per_second_of_ignite_up_to_10%";
        double Taken(double ignited, Poe2DamageType type)
        {
            var (s, t) = Bench.Enter(Bench.Plain, Stats((Node, each)));
            if (ignited > 0) Total((IEnumerable<byte[]>)WornStats.Call(s, "SpellAddDot", 0, "ignite", 1.0, t + ignited, t, "ignited")!);
            t = Bench.Play(s, t, t + ignited + 3);      // the ignite is over: the damage taken stays
            return (double)WornStats.Call(s, "RulesTakenMore", 0, (Poe2SkillKinds.Element)(1 << (int)type), t, true, 0u)!;
        }
        Assert.Equal(more, Taken(seconds, Poe2DamageType.Fire) / Taken(0, Poe2DamageType.Fire), 4);
        Assert.Equal(1, Taken(seconds, Poe2DamageType.Cold) / Taken(0, Poe2DamageType.Cold), 4);
    }

    // ---- Fated End ----

    static void Curse(InstanceSessionPoe2 s, double until)
    {
        var made = typeof(InstanceSessionPoe2).GetNestedType("Debuff", System.Reflection.BindingFlags.NonPublic)!.GetConstructors().First(c => c.GetParameters().Length > 5);
        WornStats.Call(s, "AddDebuff", 0, made.Invoke(["EnfeeblePlayer", Poe2SkillKinds.Kind.Curse, null, until, 1.0, 1.0, new Dictionary<Poe2SkillKinds.Element, int>(), 0.0, 1.0]));
    }

    [Theory]
    [InlineData(0, true, true)]
    [InlineData(1, true, false)]
    [InlineData(1, false, true)]
    public void A_cursed_enemy_does_not_recharge_its_shield(int node, bool cursed, bool recharges)
    {
        if (Off) return;
        var s = MonsterShieldPoe2Tests.World(MonsterShieldPoe2Tests.Wraith());
        s.BonusPlayerStats["enemies_you_curse_cannot_recharge_energy_shield"] = node;
        MonsterShieldPoe2Tests.Hit(s, 10);
        if (cursed) Curse(s, 60);
        for (double t = 1; t < 20; t += 0.1) s.Tick(t);
        Assert.Equal(recharges ? 32 : 22, s.MonsterShield(0));
    }

    // ---- Coagulation ----

    [Theory]
    [InlineData(false, 1.2)]
    [InlineData(true, 1)]
    public void Ground_surfaces_of_the_player_are_larger(bool hostile, double area)
    {
        if (Off) return;
        double Radius(int more)
        {
            var (s, t) = Bench.Enter(Bench.Plain, Stats(("ground_surface_area_of_effect_+%_final", more)));
            s.GroundEffectTable = Poe2GroundEffects.Load(PresetWorldPoe2.Table("ground-effects.json"));
            Total(s.LayGround(new GroundSpecPoe2("ChilledGround", 0, (230, 200), 20, 10, hostile), t));
            return s.GroundEffectsNow.Single().RadiusCells;
        }
        Assert.Equal(area, Math.Pow(Radius(20) / Radius(0), 2), 4);
    }

    // ---- Catalytic Trigger ----

    [Theory]
    [InlineData(50, 0, false)]
    [InlineData(50, 1, false)]
    [InlineData(50, 2, true)]
    [InlineData(0, 2, false)]
    public void A_kill_gives_the_traps_a_use_by_the_ailments_on_the_dead(int chance, int ailments, bool gives)
    {
        if (Off) return;
        const string Trap = "FreezingTrapThrowPlayer";
        var (s, t) = Bench.Enter(Bench.Plain with { Weapon = Bench.BaseOf(Bench.GemOf(Trap).Weapons![0]), Targets = [new(300, 200, Life: 100)] },
            Stats(("%_chance_on_kill_per_ailment_on_enemy_to_reset_single_cooldown_charge_of_each_trap_skill_independently", chance)), Trap);
        s.ChargeRandom = new ItemWorldPoe2.Always(0.75);
        int whole = s.SkillUsesLeft(First, t) ?? 0;
        s.Handle(PresetWorldPoe2.UseAt(First, 0, 40), t);
        s.Handle(Convert.FromHexString("01AC00"), t + 0.05);
        t = Bench.Play(s, t, t + 1);
        Assert.Equal(whole - 1, s.SkillUsesLeft(First, t));
        foreach (string kind in new[] { "bleeding", "ignited" }.Take(ailments)) Total(s.ApplyBuff(s.MonsterId(0), kind, 5, t));
        WornStats.Call(s, "DamageMonster", 0, 1000, t, 0, true, true, false, false, false);
        Bench.Play(s, t, t + 0.05);
        Assert.Equal(0, s.MonsterLife(0));
        Assert.Equal(gives ? whole : whole - 1, s.SkillUsesLeft(First, t));
    }

    // ---- Kaom's Blessing ----

    [Theory]
    [InlineData("FireballPlayer", 1, 1.3)]
    [InlineData("FireballPlayer", 0, 1)]
    [InlineData("FrostboltPlayer", 1, 1)]
    public void The_first_fire_spell_after_a_warcry_is_ancestrally_boosted(string spell, int node, double more)
    {
        if (Off) return;
        var hits = new List<double>();
        foreach (bool cries in new[] { false, true })
        {
            var (s, t) = Bench.Enter(Bench.Plain with { Weapon = Bench.BaseOf(5), Also = "SeismicCryPlayer", GemLevel = 20, Roll = 0.5, Whole = true, CriticalRoll = 0.99 },
                Stats(("passive_notable_kaomsblessing_fire_spells_ancestral_boosted_when_you_warcry", node)), spell);
            if (cries)
            {
                s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(1), 5, 0), t);
                s.Handle(Convert.FromHexString("01AC00"), t + 0.05);
            }
            t = Bench.Play(s, t, t + 3);
            foreach (int _ in new[] { 1, 2 })
            {
                s.CombatRandom = new ItemWorldPoe2.Always(0.5);
                int life = s.MonsterLife(0);
                Bench.UseGem(s, t);
                for (double end = t + 3; t < end && s.MonsterLife(0) == life;) t = Bench.Play(s, t, t + 0.02);
                hits.Add(life - s.MonsterLife(0));
                t = Bench.Play(s, t, t + 8);
            }
        }
        Assert.Equal(more, hits[2] / hits[0], 0.03);
        Assert.Equal(1, hits[3] / hits[1], 0.03);
    }

    // ---- Lone Warrior ----

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void Auras_and_banners_do_not_reach_the_allies(int node)
    {
        if (Off) return;
        var s = AlliesPoe2Tests.Planted(AlliesPoe2Tests.Warrior, "WarBannerReservationPlayer", 1, true);
        s.BonusPlayerStats["buff_auras_dont_affect_allies"] = node;
        Assert.Equal(node == 0 ? 50 : 0, (int)WornStats.Call(s, "AllyStat", AlliesPoe2Tests.Minion(s), "accuracy_rating_+%", 8.0)!);
        var with = AlliesPoe2Tests.World(AlliesPoe2Tests.Warrior, AlliesPoe2Tests.Transience, stats: ("buff_auras_dont_affect_allies", node));
        var without = AlliesPoe2Tests.World(AlliesPoe2Tests.Warrior, AlliesPoe2Tests.Malice);
        double Speed(InstanceSessionPoe2 w) => (double)WornStats.Call(w, "MinionSpeedMore", AlliesPoe2Tests.Minion(w), 2.0)!;
        Assert.Equal(node == 0, Speed(with) > Speed(without));
    }
}
