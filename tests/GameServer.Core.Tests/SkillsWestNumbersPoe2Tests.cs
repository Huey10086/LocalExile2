using System.Reflection;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>The numbers in the head of the Shadow's gems (mana, cooldown, attack speed) and the rest of their text that the tests of each
/// gem do not measure. What is expected stands here as the client's data has it (build 27491293).</summary>
public class SkillsWestNumbersPoe2Tests
{
    const string Assault = "ShadowAssaultPlayer", Extraction = "ShadowExtractionPlayer", Whispers = "WhispersOfTheDamnedPlayer", Nightmare = "NightmarePlayer";

    static T Field<T>(InstanceSessionPoe2 s, string name) => (T)typeof(InstanceSessionPoe2).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(s)!;

    [Theory]
    [InlineData(Assault, 1, 4)]
    [InlineData(Assault, 20, 31)]
    [InlineData(Extraction, 1, 12)]
    [InlineData(Extraction, 20, 82)]
    [InlineData(Whispers, 1, 19)]
    [InlineData(Whispers, 20, 85)]
    [InlineData(Nightmare, 1, 17)]
    [InlineData(Nightmare, 20, 121)]
    public void A_use_costs_its_mana(string effect, int level, int mana)
    {
        if (!Ready) return;
        var s = Fight(effect, level, [Still(206, 200)]);
        s.Arrange("mana", 0.02, "off");
        Run(s, 0.1, 0.5);
        s.FillGlory(0.5);
        int before = s.PlayerMana, least = before;
        s.Handle(PresetWorldPoe2.UseOn(Slot(), s.MonsterId(0), 206, 200), 0.5);
        s.Handle(Release, 0.52);
        for (double t = 0.53; t < 1.2; t += 0.01) { least = Math.Min(least, s.PlayerMana); s.Tick(t); }
        Assert.Equal(mana, before - least);
    }

    // Six seconds, one use stored.
    [Theory]
    [Trait("Confirms", Whispers)]
    [InlineData(1)]
    [InlineData(20)]
    public void The_warcry_comes_back_after_six_seconds(int level)
    {
        if (!Ready) return;
        bool Again(double after)
        {
            var s = Fight(Whispers, level, [Still(206, 200)]);
            bool Starts(double at) => Use(s, at, at + 0.2, 6).Any(m => m.Message is [0x01, 0xc8, ..]);
            Assert.True(Starts(1));
            Run(s, 1.2, 1 + after);
            return Starts(1 + after);
        }
        Assert.False(Again(5.7));
        Assert.True(Again(7.2));
    }

    // One attack for each 10 Power of the enemies in the radius, for 50 Power at most: a unique one has 20.
    [Theory]
    [Trait("Confirms", Whispers)]
    [InlineData(1, 2)]
    [InlineData(2, 4)]
    [InlineData(4, 5)]
    public void The_power_of_the_enemies_near_says_how_many_attacks_it_empowers(int uniques, int attacks)
    {
        if (!Ready) return;
        foreach (int level in new[] { 1, 20 })
        {
            var s = Fight(Whispers, level, [.. Enumerable.Range(0, uniques).Select(k => Still(206 + 6 * k, 206, rarity: MonsterRarity.Unique))]);
            Use(s, 1, 2.5, 6);
            Assert.Equal(attacks, s.EmpoweredAttacks);
        }
    }

    [Fact]
    [Trait("Confirms", Whispers)]
    public void Its_radius_is_sixty()
    {
        if (!Ready) return;
        double radius = InstanceSessionPoe2.AreaCells(60);
        var s = Fight(Whispers, 1, [Still(200, 200 + (int)radius - 3), Still(200, 200 + (int)radius + 8)]);
        Use(s, 1, 2.5, 6);
        Assert.True(s.MonsterLinked(0, 2.5));
        Assert.False(s.MonsterLinked(1, 2.5));
    }

    // 110 % and 55 % of the weapon's attack speed.
    [Theory]
    [InlineData(Assault, 1, 1.10)]
    [InlineData(Assault, 20, 1.10)]
    [InlineData(Extraction, 1, 0.55)]
    [InlineData(Extraction, 20, 0.55)]
    public void An_attack_takes_its_share_of_the_weapons_time(string effect, int level, double speed)
    {
        if (!Ready) return;
        var s = Fight(effect, level, [Still(206, 200)]);
        Run(s, 0.1, 0.5);
        s.Handle(PresetWorldPoe2.UseOn(Slot(), s.MonsterId(0), 206, 200), 0.5);
        double weapon = PresetWorldPoe2.Items[Base(1)].Weapon!.AttackMs / 1000.0;
        Assert.Equal(weapon / speed, Field<double>(s, "_attackFreeAt") - 0.5, 2);
    }

    // Ambushing, and only then (0x1420348e0): from 60 cells away it dashes at once, as from close by; from 110 the player walks up first: it dashes 68 cells, and
    // the weapon, the step of 10 and both bodies reach further still.
    [Theory]
    [Trait("Confirms", Assault)]
    [InlineData(1)]
    [InlineData(20)]
    public void Shadow_Assault_dashes_sixty_eight_cells_to_its_enemy(int level)
    {
        if (!Ready) return;
        double Struck(int distance, bool hidden = true)
        {
            var s = Fight(Assault, level, [Still(200 + distance, 200)]);
            Run(s, 0.1, 0.5);
            if (hidden) foreach (var _ in s.EnterStealth(0.5)) { }
            s.Handle(PresetWorldPoe2.UseOn(Slot(), s.MonsterId(0), 200 + distance, 200), 0.5);
            s.Handle(Release, 0.52);
            double t = 0.53;
            for (; t < 5 && Lost(s, 0) == 0; t += 0.01) s.Tick(t);
            return t;
        }
        double close = Struck(6);
        Assert.InRange(Struck(60), close - 0.02, close + 0.02);
        Assert.True(Struck(60, hidden: false) > Struck(6, hidden: false) + 0.3);
        Assert.InRange(Struck(110), close + 0.1, 4.9);
    }

    // The Shade's stab at 90 % of the weapon's speed; the backstab at the weapon's own. Both dash 60 cells.
    [Theory]
    [Trait("Confirms", Assault)]
    [Trait("Confirms", Extraction)]
    [InlineData(Assault, "ShadowAssaultShadeStabPlayer", 1, 0.9)]
    [InlineData(Assault, "ShadowAssaultShadeStabPlayer", 20, 0.9)]
    [InlineData(Extraction, "ShadowExtractionBackstabPlayer", 1, 1.0)]
    [InlineData(Extraction, "ShadowExtractionBackstabPlayer", 20, 1.0)]
    public void A_Shades_attack_has_its_own_pace_and_dash(string effect, string action, int level, double speed)
    {
        if (!Ready) return;
        var s = Fight(effect, level, [Still(206, 200)]);
        Run(s, 0.1, 0.5);
        var gem = Triggered(s, action);
        object use = WornStats.Call(s, "TriggeredUse", Slot(), gem, 0.5)!;
        object Of(string name) => use.GetType().GetProperty(name)!.GetValue(use)!;
        object clock = WornStats.Call(s, "PlayerAttackClock", Slot(), Of("Weapon"), Of("Combat"))!;
        double weapon = PresetWorldPoe2.Items[Base(1)].Weapon!.AttackMs / 1000.0;
        Assert.Equal(weapon / speed, (double)clock.GetType().GetProperty("Seconds")!.GetValue(clock)!, 2);
        Assert.Equal(60, InstanceSessionPoe2.DashRange(gem));
    }

    // Engulfed for six seconds: what comes later finds nothing to consume.
    [Theory]
    [Trait("Confirms", Extraction)]
    [InlineData(1)]
    [InlineData(20)]
    public void Darkness_engulfs_for_six_seconds_and_leaves_a_remnant_for_twelve(int level)
    {
        if (!Ready) return;
        InstanceSessionPoe2 Engulfed()
        {
            var s = Fight(Extraction, level, [Still(260, 200)]);
            Run(s, 0.1, 1);
            _ = s.Engulf(Slot(), 0, 1).Count();
            return s;
        }
        var late = Engulfed();
        WornStats.Call(late, "ConsumeEngulfed", 0, 7.05);
        Assert.Empty(late.Remnants);
        var early = Engulfed();
        WornStats.Call(early, "ConsumeEngulfed", 0, 6.95);
        Assert.Single(early.Remnants);
        Run(early, 6.95, 18.9);
        Assert.Single(early.Remnants);
        Run(early, 18.9, 19.1);
        Assert.Empty(early.Remnants);
    }

    // With two daggers the backstab deals 35 % less.
    [Fact]
    [Trait("Confirms", Extraction)]
    public void The_backstab_deals_less_with_two_weapons()
    {
        if (!Ready) return;
        double Backstab(params string[] wear)
        {
            var s = Fight(Extraction, 20, [Still(206, 200)], wear: wear);
            Run(s, 0.1, 0.5);
            return More(s, "ShadowExtractionBackstabPlayer", shade: true);
        }
        double less = Backstab(Base(1)) * 0.65;
        Assert.InRange(Backstab(Base(1), Base(1)), less - 0.5, less + 0.5);      // whole numbers
    }

    // What increases damage with Shades counts for what a Shade does, and for nothing the player does.
    [Theory]
    [InlineData(Assault, "ShadowAssaultShadeStabPlayer")]
    [InlineData(Extraction, "ShadowExtractionBackstabPlayer")]
    public void Damage_with_Shades_reaches_a_Shades_attack_alone(string effect, string action)
    {
        if (!Ready) return;
        double With(int percent, bool shade)
        {
            var s = Fight(effect, 20, [Still(206, 200)]);
            if (percent > 0) s.BonusPlayerStats["damage_with_shades_+%"] = percent;
            Run(s, 0.1, 0.5);
            return More(s, action, shade);
        }
        Assert.True(With(100, true) > With(0, true) * 1.3);
        Assert.Equal(With(0, false), With(100, false), 2);
    }

    // The effect as the session has it, not as the test's own table does.
    static Poe2Gems.Gem Triggered(InstanceSessionPoe2 s, string action) => ((Poe2Gems)typeof(InstanceSessionPoe2)
        .GetField("_gemTable", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(s)!).Triggered(action)!;

    // The mean damage of a triggered effect's first set as the server rolls it.
    static double More(InstanceSessionPoe2 s, string action, bool shade)
    {
        object use = WornStats.Call(s, "TriggeredUse", Slot(), Triggered(s, action), 0.5, 0, shade, null, null)!;
        var (min, max) = ((int, int))use.GetType().GetMethod("Damage", [typeof(int)])!.Invoke(use, [0])!;
        return (min + max) / 2.0;
    }

    // Two linked enemies: a quarter of the chaos damage with 20 % less, where 30 % and 49 % of the hit are gained as chaos.
    [Theory]
    [Trait("Confirms", Whispers)]
    [InlineData(1, 0.30)]
    [InlineData(20, 0.49)]
    public void Its_attacks_gain_their_share_as_chaos(int level, double chaos)
    {
        if (!Ready) return;
        double struck = 0, shared = 0;
        try
        {
            for (Seed = 0; Seed < 40; Seed++)
            {
                var s = Fight(Whispers, level, [Still(205, 200), Still(205, 215)], CharacterClass.Warrior, [Base(5)], "ArmourBreakerPlayer");
                s.BonusPlayerStats["damage_+%"] = 30_000;      // every type alike; so that whole numbers say enough
                Use(s, 1, 3, 5);
                Use(s, 3, 5, 5, slot: 1, target: 0);
                struck += Lost(s, 0);
                shared += Lost(s, 1);
            }
        }
        finally { Seed = 0; }
        double expected = chaos / (1 + chaos) * 0.25 * 0.8;
        Assert.True(struck > 40 * 200, $"{struck}");
        Assert.InRange(shared / struck, expected * 0.94, expected * 1.06);
    }

    // Both keep 60 of the Spirit.
    [Theory]
    [Trait("Confirms", "GrimBargainPlayer")]
    [Trait("Confirms", "CloakOfDarknessPlayer")]
    [InlineData("GrimBargainPlayer", 1)]
    [InlineData("GrimBargainPlayer", 20)]
    [InlineData("CloakOfDarknessPlayer", 1)]
    [InlineData("CloakOfDarknessPlayer", 20)]
    public void The_Darkness_auras_reserve_sixty_Spirit(string effect, int level)
    {
        if (!Ready) return;
        var s = Fight(effect, level, [Still(400, 400)]);
        Run(s, 0.1, 0.5);
        Assert.Equal(60, s.SpiritReserved);
    }

    // The explosion of the darkness reaches 18 round the enemy.
    [Fact]
    [Trait("Confirms", Extraction)]
    public void The_explosion_reaches_eighteen()
    {
        if (!Ready) return;
        int radius = (int)InstanceSessionPoe2.AreaCells(18);
        var s = Fight(Extraction, 1, [Still(206, 200), Still(206 + radius - 1, 200), Still(206, 200 + radius + 7)]);
        Run(s, 0.1, 0.5);
        _ = s.Engulf(Slot(), 0, 0.5).Count();
        Use(s, 0.5, 2.5, 6, target: 0);
        Assert.True(Lost(s, 1) > 0);
        Assert.Equal(0, Lost(s, 2));
    }
}
