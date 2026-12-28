using System.Reflection;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>The spells ordinary staves and wands grant, each through its weapon: worn, used, taken off
/// (InstanceSessionPoe2.WeaponSpells.cs).</summary>
public class WeaponGrantedSpellsPoe2Tests
{
    const string Staves = "Metadata/Items/Weapons/TwoHandWeapons/Staves/", Chiming = Staves + "FourStaff6", Sanctified = Staves + "FourStaff12",
        Primordial = "Metadata/Items/Weapons/OneHandWeapons/Wands/FourWand12";
    const uint Granted = Poe2StartingSkills.WeaponGrantedSkillId;

    static InstanceSessionPoe2 World(string weapon, params Poe2Monster[] monsters)
    {
        var s = Fight("IceNovaPlayer", 20, monsters, CharacterClass.Sorceress, [weapon]);
        s.CombatRules = true;
        WornStats.Set(s, "_random", new ItemWorldPoe2.Always(0.9999));
        s.CombatRandom = new ItemWorldPoe2.Always(0.9999);
        return s;
    }

    // A value of the granted skill at the level the weapon gives it.
    static int Stat(InstanceSessionPoe2 s, string effect, string stat)
    {
        uint row = s.PlayerSkills.Single(k => k.Id == Granted).EffectsPerLevelRow;
        var gem = Gem(effect);
        return gem.Effect.Sets![0].Stats.GetValueOrDefault(stat) + gem.Levels.Single(l => l.EffectsPerLevelRow == row).Combat!.Sets![0].Stats.GetValueOrDefault(stat);
    }

    static List<byte[]> UseGranted(InstanceSessionPoe2 s, double at, double until, int dx, int dy = 0, double hold = 0.05)
    {
        List<byte[]> sent = [.. s.Handle(PresetWorldPoe2.UseAt(Granted, dx, dy), at)];
        bool held = true;
        for (double t = at + 1 / 30.0; t < until; t += 1 / 30.0)
        {
            if (held && t >= at + hold) { held = false; sent.AddRange(s.Handle(Release, t)); }
            sent.AddRange(s.Tick(t));
        }
        return sent;
    }

    // The cursor moved while the button is held (C2S 0x1a8).
    static byte[] ReAim(int dx) => Convert.FromHexString($"01A800{dx:X8}{0:X8}{Granted:X8}");

    static void Spend(InstanceSessionPoe2 s, int mana, double now) =>
        typeof(InstanceSessionPoe2).GetMethod("SpentMana", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(s, [mana, now]);

    static int MaximumMana(InstanceSessionPoe2 s) => (int)typeof(InstanceSessionPoe2).GetField("_maximumMana", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(s)!;

    // "Buff grants {0}% more Spell damage per Stage", "Gains a Stage when you Spend a total of 50% of your Maximum Mana while in Area",
    // "Maximum 4 Stages"; one sigil; it ends with its duration.
    [Fact]
    public void Sigil_of_power_gives_more_spell_damage_with_each_stage()
    {
        if (!Ready) return;
        var s = World(Chiming, Still(204, 200, 100_000_000, level: 1));
        int each = Stat(s, "SigilOfPowerPlayer", "circle_of_power_spell_damage_+%_final_per_stage"), half = MaximumMana(s) / 2 + 1;
        double seconds = Stat(s, "SigilOfPowerPlayer", "base_skill_effect_duration") / 1000.0;
        Assert.InRange(each, 10, 15);
        double before = 0;
        double Hit(double at)
        {
            Use(s, at, at + 1.6, 4);
            double lost = Lost(s, 0, 100_000_000) - before;
            before += lost;
            return lost;
        }
        double plain = Hit(1);
        Assert.True(plain > 100, $"{plain}");
        UseGranted(s, 3, 4, 5);
        var sigil = Assert.Single(s.SigilsOfPower);
        Assert.Equal(((205, 200), 1), (sigil.Cell, sigil.Stage));
        Assert.InRange(Hit(4) - plain * (1 + each / 100.0), -1.01, 1.01);
        Spend(s, half - 2, 5.7);
        Assert.Equal(1, s.SigilsOfPower[0].Stage);
        Spend(s, 2, 5.7);
        Assert.Equal(2, s.SigilsOfPower[0].Stage);
        Assert.InRange(Hit(5.8) - plain * (1 + 2 * each / 100.0), -1.01, 1.01);
        for (int k = 0; k < 5; k++) Spend(s, half, 7.5);
        Assert.Equal(4, s.SigilsOfPower[0].Stage);
        Assert.InRange(Hit(7.6) - plain * (1 + 4 * each / 100.0), -1.01, 1.01);
        Run(s, 9.3, 4 + seconds + 0.5);
        Assert.Empty(s.SigilsOfPower);
        Assert.InRange(Hit(4.6 + seconds) - plain, -1.01, 1.01);
    }

    [Fact]
    public void Sigil_of_power_helps_only_who_stands_in_it_and_goes_with_the_staff()
    {
        if (!Ready) return;
        double Hit(int dx, bool worn = true)
        {
            var s = World(Chiming, Still(204, 200, 100_000_000, level: 1));
            UseGranted(s, 1, 2, dx);
            Assert.Single(s.SigilsOfPower);
            if (dx > 40) Spend(s, MaximumMana(s) * 2, 2);
            if (dx > 40) Assert.Equal(1, s.SigilsOfPower[0].Stage);
            if (!worn)
            {
                s.Arrange("wear", 2, Sanctified);
                Run(s, 2, 2.2);
                Assert.Empty(s.SigilsOfPower);
            }
            Use(s, 2.2, 4, 4);
            return Lost(s, 0, 100_000_000);
        }
        double far = Hit(45);
        Assert.True(far > 100, $"{far}");
        Assert.True(Hit(5) > far);
        Assert.InRange(Hit(5, worn: false) - far, -1.01, 1.01);
    }

    // "Channel a debilitating hex that Withers enemies in the area": one Withered each 0.25 s, for the level's time, up to ten.
    [Fact]
    public void Wither_withers_the_area_while_it_is_channelled()
    {
        if (!Ready) return;
        int radius = (int)InstanceSessionPoe2.AreaCells(25);
        var s = World(Primordial, Still(240, 200, level: 1), Still(240, 200 + radius + 10, level: 1));
        double seconds = Stat(s, "WitherPlayer", "active_skill_withered_base_duration_ms") / 1000.0;
        Assert.InRange(seconds, 2, 3.5);
        UseGranted(s, 1, 2.1, 40, hold: 5);
        Assert.InRange(s.MonsterWithered(0, 2.1), 3, 5);
        Assert.Equal(0, s.MonsterWithered(1, 2.1));
        Run(s, 2.1, 6);
        Assert.InRange(s.MonsterWithered(0, 6), (int)(seconds / 0.25) - 2, 10);
        s.Handle(Release, 6);
        Run(s, 6, 6.2);
        Assert.Null(s.WitherArea);
        int left = s.MonsterWithered(0, 6.2);
        Run(s, 6.2, 6.6);
        Assert.True(s.MonsterWithered(0, 6.6) < left);
        Run(s, 6.6, 6.2 + seconds + 0.2);
        Assert.Equal(0, s.MonsterWithered(0, 6.2 + seconds + 0.2));
    }

    // The area goes to the aim at 18 cells a second.
    [Fact]
    public void Withers_area_follows_the_aim_slowly()
    {
        if (!Ready) return;
        var s = World(Primordial, Still(420, 420, level: 1));
        s.Handle(PresetWorldPoe2.UseAt(Granted, 40, 0), 1);
        Run(s, 1.01, 2);
        Assert.Equal((240, 200), s.WitherArea);
        s.Handle(ReAim(-40), 2);
        Run(s, 2.01, 3.05);
        Assert.InRange(s.WitherArea!.Value.X, 240 - 18 * 1.3, 240 - 18 * 0.7);
        Run(s, 3.05, 8);
        Assert.Equal((160, 200), s.WitherArea);
    }
}
