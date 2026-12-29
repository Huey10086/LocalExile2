using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Blade Plunge (InstanceSessionPoe2.BladePlunge.cs) with the real game data, at the first and last level.</summary>
public class BladePlungePoe2Tests
{
    static InstanceSessionPoe2 Duelist(int level, params Poe2Monster[] monsters) => Fight("BladePlungePlayer", level, monsters, CharacterClass.Duelist);

    [Fact]
    public void Three_fissures_share_the_turn_and_seek_blades()
    {
        var free = BladePlungePoe2.Ways((20, 0), 3, []);
        Assert.Equal([(1000, 0), (-500, 866), (-500, -866)], free);
        // One blade in the first share, one too far in the second.
        Assert.Equal([(30, 20), (-500, 866), (-500, -866)], BladePlungePoe2.Ways((20, 0), 3, [(30, 20), (-50, 50)]));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_plunge_leaves_three_blades_that_explode_when_the_channel_ends(int level)
    {
        if (!Ready) return;
        // Beside the player; at the first fissure's end, out of its line.
        var s = Duelist(level, Still(200, 208), Still(280, 208));
        Use(s, 1, 3.4, 20, hold: 9);
        Assert.Equal(3, s.BuriedBlades.Count);
        Assert.Contains((280, 200), s.BuriedBlades);
        Assert.True(Lost(s, 0) > 0);
        double before = Lost(s, 1);
        Assert.True(before > 0);   // the blade coming up
        s.Handle(Release, 3.4);
        Run(s, 3.4, 4.2);
        Assert.Empty(s.BuriedBlades);
        Assert.True(Lost(s, 1) > before);
    }

    // "Channelling for an additional attack time": 150 % more damage (the same rolls apart from the hit's own spread).
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_longer_channel_makes_the_explosion_far_stronger(int level)
    {
        if (!Ready) return;
        // Let go as soon as the blades have come up (their own hit is 50 ms later), or after a long channel.
        double Blast(bool wait)
        {
            double sum = 0;
            for (int n = 0; n < 6; n++)
            {
                var s = Duelist(level, Still(280, 208));
                double t = 1 + n * 0.01;
                s.Handle(PresetWorldPoe2.UseAt(Slot(), 20, 0), t);
                for (; s.BuriedBlades.Count < 3 && t < 4; t += 1 / 60.0) s.Tick(t);
                Assert.Equal(3, s.BuriedBlades.Count);
                double until = wait ? 4.4 : t + 0.1;
                Run(s, t, until);
                double before = Lost(s, 0);
                Assert.Equal(3, s.BuriedBlades.Count);
                s.Handle(Release, until);
                Run(s, until, until + 1.5);
                Assert.Empty(s.BuriedBlades);
                sum += Lost(s, 0) - before;
            }
            return sum;
        }
        Assert.InRange(Blast(true) / Blast(false), 1.9, 3.2);
    }

    [Fact]
    public void It_lets_go_by_itself_after_four_seconds()
    {
        if (!Ready) return;
        var s = Duelist(1);
        Use(s, 1, 4.5, 20, hold: 9);
        Assert.Equal(3, s.BuriedBlades.Count);
        Run(s, 4.5, 7);
        Assert.Empty(s.BuriedBlades);
    }

    // The scene's helpers for the cases of the sword's gems.
    [Fact]
    public void The_trainer_charges_the_blades_and_sets_the_stance()
    {
        if (!Ready) return;
        var s = Duelist(20, Still(260, 208));
        Assert.False(s.Arrange("charge", 0.9, "blades").Result.Ok);
        Use(s, 1, 3.4, 20, hold: 9);
        Assert.Equal(0, s.ChargedBlades(3.4));
        Assert.True(s.Arrange("charge", 3.4, "blades").Result.Ok);
        Assert.Equal(3, s.ChargedBlades(3.41));
        foreach (var (name, buff) in new[] { ("blood", "blood_stance"), ("sand", "sand_stance"), ("both", "blood_and_sand_stance"), ("ready", "readied_stance") })
        {
            Assert.True(s.Arrange("stance", 3.42, name).Result.Ok);
            Assert.Equal(buff, s.StanceBuff(3.43));
        }
        Assert.True(s.Arrange("stance", 3.44, "none").Result.Ok);
        Assert.Null(s.StanceBuff(3.45));
        Assert.True(s.Arrange("step", 3.46, "230", "200").Result.Ok);
        Run(s, 3.46, 3.7);
        Assert.Equal((230, 200), s.MonsterCell(0, 3.7));
        Assert.True(s.Arrange("block", 3.7, "2").Result.Ok);
        Assert.False(s.Arrange("shades", 3.7, "kill").Result.Ok);
    }

    // From Sand Stance: a disk round each blade, every 0.15 s a hit on who stands in it, until the key is let go.
    [Fact]
    public void From_Sand_Stance_a_disk_stands_round_each_blade_while_it_is_held()
    {
        if (!Ready) return;
        int Hits(string? stance)
        {
            var s = Duelist(20, Still(280, 208));
            if (stance is not null) Assert.True(s.Arrange("stance", 0.9, stance).Result.Ok);
            Use(s, 1, 2.6, 20, hold: 9);
            Assert.Equal(3, s.BuriedBlades.Count);
            int n = 0;
            double life = Lost(s, 0);
            for (double t = 2.6; t < 4.1 - 1e-9; t += 1 / 60.0) { Run(s, t, t + 1 / 60.0); if (Lost(s, 0) > life) n++; life = Lost(s, 0); }
            Assert.Equal(stance == "sand" ? 3 : 0, s.SandDisks(4.1).Count);
            s.Handle(Release, 4.1);
            Run(s, 4.1, 5);
            Assert.Empty(s.SandDisks(5));
            return n;
        }
        Assert.InRange(Hits("sand"), 9, 11);
        Assert.Equal(0, Hits(null));
        Assert.Equal(0, Hits("ready"));
    }

    // From Blood Stance the explosion makes bleed.
    [Theory]
    [InlineData(null)]
    [InlineData("sand")]
    [InlineData("blood")]
    public void A_blade_coated_in_blood_makes_bleed(string? stance)
    {
        if (!Ready) return;
        var s = Duelist(20, Still(280, 208));
        if (stance is not null) Assert.True(s.Arrange("stance", 0.9, stance).Result.Ok);
        Use(s, 1, 2.6, 20, hold: 9);
        Assert.False(s.HasBuff(s.MonsterId(0), "bleeding", 2.6));
        s.Handle(Release, 2.61);
        Run(s, 2.61, 3);
        Assert.Equal(stance == "blood", s.HasBuff(s.MonsterId(0), "bleeding", 3));
    }

    // "Charged Blade explosions Convert 60% of Physical damage to Lightning damage": without any lightning damage 40 % is left, and nothing of its beams.
    [Fact]
    public void A_charged_blade_explodes_with_lightning()
    {
        if (!Ready) return;
        double Blast(bool charged)
        {
            var s = Duelist(20, Still(280, 208));
            (s.BonusPlayerStats["lightning_damage_+%"], s.BonusPlayerStats["critical_strike_chance_+%"]) = (-1000, -1000);
            s.BonusPlayerStats["physical_damage_+%"] = 3000;     // so large that the armour takes the same share of both
            Assert.True(s.Arrange("dice", 0.9, "never", "low").Result.Ok);
            Use(s, 1, 2.6, 20, hold: 9);
            double before = Lost(s, 0);
            if (charged) Assert.True(s.Arrange("charge", 2.6, "blades").Result.Ok);
            s.Handle(Release, 2.61);
            Run(s, 2.61, 3);
            return Lost(s, 0) - before;
        }
        Assert.InRange(Blast(true) / Blast(false), 0.38, 0.42);
    }

    // The second quality: "1% more Area of Effect" for each percent, in the stat sets of the explosion, the pool and the disk (gems.json).
    [Fact]
    public void Its_second_quality_widens_the_explosion()
    {
        if (!Ready) return;
        // How many of those at one more cell each beside the first blade the explosion reaches.
        int Reached(int quality)
        {
            int n = 0;
            var gem = quality > 0 ? Gem("BladePlungePlayer").WithQuality(quality, true) : Gem("BladePlungePlayer");
            Assert.Equal(quality, gem.Effect.Own(gem.At(20)!.Combat, BladePlungePoe2.Explosion, "active_skill_area_of_effect_+%_final") ?? 0);
            var s = Duelist(20, [.. Enumerable.Range(0, 24).Select(k => Still(280, 210 + k))]);
            var gems = (SortedDictionary<byte, (Poe2Gems.Gem Gem, int Level)>)WornStats.Get(s, "_gems")!;
            byte slot = (byte)InstanceGemsPoe2.SlotOf(Slot());
            gems[slot] = (gem, gems[slot].Level);
            Use(s, 1, 2.6, 20, hold: 9);
            Assert.Contains((280, 200), s.BuriedBlades);
            var before = Enumerable.Range(0, 24).Select(k => Lost(s, k)).ToList();
            s.Handle(Release, 2.61);
            Run(s, 2.61, 3.2);
            for (int k = 0; k < 24; k++) if (Lost(s, k) > before[k]) n++;
            return n;
        }
        // At full charge 18 units, 16.6 cells: a tenth wider with 20 %.
        int plain = Reached(0);
        Assert.InRange(plain, 5, 14);
        Assert.InRange(Reached(20) - plain, 1, 2);
    }

    // It asks for a two-handed sword (gems.json, its weapons): with a wand the key does nothing.
    [Theory]
    [InlineData("Metadata/Items/Weapons/OneHandWeapons/Wands/FourWand1", 0)]
    [InlineData("Metadata/Items/Weapons/TwoHandWeapons/TwoHandSwords/FourTwoHandSword9", 3)]
    public void It_begins_with_its_own_weapon_only(string weapon, int blades)
    {
        if (!Ready) return;
        var s = Fight("BladePlungePlayer", 20, [Still(200, 208)], CharacterClass.Duelist, [weapon]);
        Use(s, 1, 2.6, 20, hold: 9);
        Assert.Equal(blades, s.BuriedBlades.Count);
        Assert.Equal(blades > 0, Lost(s, 0) > 0);
    }
}
