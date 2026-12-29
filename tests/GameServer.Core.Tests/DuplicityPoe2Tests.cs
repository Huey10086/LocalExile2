using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Duplicity (InstanceSessionPoe2.Duplicity.cs): the next hit of a near enemy is a Shade's, and the player stands behind the enemy.</summary>
public class DuplicityPoe2Tests
{
    const string Duplicity = "DuplicityPlayer";

    static InstanceSessionPoe2 Channelled(int level, params Poe2Monster[] monsters)
    {
        string dagger = Base(Gem(Duplicity).Weapons![0]);
        var s = Fight(Duplicity, level, monsters, CharacterClass.Shadow, [dagger, dagger]);
        s.BonusPlayerStats["critical_strike_chance_+%"] = -100;
        s.Handle(PresetWorldPoe2.UseAt(Slot(), 10, 0), 1);
        Run(s, 1.02, 2);
        return s;
    }

    static int Struck(InstanceSessionPoe2 s, double now, int damage = 5, int i = 0, bool shot = false)
    {
        int before = s.PlayerLife + s.PlayerEnergyShield;
        WornStats.Call(s, "DamagePlayer", new Poe2Monsters.Attack(damage, damage, 1500, 2, 0, 0, Projectile: shot ? new Poe2Monsters.ShotProjectile("", 100, 2) : null), now, i, true);
        return before - s.PlayerLife - s.PlayerEnergyShield;
    }

    // The scene's blow is baited as a monster's is.
    [Fact]
    public void A_blow_takes_the_bait()
    {
        if (!Ready) return;
        var s = Channelled(20, Still(212, 200));
        int life = s.PlayerLife;
        Assert.True(s.Arrange("hurt", 2, "10").Result.Ok);
        Assert.Equal(life, s.PlayerLife);
        Assert.True(s.InStealth);
    }

    [Theory]
    [Trait("Confirms", Duplicity)]
    [InlineData(1, 20, 0.65)]
    [InlineData(20, 1533, 2.65)]
    public void The_hit_is_the_Shades_and_the_player_stands_behind_in_Stealth(int level, int life, double share)
    {
        if (!Ready) return;
        // The attacker, one near, one out of the skill's 2.5 metres.
        var s = Channelled(level, Still(212, 200), Still(200, 215), Still(200, 235));
        Assert.Equal(Slot(), s.HeldSkillId);
        Assert.Equal(0, Struck(s, 2));
        var shade = Assert.Single(s.Shades(2));
        Assert.Equal((200, 200), shade.Cell);
        Assert.InRange(shade.Life, life - 5, life - 1);
        Assert.True(s.InStealth);
        Assert.Null(s.HeldSkillId);
        var at = s.Walk.Cell(2);
        Assert.Equal(200, at.Y);
        Assert.Equal(213, at.X);        // a cell behind it: this monster has no size
        Assert.Equal((true, true, false), (s.HasBuff(s.MonsterId(0), "engulfed_in_darkness", 2.01), s.HasBuff(s.MonsterId(1), "engulfed_in_darkness", 2.01), s.HasBuff(s.MonsterId(2), "engulfed_in_darkness", 2.01)));
        // The next hit is the player's own again.
        Run(s, 2.02, 4);
        double mean = WeaponMean(Base(Gem(Duplicity).Weapons![0])) * share;
        Assert.InRange(Lost(s, 0), mean * 0.5 - 1, mean * 1.6 + 1);
        Assert.Equal(0, Lost(s, 1));            // beside the strike
        Assert.Single(s.Shades(4));
    }

    // The share itself, a thousand times as much over many Shades.
    [Theory]
    [Trait("Confirms", Duplicity)]
    [InlineData(1, 0.65)]
    [InlineData(20, 2.65)]
    public void The_Shade_strikes_with_its_share_of_the_weapon(int level, double share)
    {
        if (!Ready) return;
        double sum = 0;
        for (Seed = 1; Seed <= 30; Seed++)
        {
            var s = Channelled(level, Still(212, 200));
            s.BonusPlayerStats["damage_+%"] = 99_900;
            Struck(s, 2);
            Run(s, 2.02, 3.5);
            sum += Lost(s, 0) / 1000;
        }
        Seed = 0;
        double mean = WeaponMean(Base(Gem(Duplicity).Weapons![0])) * share;
        Assert.Equal(mean, sum / 30, mean * 0.12);
    }

    // 2 metres past both bodies for an attack, 3 for a projectile.
    [Theory]
    [Trait("Confirms", Duplicity)]
    [InlineData(1)]
    [InlineData(20)]
    public void It_baits_two_metres_away_and_shots_at_three(int level)
    {
        if (!Ready) return;
        int Last(bool shot) => Enumerable.Range(10, 50).Last(away =>
        {
            var s = Channelled(level, Still(200 + away, 200));
            Struck(s, 2, shot: shot);
            return s.InStealth;
        });
        int near = Last(false), far = Last(true);
        Assert.InRange(near, 21, 32);
        Assert.InRange(far - near, 8, 10);      // the attack's own reach of 2 may add to the first
    }

    // What heavily stuns does nothing else; without the skill the same hit does not stun so.
    [Theory]
    [Trait("Confirms", Duplicity)]
    [InlineData(1)]
    [InlineData(20)]
    public void A_heavy_stun_ends_it_without_a_Shade(int level)
    {
        if (!Ready) return;
        var s = Channelled(level, Still(212, 200));
        s.StunMessages = true;
        Assert.Equal(0, Struck(s, 2, damage: 1_000_000));
        Assert.Empty(s.Shades(2));
        Assert.False(s.InStealth);
        Assert.False(s.HasBuff(s.MonsterId(0), "engulfed_in_darkness", 2.01));
        Assert.Equal((200, 200), s.Walk.Cell(2));
        Run(s, 2.02, 2.5);
        Assert.Equal(0, Lost(s, 0));
    }

    // The buildup stays for six seconds after the skill.
    [Fact]
    [Trait("Confirms", Duplicity)]
    public void Its_heavy_stun_buildup_stays_for_six_seconds()
    {
        if (!Ready) return;
        var s = Channelled(20, Still(212, 200));
        Struck(s, 2, damage: 60);
        object poise = Field(s, "_playerPoise");
        Assert.Equal(8, (double)poise.GetType().GetField("NoDecayUntil")!.GetValue(poise)!, 0.05);
    }

    // movement_speed_+%_final_while_performing_action -50, 160 a second there and back: a use takes half a second, the key is held for one.
    [Fact]
    public void The_walk_is_slow_until_the_key_is_let_go()
    {
        if (!Ready) return;
        var s = Channelled(20, Still(240, 200));
        Assert.Equal(0.5, s.Walk.Pace!.At(2), 3);
        s.Handle(Release, 2.1);
        Run(s, 2.1, 2.6);
        Assert.Equal(1, s.Walk.Pace?.At(2.6) ?? 1, 3);
    }

    // always_light_stun, as the trainer's effects tell it.
    [Fact]
    public void The_Shades_strike_stuns_lightly()
    {
        if (!Ready) return;
        var s = Channelled(20, Still(212, 200));
        s.StunMessages = true;
        Struck(s, 2, damage: 60);
        string Told(double now) => System.Text.Json.JsonSerializer.Serialize(s.Arrange("effects", now).Result.Data);
        Assert.DoesNotContain("light_stunned", Told(2.01));
        // The Shade stands in the same list with the life it has, and the blow it took for her is in her own stun bar.
        Assert.Contains($"\"kind\":\"shade\",\"on\":{s.Shades(2.01)[0].Id},", Told(2.01));
        Assert.Contains($"\"left\":{s.Shades(2.01)[0].Life},", Told(2.01));
        double bar = (double)WornStats.Call(s, "OwnStunBuildup", 2.01)!;
        Assert.True(bar > 0);
        Run(s, 2.02, 2.2);
        Assert.Contains("light_stunned", Told(2.2));
        Assert.DoesNotContain("heavy_stunned", Told(2.2));
    }

    // GrantedEffectQualityStats: shade_maximum_life_+% 3 for each percent; the blow of 5 is the Shade's.
    [Theory]
    [InlineData(0, 1533)]
    [InlineData(20, 1533 * 1.6)]
    public void The_gems_quality_gives_the_Shade_life(int quality, double life)
    {
        if (!Ready) return;
        string dagger = Base(Gem(Duplicity).Weapons![0]);
        var s = Fight(Duplicity, 20, [Still(212, 200)], CharacterClass.Shadow, [dagger, dagger]);
        Assert.True(s.Arrange("quality", 0.5, "0", quality.ToString()).Result.Ok);
        s.Handle(PresetWorldPoe2.UseAt(Slot(), 10, 0), 1);
        Run(s, 1.02, 2);
        Assert.Equal(0, Struck(s, 2));
        Assert.InRange(Assert.Single(s.Shades(2)).Life, (int)life - 5, (int)life - 1);
    }

    // The Shade that the hit ends does not strike.
    [Fact]
    [Trait("Confirms", Duplicity)]
    public void A_Shade_that_dies_of_the_hit_does_not_strike()
    {
        if (!Ready) return;
        var s = Channelled(1, Still(212, 200));
        Struck(s, 2, damage: 40);
        Assert.True(s.InStealth);
        Assert.Empty(s.Shades(2));
        Run(s, 2.02, 4);
        Assert.Equal(0, Lost(s, 0));
    }

    [Fact]
    [Trait("Confirms", Duplicity)]
    public void Let_go_it_baits_nothing()
    {
        if (!Ready) return;
        var s = Channelled(20, Still(212, 200));
        s.Handle(Release, 2);
        Run(s, 2.02, 2.2);
        Assert.Equal(0, Enumerable.Range(0, 12).Count(k => { Struck(s, 2.2 + k * 0.01); return s.InStealth; }));
    }

    // Behind; a place to the side when that is closed; the whole way at most 40.
    [Fact]
    public void Where_the_player_goes()
    {
        if (!Ready) return;
        var s = Channelled(20, Still(212, 200));
        Assert.Equal((220, 200), s.DuplicityPlace((200, 200), (212, 200), 8));
        Assert.Equal((240, 200), s.DuplicityPlace((200, 200), (236, 200), 8));
    }

    static object Field(InstanceSessionPoe2 s, string name) => typeof(InstanceSessionPoe2)
        .GetField(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(s)!;
}
