using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Infusions and remnants (InstanceSessionPoe2.Infusions.cs): KeywordPopups ElementalInfusion and Remnant, and what
/// each skill's text says it makes or consumes, with the real game data at the skill's first and last level.</summary>
public class InfusionsPoe2Tests
{
    static readonly System.Reflection.MethodInfo Fuel = Private("GainFuel"), AilmentOf = Private("SpellAilmentOf");
    static System.Reflection.MethodInfo Private(string name) => typeof(InstanceSessionPoe2).GetMethod(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;

    // Shocks or freezes a monster until a time, as a hit would.
    internal static void Afflict(InstanceSessionPoe2 s, int i, string field, double until)
    {
        object a = AilmentOf.Invoke(s, [i])!;
        a.GetType().GetField(field)!.SetValue(a, until);
        if (field == "ShockUntil") a.GetType().GetField("Shock")!.SetValue(a, 0.2);
    }

    static InstanceSessionPoe2 Cast(string effect, int level, IReadOnlyList<Poe2Monster> monsters, params string[] others) =>
        Fight(effect, level, monsters, CharacterClass.Sorceress, [], others);

    static void Give(InstanceSessionPoe2 s, InfusionPoe2 type, int n = 1, double at = 0.9) => _ = s.GainInfusion(type, n, at).Count();

    // What the monsters lost to one cast at (dx, dy), with an infusion or without.
    static double[] Dealt(string effect, int level, IReadOnlyList<Poe2Monster> monsters, InfusionPoe2? with, int dx, double until = 4, int? target = null)
    {
        var s = Cast(effect, level, monsters);
        if (with is { } type) Give(s, type);
        Use(s, 1, until, dx, target: target);
        if (with is { } used) Assert.Equal(0, s.Infusions(used));   // consumed, whatever it did
        return [.. Enumerable.Range(0, monsters.Count).Select(i => Lost(s, i))];
    }

    [Fact]
    public void The_most_and_the_time_follow_the_clients_calculators()
    {
        int None(string _) => 0;
        Assert.Equal(3, InfusionsPoe2.Maximum(InfusionPoe2.Fire, None));
        Assert.Equal(6, InfusionsPoe2.Maximum(InfusionPoe2.Fire, id => id switch { "maximum_fire_infusion_stacks" => 1, "additional_maximum_infusion_stacks" => 2, _ => 0 }));
        Assert.Equal(4, InfusionsPoe2.Maximum(InfusionPoe2.Verisium, id => id == "maximum_cold_infusion_stacks" ? 1 : 0));
        Assert.Equal(20, InfusionsPoe2.Seconds(InfusionPoe2.Cold, None));
        Assert.Equal(27, InfusionsPoe2.Seconds(InfusionPoe2.Cold, id => id switch { "infusion_duration_+%" => 25, "cold_infusion_duration_+%" => 10, _ => 0 }));
        Assert.Equal(double.PositiveInfinity, InfusionsPoe2.Seconds(InfusionPoe2.Cold, id => id == "cold_infusion_do_not_expire" ? 1 : 0));
    }

    [Fact]
    public void Three_are_held_at_most_and_all_go_twenty_seconds_after_the_last()
    {
        if (!Ready) return;
        var s = Cast("ArcPlayer", 1, [Still(260, 200)]);
        Give(s, InfusionPoe2.Fire, 2, 1);
        Give(s, InfusionPoe2.Fire, 2, 11);
        Run(s, 11.1, 30.9);
        Assert.Equal(3, s.Infusions(InfusionPoe2.Fire));
        var sent = Run(s, 30.9, 31.2);
        Assert.Equal(0, s.Infusions(InfusionPoe2.Fire));
        // The client learns it from the stat: base_current_fire_infusion_stacks.
        byte[] none = InstanceCombatPoe2.PlayerStatsUpdate(s.PlayerId, [(Protocol.Poe2Build.Stat(0x50d8), 0)]).First();
        Assert.Contains(sent, m => m.Message.SequenceEqual(none));
    }

    [Fact]
    public void A_remnant_lies_twelve_seconds_and_is_collected_by_walking_over_it()
    {
        if (!Ready) return;
        var s = Cast("ArcPlayer", 1, [Still(260, 200)]);
        s.LeaveInfusion(InfusionPoe2.Cold, (215, 200), 0, 1);
        s.LeaveInfusion(InfusionPoe2.Lightning, (203, 200), 0, 1);
        Run(s, 1, 12.9);
        Assert.Equal((0, 1), (s.Infusions(InfusionPoe2.Cold), s.Infusions(InfusionPoe2.Lightning)));
        Assert.Equal([(215, 200)], s.Remnants);
        Run(s, 12.9, 13.1);
        Assert.Empty(s.Remnants);

        s.BonusPlayerStats["remnant_pickup_range_+%"] = 300;
        s.LeaveInfusion(InfusionPoe2.Cold, (215, 200), 0, 14);
        Run(s, 14, 14.2);
        Assert.Equal(1, s.Infusions(InfusionPoe2.Cold));
    }

    // At the maximum a remnant stays for later and the time of those held runs on (patch notes 1.0.0c, web).
    [Fact]
    public void At_the_maximum_a_remnant_stays_and_the_time_runs_on()
    {
        if (!Ready) return;
        var s = Cast("ArcPlayer", 1, [Still(260, 200)]);
        Give(s, InfusionPoe2.Cold, 3, 1);
        s.LeaveInfusion(InfusionPoe2.Cold, (203, 200), 0, 10);
        Run(s, 10, 20.9);
        Assert.Equal(3, s.Infusions(InfusionPoe2.Cold));
        Assert.Equal([(203, 200)], s.Remnants);
        Run(s, 20.9, 21.3);
        Assert.Equal(1, s.Infusions(InfusionPoe2.Cold));
        Assert.Empty(s.Remnants);
    }

    // The skill with support gems beside it in its own slot.
    static InstanceSessionPoe2 Supported(string effect, IReadOnlyList<Poe2Monster> monsters, params string[] supports)
    {
        List<SavedGem> gems = [new(Gem(effect).Hash, 1, 0), .. supports.Select((name, k) => new SavedGem(PresetWorldPoe2.Gems.Gems.First(g => g.Name == name).Hash, 1, 0, k))];
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Sorceress, gems, monsters, random: new Random(1));
        s.PlayerClips = PresetWorldPoe2.Clips;
        s.Arrange("mana", 0.01, "on");
        return s;
    }

    // KeywordPopups ElementalInfusion: "If a Skill repeats or reoccurs, each of them must Consume an Infusion separately to gain the effect."
    [Theory]
    [InlineData("Spell Cascade", 3)]
    [InlineData("Spell Echo", 2)]
    public void Every_copy_of_a_spell_consumes_its_own(string support, int casts)
    {
        if (!Ready) return;
        for (int held = 0; held <= 3; held++)
        {
            var s = Supported("IceNovaPlayer", [Still(215, 200)], support);
            s.GroundEffectsEnabled = true;
            Give(s, InfusionPoe2.Cold, held);
            Use(s, 1, 3.5, 15);
            Assert.Equal(Math.Max(0, held - casts), s.Infusions(InfusionPoe2.Cold));
            Assert.Equal(Math.Min(held, casts), s.GroundEffectsNow.Count(g => g.Type == "ChilledGround"));
        }
        var wall = Supported("FrostWallPlayer", [Still(260, 200)], support);
        Give(wall, InfusionPoe2.Lightning, 3);
        Use(wall, 1, 3.5, 30);
        Assert.Equal(3 - casts, wall.Infusions(InfusionPoe2.Lightning));
    }

    // virtual_maximum_number_of_frost_bombs: 1 + base_limit_+ + orb_skill_limit_+ (Secrets of the Orb). A copy over the limit ends the oldest,
    // which leaves nothing.
    [Theory]
    [InlineData("Spell Echo", false, 0, 1)]
    [InlineData("Spell Echo", true, 0, 2)]
    [InlineData("Spell Echo", false, 1, 2)]
    [InlineData("Spell Cascade", true, 0, 2)]
    [InlineData("Spell Cascade", true, 1, 3)]
    public void The_copies_of_a_frost_bomb_count_against_its_limit(string support, bool overabundance, int node, int infusions)
    {
        if (!Ready) return;
        var s = Supported("FrostBombPlayer", [Still(300, 200)], overabundance ? [support, "Overabundance I"] : [support]);
        if (node > 0) s.BonusPlayerStats["orb_skill_limit_+"] = node;
        Use(s, 1, 8, 40);
        Assert.Equal(infusions, s.Infusions(InfusionPoe2.Cold));
    }

    [Fact]
    public void A_second_orb_of_storms_stays_with_a_higher_limit()
    {
        if (!Ready) return;
        int Orbs(int node, params string[] supports)
        {
            var s = Supported("OrbOfStormsPlayer", [Still(300, 200)], supports);
            if (node > 0) s.BonusPlayerStats["orb_skill_limit_+"] = node;
            for (int k = 0; k < 3; k++) Use(s, 1 + k * 1.2, 2.2 + k * 1.2, 30, 10 * k);
            return s.SpellOrbs.Count;
        }
        Assert.Equal((1, 2, 2, 3), (Orbs(0), Orbs(1), Orbs(0, "Overabundance I"), Orbs(1, "Overabundance I")));
        Assert.Equal(2, Orbs(0, "Overabundance III"));   // skill_has_double_limit
    }

    // Unleash: the seals broken cast the orb again; each orb that expires leaves an infusion, one that the limit ends leaves none.
    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 2)]
    public void An_unleashed_orb_of_storms_leaves_an_infusion_for_each_orb(bool overabundance, int orbs)
    {
        if (!Ready) return;
        var s = Supported("OrbOfStormsPlayer", [Still(300, 200)], overabundance ? ["Unleash", "Overabundance I"] : ["Unleash"]);
        Run(s, 0.1, 8);
        Assert.Equal(2, s.Seals(InstanceGemsPoe2.GemSkillId(0)));
        Use(s, 8, 11, 40);
        Assert.Equal(orbs, s.SpellOrbs.Count);
        Assert.Equal(0, s.Infusions(InfusionPoe2.Lightning));
        Run(s, 11, 26);
        Assert.Empty(s.SpellOrbs);
        Assert.Equal(orbs, s.Infusions(InfusionPoe2.Lightning));
    }

    // A seed beside the target goes into who stands there; more than the limit takes the oldest out.
    [Fact]
    public void A_cascaded_living_bomb_seeds_the_enemies_beside_the_target()
    {
        if (!Ready) return;
        Poe2Monster[] ring = [Still(250, 200), .. Enumerable.Range(0, 24).Select(k => Still(250 + (int)Math.Round(33 * Math.Cos(k * Math.Tau / 24)), 200 + (int)Math.Round(33 * Math.Sin(k * Math.Tau / 24))))];
        int[] Seeded(params string[] supports)
        {
            var s = Supported("LivingBombPlayer", ring, supports);
            Use(s, 1, 2.6, 50, target: 0);
            var bombs = (System.Collections.IEnumerable)typeof(InstanceSessionPoe2).GetField("_spellBombs", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(s)!;
            return [.. bombs.Cast<object>().Select(b => (int)b.GetType().GetProperty("Monster")!.GetValue(b)!)];
        }
        Assert.Equal([0], Seeded());
        Assert.Equal([0], Seeded("Overabundance I"));
        int[] both = Seeded("Spell Cascade", "Overabundance I");
        Assert.Equal(2, both.Distinct().Count());
        Assert.DoesNotContain(0, both);          // the first of the three is the oldest
    }

    // The client takes the infusion as the first ember leaves (0x141f5cad0), one for the whole fusillade.
    [Fact]
    public void A_fusillade_consumes_one_lightning_infusion_as_it_leaves()
    {
        if (!Ready) return;
        double Dealt(int before, int later)
        {
            var s = Cast("EmberFusilladePlayer", 1, [Still(230, 200), Still(236, 200)]);
            if (before > 0) Give(s, InfusionPoe2.Lightning, before);
            for (int k = 0; k < 3; k++) Use(s, 1 + 0.45 * k, 1.44 + 0.45 * k, 30, target: 0);
            Assert.Equal(3, s.SpellEmbersHovering);
            Assert.Equal(before, s.Infusions(InfusionPoe2.Lightning));
            if (later > 0) Give(s, InfusionPoe2.Lightning, later, 2.4);
            Run(s, 2.4, 6);
            Assert.Equal(Math.Max(0, Math.Max(before, later) - 1), s.Infusions(InfusionPoe2.Lightning));
            return Lost(s, 0) + Lost(s, 1);
        }
        double plain = Dealt(0, 0);
        Assert.True(Dealt(0, 1) > plain);
        Assert.True(Dealt(3, 0) > plain);
    }

    // KeywordPopups ElementalEquilibrium.
    [Fact]
    public void Elemental_equilibrium_shifts_what_is_created()
    {
        if (!Ready) return;
        foreach (var (made, held) in new[] { (InfusionPoe2.Fire, InfusionPoe2.Lightning), (InfusionPoe2.Lightning, InfusionPoe2.Cold), (InfusionPoe2.Cold, InfusionPoe2.Fire) })
        {
            var s = Cast("ArcPlayer", 1, [Still(260, 200)]);
            s.BonusPlayerStats["keystone_elemental_equilibrium"] = 1;
            s.LeaveInfusion(made, (203, 200), 0, 1);
            Run(s, 1, 1.2);
            Assert.Equal(held, Assert.Single(InfusionsPoe2.All, t => s.Infusions(t) > 0));
        }
    }

    [Fact]
    public void A_verisium_infusion_stands_in_for_a_missing_one_only()
    {
        if (!Ready) return;
        var s = Cast("ArcPlayer", 1, [Still(215, 200)]);
        Give(s, InfusionPoe2.Verisium);
        Give(s, InfusionPoe2.Lightning);
        Use(s, 1, 3, 15);
        Assert.Equal((0, 1), (s.Infusions(InfusionPoe2.Lightning), s.Infusions(InfusionPoe2.Verisium)));
        Use(s, 3, 5, 15);
        Assert.Equal(0, s.Infusions(InfusionPoe2.Verisium));
    }

    // Arc: "Consumes a Lightning Infusion if possible to deal more damage and Chain further": 100 % more, 6 chains more.
    [Theory]
    [InlineData(1, 5)]
    [InlineData(20, 9)]
    public void Arc_deals_double_and_chains_six_times_more(int level, int chains)
    {
        if (!Ready) return;
        Poe2Monster[] row = [.. Enumerable.Range(0, 20).Select(k => Still(215 + 5 * k, 200, level: 1))];
        var plain = Dealt("ArcPlayer", level, row, null, 15, target: 0);
        var infused = Dealt("ArcPlayer", level, row, InfusionPoe2.Lightning, 15, target: 0);
        Assert.Equal(1 + chains, plain.Count(d => d > 0));
        Assert.Equal(7 + chains, infused.Count(d => d > 0));
        if (level == 20) Assert.InRange(infused[0] / plain[0], 1.97, 2.03);   // at level 1 the hits are too small to compare
    }

    // Comet: the infused set hits for as much fire as cold in radius 34 instead of 28.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Comet_blasts_wider_with_fire_too(int level)
    {
        if (!Ready) return;
        Poe2Monster[] two = [Still(260, 200, level: 1), Still(260, 229, level: 1)];   // 29 cells away: past 28 × 0.92, within 34 × 0.92
        var plain = Dealt("CometPlayer", level, two, null, 60, 6);
        var infused = Dealt("CometPlayer", level, two, InfusionPoe2.Fire, 60, 6);
        Assert.True(plain[0] > 0);
        Assert.Equal(0, plain[1]);
        Assert.True(infused[1] > 0);
        Assert.InRange(infused[0] / plain[0], 1.3, 2.9);     // two rolls of the same range against one: 0.8 to 1.2 of the middle each
    }

    // Fireball: "The explosion Consumes a Fire Infusion if possible to launch a ring of smaller firebolts": 12 of them.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Fireballs_explosion_launches_a_ring(int level)
    {
        if (!Ready) return;
        // One monster to strike, and a ring of others 35 cells round it, open where the ball comes from.
        var round = Enumerable.Range(0, 72).Select(k => (X: 230 + (int)Math.Round(35 * Math.Cos(k * Math.Tau / 72)), Y: 200 + (int)Math.Round(35 * Math.Sin(k * Math.Tau / 72))));
        Poe2Monster[] ring = [Still(230, 200, level: 1), .. round.Where(p => p.X > 200 || Math.Abs(p.Y - 200) > 5).Select(p => Still(p.X, p.Y, level: 1))];
        Assert.Equal(1, Dealt("FireballPlayer", level, ring, null, 30).Count(d => d > 0));
        var infused = Dealt("FireballPlayer", level, ring, InfusionPoe2.Fire, 30);
        Assert.InRange(infused.Count(d => d > 0), 12, 13);   // the struck one and 12 firebolts, the gap at the player's side may let one out
    }

    // Spark: "Consumes a Cold Infusion if possible to fire many sparks in a circle": 12 at level 1, 16 at level 20, a cast of 0.5 s.
    [Theory]
    [InlineData(1, 4, 12)]
    [InlineData(20, 9, 16)]
    public void Spark_fires_a_circle(int level, int plain, int circle)
    {
        if (!Ready) return;
        (int Sparks, double Seconds, int Behind) Fired(bool infused)
        {
            var s = Cast("SparkPlayer", level, [Still(260, 200)]);
            if (infused) Give(s, InfusionPoe2.Cold);
            Use(s, 1, 2.5, 30);
            Assert.Equal(0, s.Infusions(InfusionPoe2.Cold));
            return (s.LastSparks.Count, s.LastPlayerAction!.Value.Seconds, s.LastSparks.Count(f => f.Flight.Legs[^1].To.X < 200));
        }
        var (without, with) = (Fired(false), Fired(true));
        Assert.Equal((plain, circle), (without.Sparks, with.Sparks));
        Assert.Equal(500.0 / 700, with.Seconds / without.Seconds, 2);
        Assert.True(with.Behind > 0);
    }

    // Firestorm: a fire infusion doubles its bolts and their damage; cold and lightning ones bring a storm of theirs beside it.
    [Theory]
    [InlineData(20, InfusionPoe2.Fire, 3.6, 4.4)]
    [InlineData(20, InfusionPoe2.Cold, 1.7, 2.0)]              // 114 to 171 beside 133 to 200
    [InlineData(20, InfusionPoe2.Lightning, 1.75, 2.55)]       // 19 to 361
    [InlineData(1, InfusionPoe2.Fire, 3.6, 4.4)]
    [InlineData(1, InfusionPoe2.Cold, 1.75, 2.05)]             // 4 to 5 beside 4 to 6
    [InlineData(1, InfusionPoe2.Lightning, 1.75, 2.65)]        // 1 to 11
    public void Firestorm_grows_with_each_type(int level, InfusionPoe2 type, double low, double high)
    {
        if (!Ready) return;
        Poe2Monster[] one = [Still(240, 200, level: 1)];
        double plain = Dealt("FirestormPlayer", level, one, null, 40, 10)[0], infused = Dealt("FirestormPlayer", level, one, type, 40, 10)[0];
        Assert.InRange(infused / plain, low, high);
    }

    // Ice Nova and Incinerate leave their ground only with an infusion.
    [Theory]
    [InlineData("IceNovaPlayer", InfusionPoe2.Cold, "ChilledGround")]
    [InlineData("IncineratePlayer", InfusionPoe2.Fire, "IgnitedGround")]
    public void Ground_is_left_only_when_one_is_consumed(string effect, InfusionPoe2 type, string ground)
    {
        if (!Ready) return;
        foreach (bool infused in new[] { false, true })
        {
            var s = Cast(effect, 1, [Still(215, 200)]);
            s.GroundEffectsEnabled = true;
            if (effect == "IncineratePlayer") Fuel.Invoke(s, [1_000]);
            if (infused) Give(s, type, 2);
            Use(s, 1, 3, 15, hold: effect == "IncineratePlayer" ? 1.5 : 0.05);
            Assert.Equal(infused ? [ground] : [], s.GroundEffectsNow.Select(g => g.Type).Distinct());
            Assert.Equal(infused ? 1 : 0, s.Infusions(type));    // one for the whole channel
        }
    }

    [Theory]
    [InlineData("FrostBombPlayer", InfusionPoe2.Cold, 7)]         // when it detonates
    [InlineData("OrbOfStormsPlayer", InfusionPoe2.Lightning, 14)] // when it expires
    public void Bombs_and_orbs_leave_an_infusion_taken_from_any_distance(string effect, InfusionPoe2 type, double until)
    {
        if (!Ready) return;
        foreach (int level in new[] { 1, 20 })
        {
            var s = Cast(effect, level, [Still(240, 200)]);
            Use(s, 1, 4, 40);
            Assert.Equal(0, s.Infusions(type));
            Run(s, 4, until);
            Assert.Equal(1, s.Infusions(type));
        }
    }

    // Without skill_detonation_time in its record the client's bomb has no pulse, takes one off all the same and ends the
    // client (Poe2SkillRecordStats.FrostBomb; live 2026-12-25). The limit and the radius go with it.
    [Theory]
    [InlineData(1, 24)]
    [InlineData(20, 31)]
    public void Frost_bombs_record_has_what_the_clients_bomb_runs_on(int level, int radius)
    {
        if (!Ready) return;
        var stats = InstanceGemsPoe2.Skill(Gem("FrostBombPlayer"), level, 0)!.RecordStats!.ToDictionary(x => x.Key, x => x.Value);
        Assert.Equal((4000, 1, radius), (stats[Protocol.Poe2Build.Stat(0x54a3)], stats[Protocol.Poe2Build.Stat(0x5c6e)], stats[Protocol.Poe2Build.Stat(0x42b6)]));
    }

    // What the skill's action class reads (Poe2SkillRecordStats.ActionStats): Flame Wall drew no wall without its duration
    // and length (live 2026-12-25). Keys: skill_effect_duration, virtual_wall_maximum_length, number_of_allowed_firewalls.
    [Fact]
    public void Flame_walls_record_has_what_the_clients_wall_is_made_of()
    {
        if (!Ready) return;
        var stats = InstanceGemsPoe2.Skill(Gem("FlameWallPlayer"), 1, 0)!.RecordStats!.ToDictionary(x => x.Key, x => x.Value);
        Assert.Equal((4500, 50, 3), (stats.GetValueOrDefault(0x160u), stats.GetValueOrDefault(Protocol.Poe2Build.Stat(0x46ec)), stats.GetValueOrDefault(Protocol.Poe2Build.Stat(0x2cb0))));
    }

    // The finals of the other actions: the most stages, a cascade's length, a totem's limit and range.
    [Theory]
    [InlineData("FlameblastPlayer", "virtual_flameblast_maximum_stages", "flameblast_maximum_stages")]
    [InlineData("ProfaneRitualPlayer", "virtual_ritual_of_power_maximum_number_of_rituals", "ritual_of_power_maximum_number_of_rituals")]
    [InlineData("ThunderstormPlayer", "virtual_lightning_storm_max_number_of_storms", "lightning_storm_max_number_of_storms")]
    [InlineData("BatwingBrumePlayer", "virtual_batstorm_maximum_number_of_storms_allowed", "batstorm_maximum_number_of_storms_allowed")]
    [InlineData("IncineratePlayer", "virtual_incinerate_maximum_stages", "incinerate_maximum_stages")]
    [InlineData("SuperchargedSlamPlayer", "virtual_channelled_slam_max_stages", "channelled_slam_max_stages")]
    [InlineData("DetonatingArrowPlayer", "virtual_detonating_arrow_max_number_of_stages", "detonating_arrow_max_number_of_stages")]
    [InlineData("SiegeOfSandsPlayer", "virtual_sandstorm_waltz_max_stages", "sandstorm_waltz_max_stages")]
    [InlineData("ShardOfWinterPlayer", "winter_fusillade_maximum_number_of_stages", "winter_fusillade_maximum_number_of_stages")]
    [InlineData("GlacialCascadePlayer", "cascade_attack_total_distance", "cascade_attack_base_total_distance")]
    [InlineData("GlacialCascadePlayer", "cascade_attack_ease_in_exponent_%", "cascade_attack_ease_in_exponent_%")]
    [InlineData("ShockwaveTotemPlayer", "number_of_totems_allowed", "base_number_of_totems_allowed")]
    [InlineData("ShockwaveTotemPlayer", "totem_range", "base_totem_range")]
    public void A_record_has_the_final_its_action_reads(string effect, string final, string from)
    {
        if (!Ready) return;
        int own = SkillCooldownPoe2.SkillStats(Gem(effect), 1)[from];
        Assert.True(own > 0);
        Assert.Equal([own], InstanceGemsPoe2.Skill(Gem(effect), 1, 0)!.RecordStats!.Where(s => s.Key == GameServer.Core.Protocol.Poe2Build.Stat(Poe2ActionStatReads100.Keys[final])).Select(s => s.Value));
    }

    // The count of stages is made by the client's calculators, which do not run for a skill record: one that lacks it has none. Supercharged Slam then
    // slammed as its channel began, 1.2 s before the server (lab 2026-12-27), and Detonating Arrow's channel never ended. So each skill with a most
    // must send it, but for those whose action class does not read one (the count is the server's, in a buff or a circle).
    static readonly HashSet<string> CountedByTheServer = ["SigilOfPowerPlayer", "SacredGroundPlayer", "WindDancerPlayer", "ArcticTombPlayer"];

    [Fact]
    public void Every_skill_with_a_most_stages_sends_it()
    {
        if (!Ready) return;
        static bool Most(string name) => name.Contains("stages") && name.Contains("max") && !name.Contains("per_") && !name.Contains("while_at");
        var gems = PresetWorldPoe2.Gems.Gems.Where(g => g.Kind is Poe2Gems.SkillKind or Poe2Gems.SpiritKind).ToList();
        int seen = 0;
        foreach (var gem in gems)
        {
            var names = SkillCooldownPoe2.SkillStats(gem, 1).Where(s => s.Value > 0 && Most(s.Key)).Select(s => s.Key).ToList();
            if (names.Count == 0 || CountedByTheServer.Contains(gem.Effect.Id)) continue;
            seen++;
            var read = (Poe2ActionStatReads100.ByEffect.GetValueOrDefault(gem.Effect.Id) ?? []).Where(Most).ToList();
            Assert.True(read.Count > 0, $"{gem.Effect.Id}: {string.Join(", ", names)} is in no list of what its class reads");
            var sent = InstanceGemsPoe2.Skill(gem, 1, 0)!.RecordStats!.ToDictionary(s => s.Key, s => s.Value);
            Assert.All(read, name => Assert.True(sent.GetValueOrDefault(GameServer.Core.Protocol.Poe2Build.Stat(Poe2ActionStatReads100.Keys[name])) > 0, $"{gem.Effect.Id}: its record lacks {name}"));
        }
        Assert.InRange(seen, 9, 40);
    }

    // Asked for its limit when a new one stands, the client ends the oldest past it (0x141c14e90), and one alone may stand when the record has none:
    // each of Earthshatter's pillars took the last one's place while the server's five stood.
    [Theory]
    [InlineData("EarthshatterPlayer", "virtual_spike_slam_max_spikes", "spike_slam_max_spikes")]
    [InlineData("VolcanicFissurePlayer", "volcanic_fissure_maximum_number_of_fissures", "volcanic_fissure_base_maximum_number_of_fissures")]
    [InlineData("BearFuryOfTheMountainPlayer", "fury_of_the_mountain_maximum_number_of_fissures", "fury_of_the_mountain_base_maximum_number_of_fissures")]
    [InlineData("ForgeHammerPlayer", "forge_hammer_maximum_number_of_fissures", "forge_hammer_base_maximum_number_of_fissures")]
    [InlineData("FirestormPlayer", "virtual_firestorm_max_number_of_storms", "firestorm_max_number_of_storms")]
    [InlineData("IcestormPlayer", "virtual_icestorm_max_number_of_storms", "icestorm_max_number_of_storms")]
    [InlineData("LivingBombPlayer", "living_bomb_number_of_bombs_allowed", "living_bomb_base_number_of_bombs_allowed")]
    [InlineData("FragmentsOfThePastPlayer", "number_of_ice_volcanos_allowed", "base_number_of_ice_volcanos_allowed")]
    public void What_may_stand_of_a_skill_is_in_its_record(string effect, string final, string own)
    {
        if (!Ready) return;
        var gem = Gem(effect);
        int most = SkillCooldownPoe2.SkillStats(gem, 1).GetValueOrDefault(own);
        Assert.True(most > 0);
        Assert.Equal(most, InstanceGemsPoe2.Skill(gem, 1, 0)!.RecordStats!.Single(s => s.Key == GameServer.Core.Protocol.Poe2Build.Stat(Poe2ActionStatReads100.Keys[final])).Value);
    }

    [Fact]
    public void Supercharged_slams_quality_is_one_more_stage_in_its_record()
    {
        if (!Ready) return;
        uint key = GameServer.Core.Protocol.Poe2Build.Stat(Poe2ActionStatReads100.Keys["virtual_channelled_slam_max_stages"]);
        int Of(int quality) => InstanceGemsPoe2.Skill(Gem("SuperchargedSlamPlayer").WithQuality(quality), 1, 0)!.RecordStats!.Single(s => s.Key == key).Value;
        Assert.Equal((3, 4), (Of(0), Of(20)));
    }

    // How often the use empowers another skill (0x1427eda70: 1 + the supports' further ones). The client ends an empowerment of 0
    // as it makes it; Echoing Strikes' (0x141cab309, live 2026-12-25) and Barrage's (0x1416e2729) then read a null pointer.
    [Theory]
    [InlineData("BarragePlayer", 5000)]
    [InlineData("EchoingStrikesPlayer", 10000)]
    [InlineData("EmergencyReloadPlayer", 6000)]
    [InlineData("MantraOfDestructionPlayer", 8000)]
    [InlineData("MechanicalLimitsPlayer", 10000)]
    [InlineData("PrimalBountyPlayer", 0)]
    [InlineData("TriskelionCascadePlayer", 4000)]
    [InlineData("UnleashPlayer", 4000)]
    public void An_empowering_skills_record_has_its_count(string effect, int lasts)
    {
        if (!Ready) return;
        var stats = InstanceGemsPoe2.Skill(Gem(effect), 1, 0)!.RecordStats!.ToDictionary(x => x.Key, x => x.Value);
        Assert.Equal((1, lasts), (stats.GetValueOrDefault(Protocol.Poe2Build.Stat(0x66bc)), stats.GetValueOrDefault(Protocol.Poe2Build.Stat(0x6f26))));
    }

    // Every gem whose action asks for that count has it, and no other skill does.
    [Fact]
    public void Only_empowering_skills_have_the_count()
    {
        if (!Ready) return;
        Assert.Equal(1, Count("BarragePlayer"));
        Assert.Equal(0, Count("FireballPlayer"));
        Assert.Equal(0, Count("LightningArrowPlayer"));
        static int Count(string effect) => (InstanceGemsPoe2.Skill(Gem(effect), 1, 0)!.RecordStats ?? []).Where(s => s.Key == Protocol.Poe2Build.Stat(0x66bc)).Sum(s => s.Value);
    }

    // Every skill, first and last level: no stat twice, and each one its action reads is there when the gem has it.
    [Fact]
    public void Every_record_has_what_its_action_reads_once()
    {
        if (!Ready) return;
        var faults = new List<string>();
        int seen = 0;
        foreach (var gem in PresetWorldPoe2.Gems.Gems.Where(g => g.Kind != Poe2Gems.SupportKind && Poe2ActionStatReads100.ByEffect.ContainsKey(g.Effect.Id)))
            foreach (int level in new[] { 1, 20 })
            {
                if (gem.At(level) is null || InstanceGemsPoe2.Skill(gem, level, 0) is not { } skill) continue;
                seen++;
                var keys = (skill.RecordStats ?? []).Select(s => s.Key).ToList();
                foreach (var twice in keys.GroupBy(k => k).Where(g => g.Count() > 1)) faults.Add($"{gem.Effect.Id} {level}: 0x{twice.Key:x} twice");
                var own = SkillCooldownPoe2.SkillStats(gem, level);
                foreach (string name in Poe2ActionStatReads100.ByEffect[gem.Effect.Id].Where(n => own.GetValueOrDefault(n) != 0))
                    if (!keys.Contains(GameServer.Core.Protocol.Poe2Build.Stat(Poe2ActionStatReads100.Keys[name]))) faults.Add($"{gem.Effect.Id} {level}: lacks {name}");
            }
        Assert.True(seen > 200, $"{seen} records");
        Assert.Empty(faults);
    }

    // GrantedEffects' variations in the record (Poe2SkillRecordStats.PlayerVariations): behaviour, art, hit effect.
    [Theory]
    [InlineData("IceNovaPlayer", 1, 4, 0)]
    [InlineData("EarthshatterPlayer", 1, 0, 0)]
    [InlineData("SparkPlayer", 5, 0, 0)]
    [InlineData("SunderPlayer", 0, 5, 0)]
    [InlineData("BoneshatterPlayer", 0, 0, 30)]
    [InlineData("ArcPlayer", 0, 0, 0)]
    public void The_record_names_the_skills_variations(string effect, int behaviour, int art, int hitEffect)
    {
        if (!Ready) return;
        var record = (InstanceGemsPoe2.Skill(Gem(effect), 1, 0)!.RecordStats ?? []).ToLookup(x => x.Key, x => x.Value);
        Assert.Equal((behaviour, art, hitEffect), (record[Protocol.Poe2Build.Stat(0x16e7)].SingleOrDefault(), record[0x152].SingleOrDefault(), record[Protocol.Poe2Build.Stat(0x2b0d)].SingleOrDefault()));
    }

    [Fact]
    public void The_fuse_is_the_clients_calculation()
    {
        Assert.Equal(6800, Poe2SkillRecordStats.DetonationMs(n => n switch { "base_skill_detonation_time" => 4000, "skill_detonation_time_+%" => 70, _ => 0 }));
        Assert.Equal(2400, Poe2SkillRecordStats.DetonationMs(n => n switch { "base_skill_detonation_time" => 4000, "support_fast_forward_detonation_time_+%_final" => -40, _ => 0 }));
        Assert.Equal(0, Poe2SkillRecordStats.DetonationMs(_ => 0));
    }

    // Ball Lightning: "Consumes a Fire Infusion if possible to slow down over time, create Ignited Ground along its path and
    // explode": still after 4 s, a ground every 350 ms, the explosion of radius 26 where it stands.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Ball_lightning_slows_burns_and_explodes(int level)
    {
        if (!Ready) return;
        (int Grounds, double End) Flown(bool infused)
        {
            var s = Cast("BallLightningPlayer", level, [Still(220, 200)]);
            s.GroundEffectsEnabled = true;
            if (infused) Give(s, InfusionPoe2.Fire);
            Use(s, 1, 4.5, 60);
            Assert.Equal(0, s.Infusions(InfusionPoe2.Fire));
            var lying = s.GroundEffectsNow;
            Assert.All(lying, g => Assert.Equal("IgnitedGround", g.Type));
            return (lying.Count, lying.Count == 0 ? 0 : lying.Max(g => g.Centre.X));
        }
        var (without, with) = (Flown(false), Flown(true));
        Assert.Equal(0, without.Grounds);
        Assert.InRange(with.Grounds, 7, 11);
        // It explodes there, away from everything it passed: a monster beside the way's end, past the bolts' radius of 18.
        int x = (int)with.End, off = 21;
        Poe2Monster[] beside = [Still(x, 200 + off, level: 1)];
        Assert.Equal(0, Dealt("BallLightningPlayer", level, beside, null, 60, 8)[0]);
        Assert.True(Dealt("BallLightningPlayer", level, beside, InfusionPoe2.Fire, 60, 8)[0] > 0);
    }

    [Fact]
    public void Living_bomb_leaves_a_fire_infusion_when_it_explodes()
    {
        if (!Ready) return;
        var s = Cast("LivingBombPlayer", 1, [Still(240, 200), Still(250, 200)]);
        Use(s, 1, 2.5, 40, target: 0);
        Assert.Equal(0, Lost(s, 1));
        _ = s.DamageMonsterQuietly(0, (int)Math.Ceiling(s.MonsterAilmentThreshold(0) * 2), 2.5).Count();
        Run(s, 2.5, 3);
        Assert.True(Lost(s, 1) > 0);
        Assert.Equal(1, s.Infusions(InfusionPoe2.Fire));
    }

    // Snap: consumes the ailment, blasts, leaves that element's remnant; others with the ailment near by blast once too.
    [Fact]
    public void Snap_needs_an_ailment_and_leaves_its_element()
    {
        if (!Ready) return;
        Poe2Monster[] near = [Still(204, 200, level: 1), Still(204, 210, level: 1), Still(204, 235, level: 1)];
        var s = Cast("SnapPlayer", 20, near);
        Use(s, 1, 2.5, 4, target: 0);
        Assert.Equal((0, 0), (Lost(s, 0), Lost(s, 1)));
        Assert.Empty(s.Remnants);

        for (int i = 0; i < 3; i++) Afflict(s, i, "ShockUntil", 9);
        Use(s, 5, 6.5, 4, target: 0);
        Assert.Equal(1, s.MonsterShockFactor(0, 6.5));                   // consumed
        // The first blast reaches the second; the second's own would reach the third only by spreading further.
        Assert.True(Lost(s, 0) > 0 && Lost(s, 1) > Lost(s, 0) * 1.3 && Lost(s, 2) == 0);
        Assert.Equal(1, s.Infusions(InfusionPoe2.Lightning));            // it lay at the player's feet
    }

    // What consumes an ignite takes the Flammability too, and none is added while the target is immune (official notes of 0.3.0).
    [Fact]
    public void Snap_takes_the_flammability_with_the_ignite()
    {
        if (!Ready) return;
        var s = Cast("SnapPlayer", 20, [Still(204, 200, level: 1)]);
        object a = AilmentOf.Invoke(s, [0])!;
        ((TimedModifiersPoe2)a.GetType().GetField("Flammability")!.GetValue(a)!).Add(40, 8, 5);
        Assert.Equal(40, s.MonsterFlammability(0, 5));
        _ = ((IEnumerable<byte[]>)Private("ConsumeAilment").Invoke(s, [0, InfusionPoe2.Fire, 5.0])!).Count();
        Assert.Equal(0, s.MonsterFlammability(0, 5));
        double After(double at)
        {
            (Poe2DamageType, int)[] fire = [(Poe2DamageType.Fire, (int)s.MonsterAilmentThreshold(0))];
            _ = ((IEnumerable<byte[]>)WornStats.Call(s, "ApplyHitAilments", 0u, (Func<string, int>)(_ => 0), (Func<string, bool>)(_ => false), new SkillModifiers(), 0, fire, at, false)!).Count();
            return s.MonsterFlammability(0, at);
        }
        Assert.Equal(0, After(5.5));
        Assert.True(After(6.5) > 0);
    }

    // Lightning Warp: a target in culling range (35 % for a normal one) is destroyed; another carries the debuff for 6 s.
    [Fact]
    public void Lightning_warp_waits_for_the_culling_range()
    {
        if (!Ready) return;
        const int life = 100_000;
        var s = Cast("LightningWarpPlayer", 20, [Still(240, 200, life, level: 1), Still(250, 200)]);
        s.GroundEffectsEnabled = true;
        Use(s, 1, 3, 40, target: 0);
        Assert.Equal(0, Lost(s, 1));
        _ = s.DamageMonsterQuietly(0, life * 7 / 10, 3).Count();
        Run(s, 3, 3.5);
        Assert.False(s.MonsterAlive(0));
        Assert.True(Lost(s, 1) > 0);
        Assert.Equal((240, 200), s.PlayerCellAt(3.5));
        Assert.Equal(1, s.Infusions(InfusionPoe2.Lightning));            // it lay where the player came out
        Assert.Equal(["ShockedGround"], s.GroundEffectsNow.Select(g => g.Type));

        var late = Cast("LightningWarpPlayer", 20, [Still(240, 200, life, level: 1), Still(250, 200)]);
        Use(late, 1, 9, 40, target: 0);
        _ = late.DamageMonsterQuietly(0, life * 7 / 10, 9).Count();
        Run(late, 9, 9.5);
        Assert.True(late.MonsterAlive(0));
        Assert.Equal(0, Lost(late, 1));

        // A pause longer than the debuff does not use it up.
        var paused = Cast("LightningWarpPlayer", 20, [Still(240, 200, life, level: 1), Still(250, 200)]);
        Use(paused, 1, 3, 40, target: 0);
        HeldSkillsPoe2TestsLockout.Pause(paused, true, 3);
        Run(paused, 3, 13);
        HeldSkillsPoe2TestsLockout.Pause(paused, false, 13);
        _ = paused.DamageMonsterQuietly(0, life * 7 / 10, paused.GameTime(13)).Count();
        Run(paused, 13, 13.5);
        Assert.False(paused.MonsterAlive(0));
    }
}
