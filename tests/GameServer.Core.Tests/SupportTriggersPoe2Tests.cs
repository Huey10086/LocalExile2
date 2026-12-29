using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit;

namespace GameServer.Core.Tests;

// The supports that make a skill trigger another one: what each does to the monsters, against what the triggered skill's own data
// says (the damage grows with the supported gem's level, so at its first and its last).
public class SupportTriggersPoe2Tests(Xunit.Abstractions.ITestOutputHelper output) : SkillSurveyKitPoe2
{
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Armour_Implosion_takes_the_broken_armour_for_an_area_hit(int level)
    {
        if (!HitSupports) return;
        (int[] Lost, bool Broken) Fight(string? support, bool broken)
        {
            var s = Equipped($"Mace Strike:{level}", support, [], Still(205, 200, Many), Still(210, 200, Many), Still(210, 203, Many, MonsterRarity.Unique), Still(240, 200, Many));
            if (broken) BreakFully(s, 0, 0.45);
            UseFirst(s, 0.5, 2);
            return (Losses(s, 4), s.MonsterArmourFullyBroken(0, 2));
        }
        var plain = Fight(null, false);
        var with = Fight("Armour Implosion", true);
        output.WriteLine($"{string.Join(",", plain.Lost)} {string.Join(",", with.Lost)}");
        double implosion = plain.Lost[0] * Share(Effect("TriggeredArmourImplosionPlayer"), level) / Share(GemNamed("Mace Strike"), level);
        Assert.Equal((0, 0), (plain.Lost[1], plain.Lost[3]));
        Assert.InRange(with.Lost[1] / implosion, 0.96, 1.04);
        Assert.InRange(with.Lost[2] / implosion, 1.44, 1.56);       // 50 % more against a unique
        Assert.Equal(0, with.Lost[3]);
        Assert.False(with.Broken);
        Assert.True(Fight(null, true).Broken);
        Assert.Equal(0, Fight("Armour Implosion", false).Lost[1]);  // no broken armour, no implosion
        if (level == 1) SupportProof.Of("Armour Implosion", "consume_enemy_fully_broken_armour_to_trigger_armour_implosion");
    }

    [Fact]
    public void Armour_Implosion_keeps_its_skill_from_breaking_armour()
    {
        if (!HitSupports) return;
        int Left(string? support)
        {
            var s = WithMana(Leveled("Armour Breaker", support, 1, Armoured(1_000_000)));
            UseFirst(s, 0.5, 2);
            return s.MonsterArmour(0, 2);
        }
        Assert.True(Left(null) < 1_000_000);
        Assert.Equal(1_000_000, Left("Armour Implosion"));
        SupportProof.Of("Armour Implosion", "cannot_break_armour");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Volcanic_Eruption_throws_molten_rock_from_an_ignited_target(int level)
    {
        if (!HitSupports) return;
        (int[] Lost, int Again) Fight(string? support, bool ignited)
        {
            var s = Equipped($"Mace Strike:{level}", support, [], Still(205, 200, Many), Still(210, 200, Many), Still(245, 200, Many));
            s.TriggerRandom = new Middle(0);
            if (ignited) Afflict(s, 0, "ignite", 0.001, 60);
            UseFirst(s, 0.5, 1.6);
            var lost = Losses(s, 3);
            UseFirst(s, 1.7, 3);
            return (lost, Many - s.MonsterLife(1) - lost[1]);
        }
        var plain = Fight(null, true);
        var with = Fight("Volcanic Eruption", true);
        output.WriteLine($"{string.Join(",", plain.Lost)} {string.Join(",", with.Lost)} {with.Again}");
        double rock = plain.Lost[0] * Share(Effect("TriggeredVolcanicEruptionPlayer"), level) / Share(GemNamed("Mace Strike"), level);
        Assert.Equal(0, plain.Lost[1]);
        Assert.InRange(with.Lost[1] / rock, 0.9, 1.1);      // one of its projectiles alone, however many come down on it
        Assert.InRange((with.Lost[0] - plain.Lost[0]) / rock, 0.9, 1.1);
        Assert.Equal(0, with.Lost[2]);
        Assert.InRange(with.Again / rock, 0.9, 1.1);
        Assert.Equal(0, Fight("Volcanic Eruption", false).Lost[1]);
        if (level == 1) SupportProof.Of("Volcanic Eruption", "support_volcanic_eruption_%_chance_to_trigger_vs_ignited_enemies");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Gouge_carves_a_chunk_that_detonates_when_it_inflicts_bleeding(int level)
    {
        if (!HitSupports) return;
        (int Early, int[] Late) Fight(string? support, bool bleeds)
        {
            var s = Equipped($"Mace Strike:{level}", support, [], Still(205, 200, Many), Still(210, 200, Many));
            s.TriggerRandom = new Middle(0);
            if (bleeds) s.BonusPlayerStats["base_chance_to_inflict_bleeding_%"] = 100;
            UseFirst(s, 0.5, 1.9);
            int early = Many - s.MonsterLife(1);
            To(s, 1.9, 3.5);
            return (early, Losses(s, 2));
        }
        var plain = Fight(null, false);
        var with = Fight("Gouge", true);
        double chunk = plain.Late[0] * Share(Effect("TriggeredSupportGougePlayer"), level) / Share(GemNamed("Mace Strike"), level);
        output.WriteLine($"{plain} {with.Early} {string.Join(",", with.Late)} {chunk}");
        Assert.Equal(0, with.Early);
        // The chunk's own hit bleeds too: the hit first, then some of the bleeding.
        Assert.InRange(with.Late[1] / chunk, 0.9, 1.6);
        Assert.Equal((0, 0), (Fight(null, true).Late[1], Fight("Gouge", false).Late[1]));
        if (level == 1) SupportProof.Of("Gouge", "support_%_chance_trigger_flesh_chunks_on_applying_bleed");
    }

    [Theory]
    [InlineData("Mace Strike")]
    [InlineData("Ice Nova")]
    public void Frozen_Spite_shatters_a_slain_frozen_enemy(string skill)
    {
        if (!HitSupports) return;
        (int Early, int Late) Fight(string? support, bool frozen)
        {
            var s = Equipped(skill, support, [], Still(205, 200, 1_000_000), Still(211, 200, Many));
            s.TriggerRandom = new Middle(0);
            To(s, 0.46, 0.5);
            if (frozen) s.FreezeMonster(0, 60);
            Life(s, 0, 1);
            UseFirst(s, 0.51, 1.9);
            Assert.Equal(0, s.MonsterLife(0));
            int early = Many - s.MonsterLife(1);
            To(s, 1.9, 3.5);
            return (early, Many - s.MonsterLife(1) - early);
        }
        var with = Fight("Frozen Spite", true);
        output.WriteLine($"{Fight(null, true)} {with}");
        Assert.InRange(with.Late, 98_000, 102_000);         // a tenth of the corpse's life, one fragment of three
        Assert.InRange(Fight(null, true).Late, 0, 1000);
        Assert.InRange(Fight("Frozen Spite", false).Late, 0, 1000);
        SupportProof.Of("Frozen Spite", "trigger_ballistic_ice_chunks_on_killing_frozen_enemy");
    }

    [Theory]
    [InlineData("Impaling Blade I", "", 1, 0)]
    [InlineData("Impaling Blade I", "", 20, 0)]
    [InlineData("Impaling Blade II", "Two", 20, 1)]
    [InlineData("Impaling Blade III", "Three", 20, 3)]
    public void Impaling_Blade_erupts_once_in_five_seconds(string support, string suffix, int level, int impales)
    {
        if (!HitSupports) return;
        var s = Equipped($"Mace Strike:{level}", support, [], Still(205, 200, Many), Still(225, 200, Many), Still(270, 200, Many));
        var bare = Equipped($"Mace Strike:{level}", null, [], Still(205, 200, Many), Still(225, 200, Many));
        UseFirst(bare, 0.5, 1.5);
        var sword = Effect("TriggeredImpalingBladePlayer" + suffix);
        double hit = (Many - bare.MonsterLife(0)) * Share(sword, level) / Share(GemNamed("Mace Strike"), level);
        UseFirst(s, 0.5, 1.5);
        var lost = Losses(s, 3);
        output.WriteLine($"{string.Join(",", lost)} {hit}");
        Assert.InRange(lost[1] / hit, 0.95, 1.05);
        Assert.Equal((0, 0), (Many - bare.MonsterLife(1), lost[2]));
        Assert.Equal(impales, s.MonsterImpales(1, 1.5).Count);
        if (impales > 0) Assert.InRange(s.MonsterImpales(1, 1.5)[0] / (hit * 0.3), 0.95, 1.05);
        UseFirst(s, 3, 5.4);
        Assert.Equal(lost[1], Many - s.MonsterLife(1));     // its cooldown
        UseFirst(s, 6.2, 7.5);
        Assert.InRange((Many - s.MonsterLife(1)) / hit, 1.9, 2.1);
        if (level == 20) SupportProof.Of(support, "support_%_chance_to_trigger_forward_sword_on_attack_hit");
    }

    [Theory]
    [InlineData("Lightning Arrow", "TriggeredStaticShocksAttackPlayer")]
    [InlineData("Arc", "TriggeredStaticShocksPlayer")]
    [InlineData("Lightning Arrow:1", "TriggeredStaticShocksAttackPlayer")]
    [InlineData("Arc:1", "TriggeredStaticShocksPlayer")]
    public void Static_Shocks_pulses_round_a_shocked_target(string skill, string effect)
    {
        if (!HitSupports) return;
        (List<double> Pulses, List<int> Each, int On) Fight(string? support)
        {
            // The second monster stands behind a gap where only the pulses reach it.
            var s = Equipped(skill, support, [], Still(205, 200, Many), Still(205, 225, Many));
            s.AilmentRandom = new Middle(0);
            Put(s, "_random", new Middle(0.0001));
            s.BonusPlayerStats["shock_chance_+%"] = 100_000_000;      // against a monster of this much life
            s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 205, 200), 0.5);
            s.Handle(Release, 0.52);
            List<double> pulses = []; List<int> each = [];
            HashSet<int> on = [];
            for (double t = 0.53; t < 7; t += Frame)
            {
                int before = s.MonsterLife(1);
                s.Tick(t);
                on.UnionWith(s.StaticShocksOn);
                if (s.MonsterLife(1) < before) { pulses.Add(t); each.Add(before - s.MonsterLife(1)); }
            }
            Assert.Empty(s.StaticShocksOn);
            return (pulses, each, on.Count);
        }
        var with = Fight("Static Shocks");
        var plain = Fight(null);
        output.WriteLine($"{string.Join(" ", with.Pulses.Zip(with.Each))} | {string.Join(" ", plain.Pulses)}");
        // An arrow's lightning shocks both: each has its own.
        Assert.True(with.On >= 1);
        // 4 s, one every 0.65 s; two put on at once also pulse at once.
        var pulses = with.Pulses.Skip(plain.Pulses.Count).ToList();
        int together = 6 * with.On / pulses.Count, apart = with.On / together;
        Assert.Equal(6 * with.On, pulses.Count * together);
        Assert.All(pulses.Zip(pulses.Skip(apart)), p => Assert.InRange(p.Second - p.First, 0.6, 0.7));
        int level = skill.EndsWith(":1") ? 1 : 20;
        var set = Effect(effect).At(level)!.Combat!.Sets!.First(x => x.Set == 0);
        var damage = (effect.Contains("Attack") ? set.Weapon : set.Damage)["lightning"];
        Assert.All(with.Each.Skip(plain.Pulses.Count), d => Assert.InRange(d / (double)together, Math.Floor(damage.Min * 0.9), damage.Max * 1.15 + 1));
        SupportProof.Of("Static Shocks", "grounding_shocks_chance_%_to_create_orb_on_shocking_enemy");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Infernal_Empowerment_makes_the_slain_combust(int level)
    {
        if (!HitSupports) return;
        (int Early, int Late, int Strike) Fight(string? support, bool shout)
        {
            var s = Supporting("Mace Strike", $"Infernal Cry:{level}", support, Still(205, 200, Many), Still(210, 200, Many), Still(206, 203, Many));
            UseFirst(s, 0.5, 1.5);
            int strike = Many - s.MonsterLife(0);
            if (shout)
            {
                s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(1), 0, 0), 1.6);
                To(s, 1.61, 3.5);
                Assert.True(s.EmpoweredAttacks > 0);
            }
            int before = s.MonsterLife(1);
            Life(s, 0, 1);
            s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 205, 200), 3.6);
            s.Handle(Release, 3.62);
            double t = 3.63;
            while (s.MonsterLife(0) > 0 && t < 5) s.Tick(t += Frame);
            To(s, t, t + 0.12);
            int early = before - s.MonsterLife(1);
            To(s, t + 0.12, t + 1);
            return (early, before - s.MonsterLife(1), strike);
        }
        var with = Fight("Infernal Empowerment", true);
        // The explosion is the warcry gem's, of its level, in the hand's weapon; a normal corpse has a power of 1: 10 % more.
        double blast = with.Strike * Share(Effect("TriggeredInfernalEmpowermentExplosionPlayer"), level) / Share(GemNamed("Mace Strike"), 20) * 1.1;
        // Infernal Cry alone makes the destabilised combust on death (InstanceSessionPoe2.WarriorCries.cs): the support's comes on top.
        var alone = Fight(null, true);
        output.WriteLine($"{with} {blast} {alone}");
        Assert.Equal(0, with.Early);
        Assert.InRange((with.Late - alone.Late) / blast, 0.95, 1.05);
        Assert.Equal(0, Fight("Infernal Empowerment", false).Late);
        if (level == 1) SupportProof.Of("Infernal Empowerment", "support_trigger_empowered_fire_explosion_on_kill");
    }

    // The first skill in slot 0 at level 20, a second one with the support in slot 1.
    static InstanceSessionPoe2 Supporting(string skill, string other, string? support, params Poe2Monster[] monsters)
    {
        var (name, level) = other.Split(':') is [var n, var l] ? (n, int.Parse(l)) : (other, 20);
        List<SavedGem> gems = [new(GemNamed(skill).Hash, 20, 0), new(GemNamed(name).Hash, level, 1)];
        if (support is not null) gems.Add(new(GemNamed(support).Hash, 1, 1, 0));
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, ClassOf(GemNamed(skill)), gems, monsters, new Middle());
        s.CombatRules = true;
        s.CombatRandom = new Middle(0.999);
        if (HeldFor(GemNamed(skill)) is { } weapon) s.Arrange("wear", 0.01, weapon);
        s.Arrange("mana", 0.01, "on");
        To(s, 0.02, 0.5);
        return s;
    }

    [Fact]
    public void Frost_Nexus_chills_the_ground_round_a_frozen_target()
    {
        if (!HitSupports) return;
        // (Where the target stood when it was hit: each Ice Nova pushes it off, the ones before that did not freeze it too.)
        (int X, int Y) stands = default;
        GroundEffectInfoPoe2? Ground(string? support)
        {
            var s = WithMana(Leveled("Ice Nova", support, 1, Still(205, 200, 4_000)));
            s.GroundEffectsEnabled = true;
            for (double t = 0.5; t < 20 && s.MonsterLife(0) > 0; t += 1)
            {
                stands = s.MonsterCell(0, t);
                UseFirst(s, t, t + 0.9);
                if (!s.IsMonsterFrozen(0, t + 0.9)) continue;
                var ground = s.GroundEffectsNow.FirstOrDefault(g => g.Type == "ChilledGround");
                if (ground is null) return null;
                Assert.InRange(ground.Ends - t, 8, 8.9);
                return ground;
            }
            Assert.Fail("not frozen");
            return null;
        }
        Assert.Null(Ground(null));
        var g = Ground("Frost Nexus")!;
        Assert.Equal(stands, ((int)g.Centre.X, (int)g.Centre.Y));
        Assert.Equal(InstanceSessionPoe2.AreaCells(30), g.RadiusCells, 3);
        SupportProof.Of("Frost Nexus", "chilling_ice_freezing_area_base_radius", "chilling_ice_create_chilled_ground_on_freeze_base_duration_ms");
    }

    [Fact]
    public void Bursting_Plague_stores_the_poison_and_bursts_on_death()
    {
        if (!HitSupports) return;
        (double Plague, int Burst) Fight(string? support, double wait, int life, int far)
        {
            var s = Equipped("Mace Strike", support, [], Still(205, 200, life), Still(205 + far, 200, Many));
            s.BonusPlayerStats["base_chance_to_poison_on_hit_%"] = 100;
            UseFirst(s, 0.5, 1.2);
            double rate = s.MonsterSpellDot(0);
            Assert.True(rate > 1, $"{rate}");
            To(s, 1.2, 1.2 + wait);
            double plague = s.PlagueOn(0);
            int before = s.MonsterLife(1);
            _ = s.DamageMonsterQuietly(0, s.MonsterLife(0), 1.2 + wait).Count();
            To(s, 1.21 + wait, 1.5 + wait);
            return (plague / rate, before - s.MonsterLife(1));
        }
        var early = Fight("Bursting Plague", 0.1, Many, 8);
        var later = Fight("Bursting Plague", 1.1, Many, 8);
        output.WriteLine($"{early} {later}");
        Assert.InRange(later.Plague - early.Plague, 0.9, 1.1);          // all of a second's poison
        Assert.True(later.Burst > early.Burst);
        Assert.Equal((0, 0), Fight(null, 1.1, Many, 8));
        // At most a fifth of the maximum life; there its area is twice as large: from 18 to 25.5 units.
        var s2 = Fight("Bursting Plague", 1.7, 400, 20);
        output.WriteLine($"{s2}");
        Assert.InRange(s2.Burst, 78, 82);
        Assert.Equal(0, later.Burst == 0 ? 1 : Fight("Bursting Plague", 1.1, Many, 20).Burst);
        SupportProof.Of("Bursting Plague", "support_bursting_plague_store_%_poison_applied_magnitude_towards_burst", "support_bursting_plague_max_value_%_of_max_life");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Blade_Eruption_raises_a_buried_blade_on_a_hit(int level)
    {
        if (!HitSupports) return;
        (int Blades, int[] Lost) Fight(string? support, double roll)
        {
            var s = Equipped($"Mace Strike:{level}", support, [], Still(205, 200, Many), Still(209, 200, Many));
            s.TriggerRandom = new Middle(roll);
            UseFirst(s, 0.5, 1.5);
            return (s.BuriedBlades.Count, Losses(s, 2));
        }
        var plain = Fight(null, 0);
        var with = Fight("Blade Eruption", 0.049);          // 5 %
        double blade = plain.Lost[0] * Share(Effect("TriggeredBladePillarOnHitPlayer"), level) / Share(GemNamed("Mace Strike"), level);
        output.WriteLine($"{string.Join(",", with.Lost)} {blade}");
        Assert.Equal((0, 1, 0), (plain.Blades, with.Blades, Fight("Blade Eruption", 0.051).Blades));
        Assert.InRange(with.Lost[1] / blade, 0.95, 1.05);
        if (level == 1) return;
        // "No more than once every 0.15 seconds", of all its hits: a hit on two monsters raises one.
        var s = Equipped("Rolling Slam", "Blade Eruption", [], Still(205, 200, Many), Still(206, 201, Many), Still(206, 199, Many));
        s.TriggerRandom = new Middle(0);
        var raised = new List<double>();
        s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 205, 200), 0.5);
        s.Handle(Release, 0.52);
        for (double t = 0.53; t < 4; t += Frame)
        {
            int had = s.BuriedBlades.Count;
            s.Tick(t);
            for (int k = had; k < s.BuriedBlades.Count; k++) raised.Add(t);
        }
        Assert.True(raised.Count >= 1);
        Assert.All(raised.Zip(raised.Skip(1)), p => Assert.True(p.Second - p.First > 0.149));
        SupportProof.Of("Blade Eruption", "support_trigger_buried_blade_on_hit_%", "support_trigger_buried_blade_on_hit_base_minimum_interval_ms");
    }

    [Fact]
    public void Glorious_Carnage_gives_its_skill_glory_for_a_kill()
    {
        if (!HitSupports) return;
        double Held(string? support)
        {
            var s = Supporting("Mace Strike", GloryGem.Name, support, Still(205, 200, Many), Still(215, 200, Many));
            _ = s.DamageMonsterQuietly(0, Many, 0.6).Count();
            var held = (System.Collections.IDictionary)Hidden(s, "_glory")!;
            return held.Values.Cast<object>().Sum(h => (double)h.GetType().GetField("Amount")!.GetValue(h)!);
        }
        Assert.Equal(0, Held(null));
        Assert.Equal(1, Held("Glorious Carnage"), 6);
        SupportProof.Of("Glorious Carnage", "gain_X_glory_when_an_enemy_is_killed");
    }

    // A gem whose own skill needs Glory from a source the server has.
    static Poe2Gems.Gem GloryGem => PresetWorldPoe2.Gems.Gems.First(g => g.Kind == Poe2Gems.SkillKind && g.CraftingLevel > 0
        && InstanceSessionPoe2.GloryStats(g.Effect, g.At(1)?.Combat) is not null);

    [Theory]
    [InlineData("Blood Reave", "bleeding", "coated_in_blood")]
    [InlineData("Sand and Death", "blinded", "coated_in_sand")]
    public void A_kill_of_the_bleeding_or_the_blinded_coats_the_player(string support, string state, string buff)
    {
        if (!HitSupports) return;
        bool Coated(string? with, bool on)
        {
            var s = Equipped("Mace Strike", with, [], Still(205, 200, Many));
            if (on && state == "bleeding") Afflict(s, 0, "bleeding", 0.001, 60);
            if (on && state == "blinded") _ = ((IEnumerable<byte[]>)WornStats.Call(s, "ApplyBuff", s.MonsterId(0), "blinded", 60.0, 0.45)!).Count();
            Life(s, 0, 1);
            UseFirst(s, 0.5, 1.5);
            Assert.Equal(0, s.MonsterLife(0));
            return s.BuffsOn(s.PlayerId).Contains(buff);
        }
        Assert.Equal((false, true, false), (Coated(null, true), Coated(support, true), Coated(support, false)));
        SupportProof.Of(support, state == "bleeding" ? "apply_coated_in_blood_on_killing_a_bleeding_enemy" : "apply_coated_in_sand_on_killing_a_blinded_enemy");
    }

    [Fact]
    public void Sand_and_Death_blinds_nobody()
    {
        if (!HitSupports) return;
        bool Blinded(string? with)
        {
            var s = Equipped("Mace Strike", with, [], Still(205, 200, Many));
            _ = ((IEnumerable<byte[]>)WornStats.Call(s, "BlindMonster", 0, 1.0, InstanceGemsPoe2.GemSkillId(0))!).Count();
            return s.BuffsOn(s.MonsterId(0)).Contains("blinded");
        }
        Assert.Equal((true, false), (Blinded(null), Blinded("Sand and Death")));
        SupportProof.Of("Sand and Death", "cannot_inflict_blind");
    }
}

/// <summary>Sets a switch of the server (FragmentsShown), so it runs alone.</summary>
[Collection(SharedState.Name)]
public class HaemocrystalsPoe2Tests(Xunit.Abstractions.ITestOutputHelper output) : SkillSurveyKitPoe2
{
    [Theory]
    [InlineData(false, 4)]
    [InlineData(true, 6)]
    public void Haemocrystals_carry_a_share_of_the_bleeding(bool aggravated, int crystals)
    {
        if (!HitSupports) return;
        (int Lost, int[] Later) Fight(string? support, bool bleeding)
        {
            var s = Equipped("Mace Strike", support, [], Still(205, 200, Many), Still(210, 200, Many));
            s.TriggerRandom = new Middle(0);
            if (bleeding) Afflict(s, 0, "bleeding", 10_000, 20.5);
            if (aggravated) WornStats.Call(s, "AggravateBleeding", 0);
            var shown = InstanceSessionPoe2.FragmentsShown;
            InstanceSessionPoe2.FragmentsShown = false;     // the dice above put every crystal within reach, the client's numbers would not
            try { UseFirst(s, 0.5, 1.9); } finally { InstanceSessionPoe2.FragmentsShown = shown; }
            int before = Many - s.MonsterLife(1);
            To(s, 1.9, 4);
            return (before, Losses(s, 2));
        }
        var with = Fight("Haemocrystals", true);
        output.WriteLine($"{with.Lost} {string.Join(",", with.Later)}");
        Assert.Equal(0, with.Lost);                         // not before the crystals detonate, 1.5 s after the hit
        // 8 % of what is left at the hit (some 19.7 s of 10,000 a second, twice that when aggravated) from each crystal.
        Assert.InRange(with.Later[1] / (crystals * 0.08 * 197_000 * (aggravated ? 2 : 1)), 0.97, 1.03);
        Assert.Equal(0, Fight(null, true).Later[1]);
        Assert.Equal(0, Fight("Haemocrystals", false).Later[1]);
        if (aggravated) SupportProof.Of("Haemocrystals", "trigger_haemocrystals_on_hit_vs_bleeding_enemy", "haemocrystals_X_additional_crystals_on_consuming_aggravated_bleed");
        bool Bleeds(string? support)
        {
            var s = Equipped("Mace Strike", support, [], Still(205, 200, Many));
            s.BonusPlayerStats["base_chance_to_inflict_bleeding_%"] = 100;
            UseFirst(s, 0.5, 1.5);
            return s.BuffsOn(s.MonsterId(0)).Contains("bleeding");
        }
        Assert.True(Bleeds(null));
        Assert.False(Bleeds("Haemocrystals"));
        SupportProof.Of("Haemocrystals", "cannot_cause_bleeding");
    }
}
