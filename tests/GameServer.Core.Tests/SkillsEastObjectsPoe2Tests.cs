using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Skills of the Monk that put something down for the player's own hits: Frozen Locus and Tempest Bell.</summary>
public class SkillsEastObjectsPoe2Tests
{
    const string Locus = "FrozenLocusPlayer", Bell = "TempestBellPlayer", Strike = "KillingPalmPlayer";
    static readonly uint Second = InstanceGemsPoe2.GemSkillId(1);

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Frozen_Locus_leaves_a_crystal_that_explodes_when_its_life_is_gone(int level)
    {
        if (!Ready) return;
        var s = InFight(Locus, level, 1, Still(206, 200), Still(290, 200));
        Assert.Empty(Use(s, 1, 3, x: 10, monsters: 2));   // "call forth an Ice Crystal": the use itself strikes nobody
        var crystal = Assert.Single(s.StandingObjects);
        Assert.False(crystal.Bell);
        int life = Data(Locus, level, 0, "frost_wall_maximum_life");
        Assert.Equal(life, crystal.Left);
        Assert.InRange(crystal.Until, 11, 13);            // 10 seconds from when it is put down
        var crystals = ((System.Collections.IEnumerable)Field(s, "_standing")!).Cast<object>();
        int before = (int)s.MonsterLife(0);
        object[] hit = [crystals.Single(), life - 1, life - 1, 3.0];
        foreach (var _ in (IEnumerable<byte[]>)Call(s, "StrikeStanding", hit)!) { }
        Assert.Single(s.StandingObjects);                 // one point of life is left
        Assert.Equal(before, (int)s.MonsterLife(0));
        foreach (var _ in (IEnumerable<byte[]>)Call(s, "StrikeStanding", crystals.Single(), 1, 1, 3.1)!) { }
        Assert.Empty(s.StandingObjects);
        Assert.True((int)s.MonsterLife(0) < before);
        Assert.Equal(Many, (int)s.MonsterLife(1));        // far outside its radius
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_crystals_explosion_deals_its_sets_share_and_a_crystal_whose_time_is_up_deals_none(int level)
    {
        if (!Ready) return;
        double Explosion(int seed)
        {
            var s = InFight(Locus, level, seed, Still(206, 200));
            Use(s, 1, 3, x: 10);
            int before = (int)s.MonsterLife(0);
            var o = ((System.Collections.IEnumerable)Field(s, "_standing")!).Cast<object>().Single();
            foreach (var _ in (IEnumerable<byte[]>)Call(s, "StrikeStanding", o, 100_000, 100_000, 3.0)!) { }
            return before - (int)s.MonsterLife(0);
        }
        double Glacial(int seed) => Use(InFight("IceStrikePlayer", level, seed, Still(206, 200)), 1, 1.9, target: 0, monsters: 1).First().Life;
        double expected = Share(Locus, level, 1) / Share("IceStrikePlayer", level, 0);
        Assert.InRange(Mean(Explosion) / Mean(Glacial), expected * 0.93, expected * 1.07);

        var late = InFight(Locus, level, 1, Still(206, 200));
        Assert.Empty(Use(late, 1, 14, x: 10, monsters: 1));
        Assert.Empty(late.StandingObjects);
    }

    // Strikes with the second gem until the bell's skill has so much Combo; the time after it.
    static double BuildCombo(InstanceSessionPoe2 s, int count, double at)
    {
        for (int k = 0; k < count; k++) { Use(s, at, at + 1.5, target: 0, skill: Second); at += 1.5; }
        return at;
    }

    // "{0}% Chance to build an additional Combo on Hit", of the strike that hits (0x1423db4da). The client counts by itself, so the
    // roll is its own, 0 to 99 by the action's number (0x1423db4f1): a chance above it builds one more, one that equals it does not.
    [Fact]
    public void A_strike_may_build_an_additional_Combo()
    {
        if (!Ready) return;
        int Struck(Func<int, int> chance)
        {
            var s = InFight([Bell, Strike], 1, 1, Still(206, 200));
            int roll = new Poe2TinyMt((ushort)Call(s, "UpcomingSequence", s.PlayerId)!, 0, s.PlayerId, 0, 0, 0, 0, 0).Range(0, 99);
            s.BonusPlayerStats["additional_combo_gain_chance_%"] = chance(roll);
            return s.Combo(Skill, BuildCombo(s, 1, 1));
        }
        Assert.Equal(1, Struck(_ => 0));
        Assert.Equal(2, Struck(_ => 100));
        Assert.Equal(2, Struck(roll => roll + 1));
        Assert.Equal(1, Struck(roll => roll));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Tempest_Bell_needs_four_Combo_from_strikes_and_takes_them(int level)
    {
        if (!Ready) return;
        InstanceSessionPoe2 Fight() => InFight([Bell, Strike], level, 1, Still(206, 200));
        var s = Fight();
        double at = BuildCombo(s, 3, 1);
        Assert.Equal(3, s.Combo(Skill, at));
        Use(s, at, at + 1.5, x: 6);
        Assert.Empty(s.StandingObjects);                  // three are too few
        s = Fight();
        at = BuildCombo(s, 4, 1);
        Assert.Equal(4, s.Combo(Skill, at));
        Use(s, at, at + 1.5, x: 6);
        Assert.True(Assert.Single(s.StandingObjects).Bell);
        Assert.Equal(0, s.Combo(Skill, at + 1.5));
        s = Fight();
        at = BuildCombo(s, 4, 1);
        Assert.Equal(0, s.Combo(Skill, at + 6.1));        // "lose all Combo if they do not gain any Combo for 6 seconds"
    }

    // combo_stacks_decay_delay_ms (0x1427c0570): Flow's 60 % slower falloff and the duration's increases are one sum: 6 s x (1 + 0.6 + 0.5).
    [Theory]
    [InlineData(null, 0, 0)]
    [InlineData("SupportFlowPlayer", 0, 3.6)]
    [InlineData(null, 50, 3)]
    [InlineData("SupportFlowPlayer", 50, 6.6)]
    public void Combo_lasts_by_its_falloff_and_the_duration(string? support, int duration, double longer)
    {
        if (!Ready) return;
        double Until(string? with, int increase)
        {
            var s = Supported([Bell, Strike], with, 20, 1, Still(206, 200));
            if (increase != 0) s.BonusPlayerStats["skill_effect_duration_+%"] = increase;
            BuildCombo(s, 1, 1);
            return ((Dictionary<uint, (int Count, double Until)>)Field(s, "_combo")!)[Skill].Until;
        }
        Assert.Equal(longer, Until(support, duration) - Until(null, 0), 0.002);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Each_hit_on_the_bell_is_a_shockwave_ten_at_most_and_one_in_300_ms(int level)
    {
        if (!Ready) return;
        var s = InFight([Bell, Strike], level, 1, Still(206, 200), Still(216, 200));
        double at = BuildCombo(s, 4, 1);
        var impact = Use(s, at, at + 1.5, x: 6, monsters: 2);
        Assert.Contains(impact, l => l.Monster == 1);
        var bell = ((System.Collections.IEnumerable)Field(s, "_standing")!).Cast<object>().Single();
        Assert.Equal(10, s.StandingObjects[0].Left);
        int Loses(double t)
        {
            int before = (int)s.MonsterLife(1);
            foreach (var _ in (IEnumerable<byte[]>)Call(s, "StrikeStanding", bell, 1, 1, t)!) { }
            return before - (int)s.MonsterLife(1);
        }
        at += 1.5;
        Assert.True(Loses(at) > 0);
        Assert.Equal(0, Loses(at + 0.2));                 // within bell_shockwave_cooldown_ms
        for (int k = 1; k < 10; k++) Assert.True(Loses(at + 0.31 * k) > 0);
        Assert.Empty(s.StandingObjects);
    }

    // "Tempest Bells are destroyed after an additional {0} Hits".
    [Fact]
    public void The_players_bells_last_two_more_hits()
    {
        if (!Ready) return;
        var s = InFight([Bell, Strike], 1, 1, Still(206, 200));
        s.BonusPlayerStats["bell_hit_limit"] = 2;
        double at = BuildCombo(s, 4, 1);
        Use(s, at, at + 1.5, x: 6);
        Assert.Equal(12, s.StandingObjects[0].Left);
    }

    // 0x141c91660: 18.4 cells the way she faces, however near or far the aim is, from the cell the clip has carried her to by the blow. That cell is read
    // at the first tick after it, a cell on at most.
    [Theory]
    [InlineData(6, 0, 218, 200)]
    [InlineData(40, 0, 218, 200)]
    [InlineData(10, -10, 213, 187)]
    public void The_bell_stands_eighteen_cells_in_front_of_the_player_wherever_she_aims(int x, int y, int cellX, int cellY)
    {
        if (!Ready) return;
        var s = InFight([Bell, Strike], 1, 1, Still(206, 200));
        GiveCombo(s, Skill, 4, 1);
        s.Handle(PresetWorldPoe2.UseAt(Skill, x, y), 1);
        (int X, int Y)? stands = null;
        for (double t = 1.01; t < 2.5; t += 0.01)
        {
            foreach (var _ in s.Tick(t)) { }
            if (s.StandingObjects.Count > 0) stands ??= s.PlayerCellAt(t);
        }
        var bell = Assert.Single(s.StandingObjects).Cell;
        Assert.InRange(bell.X - stands!.Value.X - (cellX - 200), -1, 1);
        Assert.InRange(bell.Y - stands.Value.Y - (cellY - 200), -1, 1);
    }

    [Fact]
    public void A_melee_area_rings_the_bell()
    {
        if (!Ready) return;
        var s = InFight([Bell, Strike, "GlacialCascadePlayer"], 20, 1, Still(206, 200));
        double at = BuildCombo(s, 4, 1);
        Use(s, at, at + 1.5, x: 6);
        Use(s, at + 1.5, at + 3, x: 10, skill: InstanceGemsPoe2.GemSkillId(2));
        Assert.True(s.StandingObjects[0].Left < 10);
    }

    // The plain attack of the weapon and a strike, at the bell's place and with the bell itself as the target.
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void A_strike_at_the_bell_sends_its_shockwave_into_the_pack(bool plain, bool named)
    {
        if (!Ready) return;
        var s = InFight([Bell, Strike], 20, 1, Still(206, 200), Still(216, 206));
        double at = BuildCombo(s, 4, 1);
        var dropped = s.Handle(PresetWorldPoe2.UseAt(Skill, 6, 0), at).ToList();
        for (double t = at + 0.01; t < at + 1.5; t += 0.01) dropped.AddRange(s.Tick(t));
        at += 1.5;
        var bell = ((System.Collections.IEnumerable)Field(s, "_standing")!).Cast<object>().Single();
        uint id = (uint)bell.GetType().GetProperty("Id")!.GetValue(bell)!, skill = plain ? Poe2StartingSkills.PunchId : Second;
        var cell = s.StandingObjects[0].Cell;
        // One action follows the bell, with the hits it can take.
        Assert.Single(dropped, m => m[0] == 1 && m[1] == 0xfb && m.AsSpan().EndsWith(InstanceSkillsPoe2.BellData(id, 10)));
        int before = (int)s.MonsterLife(1);
        var sent = s.Handle(named ? PresetWorldPoe2.UseOn(skill, id, cell.X, cell.Y) : PresetWorldPoe2.UseAt(skill, cell.X - 200, cell.Y - 200), at).ToList();
        sent.AddRange(s.Handle(Release, at + 0.01));       // one swing: the plain attack goes on while its button is held
        for (double t = at + 0.02; t < at + 1.5; t += 0.01) sent.AddRange(s.Tick(t));
        // The hit names the bell (its target is 18 bytes in): the client draws the shockwave from it.
        var target = InstanceSkillsPoe2.ActionHit(0, id, 0, 0, 0)[18..^7];
        Assert.Contains(sent, m => m.Length > 18 && m[0] == 1 && m[1] == 0xcd && m.AsSpan(18).StartsWith(target));
        Assert.Equal(9, s.StandingObjects[0].Left);
        Assert.True(s.MonsterLife(1) < before);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(20, 3)]
    public void As_many_bells_stand_as_the_level_allows(int level, int allowed)
    {
        if (!Ready) return;
        Assert.Equal(allowed, Data(Bell, level, 0, "base_number_of_tempest_bells_allowed"));
        var s = InFight([Bell, Strike], level, 1, Still(206, 200));
        double at = 1;
        // Longer than they stand between two builds: put down at once with the Combo given.
        for (int k = 0; k < allowed + 1; k++)
        {
            GiveCombo(s, Skill, 4, at);
            Use(s, at, at + 1.2, x: 6);
            at += 1.2;
        }
        Assert.Equal(allowed, s.StandingObjects.Count);
    }
}
