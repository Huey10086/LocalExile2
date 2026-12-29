using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Sandblast, and the Sand Disks of Sand Scour and Gladiator's Prowess, against their texts and data (build 27491293).</summary>
public class SandDisksPoe2Tests
{
    const string Sandblast = "SandblastPlayer", Scour = "ChannelledSandScourPlayer", Prowess = "GladiatorsProwessPlayer";

    static InstanceSessionPoe2 World(string effect, int level, Poe2Monster[] monsters, params string[] others)
    {
        var s = Fight(effect, level, monsters, CharacterClass.Duelist, others: others);
        s.BonusPlayerStats["damage_+%"] = 99_900;                   // a thousand times, so that whole numbers say enough
        s.BonusPlayerStats["critical_strike_chance_+%"] = -100;
        return s;
    }

    static double Weapon(string effect) => WeaponMean(Gem(effect).Weapons is { Count: > 0 } ? Blade(effect) : Base(0));

    // The hits a monster takes until a time, each with its damage.
    static List<(double At, double Loss)> Struck(InstanceSessionPoe2 s, int i, double from, double until)
    {
        var hits = new List<(double, double)>();
        for (double t = from, life = s.MonsterLife(i); t < until; t += 1 / 60.0)
        {
            _ = s.Tick(t).Count();
            if (s.MonsterLife(i) != life) hits.Add((t, (life - s.MonsterLife(i)) / 1000));
            life = s.MonsterLife(i);
        }
        return hits;
    }

    // A disk of 3 metres round the player for ten seconds that hits every 0.15 s with 10 % of the weapon's damage at the first level and 36 %
    // at the last; the attack itself deals none.
    [Theory]
    [Trait("Confirms", Sandblast)]
    [InlineData(1, 0.10)]
    [InlineData(20, 0.36)]
    public void A_sand_disk_stays_round_the_player(int level, double share)
    {
        if (!Ready) return;
        var s = World(Sandblast, level, [Still(225, 200), Still(240, 200)]);
        s.FillGlory(0.9);
        Use(s, 1, 1.02, 5);
        var hits = Struck(s, 0, 1.02, 16);
        Assert.InRange(hits.Count, 64, 68);
        Assert.InRange(hits[^1].At - hits[0].At, 9.7, 10.05);
        Assert.Equal(Weapon(Sandblast) * share, hits.Average(h => h.Loss), Weapon(Sandblast) * share * 0.1);
        Assert.Equal(0, Lost(s, 1));
        Assert.Empty(s.SandDisks(16));
        Assert.False(s.HasBuff(s.PlayerId, "sand_vortex", 16));
    }

    [Fact]
    [Trait("Confirms", Sandblast)]
    public void Quality_makes_it_last_longer()
    {
        if (!Ready) return;
        var s = WarriorWorldPoe2.Fight(Sandblast, 20, 20, [Still(225, 200)]);
        s.FillGlory(0.9);
        Use(s, 1, 4, 5);
        var disk = Assert.Single(s.SandDisks(4));
        Assert.Equal((200, 200), disk.At);
        Assert.InRange(disk.Until, 1 + 13, 4 + 13);
        Run(s, 4, disk.Until - 0.1);
        Assert.Single(s.SandDisks(disk.Until - 0.1));
        // It is among the scene's effects.
        Assert.Equal(0.1, Assert.Single(Shown(s, "sand_disk", disk.Until - 0.1)).GetProperty("seconds").GetDouble(), 2);
        Assert.Empty(Shown(s, "sand_disk", disk.Until + 0.1));
    }

    static List<System.Text.Json.JsonElement> Shown(InstanceSessionPoe2 s, string kind, double t) =>
        [.. System.Text.Json.JsonSerializer.SerializeToElement(s.Arrange("effects", t).Result.Data).EnumerateArray().Where(e => e.GetProperty("kind").GetString() == kind)];

    // Without its Glory it does nothing, and its own hits give none while it is there.
    [Fact]
    [Trait("Confirms", Sandblast)]
    public void It_needs_a_hundred_Glory()
    {
        if (!Ready) return;
        var s = World(Sandblast, 20, [Still(225, 200)]);
        Use(s, 1, 4, 5);
        Assert.Empty(s.SandDisks(4));
        s.FillGlory(4);
        Use(s, 4.1, 7, 5);
        double until = Assert.Single(s.SandDisks(7)).Until;
        Use(s, 7, 9, 5);
        Assert.Equal(until, Assert.Single(s.SandDisks(9)).Until);
    }

    // "Creating additional Sand Disks while the disk is attached to you extends its duration": 10 % for each metre of radius, here three of 0.7.
    [Fact]
    [Trait("Confirms", Sandblast)]
    public void Other_disks_lengthen_it()
    {
        if (!Ready) return;
        var s = World(Sandblast, 1, [Still(225, 200)], Scour);
        s.FillGlory(0.9);
        Use(s, 1, 3, 5);
        double until = s.SandDisks(3).Single().Until;
        s.GainCharges(ChargeTypePoe2.Frenzy, 3, 3);
        Use(s, 3, 6, 10, slot: 1);
        Assert.Equal(until + 2.1, s.SandDisks(6).Single().Until, 3);
        for (int k = 0; k < 2; k++) Use(s, 6 + 2 * k, 8 + 2 * k, 10, slot: 1);
        Assert.Equal(until + 6.3, s.SandDisks(10).Single().Until, 3);
    }

    // With a Frenzy Charge three disks 30 degrees apart fly 5 metres in 1.4 s, their area growing by 150 %: from 0.7 to 1.1 metres of radius, and hit with 20 % of the
    // weapon's damage at the first level and 62 % at the last; without one there are none.
    [Theory]
    [Trait("Confirms", Scour)]
    [InlineData(1, 0.20)]
    [InlineData(20, 0.62)]
    public void Sand_Scour_flings_three_disks_for_a_Frenzy_Charge(int level, double share)
    {
        if (!Ready) return;
        var s = World(Scour, level, [Still(240, 200), Still(160, 200)]);
        s.AllGlides = false;     // the disks' way is measured from the place he starts at, not from where the clip takes him back to
        Use(s, 1, 3.5, 10);
        Assert.Equal(0, Lost(s, 0));
        s.GainCharges(ChargeTypePoe2.Frenzy, 1, 3.6);
        s.Handle(PresetWorldPoe2.UseAt(Slot(), 10, 0), 4);
        s.Handle(Release, 4.02);
        var hits = new List<double>();
        IReadOnlyList<((double X, double Y) At, double Radius, double Until)> first = [], last = [];
        double life = s.MonsterLife(0);
        for (double t = 4.03; t < 8; t += 1 / 60.0)
        {
            _ = s.Tick(t).Count();
            if (s.SandDisks(t) is { Count: > 0 } now) { if (first.Count == 0) first = now; last = now; }
            if (s.MonsterLife(0) != life) hits.Add((life - s.MonsterLife(0)) / 1000);
            life = s.MonsterLife(0);
        }
        Assert.Equal(3, first.Count);
        Assert.InRange(first[0].Radius, 6, 7.5);
        Assert.Equal(11, last[0].Radius, 0.1);         // 7 x root of 2.5, cut to whole units
        double x0 = first[0].At.X, y0 = first[0].At.Y;
        Assert.InRange(last[0].At.X - x0, 48, 54);
        Assert.Equal(y0, last[0].At.Y, 0.5);
        Assert.Equal(30, Math.Abs(Math.Atan2(last[1].At.Y - y0, last[1].At.X - x0) * 180 / Math.PI), 2.0);
        Assert.Equal(last[1].At.Y - y0, y0 - last[2].At.Y, 0.5);
        Assert.InRange(hits.Count, 4, 10);
        Assert.Equal(Weapon(Scour) * share, hits.Average(), Weapon(Scour) * share * 0.35);
        Assert.Equal(0, Lost(s, 1));
    }

    [Theory]
    [Trait("Confirms", Prowess)]
    [InlineData(1, 0.15)]
    [InlineData(20, 0.47)]
    public void Gladiators_Prowess_sends_three_out_for_a_Frenzy_Charge(int level, double share)
    {
        if (!Ready) return;
        string sword = Base(Gem(Prowess).Weapons![0]);
        double[] losses = [.. new[] { false, true }.Select(charge =>
        {
            var s = Fight(Prowess, level, [Still(240, 200)], CharacterClass.Duelist, [sword, sword]);
            s.AllGlides = false;     // the enemy stands out of the strike's own reach: carried up to it, he would hit it with the strike too
            s.BonusPlayerStats["damage_+%"] = 99_900;
            s.BonusPlayerStats["critical_strike_chance_+%"] = -100;
            if (charge) s.GainCharges(ChargeTypePoe2.Frenzy, 1, 0.9);
            Use(s, 1, 6, 10);
            return Lost(s, 0) / 1000;
        })];
        Assert.Equal(0, losses[0]);
        Assert.InRange(losses[1], 4 * WeaponMean(sword) * share * 0.7, 10 * WeaponMean(sword) * share * 1.3);
    }

    // From Sand Stance one disk each third of a second for the first six seconds, each 60 degrees on.
    [Theory]
    [Trait("Confirms", "CyclonePlayer")]
    [InlineData(1)]
    [InlineData(20)]
    public void Cyclone_from_Sand_Stance_throws_disks_for_six_seconds(int level)
    {
        if (!Ready) return;
        int Thrown(bool stance)
        {
            var s = World("CyclonePlayer", level, [], Scour);
            if (stance)
            {
                s.GainCharges(ChargeTypePoe2.Frenzy, 1, 0.5);
                Use(s, 1, 3, 10, hold: 9, slot: 1);
                Assert.Equal("sand_stance", s.StanceBuff(3));
            }
            var untils = new HashSet<double>();
            s.Handle(PresetWorldPoe2.UseAt(Slot(), 10, 0), 3);
            for (double t = 3.01; t < 12; t += 1 / 60.0)
            {
                _ = s.Tick(t).Count();
                foreach (var d in s.SandDisks(t).Where(d => d.Until > 5.2)) untils.Add(Math.Round(d.Until, 3));
            }
            return untils.Count;
        }
        Assert.Equal(0, Thrown(false));
        Assert.InRange(Thrown(true), 14, 18);
    }

    // The disks' set has the main one's "both weapons hit": two swords strike twice as hard as one two-handed one, for what each deals.
    [Theory]
    [Trait("Confirms", "CyclonePlayer")]
    [InlineData(1)]
    [InlineData(20)]
    public void Cyclones_disks_hit_with_both_weapons(int level)
    {
        if (!Ready) return;
        string sword = Base(Gem(Prowess).Weapons![0]);
        double Mean(params string[] wear)
        {
            var s = Fight("CyclonePlayer", level, [Still(235, 200)], CharacterClass.Duelist, wear, Scour);
            s.BonusPlayerStats["damage_+%"] = 99_900;
            s.BonusPlayerStats["critical_strike_chance_+%"] = -100;
            s.BonusPlayerStats["global_always_hit"] = 1;
            s.GainCharges(ChargeTypePoe2.Frenzy, 1, 0.5);
            Use(s, 1, 3, -10, hold: 9, slot: 1);        // away from the monster
            Assert.Equal("sand_stance", s.StanceBuff(3));
            double before = Lost(s, 0);
            s.Handle(PresetWorldPoe2.UseAt(Slot(), 10, 0), 3);
            var hits = Struck(s, 0, 3.01, 9);
            Assert.True(before == 0 && hits.Count >= 5, $"{before} {hits.Count}");
            return hits.Average(h => h.Loss);
        }
        string great = Blade("CyclonePlayer");
        double one = Mean(great) / WeaponMean(great), two = Mean(sword, sword) / WeaponMean(sword);
        Assert.InRange(two / one, 1.7, 2.3);
    }

    // The passive tree's: how much farther and how much wider the disks of Sand Scour go. 44 % more of the area is a fifth of the radius, 7 to 8.4,
    // cut to 8; the wave of its own hit does not grow with it.
    [Theory]
    [InlineData("sand_disk_movement_speed_+%", 50, 1.5, 7, 11)]
    [InlineData("sand_disk_movement_speed_+%", -30, 0.7, 7, 11)]
    [InlineData("sand_disk_area_of_effect_+%", 44, 1, 8, 13)]
    [InlineData("sand_disk_area_of_effect_+%", -20, 1, 6, 9)]
    public void The_players_own_stats_change_the_disks(string stat, int value, double way, int first, int last)
    {
        if (!Ready) return;
        (double Way, double First, double Last, double Hit) Thrown(int amount)
        {
            var s = World(Scour, 20, []);
            if (amount != 0) s.BonusPlayerStats[stat] = amount;
            s.GainCharges(ChargeTypePoe2.Frenzy, 1, 0.9);
            s.Handle(PresetWorldPoe2.UseAt(Slot(), 10, 0), 1);
            s.Handle(Release, 1.02);
            (double X, double Y)? from = null;
            double to = 0, begins = 0, ends = 0;
            for (double t = 1.03; t < 5; t += 1 / 60.0)
            {
                _ = s.Tick(t).Count();
                if (s.SandDisks(t) is not [var disk, ..]) continue;
                if (from is null) (from, begins) = (disk.At, disk.Radius);
                (to, ends) = (disk.At.X - from.Value.X, disk.Radius);
            }
            var gem = ((ValueTuple<Poe2Gems.Gem, int, byte>)WornStats.Call(s, "GemOf", Slot())!).Item1;
            return (to, begins, ends, (double)WornStats.Call(s, "SetRadius", WornStats.Call(s, "TriggeredUse", Slot(), gem, 5.0), 0)!);
        }
        var plain = Thrown(0);
        var with = Thrown(value);
        Assert.Equal(plain.Way * way, with.Way, plain.Way * 0.03);
        Assert.Equal(first, with.First, 0.01);
        Assert.InRange(with.Last, last - 1 - 0.01, last + 0.01);      // the last step may lack a whole unit
        Assert.Equal(plain.Hit, with.Hit);
    }

    // Runemastered Vampiric Longsword, "Your Sand Disks deal {0}% more Damage against Frozen enemies"; the attack itself keeps its damage.
    [Theory]
    [InlineData(25)]
    [InlineData(40)]
    public void Disks_hurt_the_frozen_more(int percent)
    {
        if (!Ready) return;
        double Mean(int value, bool frozen)
        {
            var s = World(Sandblast, 20, [Still(225, 200)]);
            WornStats.Set(s, "_random", new ItemWorldPoe2.Always(0.5));
            s.BonusPlayerStats["sand_disk_damage_+%_final_against_frozen_enemies"] = value;
            s.FillGlory(0.9);
            Use(s, 1, 1.02, 5);
            if (frozen) s.FreezeMonster(0, 20);
            var hits = Struck(s, 0, 1.05, 4);
            Assert.True(hits.Count > 10);
            return hits.Average(h => h.Loss);
        }
        double plain = Mean(0, true);
        Assert.Equal(1 + percent / 100.0, Mean(percent, true) / plain, 0.005);
        Assert.Equal(1, Mean(percent, false) / Mean(0, false), 0.0001);
    }

    // Blood's sword suffix, "Your Sand Disks are Vampirically Boosted": 30 % more physical damage, 30 % of it leeched as life (KeywordPopups).
    [Fact]
    public void Vampiric_disks_deal_and_leech_more()
    {
        if (!Ready) return;
        (double Damage, int Life) Of(int value)
        {
            var s = World(Sandblast, 20, [Still(225, 200)]);
            WornStats.Set(s, "_random", new ItemWorldPoe2.Always(0.5));
            s.BonusPlayerStats["sand_disks_are_vampiric"] = value;
            s.FillGlory(0.9);
            Use(s, 1, 1.02, 5);
            WornStats.Set(s, "_playerLife", 1);
            var hits = Struck(s, 0, 1.05, 1.6);
            Assert.NotEmpty(hits);
            return (hits.Average(h => h.Loss), (int)WornStats.Get(s, "_playerLife")!);
        }
        var (plain, with) = (Of(0), Of(1));
        Assert.Equal(1.3, with.Damage / plain.Damage, 0.005);
        Assert.True(with.Life > plain.Life + 10, $"{with.Life} {plain.Life}");
    }

    // The client makes the disks itself, out of the list of their stat set: it has to find both there, and the main list stays as it is.
    [Theory]
    [InlineData(Scour)]
    [InlineData("CyclonePlayer")]
    [InlineData("PerforatePlayer")]
    [InlineData(Prowess)]
    public void The_players_own_stats_reach_the_clients_disks(string effect)
    {
        if (!Ready) return;
        var gem = Gem(effect);
        int set = gem.Effect.Sets!.ToList().FindIndex(x => x.Flags.Contains("is_sand_disk_stat_set"));
        uint radius = Poe2FurtherSetStats.KeyOf("active_skill_area_of_effect_radius")!.Value;
        int units = gem.Effect.Sets![set].Stats["active_skill_base_area_of_effect_radius"];
        GrantedSkillPoe2 Record(params (string Stat, int Value)[] own) => InstanceGemsPoe2.Skill(gem, 20, 0, playerStats: own.ToDictionary(x => x.Stat, x => x.Value))!;
        var plain = Record();
        var with = Record(("sand_disk_movement_speed_+%", 30), ("sand_disk_area_of_effect_+%", 44));
        for (int k = 1; k < gem.Effect.Sets.Count; k++)
        {
            var (before, after) = (plain.FurtherSetStats![k - 1], with.FurtherSetStats![k - 1]);
            if (k != set) { Assert.Equal(before, after); continue; }
            Assert.Contains((InstanceGemsPoe2.DiskSpeedStat, 30), after);
            Assert.Contains((radius, (int)(units * 1.2f)), after);
            Assert.Equal(before.Where(x => x.Key != radius), after.Where(x => x.Key != radius && x.Key != InstanceGemsPoe2.DiskSpeedStat));
        }
        Assert.Equal(plain.RecordStats, with.RecordStats);
        // A session with one of them alone builds its records with it.
        var s = World(effect, 20, []);
        s.BonusPlayerStats.Clear();
        s.BonusPlayerStats["sand_disk_movement_speed_+%"] = 30;
        Assert.Equal(30, s.SkillPlayerStats()?.GetValueOrDefault("sand_disk_movement_speed_+%"));
    }

    [Fact]
    public void Disks_fly_side_by_side()
    {
        Assert.Equal([0], InstanceSessionPoe2.DiskWays(1));
        Assert.Equal([15, -15], InstanceSessionPoe2.DiskWays(2));
        Assert.Equal([0, 30, -30], InstanceSessionPoe2.DiskWays(3));
        Assert.Equal([15, -15, 45, -45], InstanceSessionPoe2.DiskWays(4));
    }
}
