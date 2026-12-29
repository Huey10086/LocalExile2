using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit;

namespace GameServer.Core.Tests;

// Deadly Resolve, the fonts, Galvanising Blades, Quench and Grounding Rod (InstanceSessionPoe2.SupportFields.cs).
public class SupportFieldsPoe2Tests(Xunit.Abstractions.ITestOutputHelper output) : SkillSurveyKitPoe2
{
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Deadly_Resolve_gains_a_stage_a_second_and_slashes_back(int level)
    {
        if (!HitSupports) return;
        int per = Effect("TriggeredDeadlyResolvePlayer").At(level)!.Combat!.Sets![0].Stats["dangerous_resolve_attack_damage_+1%_final_per_X_armour"];
        Assert.True(per > 0);
        (List<int> Stages, int[] Lost, List<int> After) Fight(string? with, int armour)
        {
            // Before the player, and behind it.
            var s = Equipped($"Supercharged Slam:{level}", with, [], Still(212, 200, Many), Still(188, 200, Many));
            Tell(s, ("base_physical_damage_reduction_rating", armour - (int)s.PlayerArmour(0.5)));
            s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 212, 200), 1);
            List<int> stages = [];
            for (int k = 0; k < 4; k++) { To(s, 1.02 + k, 2.02 + k + (k == 0 ? 0.1 : 0)); stages.Add(s.ResolveStages(2.1 + k)); }
            Put(s, "_channel", null!);
            int[] had = [s.MonsterLife(0), s.MonsterLife(1)];
            List<int> after = [];
            Struck(s, 5.2); Struck(s, 5.3);                          // 0.3 s of cooldown: the second does nothing
            To(s, 5.31, 5.4);
            int[] lost = [had[0] - s.MonsterLife(0), had[1] - s.MonsterLife(1)];
            after.Add(s.ResolveStages(5.4));
            Struck(s, 5.6); To(s, 5.61, 5.8); after.Add(s.ResolveStages(5.8));
            s.Handle(Release, 5.8);
            To(s, 5.81, 18); after.Add(s.ResolveStages(18));
            return (stages, lost, after);
        }
        var plain = Fight(null, per);
        Assert.Equal([0, 0, 0, 0], plain.Stages);
        Assert.Equal(0, plain.Lost[0]);
        var low = Fight("Deadly Resolve", per);
        var mid = Fight("Deadly Resolve", 100 * per + per / 2);
        var high = Fight("Deadly Resolve", 400 * per);
        output.WriteLine($"{string.Join(",", low.Stages)}; {low.Lost[0]} {mid.Lost[0]} {high.Lost[0]}; {string.Join(",", low.After)}");
        Assert.Equal([1, 2, 3, 3], low.Stages);
        Assert.Equal([2, 1, 0], low.After);
        Assert.Equal(0, low.Lost[1]);
        Assert.InRange((double)mid.Lost[0] / low.Lost[0], 2.00 / 1.01 * 0.97, 2.00 / 1.01 * 1.03);
        Assert.InRange((double)high.Lost[0] / low.Lost[0], 3.00 / 1.01 * 0.97, 3.00 / 1.01 * 1.03);       // "up to 200%"
        SupportProof.Of("Deadly Resolve", "maximum_dangerous_resolve_stacks", "dangerous_resolve_stack_duration_ms", "gain_dangerous_resolve_stack_per_X_ms_channeling", "dangerous_resolve_explosion_cooldown_ms");
    }

    [Theory]
    [InlineData("Font of Blood", 1)]
    [InlineData("Font of Blood", 20)]
    [InlineData("Font of Mana", 1)]
    [InlineData("Font of Mana", 20)]
    public void A_font_leeches_the_totems_physical_damage_to_who_stands_in_it(string support, int level)
    {
        if (!HitSupports) return;
        (int Dealt, double Gained) Fight(string? with, int x)
        {
            var (s, at) = Font(with, level, x);
            s.Arrange("mana", at, "off");
            // The totem's slams cost nothing here: the player has no mana for them.
            Tell(s, ("life_regeneration_rate_+%", -100), ("mana_regeneration_rate_+%", -100), ("skills_used_by_totem_mana_cost_efficiency_+%", 1_000_000));
            Put(s, "_playerLife", 1);
            Put(s, "_playerMana", 0);
            int life = s.MonsterLife(0);
            To(s, at, at + 6);
            return (life - s.MonsterLife(0), support.EndsWith("Blood") ? s.PlayerLife - 1 : s.PlayerMana);
        }
        var (plain, near, far) = (Fight(null, 200), Fight(support, 200), Fight(support, 260));
        output.WriteLine($"{plain} {near} {far}");
        Assert.True(near.Dealt > 0);
        // 12 %; of the last hit part is still to come (a leech lasts a second).
        Assert.InRange((near.Gained - plain.Gained) / near.Dealt, 0.095, 0.1205);
        Assert.Equal(plain.Gained, far.Gained);
        string pool = support.EndsWith("Blood") ? "blood" : "mana";
        SupportProof.Of(support, $"allies_in_font_of_{pool}_radius_leech_%_of_my_physical_damage_as_{(pool == "blood" ? "life" : "mana")}", $"font_of_{pool}_radius");
    }

    [Fact]
    public void Font_of_Anger_adds_fire_to_the_attacks_of_who_stands_in_it()
    {
        if (!HitSupports) return;
        int Fire(string? with, int x)
        {
            var (s, at) = Font(with, 20, x);
            To(s, at, at + 0.1);
            return s.CombatStats(at + 0.1).GetValueOrDefault("non_skill_base_all_damage_%_to_gain_as_fire_with_attacks");
        }
        Assert.Equal((0, 15, 0), (Fire(null, 200), Fire("Font of Anger", 200), Fire("Font of Anger", 260)));
        SupportProof.Of("Font of Anger", "allies_in_font_of_anger_radius_non_skill_base_all_damage_%_to_gain_as_fire_with_attacks", "font_of_anger_radius");
    }

    [Theory]
    [InlineData("Galvanising Blades I", 3)]
    [InlineData("Galvanising Blades II", 4)]
    public void Galvanising_Blades_gives_melee_damage_for_each_blade_near(string support, int each)
    {
        if (!HitSupports) return;
        double Strike(string? with, int blades, int away = 0)
        {
            var s = Equipped("Earthrend", with, [], Still(205, 200, Many));
            for (int k = 0; k < blades; k++) WornStats.Call(s, "RaiseBlade", First, "TriggeredBladePillarPlayer", (195 - k - away, 200), 0.6);
            Assert.Equal(blades, s.BuriedBlades.Count);
            To(s, 0.61, 2);
            return Hit(s, 2.1);
        }
        double none = Strike(support, 0);
        output.WriteLine($"{none}: {Strike(support, 1) / none} {Strike(support, 5) / none} {Strike(support, 7) / none}");
        Assert.True(none > 0);
        Assert.Equal(1, Strike(null, 5) / none, 0.01);
        Assert.Equal(1 + each / 100.0, Strike(support, 1) / none, 0.01);
        Assert.Equal(1 + 5 * each / 100.0, Strike(support, 5) / none, 0.01);
        Assert.Equal(1 + 5 * each / 100.0, Strike(support, 7) / none, 0.01);     // "up to a maximum of 5 Blades"
        Assert.Equal(1, Strike(support, 5, away: 30) / none, 0.01);
        SupportProof.Of(support, "support_buried_blade_fountain_melee_weapon_damage_+%_final", "buried_blade_damage_font_radius");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Quench_takes_a_frenzy_charge_for_cold_damage_and_chilled_ground(int level)
    {
        if (!HitSupports) return;
        (int Lost, int Charges, bool Chilled) Fight(string? with, bool charged)
        {
            // On the fissure, and beside where the blade comes up.
            var s = Equipped($"Earthrend:{level}", with, [], Still(215, 200, Many), Still(260, 210, Many));
            s.GroundEffectsEnabled = true;
            if (charged) s.GainCharges(ChargeTypePoe2.Frenzy, 1, 0.6);
            s.Handle(PresetWorldPoe2.UseAt(First, 20, 0), 1);
            s.Handle(Release, 1.02);
            bool chilled = false;
            for (double t = 1.03; t < 4; t += Frame) { s.Tick(t); chilled |= s.GroundEffectsNow.Any(g => g.Type == "ChilledGround") && s.MonsterActionSpeed(1, t) < 1; }
            return (Many - s.MonsterLife(0), s.Charges(ChargeTypePoe2.Frenzy, 4), chilled);
        }
        var (plain, idle, with) = (Fight(null, true), Fight("Quench", false), Fight("Quench", true));
        output.WriteLine($"{plain} {idle} {with}");
        Assert.Equal((1, 0), (plain.Charges, with.Charges));
        Assert.Equal(plain.Lost, idle.Lost);
        Assert.Equal((false, false, true), (plain.Chilled, idle.Chilled, with.Chilled));
        Assert.True(with.Lost > plain.Lost);
        // The strike of a channelled skill that triggers blades gains its fifth as well.
        int Plunge(string? with)
        {
            var s = Equipped($"Blade Plunge:{level}", with, [], Still(206, 200, Many));
            s.GainCharges(ChargeTypePoe2.Frenzy, 1, 0.6);
            s.Handle(PresetWorldPoe2.UseAt(First, 6, 0), 1);
            To(s, 1.03, 1.9);
            return Many - s.MonsterLife(0);
        }
        output.WriteLine($"plunge {Plunge(null)} {Plunge("Quench")}");
        Assert.InRange(Plunge("Quench"), Plunge(null) * 1.2 - 4, Plunge(null) * 1.2);      // four hits, each in whole life
        SupportProof.Of("Quench", "support_chilly_blades_chilled_ground_radius", "support_chilly_blades_chilled_ground_duration_ms", "support_chilly_blade_ground_effect_radius_+%_per_second", "support_chilly_blade_ground_effect_radius_+%_max", "support_consume_X_frenzy_charge_to_create_chilled_ground_around_buried_blades", "support_buried_blade_%_damage_to_gain_as_cold_when_consuming_frenzy_charges_for_chilled_ground");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Grounding_Rod_bursts_when_a_chaining_beam_hits_the_electrocuted(int level)
    {
        if (!HitSupports) return;
        (int[] Lost, bool Rod, bool Left) Fight(string? with)
        {
            var s = Equipped($"Electrocuting Arrow:{level}", with, ["Lightning Arrow:1"], Still(230, 200, Many), Still(230, 216, Many));
            s.HitStats = s.StunBar = true;
            Tell(s, ("hit_damage_electrocute_multiplier_+%", 100_000_000));
            s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 230, 200), 1);
            s.Handle(Release, 1.02);
            bool rod = false;
            To(s, 1.03, 2);
            // The first arrow's rod lets lightning electrocute; the second one does.
            s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 230, 200), 2);
            s.Handle(Release, 2.02);
            for (double t = 2.03; t < 3.2; t += Frame) { s.Tick(t); rod |= s.GroundingRods(t).Contains(0); }
            var had = Losses(s, 2);
            s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(1), s.MonsterId(1), 230, 216), 3.2);
            s.Handle(Release, 3.22);
            To(s, 3.23, 5);
            var lost = Losses(s, 2).Zip(had, (a, b) => a - b).ToArray();
            To(s, 5, 14);
            return (lost, rod, s.GroundingRods(14).Count > 0);
        }
        var plain = Fight(null);
        var with = Fight("Grounding Rod");
        output.WriteLine($"{string.Join(",", plain.Lost)} -> {string.Join(",", with.Lost)}");
        Assert.Equal((false, true, false), (plain.Rod, with.Rod, with.Left));
        Assert.True(with.Lost[0] > plain.Lost[0]);
        Assert.True(with.Lost[1] > plain.Lost[1]);
        SupportProof.Of("Grounding Rod", "grounding_rod_create_rod_on_electrocuting_enemy");
    }

    // KeywordPopups AncestralBoost: a Strike gets two spirits that echo it at half its damage, any other skill 30 % more damage.
    [Fact]
    public void Ancestral_Advantage_boosts_the_next_strike_or_slam_after_consuming_Parried()
    {
        if (!HitSupports) return;
        // What the monster struck and the two beside it, in the spirits' reach only, lose by each of two attacks after Disengage consumed Parried.
        double[][] Fight(string? with, string next = "Rapid Assault", double wait = 0, bool parried = true)
        {
            // Monsters of its own for each strike: a spearhead of the one before would count in the next.
            var s = Equipped("Disengage", with, [next], [.. new[] { 200, 320 }.SelectMany(y => new[] { Still(205, y, Many), Still(205, y + 20, Many), Still(205, y - 20, Many) })]);
            if (parried) _ = s.ParryMonster(0, 0.9).Count();
            UseFirst(s, 1, 2.5 + wait);
            var lost = new List<double[]>();
            for (int k = 0; k < 2; k++)
            {
                double at = 2.7 + wait + 2 * k;
                s.Arrange("tp", at - 0.1, "200", (200 + 120 * k).ToString());
                int[] life = [.. Enumerable.Range(3 * k, 3).Select(i => (int)s.MonsterLife(i))];
                s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(1), s.MonsterId(3 * k), 205, 200 + 120 * k), at);
                s.Handle(Release, at + 0.02);
                double t = at + 0.03;
                for (; t < at + 1.8 && s.MonsterLife(3 * k) == life[0]; t += Frame) s.Tick(t);
                lost.Add([.. Enumerable.Range(0, 3).Select(i => (double)life[i] - s.MonsterLife(3 * k + i))]);
                To(s, t, at + 1.85);
            }
            return [.. lost];
        }
        const string A = "Ancestral Advantage";
        static string Text(double[][] all) => string.Join(" ", all.Select(a => string.Join(",", a)));
        var (plain, with) = (Fight(null), Fight(A));
        string seen = $"{Text(plain)} -> {Text(with)}";
        output.WriteLine(seen);
        Assert.True(plain[0] is [> 0, 0, 0], seen);
        Assert.True(with[0][0] == plain[0][0] && with[0].Skip(1).All(e => Math.Abs(e / plain[0][0] - 0.5) < 0.03), seen);
        Assert.True(with[1].SequenceEqual(plain[1]), seen);                // the next one only
        Assert.Equal(plain[0], Fight(A, parried: false)[0]);
        Assert.Equal(Fight(null, wait: 8)[0], Fight(A, wait: 8)[0]);      // 8 s
        var (slam, more) = (Fight(null, "Thunderous Leap"), Fight(A, "Thunderous Leap"));
        Assert.True(slam[0][0] > 0 && Math.Abs(more[0][0] / slam[0][0] - 1.3) < 0.03, $"{Text(slam)} -> {Text(more)}");
        SupportProof.Of("Ancestral Advantage", "ancestral_advantage_ancestrally_boost_next_X_attacks_on_consuming_parried", "ancestral_advantage_cooldown_ms", "ancestral_advantage_duration_ms");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Catalysing_Elements_discharges_the_grounds_element(int level)
    {
        if (!HitSupports) return;
        int Fight(string? with, string? ground)
        {
            // Beside the storm, 1.5 metres off.
            var s = Equipped($"Whirling Slash:{level}", with, [], Still(214, 200, Many));
            s.GroundEffectsEnabled = true;
            if (ground is not null)
                WornStats.Call(s, "AddGround", new GroundSpecPoe2(ground, 0, (205, 200), 20, 10, Hostile: false, Dot: [], Key: "test"), 0.6);
            UseFirst(s, 1, 1.9);
            return Losses(s, 1)[0];
        }
        const string C = "Catalysing Elements";
        int none = Fight(null, null);
        Assert.Equal(none, Fight(C, null));
        foreach (var (ground, set, element) in new[] { ("IgnitedGround", 1, "fire"), ("ShockedGround", 2, "lightning"), ("ChilledGround", 3, "cold") })
        {
            int more = Fight(C, ground) - Fight(null, ground);
            var damage = Effect("TriggeredCatalysingDischargeAttackPlayer").At(level)!.Combat!.Sets!.First(x => x.Set == set).Weapon[element];
            output.WriteLine($"{ground} {more}, {damage}");
            Assert.True(more >= damage.Min * 0.5, $"{ground}: {more}");
        }
        SupportProof.Of("Catalysing Elements", "support_catalysing_elements_triggers_elemental_discharge");
    }

    // Without it nobody sees in the real client's run when and how hard a totem's slam hit.
    [Fact]
    public void Each_hit_of_a_totems_slam_is_in_the_trace()
    {
        if (!HitSupports) return;
        var (s, at) = Font(null, 1, 200);
        List<string> hits = [];
        s.MonsterTrace = l => { if (l.StartsWith("lab-hit ", StringComparison.Ordinal)) hits.Add(l); };
        int life = s.MonsterLife(0);
        To(s, at, at + 6);
        Assert.True(hits.Count > 1);
        Assert.All(hits, l => Assert.Contains(" by minion:", l));
        Assert.StartsWith($"lab-hit {s.MonsterId(0)} ", hits[0]);
        Assert.Equal(life - s.MonsterLife(0), hits.Where(l => l.StartsWith($"lab-hit {s.MonsterId(0)} ", StringComparison.Ordinal)).Sum(l => l.Split(' ')[^1].Split("->") is [var b, var a] ? int.Parse(b) - int.Parse(a) : 0));
    }

    [Fact]
    public void The_field_supports_take_the_skills_their_text_names()
    {
        if (!HitSupports) return;
        bool Takes(string skill, string support) => SupportsPoe2.Taken(GemNamed(skill), [(GemNamed(support), 1)]).Any();
        Assert.Equal((true, false), (Takes("Supercharged Slam", "Deadly Resolve"), Takes("Mace Strike", "Deadly Resolve")));
        foreach (string s in new[] { "Font of Blood", "Font of Mana", "Font of Anger" }) Assert.Equal((true, false), (Takes("Shockwave Totem", s), Takes("Mace Strike", s)));
        foreach (string s in new[] { "Galvanising Blades I", "Galvanising Blades II", "Quench" }) Assert.Equal((true, false), (Takes("Earthrend", s), Takes("Mace Strike", s)));
        Assert.Equal((true, false), (Takes("Disengage", "Ancestral Advantage"), Takes("Mace Strike", "Ancestral Advantage")));
        Assert.Equal((true, false), (Takes("Whirling Slash", "Catalysing Elements"), Takes("Mace Strike", "Catalysing Elements")));
        Assert.Equal((true, false), (Takes("Electrocuting Arrow", "Grounding Rod"), Takes("Frostbolt", "Grounding Rod")));
    }
}
