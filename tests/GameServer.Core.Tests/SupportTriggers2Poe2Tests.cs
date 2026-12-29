using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit;

namespace GameServer.Core.Tests;

// The supports of curses, marks, warcries, projectiles, critical hits and Ice Crystals that trigger something.
public class SupportTriggers2Poe2Tests(Xunit.Abstractions.ITestOutputHelper output) : SkillSurveyKitPoe2
{
    static void Always(InstanceSessionPoe2 s) => s.CombatRandom = new Middle(0);

    [Theory]
    [InlineData(1, 246)]
    [InlineData(20, 11896)]
    public void Decaying_Hex_inflicts_decay_on_each_cursed_enemy(int level, int perMinute)
    {
        if (!HitSupports) return;
        double[] Decay(string? support)
        {
            // The first level's curse takes no monster of a high level.
            Poe2Monster Of(int x, int y) => Still(x, y, Many) with { Level = (byte)(level == 1 ? LowLevel : HighLevel) };
            var s = Equipped($"Enfeeble:{level}", support, [], Of(205, 200), Of(208, 204), Of(300, 200));
            UseFirst(s, 0.5, 3);
            double[] before = [s.MonsterDecay(0), s.MonsterDecay(1), s.MonsterDecay(2)];
            To(s, 3, 5);
            double[] rate = [.. before.Select((b, i) => (s.MonsterDecay(i) - b) / 2)];
            To(s, 5, 12);
            double done = s.MonsterDecay(0);
            To(s, 12, 14);
            return [.. rate, s.MonsterDecay(0) - done, Many - s.MonsterLife(0)];
        }
        Assert.Equal([0, 0, 0, 0, 0], Decay(null));
        var with = Decay("Decaying Hex");
        output.WriteLine(string.Join(" ", with));
        Assert.Equal(perMinute / 60.0, with[0], perMinute / 60.0 * 0.03);
        Assert.Equal(with[0], with[1], 0.001);
        Assert.Equal((0, 0, 0), (with[2], with[3], with[4]));     // not on one that is not cursed, not after its 8 s, no damage of its own
        if (level == 1) SupportProof.Of("Decaying Hex", "curse_triggers_decaying_hex");
    }

    [Fact]
    public void Hex_Bloom_spreads_the_curse_of_a_slain_enemy()
    {
        if (!HitSupports) return;
        double[] Fight(string? support)
        {
            // The curse's circle, round 280, takes in the second monster alone; the third is within 3 metres of that one, the fourth beyond.
            var s = Equipped("Enfeeble", support, [], Still(205, 200, Many), Still(300, 200, Many), Still(322, 200, Many), Still(345, 200, Many));
            s.Tick(0.6);
            s.Handle(PresetWorldPoe2.UseAt(First, 80, 0), 0.7);
            s.Handle(Release, 0.72);
            To(s, 0.73, 2.5);
            double[] before = [s.MonsterDamageMore(1, 2.5), s.MonsterDamageMore(0, 2.5)];
            _ = s.DamageMonsterQuietly(1, s.MonsterLife(1), 2.5).Count();
            To(s, 2.51, 2.7);
            return [.. before, s.MonsterDamageMore(2, 2.7), s.MonsterDamageMore(3, 2.7)];
        }
        var plain = Fight(null);
        var with = Fight("Hex Bloom");
        output.WriteLine($"{string.Join(" ", plain)} / {string.Join(" ", with)}");
        Assert.True(plain[0] < 1);
        Assert.Equal(1, plain[2]);
        Assert.Equal(1, with[1], 6);
        Assert.Equal(with[0], with[2], 6);
        Assert.Equal(1, with[3], 6);
        SupportProof.Of("Hex Bloom", "transfer_hexes_to_X_nearby_enemies_on_kill");
    }

    // Veilpiercer, "Curses you inflict spread to enemies within 3 metres when Cursed enemy dies": without the support.
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void Veilpiercer_spreads_the_curse_of_a_slain_enemy(int value)
    {
        if (!HitSupports) return;
        var s = Equipped("Enfeeble", null, [], Still(205, 200, Many), Still(300, 200, Many), Still(322, 200, Many), Still(345, 200, Many));
        s.BonusPlayerStats["transfer_hexes_to_X_nearby_enemies_on_kill"] = value;
        s.Tick(0.6);
        s.Handle(PresetWorldPoe2.UseAt(First, 80, 0), 0.7);
        s.Handle(Release, 0.72);
        To(s, 0.73, 2.5);
        double cursed = s.MonsterDamageMore(1, 2.5);
        Assert.True(cursed < 1);
        _ = s.DamageMonsterQuietly(1, s.MonsterLife(1), 2.5).Count();
        To(s, 2.51, 2.7);
        Assert.Equal((value > 0 ? cursed : 1, 1.0), (s.MonsterDamageMore(2, 2.7), s.MonsterDamageMore(3, 2.7)));
    }

    // Kulemak's coins: a quarter of the maximum life as chaos, of a slain enemy that is cursed.
    [Theory]
    [InlineData(100, true, 0.25)]
    [InlineData(100, false, 0)]
    [InlineData(0, true, 0)]
    public void Slain_cursed_enemies_explode_for_a_quarter_of_their_life(int chance, bool curse, double share)
    {
        if (!HitSupports) return;
        var s = Equipped("Enfeeble", null, [], Still(205, 200, Many), Still(300, 200, Many), Still(308, 200, Many), Still(340, 200, Many));
        s.BonusPlayerStats["explode_cursed_enemies_for_25%_life_as_chaos_on_kill_chance_%"] = chance;
        s.Tick(0.6);
        if (curse) s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(1), 300, 200), 0.7);
        if (curse) s.Handle(Release, 0.72);
        To(s, 0.73, 2.5);
        Assert.Equal(curse, s.MonsterDamageMore(1, 2.5) < 1);
        _ = s.DamageMonsterQuietly(1, s.MonsterLife(1), 2.5).Count();
        To(s, 2.51, 2.7);
        Assert.Equal((share, 0.0), (1 - s.MonsterLife(2) / (double)Many, 1 - s.MonsterLife(3) / (double)Many));
    }

    [Fact]
    public void Burning_Inscription_ignites_the_ground_where_a_curse_lands()
    {
        if (!HitSupports) return;
        (GroundEffectInfoPoe2? Ground, double Burning) Fight(string? support, int times)
        {
            // Little life, so that fire of this size ignites it.
            var s = Equipped("Enfeeble", support, [], Still(205, 200, 200));
            s.GroundEffectsEnabled = true;
            s.Tick(0.49);
            Put(s, "_maximumMana", (int)Hidden(s, "_maximumMana")! * times);
            UseFirst(s, 0.5, 1.0);
            double until = 1;
            while (until < 4 && !s.GroundEffectsNow.Any(g => g.Type == "IgnitedGround")) To(s, until, until += 0.1);
            var ground = s.GroundEffectsNow.FirstOrDefault(g => g.Type == "IgnitedGround");
            double burning = 0;
            for (double end = until + 3; until < end; until += Frame) { s.Tick(until); burning = Math.Max(burning, s.MonsterSpellDot(0)); }
            return (ground, burning);
        }
        Assert.Null(Fight(null, 1).Ground);
        var few = Fight("Burning Inscription", 1);
        var many = Fight("Burning Inscription", 3);
        output.WriteLine($"{few} {many}");
        Assert.NotNull(few.Ground);
        Assert.Equal(InstanceSessionPoe2.AreaCells(20), few.Ground!.RadiusCells, 3);
        Assert.True(few.Burning > 0 && Math.Abs(many.Burning / few.Burning - 3) < 0.1, $"{few.Burning} {many.Burning}");
        SupportProof.Of("Burning Inscription", "triggers_burning_runes_on_placing_ground_rune");
    }

    [Theory]
    [InlineData(1, 14)]
    [InlineData(20, 23)]
    public void Charged_Mark_shocks_the_ground_when_the_mark_activates(int level, int radius)
    {
        if (!HitSupports) return;
        (GroundEffectInfoPoe2? Before, GroundEffectInfoPoe2? After) Fight(string? support)
        {
            var s = Equipped($"Voltaic Mark:{level}", support, [], Still(205, 200, Many));
            s.GroundEffectsEnabled = true;
            UseFirst(s, 0.5, 2.5);
            Assert.Contains("VoltaicMarkPlayer", s.MonsterDebuffs(0, 2.5));
            var before = s.GroundEffectsNow.FirstOrDefault(g => g.Type == "ShockedGround");
            s.ElectrocuteForTest(0, 2.5);
            return (before, s.GroundEffectsNow.FirstOrDefault(g => g.Type == "ShockedGround"));
        }
        Assert.Equal((null, null), Fight(null));
        var (none, ground) = Fight("Charged Mark");
        Assert.Null(none);
        Assert.NotNull(ground);
        Assert.Equal(InstanceSessionPoe2.AreaCells(radius), ground!.RadiusCells, 3);
        Assert.Equal((205, 200), ((int)ground.Centre.X, (int)ground.Centre.Y));
        Assert.InRange(ground.Ends, 8.4, 8.6);
        if (level == 1) SupportProof.Of("Charged Mark", "support_trigger_shocked_ground_on_mark_activate");
    }

    [Theory]
    [InlineData(1, 3, 5)]
    [InlineData(20, 215, 322)]
    public void Battershout_blasts_each_enemy_whose_armour_is_broken(int level, int least, int most)
    {
        if (!HitSupports) return;
        (int[] Lost, bool Broken) Fight(string? support, bool broken, int armour)
        {
            var s = Equipped($"Seismic Cry:{level}", support, [], Still(205, 200, Many), Still(218, 200, Many), Still(260, 200, Many));
            if (broken) BreakFully(s, 0, 0.45);
            ((Dictionary<int, int>)Hidden(s, "_armourBroken")!)[0] = armour;
            s.Handle(PresetWorldPoe2.UseAt(First, 0, 0), 0.5);
            To(s, 0.51, 2);
            return (Losses(s, 3), s.MonsterArmourFullyBroken(0, 2));
        }
        var plain = Fight(null, true, 10_000);
        var small = Fight("Battershout", true, 0);
        var large = Fight("Battershout", true, 10_000);
        output.WriteLine($"{string.Join(",", plain.Lost)} {string.Join(",", small.Lost)} {string.Join(",", large.Lost)}");
        Assert.True(plain.Broken);
        Assert.False(large.Broken);
        Assert.InRange(small.Lost[1] - plain.Lost[1], least, most);
        Assert.Equal(4_000, large.Lost[1] - small.Lost[1], 2.0);      // 40 % of the armour broken
        Assert.Equal(plain.Lost[2], large.Lost[2]);
        Assert.Equal(plain.Lost[1], Fight("Battershout", false, 10_000).Lost[1]);
        if (level == 1) SupportProof.Of("Battershout", "consume_armour_break_to_trigger_battershout_explosion", "cannot_break_armour");
    }

    // Neither text names attacks or spells: a cry that hits breaks armour by them too, and none with Battershout.
    [Theory]
    [InlineData("armour_break_physical_damage_%_dealt_as_armour_break")]
    [InlineData("armour_break_damage_%_dealt_as_armour_break")]
    public void A_warcrys_own_hit_breaks_armour_by_the_players_stat(string stat)
    {
        if (!HitSupports) return;
        (int Lost, int Broken) Fight(string? support, int share)
        {
            var target = Still(205, 200, Many);
            var s = Equipped("Seismic Cry:20", support, [], target with { Object = target.Object with { Rarity = MonsterRarity.Rare }, LevelStats = new(60, Many, 0, 0, 0, 0, 1000) });
            if (share > 0) s.BonusPlayerStats[stat] = share;
            s.Handle(PresetWorldPoe2.UseAt(First, 0, 0), 0.5);
            To(s, 0.51, 2);
            return (Losses(s, 1)[0], 1000 - (int)s.MonsterArmour(0, 2));
        }
        Assert.Equal(0, Fight(null, 0).Broken);
        var hit = Fight(null, 40);
        Assert.InRange(hit.Broken, (int)(hit.Lost * 0.4) - 1, (int)(hit.Lost * 0.4) + 1);
        Assert.Equal(0, Fight("Battershout", 40).Broken);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Caltrops_lie_where_a_projectile_ends(int level)
    {
        if (!HitSupports) return;
        (int[] Lost, int Lying) Fight(string? support, int x)
        {
            var s = Equipped($"Lightning Spear:{level}", support, [], Still(x, 200, Many));
            s.Arrange("tp", 0.49, "200", "200");
            s.Handle(PresetWorldPoe2.UseAt(First, 30, 0), 0.5);
            s.Handle(Release, 0.52);
            To(s, 0.53, 3);
            return (Losses(s, 1), s.Caltrops.Count);
        }
        var plain = Fight(null, 230);
        var with = Fight("Caltrops", 230);
        output.WriteLine($"{plain.Lost[0]} {with.Lost[0]} {with.Lying}");
        double caltrop = plain.Lost[0] * Share(Effect("TriggeredCaltropsPlayer"), level) / Share(GemNamed("Lightning Spear"), level);
        Assert.InRange((with.Lost[0] - plain.Lost[0]) / caltrop, 0.9, 1.1);
        Assert.Equal((0, 0), (plain.Lying, with.Lying));              // it goes as it strikes
        var missed = Fight("Caltrops", 700);
        Assert.True(missed.Lying >= 1);
        Assert.Equal(0, Fight(null, 700).Lying);
        if (level == 1) SupportProof.Of("Caltrops", "trigger_caltrops_at_end_of_projectile_flight");
    }

    [Theory]
    [InlineData("Mace Strike")]
    [InlineData("Ice Nova")]
    public void Mana_Flare_burns_a_quarter_of_the_mana_on_a_critical_hit(string skill)
    {
        if (!HitSupports) return;
        (int[] Lost, int Mana) Fight(string? support, bool critical)
        {
            var s = Equipped(skill, support, [], Still(205, 200, Many), Still(222, 200, Many));
            s.BonusPlayerStats["base_maximum_mana"] = 5000;
            s.Tick(0.45);
            s.SetPools(mana: 4000);
            if (critical) Always(s);
            UseFirst(s, 0.5, 1.4);
            return (Losses(s, 2), s.PlayerMana);
        }
        var plain = Fight(null, true);
        var with = Fight("Mana Flare", true);
        output.WriteLine($"{string.Join(",", plain.Lost)} {plain.Mana} {string.Join(",", with.Lost)} {with.Mana}");
        int spent = plain.Mana - with.Mana;
        Assert.InRange(spent, 900, 1100);
        // The flare is a critical hit of its own under the same roll: at least its fire, at most with the critical bonus on top.
        Assert.InRange((with.Lost[1] - plain.Lost[1]) / (double)spent, 0.95, 3.5);
        Assert.Equal(Fight(null, false).Lost, Fight("Mana Flare", false).Lost);
        SupportProof.Of("Mana Flare", "support_trigger_mana_flare_on_crit");
    }

    // ---- Ice Crystals ----

    // Frozen Locus' crystal and what its breaking by a hit of this size does.
    static (InstanceSessionPoe2 Session, object Crystal, (int X, int Y) Cell, double Life) Crystal(string? support, int level, Action<InstanceSessionPoe2>? before = null, int supportLevel = 1)
    {
        var s = Armed("Frozen Locus", support, Many, gemLevel: level, supportLevel: supportLevel);
        s.GroundEffectsEnabled = true;
        s.TriggerRandom = new Middle(0);
        before?.Invoke(s);
        Strike(s, 1, 3);
        var standing = Assert.Single(s.StandingObjects);
        return (s, ((System.Collections.IList)Hidden(s, "_standing")!)[0]!, standing.Cell, standing.Left);
    }

    static void LeftOf(object crystal, double life)
    {
        var type = crystal.GetType();
        if (type.GetProperty("Left") is { } p) p.SetValue(crystal, life); else type.GetField("Left")!.SetValue(crystal, life);
    }

    [Fact]
    public void Crystalline_Shards_impale_with_the_cold_of_the_explosion()
    {
        if (!HitSupports) return;
        (int Lost, IReadOnlyList<double> Impales) Fight(string? support)
        {
            var (s, crystal, _, _) = Crystal(support, 20);
            int life = s.MonsterLife(0);
            Break(s, crystal, 10_000_000, 3);
            To(s, 3.01, 3.3);
            return (life - s.MonsterLife(0), s.MonsterImpales(0, 3.3));
        }
        var plain = Fight(null);
        var with = Fight("Crystalline Shards");
        output.WriteLine($"{plain.Lost} {string.Join(",", plain.Impales)} {with.Lost} {string.Join(",", with.Impales)}");
        Assert.True(plain.Lost > 0);
        Assert.Empty(plain.Impales);
        Assert.InRange(Assert.Single(with.Impales) / (plain.Lost * InstanceSessionPoe2.ImpalePercent / 100.0), 0.9, 1.1);
        Assert.InRange(with.Lost / (double)plain.Lost, 0.99, 1.01);    // it takes no Impale itself
        SupportProof.Of("Crystalline Shards", "ice_crystal_explosion_cold_damage_can_impale", "ice_crystal_explosion_impales_X_times_on_hit", "cannot_extract_impale");
    }

    [Theory]
    [InlineData(1, 10)]
    [InlineData(40, 7807)]
    public void Splintering_Ice_sends_a_fragment_for_each_part_of_the_life_lost(int level, int each)
    {
        if (!HitSupports) return;
        var gem = GemNamed("Splintering Ice");
        int part = gem.SupportData!.At(level)!.Stats["support_frozen_fragments_create_ice_fragment_every_X_life_lost"];
        Assert.Equal(each, part);
        int Pieces(string? support, int lost)
        {
            var (s, crystal, _, life) = Crystal(support, 20, supportLevel: level);
            // Enough life for seven parts of the last level.
            LeftOf(crystal, life + 1_000_000);
            Break(s, crystal, lost, 3);
            return ((System.Collections.ICollection)Hidden(s, "_pieces")!).Count;
        }
        Assert.Equal(0, Pieces(null, part * 3));
        int one = Pieces("Splintering Ice", part);
        Assert.True(one > 0);
        Assert.Equal(0, Pieces("Splintering Ice", part - 1));
        Assert.Equal(one * 3, Pieces("Splintering Ice", part * 3 + part / 2));
        Assert.Equal(one * 5, Pieces("Splintering Ice", part * 7));      // no more than its stored uses
        SupportProof.At("Splintering Ice", level, "support_frozen_fragments_create_ice_fragment_every_X_life_lost");
    }

    // The same two on Frost Wall's crystals, whose explosion is a spell's.
    static (InstanceSessionPoe2 Session, (int X, int Y) Cell) Wall(string? support, int supportLevel = 1)
    {
        var s = Armed("Frost Wall", support, Many, gemLevel: 20, supportLevel: supportLevel);
        s.TriggerRandom = new Middle(0);
        Strike(s, 1, 3);
        return (s, s.FrostWallCrystals.MinBy(o => Math.Abs(o.Cell.X - 205) + Math.Abs(o.Cell.Y - 200)).Cell);
    }

    [Fact]
    public void Crystalline_Shards_impale_with_the_cold_of_a_walls_explosion()
    {
        if (!HitSupports) return;
        (int Lost, IReadOnlyList<double> Impales) Fight(string? support)
        {
            var (s, cell) = Wall(support);
            int life = s.MonsterLife(0);
            s.BreakFrostWallCrystal(cell.X, cell.Y, false, 3);
            To(s, 3.01, 3.3);
            return (life - s.MonsterLife(0), s.MonsterImpales(0, 3.3));
        }
        var plain = Fight(null);
        var with = Fight("Crystalline Shards");
        output.WriteLine($"{plain.Lost} {string.Join(",", plain.Impales)} {with.Lost} {string.Join(",", with.Impales)}");
        Assert.True(plain.Lost > 0);
        Assert.Empty(plain.Impales);
        Assert.InRange(Assert.Single(with.Impales) / (plain.Lost * InstanceSessionPoe2.ImpalePercent / 100.0), 0.99, 1.01);
        Assert.Equal(plain.Lost, with.Lost);
    }

    [Theory]
    [InlineData(1, 10)]
    [InlineData(40, 7807)]
    public void Splintering_Ice_sends_a_fragment_for_each_part_of_the_life_a_wall_lost(int level, int each)
    {
        if (!HitSupports) return;
        int Pieces(string? support, params double[] hits)
        {
            var (s, cell) = Wall(support, level);
            s.LeaveFrostWallLife(cell.X, cell.Y, 1_000_000);
            foreach (double hit in hits) s.BreakFrostWallCrystal(cell.X, cell.Y, false, 3, hit);
            int waiting = s.FragmentsWaiting.Count(p => p.Effect == "TriggeredSupportSplinteringIceIceFragmentSpellPlayer");
            Assert.Equal(waiting, System.Text.Json.JsonSerializer.SerializeToElement(s.Arrange("effects", 3).Result.Data).EnumerateArray().Count(e => e.GetProperty("kind").GetString() == "fragment"));
            return waiting;
        }
        Assert.Equal(0, Pieces(null, each * 3));
        Assert.Equal(0, Pieces("Splintering Ice", each - 1));
        Assert.Equal(1, Pieces("Splintering Ice", each));
        Assert.Equal(1, Pieces("Splintering Ice", each - 1, 1));        // hit after hit adds up
        Assert.Equal(3, Pieces("Splintering Ice", each * 3 + each / 2));
        Assert.Equal(5, Pieces("Splintering Ice", each * 7));           // no more than its stored uses
        Assert.Equal(0, Pieces("Splintering Ice", double.MaxValue));    // shattered whatever its life
    }

    [Theory]
    [InlineData(1, 583)]
    [InlineData(20, 28174)]
    public void Creeping_Chill_takes_a_power_charge_for_growing_chilled_ground(int level, int perMinute)
    {
        if (!HitSupports) return;
        (GroundEffectInfoPoe2? Early, GroundEffectInfoPoe2? Late, int Charges) Fight(string? support, int charges)
        {
            var (s, _, _, _) = Crystal(support, level, w => { if (charges > 0) w.GainCharges(ChargeTypePoe2.Power, charges, 0.45); });
            var early = s.GroundEffectsNow.FirstOrDefault(g => g.Type == "ChilledGround");
            To(s, 3, 4);
            return (early, s.GroundEffectsNow.FirstOrDefault(g => g.Type == "ChilledGround"), s.Charges(ChargeTypePoe2.Power, 4));
        }
        var with = Fight("Creeping Chill", 2);
        output.WriteLine($"{with} {perMinute}");
        Assert.NotNull(with.Early);
        Assert.Equal(1, with.Charges);
        Assert.InRange(with.Early!.RadiusCells / InstanceSessionPoe2.AreaCells(12), 1, 4.01);
        Assert.True(with.Late!.RadiusCells > with.Early.RadiusCells);
        Assert.Null(Fight("Creeping Chill", 0).Early);
        var plain = Fight(null, 2);
        Assert.Equal((null, 2), (plain.Early, plain.Charges));
        Assert.Equal(perMinute, Effect("TriggeredCreepingChillPlayer").At(level)!.Combat!.Sets![0].Dot["cold"]);
        if (level == 1) SupportProof.Of("Creeping Chill", "support_creeping_chill_consume_X_power_charges_to_trigger_on_ice_crystals");
    }

    // Frost Wall: one charge for the use, chilled ground round every crystal, from when that crystal is up.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Creeping_Chill_chills_the_ground_round_each_crystal_of_a_wall(int level)
    {
        if (!HitSupports) return;
        ((int X, int Y)[] Crystals, GroundEffectInfoPoe2[] Grounds, int Charges, GroundEffectInfoPoe2[] After) Fight(string? support, int charges)
        {
            var s = Armed("Frost Wall", support, gemLevel: level);
            s.GroundEffectsEnabled = true;
            if (charges > 0) s.GainCharges(ChargeTypePoe2.Power, charges, 0.45);
            Strike(s, 0.5, 3);
            GroundEffectInfoPoe2[] Chilled() => [.. s.GroundEffectsNow.Where(g => g.Type == "ChilledGround")];
            var (crystals, grounds) = (s.FrostWallCrystals.Select(o => o.Cell).Order().ToArray(), Chilled());
            int left = s.Charges(ChargeTypePoe2.Power, 3);
            // They are among the scene's effects.
            var told = System.Text.Json.JsonSerializer.SerializeToElement(s.Arrange("effects", 3).Result.Data).EnumerateArray().Select(e => e.GetProperty("kind").GetString()).ToList();
            Assert.Equal((crystals.Length, grounds.Length), (told.Count(k => k == "ice_wall"), told.Count(k => k == "ground:ChilledGround")));
            To(s, 3, 9);
            return (crystals, grounds, left, Chilled());
        }
        var with = Fight("Creeping Chill", 2);
        Assert.True(with.Crystals.Length >= 5);
        Assert.Equal(1, with.Charges);
        Assert.Equal(with.Crystals.Select(c => ((double)c.X, (double)c.Y)), with.Grounds.Select(g => g.Centre).Order());
        Assert.All(with.Grounds, g => Assert.InRange(g.RadiusCells / InstanceSessionPoe2.AreaCells(12), 1, 4.01));
        Assert.Empty(with.After);       // its 6 seconds
        Assert.Empty(Fight("Creeping Chill", 0).Grounds);
        var plain = Fight(null, 2);
        Assert.Equal((0, 2), (plain.Grounds.Length, plain.Charges));
    }

    [Fact]
    public void Verglas_gains_cold_from_the_life_of_destroyed_crystals()
    {
        if (!HitSupports) return;
        // The explosion of the second crystal, after the first has gone.
        (int Alone, int After, int Late, double Life) Fight(string? support)
        {
            var (s, crystal, _, life) = Crystal(support, 20);
            int Lost(object c, double at)
            {
                int before = s.MonsterLife(0);
                Break(s, c, 10_000_000, at);
                To(s, at + 0.01, at + 0.3);
                return before - s.MonsterLife(0);
            }
            int alone = Lost(crystal, 3);
            object Again(double at) { Strike(s, at, at + 2); return ((System.Collections.IList)Hidden(s, "_standing")!)[0]!; }
            int after = Lost(Again(3.4), 5.5);
            To(s, 5.8, 13);
            return (alone, after, Lost(Again(13), 15.2), life);
        }
        var plain = Fight(null);
        var with = Fight("Verglas");
        output.WriteLine($"{plain} {with}");
        int gained = (int)(with.Life / 2000);
        Assert.True(gained > 0, $"{with.Life}");
        Assert.InRange(with.After / (double)plain.After, 1 + gained / 100.0 - 0.01, 1 + gained / 100.0 + 0.01);
        Assert.InRange(with.Late / (double)plain.Late, 0.99, 1.01);
        SupportProof.Of("Verglas", "support_crystalshatter_buff_damage_%_gained_as_extra_cold_per_2000_crystal_life", "support_crystalshatter_buff_duration");
    }
}
