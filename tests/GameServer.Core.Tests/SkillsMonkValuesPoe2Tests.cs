using System.Reflection;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;
using static GameServer.Core.Tests.SkillsMonkWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>The values of the Monk's gems that the other tests leave unchecked: each case fails when the value is gone from the gem
/// or half as large again.</summary>
public class SkillsMonkValuesPoe2Tests
{
    const string Locus = "FrozenLocusPlayer", Cascade = "GlacialCascadePlayer", Wind = "GaleStrikePlayer", Bell = "TempestBellPlayer", Vault = "VaultingImpactPlayer",
        Siphon = "SiphoningStrikePlayer", Frost = "WaveOfFrostPlayer", Flurry = "TempestFlurryPlayer", Mark = "FreezingMarkPlayer", Ice = "IceStrikePlayer", Staff = "ChargedStaffPlayer",
        Wave = "StormWavePlayer", Whirl = "WhirlingAssaultPlayer", Shatter = "ShatteringPalmPlayer", Flicker = "FlickerStrikePlayer", Mantra = "MantraOfDestructionPlayer",
        Gather = "GatheringStormPlayer", Palm = "KillingPalmPlayer", Radius = "active_skill_base_area_of_effect_radius", Second = "active_skill_base_secondary_area_of_effect_radius",
        FreezeMore = "active_skill_hit_damage_freeze_multiplier_+%_final", StunMore = "active_skill_hit_damage_stun_multiplier_+%_final";

    static InstanceSessionPoe2 Fight(string[] gems, int level, int seed, int quality, params Poe2Monster[] monsters)
    {
        var s = Monk(gems, level, seed, quality, monsters);
        s.CombatRules = true;
        return s;
    }

    static double Size(InstanceSessionPoe2 s, int i) => Convert.ToDouble(Call(s, "MonsterBody", i)!.GetType().GetProperty("TargetingSize")!.GetValue(Call(s, "MonsterBody", i)));

    /// <summary>How far from its middle an area of so many units strikes an enemy that stands beside it, in whole cells.</summary>
    static int Edge(double units, double size) => (int)Math.Floor(InstanceSessionPoe2.AreaCells(units) + InstanceSessionPoe2.AreaSlack + size);

    static object Standing(InstanceSessionPoe2 s) => ((System.Collections.IEnumerable)Field(s, "_standing")!).Cast<object>().Single();

    /// <summary>The same without evasion and critical hits: the dice of those are the same in every fight, so the first hit of
    /// each was critical and the second was not.</summary>
    static InstanceSessionPoe2 Plain(InstanceSessionPoe2 s)
    {
        s.CombatRules = false;
        return s;
    }

    static double Ring(InstanceSessionPoe2 s, int monster, double now)
    {
        int before = (int)s.MonsterLife(monster);
        Call(s, "StrikeStanding", Standing(s), 1, 1, now);
        return before - (int)s.MonsterLife(monster);
    }

    static Dictionary<int, InstanceSessionPoe2.Bar> FreezeBars(InstanceSessionPoe2 s) => (Dictionary<int, InstanceSessionPoe2.Bar>)Field(s, "_freezeBars")!;

    // ---- what only the client uses ----

    [Theory]
    [InlineData(Wind, Second)]
    [InlineData(Vault, "vaulting_impact_short_animation_maximum_range")]
    [InlineData(Wave, "active_skill_base_tertiary_area_of_effect_radius")]
    [InlineData(Mantra, "base_osm_duration")]
    [InlineData(Cascade, "cascade_attack_radius_per_stage_+1_per_100")]
    [InlineData(Gather, "gathering_storm_perfect_aoe_limit")]
    public void The_skills_record_carries_what_its_action_reads(string id, string stat)
    {
        if (!Ready) return;
        foreach (int level in new[] { 1, 20 })
        {
            var record = Fight([id], level, 1, 0).PlayerSkills.First(k => k.Id == Skill).RecordStats!;
            Assert.Equal(Data(id, level, 0, stat), Assert.Single(record, x => x.Key == Poe2ActionStatReads100.Keys[stat]).Value);
        }
    }

    // ---- freeze and chill ----

    // What a hit adds to the freeze bar for each point of cold damage.
    static double PerCold(InstanceSessionPoe2 s, double life, double cold) => FreezeBars(s)[0].Value / (life * cold);

    static double Cold(string id, int level, int set) => Math.Min(100, Data(id, level, set, "active_skill_base_physical_damage_%_to_convert_to_cold")) / 100.0;

    static double FreezeOf(string id, int level, int seed)
    {
        var s = Fight([id], level, seed, 0, Still(206, 200));
        s.StunBar = true;
        return PerCold(s, Use(s, 1, 3, target: 0, monsters: 1)[0].Life, Cold(id, level, 0));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Wave_of_Frost_and_the_crystals_explosion_build_up_more_freeze(int level)
    {
        if (!Ready) return;
        double plain = FreezeOf(Ice, level, 1), more = 1 + Data(Frost, level, 0, FreezeMore) / 100.0;
        Assert.InRange(FreezeOf(Frost, level, 1) / plain, more * 0.97, more * 1.03);

        var s = Fight([Locus], level, 1, 0, Still(206, 200));
        s.StunBar = true;
        Use(s, 1, 3, x: 10);
        Assert.Empty(FreezeBars(s));
        int before = (int)s.MonsterLife(0);
        Call(s, "StrikeStanding", Standing(s), 100_000, 100_000, 3.0);
        more = 1 + Data(Locus, level, 1, FreezeMore) / 100.0;
        Assert.InRange(PerCold(s, before - (int)s.MonsterLife(0), Cold(Locus, level, 1)) / plain, more * 0.97, more * 1.03);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Wave_of_Frost_chills_more(int level)
    {
        if (!Ready) return;
        (double Slow, double Cold) Hit(int threshold)
        {
            var s = Fight([Frost], level, 1, 0, Still(206, 200));
            s.HitTypes = new([.. Enumerable.Repeat((0, threshold), 100)], new Dictionary<string, Poe2HitTypes.VarietyHits>());
            double life = Use(s, 1, 3, target: 0, monsters: 1)[0].Life;
            object a = Call(s, "SpellAilmentOf", 0)!;
            return ((double)a.GetType().GetField("Slow")!.GetValue(a)!, life * Cold(Frost, level, 0));
        }
        double more = 1 + Data(Frost, level, 0, "active_skill_chill_effect_+%_final") / 100.0;
        // A threshold at which the chill is 40 % with it: under the least chill without, at the most with half as much again.
        int threshold = (int)(Hit(1_000_000_000).Cold * more / 0.4);
        Assert.InRange(Hit(threshold).Slow, 0.38, 0.42);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Glacial_Cascade_never_freezes_and_its_last_spike_never_knocks_back(int level)
    {
        if (!Ready) return;
        var s = Supported([Cascade], "SupportKnockbackPlayer", level, 1, Still(206, 200), Still(262, 200));
        s.CombatRules = s.StunBar = true;
        var lost = Use(s, 1, 4, x: 40, monsters: 2);
        Assert.Contains(lost, l => l.Monster == 0);
        Assert.Single(lost, l => l.Monster == 1);
        Assert.DoesNotContain(FreezeBars(s), b => b.Value.Value > 0);
        Assert.True(s.MonsterCell(0, 4).X > 206);
        Assert.Equal(262, s.MonsterCell(1, 4).X);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Glacial_Cascades_bursts_grow_and_its_last_spike_is_the_widest(int level)
    {
        if (!Ready) return;
        // Enemies side by side, across the fissure at x.
        (int Struck, double Size) Widest(int x)
        {
            var s = Fight([Cascade], level, 1, 0, [.. Enumerable.Range(0, 16).Select(y => Still(x, 200 + y))]);
            return (Use(s, 1, 4, x: 40, monsters: 16).Max(l => l.Monster), Size(s, 0));
        }
        int units = Data(Cascade, level, 0, Radius), spikes = Data(Cascade, level, 0, "upheaval_number_of_spikes");
        double first = Data(Cascade, level, 0, "cascade_attack_starting_distance_offset"), whole = Data(Cascade, level, 0, "cascade_attack_base_total_distance");
        // The first burst, and the last one the spike's own line does not reach.
        int k = spikes - 4;
        int far = (int)Math.Round(first + (whole - first) * Math.Pow(k / (spikes - 2.0), Data(Cascade, level, 0, "cascade_attack_ease_in_exponent_%") / 100.0));
        var near = Widest(200 + (int)first);
        Assert.Equal(Edge(units, near.Size), near.Struck);
        Assert.Equal(Edge(units + Math.Floor(k * Data(Cascade, level, 0, "cascade_attack_radius_per_stage_+1_per_100") / 100.0), near.Size), Widest(200 + far).Struck);
        Assert.Equal(Edge(Data(Cascade, level, 1, Radius), near.Size), Widest(200 + (int)whole + 4).Struck);
    }

    static void PrimeForFreeze(InstanceSessionPoe2 s, int i, double now)
    {
        FreezeBars(s)[i] = new() { Value = (double)Call(s, "MonsterBarThreshold", i)! * 0.9, LastHit = now };
        Assert.True(s.MonsterPrimedForFreeze(i, now));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Freezing_Marks_target_freezes_when_hit_while_primed_and_the_mark_ends_by_itself(int level)
    {
        if (!Ready) return;
        // The palm deals no cold damage.
        foreach (bool marked in new[] { false, true })
        {
            var s = Fight([Palm, Mark], level, 1, 0, Still(203, 200));
            s.StunBar = true;
            if (marked) Use(s, 1, 1.9, target: 0, skill: SkillAt(1));
            PrimeForFreeze(s, 0, 2);
            Use(s, 2, 2.9, target: 0);
            Assert.Equal(marked, s.IsMonsterFrozen(0, 2.9));
        }
        var alone = Fight([Palm, Mark], level, 1, 0, Still(203, 200));
        double seconds = Data(Mark, level, 0, "base_skill_effect_duration") / 1000.0, from = double.NaN, to = double.NaN;
        Use(alone, 1, 1.5 + 2 * seconds, target: 0, skill: SkillAt(1), each: t =>
        {
            bool on = alone.MonsterDebuffs(0, t).Contains(Mark);
            if (on && double.IsNaN(from)) from = t;
            if (!on && !double.IsNaN(from) && double.IsNaN(to)) to = t;
        });
        Assert.InRange(to - from, seconds - 0.05, seconds + 0.05);
    }

    // ---- stun and critical hits ----

    // The stun a strike builds up for the damage it deals.
    static double Stun(string id, int level, int seed, int quality)
    {
        var s = Fight([id], level, seed, quality, Still(204, 200, rarity: MonsterRarity.Unique));
        s.StunBar = true;
        double life = Use(s, 1, 2.6, target: 0, monsters: 1).Sum(l => (double)l.Life);
        return s.MonsterStunShare(0) / life;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Quality_raises_the_stun_of_Siphoning_Strike_and_Whirling_Assault_by_30_more(int level)
    {
        if (!Ready) return;
        double own = Data(Siphon, level, 0, StunMore), siphon = (130 + own) / (100 + own);
        Assert.InRange(Mean(k => Stun(Siphon, level, k, 20), 10) / Mean(k => Stun(Siphon, level, k, 0), 10), siphon - 0.04, siphon + 0.04);
        Assert.InRange(Mean(k => Stun(Whirl, level, k, 20), 10) / Mean(k => Stun(Whirl, level, k, 0), 10), 1.26, 1.34);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Wind_Blast_builds_up_more_stun(int level)
    {
        if (!Ready) return;
        // Vaulting Impact is a strike over an area too, all of it physical, with no more of its own.
        double more = 1 + Data(Wind, level, 0, StunMore) / 100.0;
        double Of(string id) => Mean(seed =>
        {
            var s = Fight([id], level, seed, 0, Still(215, 200, rarity: MonsterRarity.Unique));
            s.StunBar = true;
            double life = Use(s, 1, 3.5, x: 15, monsters: 1)[0].Life;
            return s.MonsterStunShare(0) / life;
        }, 10);
        Assert.InRange(Of(Wind) / Of(Vault), more * 0.93, more * 1.07);
    }

    [Theory]
    [InlineData(Shatter)]
    [InlineData(Flicker)]
    public void Quality_gives_20_more_chance_of_a_critical_hit(string id)
    {
        if (!Ready) return;
        double Chance(int quality) => Fight([id], 20, 1, quality, Still(203, 200)).PlayerAttackCriticalChance(Skill, 1);
        double without = Chance(0);
        Assert.InRange(without, 1, 80);
        Assert.Equal(1.2, Chance(20) / without, 2);
    }

    // ---- shock ----

    // The next use is the series' final strike (part `part` of part + 1).
    static void Final(InstanceSessionPoe2 s, int part)
    {
        var chain = typeof(InstanceSessionPoe2).GetField("_clipChain", BindingFlags.Instance | BindingFlags.NonPublic)!;
        chain.SetValue(s, Activator.CreateInstance(chain.FieldType, part + 1, part, 0.0, 1.6));
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(1)]
    [InlineData(20)]
    public void Tempest_Flurrys_bolt_shocks_twice_as_often_and_twice_as_much(int level)
    {
        if (!Ready) return;
        const int Last = 3, Hits = 500;
        double lightning = Math.Min(100, Data(Flurry, level, 2, "active_skill_base_physical_damage_%_to_convert_to_lightning")) / 100.0, more = 1 + Data(Flurry, level, 2, "active_skill_shock_chance_+%_final") / 100.0;
        (double Shock, double Lightning) Hit(int seed, int threshold, bool last = true)
        {
            var s = Fight([Flurry], level, seed, 0, Still(206, 200));
            s.HitTypes = new([.. Enumerable.Repeat((0, threshold), 100)], new Dictionary<string, Poe2HitTypes.VarietyHits>());
            if (last) Final(s, Last);
            int life = Use(s, 1, 2.2, target: 0, monsters: 1)[0].Life;
            Assert.Equal(last ? Last : 0, s.ComboPart);
            object a = Call(s, "SpellAilmentOf", 0)!;
            return ((double)a.GetType().GetField("Shock")!.GetValue(a)!, life * lightning);
        }
        int threshold = (int)(Mean(k => Hit(k, 1_000_000_000).Lightning, 20) * Poe2CombatRules.ShockChanceMultiplier / 100 * 6);
        var hits = new (double Shock, double Lightning)[Hits + 1];                // both are asked of the same hits
        Parallel.For(1, Hits + 1, new ParallelOptions { MaxDegreeOfParallelism = 4 }, k => hits[k] = Hit(k, threshold));
        double expected = Mean(k => hits[k].Lightning, Hits) / threshold * Poe2CombatRules.ShockChanceMultiplier / 100 * more;
        double found = Mean(k => hits[k].Shock > 0 ? 1 : 0, Hits);
        Assert.InRange(expected, 0.2, 0.5);
        Assert.InRange(found / expected, 0.8, 1.2);
        // How strong it is, where every hit shocks.
        double plain = Hit(1, 1, last: false).Shock;
        Assert.Equal(Poe2AilmentConstants.BaseShockMagnitude / 100, plain, 3);
        Assert.Equal(plain * (1 + Data(Flurry, level, 2, "shock_effect_+%") / 100.0), Hit(1, 1).Shock, 3);
    }

    // ---- the Tempest Bell and the Ice Crystal ----

    static InstanceSessionPoe2 WithBell(string? other, int level, int seed, params Poe2Monster[] monsters)
    {
        var s = Fight(other is null ? [Bell] : [Bell, other], level, seed, 0, monsters);
        GiveCombo(s, SkillAt(0), 4, 1);
        return s;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_bell_falls_with_its_own_share_and_radius_and_rings_with_another(int level)
    {
        if (!Ready) return;
        // Where it falls: ahead of the cell the clip has carried him to.
        var alone = WithBell(null, level, 1);
        Use(alone, 1, 2.5, x: 6);
        int bell = Assert.Single(alone.StandingObjects).Cell.X;
        (double Fall, double Rings) Of(int seed)
        {
            var s = Plain(WithBell(null, level, seed, Still(bell, 206)));
            double fall = Assert.Single(Use(s, 1, 2.5, x: 6, monsters: 1)).Life;
            return (fall, Ring(s, 0, 2.6));
        }
        double strike = Mean(k => Use(Plain(Fight([Ice], level, k, 0, Still(206, 200))), 1, 3, target: 0, monsters: 1)[0].Life), other = Share(Ice, level, 0);
        double falls = Mean(k => Of(k).Fall) / strike * other / Share(Bell, level, 1), rings = Mean(k => Of(k).Rings) / strike * other / Share(Bell, level, 2);
        Assert.InRange(falls, 0.92, 1.08);
        Assert.InRange(rings, 0.92, 1.08);

        var line = WithBell(null, level, 1, [.. Enumerable.Range(0, 40).Select(y => Still(bell, 200 + y))]);
        int widest = Use(line, 1, 2.5, x: 6, monsters: 40).Max(l => l.Monster);
        Assert.Equal(Edge(Data(Bell, level, 1, Radius), Size(line, 0)), widest);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void As_many_crystals_stand_as_the_gem_allows(int level)
    {
        if (!Ready) return;
        var s = Fight([Locus], level, 1, 0);
        int allowed = Data(Locus, level, 0, "base_number_of_frozen_locus_allowed"), most = 0;
        for (int k = 0; k <= allowed; k++) Use(s, 1 + 1.5 * k, 2.4 + 1.5 * k, x: 10, y: 10 * k, each: _ => most = Math.Max(most, s.StandingObjects.Count));
        Assert.Equal((allowed, allowed), (most, s.StandingObjects.Count));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_bells_shockwave_grows_with_the_knockback_of_the_hit(int level)
    {
        if (!Ready) return;
        // Behind the player, out of Wind Blast's cone: only the bell's shockwave gets there.
        var s = WithBell(Wind, level, 1, [.. Enumerable.Range(0, 60).Select(k => Still(196 - k, 200))]);
        Use(s, 1, 2.5, x: 6);
        int bell = Assert.Single(s.StandingObjects).Cell.X, away = bell - s.PlayerCellAt(2.6).X;
        double near = Data(Wind, level, 0, "generic_knockback_+%_final_at_min_distance"), far = Data(Wind, level, 0, "generic_knockback_+%_final_at_max_distance"), limit = Data(Wind, level, 0, "generic_knockback_distance_limit");
        double knocked = Poe2Knockback.Cells((int)Math.Round(near + (far - near) * away * away / (limit * limit)), InstanceSessionPoe2.BellPushiness);
        double area = 1 + Math.Floor(knocked + 0.5) * Data(Bell, level, 2, "tempest_bell_area_of_effect_+%_final_per_1_unit_of_knockback") / 100.0;
        Assert.True(area > 1);
        int farthest = 196 - Use(s, 2.6, 4.2, x: away, skill: SkillAt(1), monsters: 60).Max(l => l.Monster);
        Assert.InRange(bell - farthest, Edge(Data(Bell, level, 2, Radius) * Math.Sqrt(area), Size(s, 0)) - 1, Edge(Data(Bell, level, 2, Radius) * Math.Sqrt(area), Size(s, 0)) + 1);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_bell_lasts_its_time_and_is_left_behind_by_a_player_too_far_away(int level)
    {
        if (!Ready) return;
        double seconds = Data(Bell, level, 0, "base_skill_effect_duration") / 1000.0, from = double.NaN, to = double.NaN;
        var s = WithBell(null, level, 1);
        Use(s, 1, 2 + 2 * seconds, x: 6, each: t =>
        {
            if (s.StandingObjects.Count > 0 && double.IsNaN(from)) from = t;
            if (s.StandingObjects.Count == 0 && !double.IsNaN(from) && double.IsNaN(to)) to = t;
        });
        Assert.InRange(to - from, seconds - 0.05, seconds + 0.05);

        int recall = (int)InstanceSessionPoe2.AreaCells(Data(Bell, level, 2, "bell_distance_limit_for_recall"));
        foreach (int past in new[] { -2, 2 })
        {
            var far = WithBell(null, level, 1);
            Use(far, 1, 2.5, x: 6);
            var bell = Assert.Single(far.StandingObjects).Cell;
            far.Walk.Place(bell.X - recall - past, bell.Y, 2.5);
            far.Tick(2.52);
            Assert.Equal(past < 0 ? 1 : 0, far.StandingObjects.Count);
        }
    }

    [Theory]
    [InlineData(Bell)]
    [InlineData(Mark)]
    [InlineData(Staff)]
    public void A_skill_that_is_no_strike_costs_its_mana_and_cools_down(string id)
    {
        if (!Ready) return;
        foreach (int level in new[] { 1, 20 })
        {
            var c = Gem(id).At(level)!.Combat!;
            var s = Fight([id], level, 1, 0, Still(210, 200));
            s.Arrange("mana", 0.01, "off");
            GiveCombo(s, Skill, 4, 1);
            Charge(s, 1, 0.9);
            s.Tick(1);
            int before = s.PlayerMana;
            var gone = new List<int>();
            s.Handle(PresetWorldPoe2.UseOn(Skill, s.MonsterId(0), 210, 200), 1);
            s.Handle(Release, 1);                                        // one use: a mark whose key is held is cast again
            gone.Add(before - s.PlayerMana);
            double free = double.NaN, from = double.NaN;
            bool spent = false;
            for (double t = 1; t < 3; t += 0.01)
            {
                s.Tick(t);
                gone.Add(before - s.PlayerMana);
                if (s.CooldownEnds(Skill) is { } end && double.IsNaN(free)) (free, from, spent) = (end, t, (bool)Call(s, "AttackCoolsDown", Skill, t)!);
            }
            Assert.Equal(c.Mana, gone.Max());
            if (c.CooldownMs == 0) continue;
            Assert.InRange(free - from, c.CooldownMs / 1000.0 - 0.011, c.CooldownMs / 1000.0 + 0.001);   // from where the use is spent (InstanceSessionPoe2.Cooldowns.cs)
            Assert.Equal(1, c.Uses);
            Assert.True(spent);                                          // that one use
            Assert.False((bool)Call(s, "AttackCoolsDown", Skill, 3.0)!);
            if (id != Bell) continue;
            double expected = Staff_.AttackMs / 1000.0 / (1 + c.AttackSpeed / 100.0);
            Assert.InRange((double)Field(s, "_attackFreeAt")! - 1, expected * 0.97, expected * 1.03);
        }
    }

    static Poe2Items.WeaponValues Staff_ => SkillsMonkWorldPoe2.Staff.Weapon!;

    // ---- the rest ----

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Vaulting_Impact_is_never_quicker_than_its_least_time(int level)
    {
        if (!Ready) return;
        var s = Fight([Vault], level, 1, 0);
        var weapon = AttackPoe2.Of(s.PlayerSkills.First(k => k.Id == Skill))!;
        double Seconds(int ms) { object clock = Call(s, "PlayerAttackClock", Skill, weapon with { AttackMs = ms }, Gem(Vault).At(level)!.Combat)!; return (double)clock.GetType().GetProperty("Seconds")!.GetValue(clock)!; }
        Assert.Equal(Data(Vault, level, 0, "skill_minimum_use_time_ms") / 1000.0, Seconds(-900), 3);
        Assert.True(Seconds(2000) > 1.5);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void With_quality_Broken_Stance_takes_two_hits_more(int level)
    {
        if (!Ready) return;
        int Hits(int quality)
        {
            var s = Fight([Vault, Ice], level, 1, quality, Still(215, 200));
            Call(s, "DazeMonster", 0, 1.0, 0u);
            Use(s, 1, 3.5, x: 15);
            return ((Dictionary<int, (double, double, int Hits, uint)>)Field(s, "_brokenStance")!)[0].Hits;
        }
        Assert.Equal((Data(Vault, level, 1, "broken_stance_hit_limit"), Data(Vault, level, 1, "broken_stance_hit_limit") + 2), (Hits(0), Hits(20)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Siphoning_Strikes_shockwave_and_Storm_Waves_fissure_reach_their_radii(int level)
    {
        if (!Ready) return;
        var s = Fight([Siphon], level, 1, 0, [Still(206, 200), .. Enumerable.Range(20, 30).Select(y => Still(206, 200 + y))]);
        Shock(s, 0, 100);
        Assert.Equal(Edge(Data(Siphon, level, 1, Radius), Size(s, 0)), Use(s, 1, 1.9, target: 0, monsters: 31).Max(l => l.Monster) + 19);
        foreach (int quality in new[] { 0, 20 })
        {
            var f = Fight([Wave], level, 1, quality, [.. Enumerable.Range(0, 40).Select(y => Still(225, 200 + y))]);
            Assert.Equal(Edge(Data(Wave, level, 0, Second) + quality / 2, Size(f, 0)), Use(f, 1, 3, x: 30, monsters: 40).Max(l => l.Monster));
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Ice_Strike_dashes_no_farther_than_its_range_and_Tempest_Flurrys_last_strike_reaches_farther(int level)
    {
        if (!Ready) return;
        double At(int x) => Use(Fight([Ice], level, 1, 0, Still(x, 200)), 1, 6, target: 0, monsters: 1)[0].At;
        int dash = Data(Ice, level, 0, "base_melee_dash_range");
        // The dash, the gem's own distance and the step, the weapon's reach not (0x141f20bf0, 0x141f20ae0; at the ground the real client stops there).
        var stands = Fight([Ice], level, 1, 0, Still(205, 200));
        var ice = Gem(Ice).At(level)!.Combat!;
        int farthest = (int)Poe2ClientReach.Reach(dash + ice.AddedReach, Poe2ClientReach.Player, (Poe2ClientReach.Body)Call(stands, "MonsterBody", 0)!, (int)Call(stands, "PlayerMeleeStep", Skill, ice)!);
        Assert.InRange(At(200 + farthest) - At(205), -0.02, 0.02);
        Assert.True(At(200 + farthest + 3) - At(205) > 0.03);

        var s = Fight([Flurry], level, 1, 0, Still(206, 200));
        // The fight's own gem, not the table the expected value is read from.
        object use = Call(s, "TriggeredUse", Skill, ((ValueTuple<Poe2Gems.Gem, Poe2Gems.Combat?, IReadOnlyList<Poe2Gems.Support>>)Call(s, "GemAttackOf", Skill)!).Item1, 1.0)!;
        double Reach(int set) => Convert.ToDouble(typeof(InstanceSessionPoe2).GetMethod("SetRange", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, [use, set]));
        Assert.Equal((double)Gem(Flurry).Effect.Sets![2].Stats["melee_range_+"], Reach(2) - Reach(0), 3);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Mantra_of_Destruction_takes_its_cast_time_and_one_attack(int level)
    {
        if (!Ready) return;
        var s = Fight([Palm, Mantra], level, 1, 0, Still(203, 200));
        GiveCombo(s, SkillAt(1), 8, 0.9);
        s.Handle(PresetWorldPoe2.UseAt(SkillAt(1), 10, 0), 1);
        Assert.Equal(0.6, (double)Field(s, "_attackFreeAt")! - 1, 2);
        s.Handle(Release, 1.02);
        for (double t = 1.02; t < 1.9; t += 0.01) s.Tick(t);
        Assert.True(s.MantraReady);
        Use(s, 2, 3, target: 0);
        Assert.False(s.MantraReady);
    }

    // ---- Gathering Storm ----

    static List<Loss> Late(InstanceSessionPoe2 s, int monsters, double at = 1, Action<double>? each = null) =>
        SkillsEastPerfectTimingPoe2Tests.Hold(s, SkillsEastPerfectTimingPoe2Tests.When.Late, monsters, target: null, x: 60, at: at, each: each).Lost;

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Gathering_Storm_channels_and_ends_in_its_time(int level)
    {
        if (!Ready) return;
        var s = Fight([Gather], level, 1, 0);
        double use = (Staff_.AttackMs + Gem(Gather).At(level)!.Combat!.AddedAttackMs) / 1000.0;
        s.Handle(PresetWorldPoe2.UseAt(Skill, 60, 0), 1);
        double free = (double)Field(s, "_attackFreeAt")! - 1, longer = Gem(Gather).Effect.Sets![0].Stats.GetValueOrDefault("skill_animation_duration_multiplier_override");
        Assert.InRange(free, use * Math.Max(1, longer) * 0.98, use * Math.Max(1, longer) * 1.02);
        double release = s.PerfectWindow!.Value.From + 0.01;
        for (double t = 1.01; t < release; t += 0.01) s.Tick(t);
        s.Handle(Release, release);
        s.Tick(release + 0.001);
        double end = use * Data(Gather, level, 0, "channel_end_duration_as_%_of_use_time") / 100.0;
        Assert.InRange((double)Field(s, "_attackFreeAt")! - release, end * 0.97, end * 1.03);
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(1)]
    [InlineData(20)]
    public void Gathering_Storm_releases_no_more_shockwaves_than_its_limit(int level)
    {
        if (!Ready) return;
        int limit = Data(Gather, level, 0, "gathering_storm_perfect_aoe_limit");
        // The last enemy stands beside the way, in reach of the shockwave of each that the dash passes.
        double Beside(int passed) => Mean(seed => Late(Plain(Fight([Gather], level, seed, 0, [.. Enumerable.Repeat(Still(230, 204), passed), Still(230, 222)])), passed + 1)
            .Where(l => l.Monster == passed).Sum(l => (double)l.Life), 6);
        double some = Beside(limit / 2);
        Assert.True(some > 0);
        Assert.InRange(Beside(limit + 20) / some, 1.9, 2.1);
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(1)]
    [InlineData(20)]
    public void Gathering_Storm_bursts_a_bell_with_its_own_share_and_shocks_the_ground_for_a_time(int level)
    {
        if (!Ready) return;
        double shocked = double.NaN;
        double Burst(int seed, string? type)
        {
            var target = Still(218, 224) with { Rolled = type is null ? null : new(MonsterRarity.Normal, [], [], new Dictionary<string, int> { [$"base_{type}_damage_resistance_%"] = 75 }) };
            var s = Fight([Gather, Bell], level, seed, 0, target);
            GiveCombo(s, SkillAt(1), 4, 1);
            Use(s, 1, 3, x: 3, skill: SkillAt(1));
            double lasts = double.NaN;
            double life = Assert.Single(Late(s, 1, at: 3, each: t => { if (double.IsNaN(lasts) && s.GroundEffectsNow.FirstOrDefault(g => g.Type == "ShockedGround") is { } ground) lasts = ground.Ends - t; })).Life;
            if (seed == 1) shocked = lasts;
            return life;
        }
        double burst = Mean(k => Burst(k, null));
        double dash = Mean(k => SkillsEastPerfectTimingPoe2Tests.Hold(Fight([Gather, Bell], level, k, 0, Still(203, 200)), SkillsEastPerfectTimingPoe2Tests.When.Early, 1, target: null, x: 60).Lost.Sum(l => (double)l.Life));
        double expected = Share(Gather, level, 3) / Share(Gather, level, 0);
        Assert.InRange(burst / dash, expected * 0.92, expected * 1.08);
        Assert.Equal(Data(Gather, level, 3, "base_skill_effect_duration") / 1000.0, shocked, 1);
        double lightning = Math.Min(100, Data(Gather, level, 3, "active_skill_base_physical_damage_%_to_convert_to_lightning")) / 100.0;
        Assert.InRange(1 - Mean(k => Burst(k, "lightning")) / burst, lightning * 0.75 - 0.03, lightning * 0.75 + 0.03);
    }
}
