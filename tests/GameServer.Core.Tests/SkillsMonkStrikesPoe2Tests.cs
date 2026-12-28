using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;
using static GameServer.Core.Tests.SkillsMonkWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Shattering Palm, Hand of Chayula, Whirling Assault and Flicker Strike (InstanceSessionPoe2.MonkStrikes.cs) at their
/// first and last gem level.</summary>
public class SkillsMonkStrikesPoe2Tests
{
    const string Shatter = "ShatteringPalmPlayer", Hand = "HandOfChayulaPlayer", Whirl = "WhirlingAssaultPlayer", Flicker = "FlickerStrikePlayer", Mark = "FreezingMarkPlayer",
        Curse = "EnfeeblePlayer", ShardBuff = "shattering_palm_debuff";

    // ---- Shattering Palm ----

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Shattering_Palm_strikes_one_and_coats_those_around_it_in_shards(int level)
    {
        if (!Ready) return;
        int near = (int)InstanceSessionPoe2.AreaCells(Data(Shatter, level, 0, "active_skill_base_area_of_effect_radius")) - 3;
        var s = Monk([Shatter], level, 1, 0, Still(203, 200), Still(203, 200 + near), Still(203, 200 + near + 14));
        var lost = Use(s, 1, 1.9, target: 0, monsters: 3);
        Assert.Equal([0], lost.Select(l => l.Monster).Distinct());
        int threshold = Data(Shatter, level, 0, "shattering_palm_debuff_damage_threshold");
        Assert.Equal([threshold, threshold, null], new[] { s.ShardsOn(0), s.ShardsOn(1), s.ShardsOn(2) });
        Assert.Contains(ShardBuff, s.BuffsOn(s.MonsterId(1)));
        Assert.DoesNotContain(ShardBuff, s.BuffsOn(s.MonsterId(2)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Enough_damage_shatters_the_shards_in_an_explosion(int level)
    {
        if (!Ready) return;
        int radius = (int)InstanceSessionPoe2.AreaCells(16);
        var s = Monk([Shatter], level, 1, 0, Still(203, 200), Still(203, 230), Still(203, 230 + radius - 1), Still(203, 230 + radius + 14));
        Use(s, 1, 1.9, target: 0);
        int threshold = Data(Shatter, level, 0, "shattering_palm_debuff_damage_threshold");
        Call(s, "DamageMonster", 1, threshold - 1, 2.0);
        Assert.Equal(1, s.ShardsOn(1));
        // The debuff's percentage: the client's instance again (0x1eb), its list the damage taken and the threshold.
        string list = $"{2:X8}{threshold - 1:X8}{threshold:X8}";
        Assert.Single(s.Tick(2.05), m => Convert.ToHexString(m) is var hex && hex.StartsWith("01EB") && hex.EndsWith(list));
        int[] before = [.. Enumerable.Range(0, 4).Select(i => (int)s.MonsterLife(i))];
        Call(s, "DamageMonster", 1, 1, 2.1);
        s.Tick(2.12);
        Assert.Null(s.ShardsOn(1));
        Assert.DoesNotContain(ShardBuff, s.BuffsOn(s.MonsterId(1)));
        Assert.True(s.MonsterLife(1) < before[1] - 1);
        Assert.True(s.MonsterLife(2) < before[2]);
        Assert.Equal(before[3], (int)s.MonsterLife(3));
        Assert.Equal(before[0], (int)s.MonsterLife(0));
    }

    [Fact]
    public void Shattering_Palm_deals_its_share() { if (Ready) DealsItsShare(Shatter, 0, (level, k) => Use(Monk([Shatter], level, k, 0, Still(203, 200)), 1, 1.9, target: 0, monsters: 1).First().Life); }

    // ---- Hand of Chayula ----

    static InstanceSessionPoe2 HandWith(string inner, int level, int seed, params Poe2Monster[] monsters)
    {
        var gems = new List<SavedGem> { new(Gem(Hand).Hash, level, 0), new(Gem(inner).Hash, level, 0, 1) };
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Monk, gems, monsters, new Random(seed));
        s.PlayerClips = PresetWorldPoe2.Clips;
        s.Arrange("wear", 0.01, PresetWorldPoe2.Items.Values.Where(t => t.Wieldable == 16 && t.DropLevel > 0 && !t.Id.Contains("Dev") && !t.Id.Contains("Unique")
            && !t.Id.Contains("Test") && t.Weapon is not null && Item.CanSerialize(t.Components)).OrderByDescending(t => t.DropLevel).ThenBy(t => t.Row).First().Id);
        s.Arrange("mana", 0.01, "on");
        s.Tick(0.05);
        return s;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Hand_of_Chayula_marks_whom_it_strikes_with_more_effect(int level)
    {
        if (!Ready) return;
        var s = HandWith(Mark, level, 1, Still(203, 200), Still(203, 210));
        Use(s, 1, 1.9, target: 0);
        Assert.Contains(Mark, s.MonsterDebuffs(0, 1.9));
        Assert.DoesNotContain(Mark, s.MonsterDebuffs(1, 1.9));
        int more = Gem(Hand).At(level)!.Combat!.Meta["mark_effect_+%"];
        Assert.True(more > 0);
        double expected = Math.Round(Data(Mark, level, 0, "freezing_mark_hit_damage_freeze_multiplier_+%_final") * (1 + more / 100.0));
        Assert.Equal(1 + expected / 100, s.FreezeBuildupForTest(0, 1.9), 6);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Hand_of_Chayula_curses_whom_it_strikes_for_longer(int level)
    {
        if (!Ready) return;
        // A curse's level limits whom it takes: these are of level 1.
        var s = HandWith(Curse, level, 1, Still(203, 200) with { Level = 1 }, Still(203, 210) with { Level = 1 });
        Use(s, 1, 1.9, target: 0);
        Assert.Contains(Curse, s.MonsterDebuffs(0, 1.9));
        Assert.DoesNotContain(Curse, s.MonsterDebuffs(1, 1.9));
        double seconds = Data(Curse, level, 0, "base_skill_effect_duration") / 1000.0 * (1 + Gem(Hand).At(level)!.Combat!.Meta["base_curse_duration_+%"] / 100.0);
        Assert.Contains(Curse, s.MonsterDebuffs(0, 1.0 + seconds));
        Assert.DoesNotContain(Curse, s.MonsterDebuffs(0, 1.9 + seconds));
    }

    [Fact]
    public void Hand_of_Chayula_deals_its_share() { if (Ready) DealsItsShare(Hand, 0, (level, k) => Use(Monk([Hand], level, k, 0, Still(203, 200)), 1, 1.9, target: 0, monsters: 1).First().Life); }

    // ---- Whirling Assault ----

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Whirling_Assault_strikes_again_and_again_on_its_way(int level)
    {
        if (!Ready) return;
        var s = Monk([Whirl], level, 1, 0, Still(206, 200), Still(262, 200), Still(200, 240));
        var lost = Use(s, 1, 3.5, x: 60, monsters: 3);
        Assert.True(lost.Count(l => l.Monster == 0) > 1);
        Assert.True(lost.Count(l => l.Monster == 1) > 1);
        Assert.DoesNotContain(lost, l => l.Monster == 2);
        Assert.True(lost.First(l => l.Monster == 0).At < lost.First(l => l.Monster == 1).At);
        // It moved the player along, and no pattern struck whom the one before had.
        double cells = WhirlGlide(s) ?? InstanceSessionPoe2.WhirlCells;
        Assert.InRange(PlayerAt(s, 3.5).X, 200 + (int)cells - 2, 200 + (int)cells + 2);
        foreach (int i in new[] { 0, 1 })
        {
            var at = lost.Where(l => l.Monster == i).Select(l => l.At).ToList();
            Assert.True(at.Zip(at.Skip(1), (a, b) => b - a).All(gap => gap > 0.03));
        }
    }

    // As far as the clip's glide takes him; null when the data has none.
    static double? WhirlGlide(InstanceSessionPoe2 s)
    {
        var main = WornStats.Call(s, "get_MainHand");
        int? stance = (byte?)main?.GetType().GetProperty("Stance")!.GetValue(main);
        string of = ((Poe2Classes.Row)WornStats.Call(s, "get_ClassRow")!).ObjectType;
        return PresetWorldPoe2.Clips.Glides(of, Whirl, stance, null, s.LastPlayerAction!.Value.Seconds) is [var glide, ..] ? Poe2MoveEnd.Glide(glide, null, 0) : null;
    }

    // His pace is the glide's: slow at first and at the end (the real client's way on 2026-12-27).
    [Fact]
    public void Whirling_Assault_goes_the_way_of_its_clip()
    {
        if (!Ready) return;
        var s = Monk([Whirl], 1, 1, 0, Still(200, 350));
        double start = 1, end = 0;
        var way = new List<(double At, int X)>();
        Use(s, 1, 3.5, x: 60, monsters: 1, each: t => way.Add((t, PlayerAt(s, t).X - 200)));
        end = start + s.LastPlayerAction!.Value.Seconds;
        if (WhirlGlide(s) is not double cells) return;
        double Gone(double share) => way.Last(w => w.At <= start + share * (end - start) + 0.001).X / cells;
        Assert.InRange(Gone(0.5), 0.4, 0.65);
        if (!PresetWorldPoe2.Clips.HasCourses) return;
        Assert.InRange(Gone(0.1), 0, 0.07);
        Assert.InRange(Gone(0.9), 0.96, 1.03);
    }

    [Fact]
    public void Whirling_Assault_deals_its_share() { if (Ready) DealsItsShare(Whirl, 0, (level, k) => Use(Monk([Whirl], level, k, 0, Still(206, 200)), 1, 3.5, target: 0, monsters: 1).First().Life); }

    // ---- Flicker Strike ----

    [Theory]
    [InlineData(1, 0)]
    [InlineData(20, 1)]
    [InlineData(20, 3)]
    public void Flicker_Strike_strikes_twice_more_for_each_Power_Charge(int level, int charges)
    {
        if (!Ready) return;
        var s = Monk([Flicker], level, 1, 0, Still(240, 200), Still(240, 215), Still(225, 205), Still(200, 350));
        if (charges > 0) Charge(s, charges, 0.9);
        var lost = Use(s, 1, 8, target: 0, monsters: 4, each: t => { if (t > 1.1 && t < 1.12) Charge(s, 1, t); });
        Assert.Equal(1 + charges * Data(Flicker, level, 0, "flicker_strike_additional_flickers_from_power_charges"), lost.Count);
        Assert.Equal(0, lost[0].Monster);
        Assert.DoesNotContain(lost, l => l.Monster == 3);                                   // out of its reach
        Assert.Equal(0, s.Charges(ChargeTypePoe2.Power, 1.9));                             // none gained while it lasts
        if (charges == 0) return;
        Assert.Equal(3, lost.Take(3).Select(l => l.Monster).Distinct().Count());            // the least often struck first
        double repeat = lost[2].At - lost[1].At;
        var alone = Monk([Flicker], level, 1, 0, Still(240, 200));
        Use(alone, 1, 1.05, target: 0);
        double whole = (double)Field(alone, "_attackFreeAt")! - 1;
        Assert.InRange(repeat, whole / 2.85 - 0.02, whole / 2.85 + 0.02);
    }

    // Its first strike's own clip has the blow at 906 of 1500 ms; the client's came 790 ms after the start of 1307 (lab 2026-12-27).
    [Fact]
    public void Flicker_Strikes_first_blow_comes_when_its_own_clip_has_it()
    {
        if (!Ready) return;
        var s = Monk([Flicker], 1, 1, 0, Still(240, 200));
        double at = Use(s, 1, 3, target: 0, monsters: 1).First().At - 1, whole = (double)Field(s, "_attackFreeAt")! - 1;
        Assert.InRange(at / whole, 0.59, 0.64);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Flicker_Strike_finds_an_enemy_by_itself(int level)
    {
        if (!Ready) return;
        var s = Monk([Flicker], level, 1, 0, Still(255, 200), Still(200, 290));
        Assert.Equal([0], Use(s, 1, 4, x: 5, y: 5, monsters: 2).Select(l => l.Monster));
        Assert.InRange(PlayerAt(s, 4).X, 240, 255);
    }

    // The client stands idle once nobody is left for its next flicker (the lab's part blow16d): the next use starts there, and not
    // when the flickers of all its charges would have ended.
    [Fact]
    public void Flicker_Strike_ends_when_nobody_is_left_to_go_to()
    {
        if (!Ready) return;
        var s = Monk([Flicker], 20, 1, 0, Still(240, 200, life: 1), Still(240, 260));
        s.QueuePlayerActions = true;
        Charge(s, 3, 0.9);
        Use(s, 1, 1.05, target: 0);
        var (_, start, _) = s.LastPlayerAction!.Value;
        double all = (double)Field(s, "_attackFreeAt")! - start, one = all / (1 + 6 / 2.85);
        for (double t = 1.05; t < start + one + 0.05; t += 0.01) s.Tick(t);
        Assert.Equal(0, (int)s.MonsterLife(0));
        double at = start + one + 0.1;
        Assert.InRange((double)Field(s, "_attackFreeAt")!, start + one - 0.02, at);
        Use(s, at, at + 0.05, target: 1);
        Assert.InRange(s.LastPlayerAction!.Value.Start, at - 0.001, at + 0.02);
    }

    [Fact]
    public void Flicker_Strike_deals_its_share() { if (Ready) DealsItsShare(Flicker, 0, (level, k) => Use(Monk([Flicker], level, k, 0, Still(203, 200)), 1, 3, target: 0, monsters: 1).First().Life); }

    // ---- quality ----

    [Theory]
    [InlineData(Shatter, "active_skill_critical_strike_chance_+%_final", 20)]
    [InlineData(Flicker, "active_skill_critical_strike_chance_+%_final", 20)]
    [InlineData(Whirl, "active_skill_hit_damage_stun_multiplier_+%_final", 30)]
    public void Quality_adds_to_the_gems_own_stat(string effect, string stat, int value)
    {
        if (!Ready) return;
        Assert.Equal(value, Gem(effect).WithQuality(20).Effect.Stat(Gem(effect).At(20)!.Combat, 0, stat));
    }
}
