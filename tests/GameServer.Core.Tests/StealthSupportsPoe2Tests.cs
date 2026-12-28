using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit.Abstractions;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>The supports of skills that grant Stealth, spend Darkness (InstanceSessionPoe2.StealthSupports.cs) or create Sand Disks
/// (InstanceSessionPoe2.SandDisks.cs), each with and without it. Stealth comes from Bloodstalker.</summary>
public class StealthSupportsPoe2Tests(ITestOutputHelper output)
{
    const string Stalker = "BloodstalkerPlayer", Strike = "BoneshatterPlayer", Disk = "SandDiskPlayer";

    static uint Support(string name) => PresetWorldPoe2.Gems.Gems.Where(g => g.Kind == Poe2Gems.SupportKind && g.Name == name)
        .OrderByDescending(g => g.SupportData is { CraftingLevel: > 0 }).First().Hash;

    static Poe2Monster Plain(int x, int armour = 0) =>
        new("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 60, new MonsterObjectPoe2(x, 200, Life, MonsterObjectPoe2.BaseComponents)) { LevelStats = new(60, 1000, 0, 0, 0, 0, armour) };

    // The skill with its supports, each at its level; rolls that are always the middle.
    static InstanceSessionPoe2 With(string effect, int level, (string Name, int Level)[] supports, Poe2Monster[] monsters, params (string Stat, int Value)[] stats)
    {
        List<SavedGem> gems = [new(Gem(effect).Hash, level, 0), .. supports.Select((u, k) => new SavedGem(Support(u.Name), u.Level, 0, k))];
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Warrior, gems, monsters, random: new Random(1));
        s.PlayerClips = PresetWorldPoe2.Clips;
        s.CombatRules = true;
        s.CombatRandom = new Middle();
        WornStats.Set(s, "_random", new Middle());
        s.BonusPlayerStats["critical_strike_chance_+%"] = -1000;
        s.BonusPlayerStats["global_always_hit"] = 1;
        s.BonusPlayerStats["attack_minimum_added_physical_damage"] = s.BonusPlayerStats["attack_maximum_added_physical_damage"] = 5000;   // or the rounding shows
        foreach (var (stat, value) in stats) s.BonusPlayerStats[stat] = value;
        Assert.True(s.Arrange("wear", 0.01, PlayerStatBenchPoe2.BaseOf(5)).Result.Ok);
        s.Arrange("mana", 0.01, "on");
        Run(s, 0.1, 0.9);
        return s;
    }

    sealed class Middle() : SteadyRandom(0)
    {
        public override int Next(int maxValue) => maxValue / 2;
        public override int Next(int minValue, int maxValue) => minValue + (maxValue - minValue) / 2;
        public override double NextDouble() => 0.5;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Conceal_gives_ten_Darkness_on_entering_Stealth(int level)
    {
        if (!Ready) return;
        int[] Enter(params (string, int)[] supports)
        {
            var s = With(Stalker, level, supports, [Plain(400)]);
            var had = new List<int>();
            void Hide(double t) { _ = s.Stalk(Slot(), t).Count(); Assert.True(s.InStealth); had.Add(s.CurrentDarkness); }
            Hide(1);
            Hide(1.1);   // in Stealth already
            _ = s.BreakStealth(1.2).Count();
            Hide(1.3);
            return [.. had];
        }
        Assert.Equal([0, 0, 0], Enter());
        Assert.Equal([10, 10, 20], Enter(("Conceal", 1)));
        SupportProof.Of("Conceal", "support_enter_shadow_gain_darkness_on_entering_stealth");
    }

    [Fact]
    public void Deatheater_eats_as_the_player_enters_Stealth()
    {
        if (!Ready) return;
        int Eaten(params (string, int)[] supports)
        {
            var s = With(Stalker, 1, supports, [Still(205, 200, 10), Still(210, 200, 10), Plain(400)]);
            for (int i = 0; i < 2; i++) _ = s.DamageMonsterQuietly(i, 10, 0.95).Count();
            _ = s.Stalk(Slot(), 1).Count();
            return ((HashSet<int>)SkillsEastWorldPoe2.Field(s, "_usedCorpses")!).Count;
        }
        Assert.Equal((0, 2), (Eaten(), Eaten(("Deatheater", 1))));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Explosive_Retreat_leaves_a_bomb_of_two_seconds(int level)
    {
        if (!Ready) return;
        (double Near, double Far, double Early) Enter(params (string, int)[] supports)
        {
            // 1.5 metres are 13.8 cells.
            var s = With(Stalker, level, supports, [Plain(205), Plain(240)]);
            _ = s.Stalk(Slot(), 1).Count();
            Run(s, 1, 2.97);
            double early = Lost(s, 0);
            Run(s, 2.97, 3.1);
            return (Lost(s, 0), Lost(s, 1), early);
        }
        Assert.Equal((0.0, 0.0, 0.0), Enter());
        var with = Enter(("Explosive Retreat", 1));
        output.WriteLine($"level {level}: {with}");
        Assert.True(with.Near > 0);
        Assert.Equal((0.0, 0.0), (with.Far, with.Early));
        Assert.True(PresetWorldPoe2.Gems.Triggered("TriggeredExplosiveRetreatPlayer")!.Is("Detonator"));
        SupportProof.Of("Explosive Retreat", "support_trigger_destructive_escape_on_entering_stealth");
    }

    [Fact]
    public void Beguiling_Shades_gives_a_Shade_for_the_detection()
    {
        if (!Ready) return;
        // The monster finds the player; when, and whether the Shade stands then.
        (double At, int Shades) Found(params (string, int)[] supports)
        {
            var s = With(Stalker, 1, supports, [Plain(230)]);
            _ = s.Stalk(Slot(), 1).Count();
            Assert.Single(s.Shades(1));
            for (double t = 1; t < 7; t += 1 / 60.0) { s.Tick(t); if (!s.InStealth) return (t - 1, s.Shades(t).Count); }
            return (double.NaN, -1);
        }
        double detected = InstanceSessionPoe2.DetectionGraceSeconds + (1 - InstanceSessionPoe2.DetectionStart) * InstanceSessionPoe2.DetectionSeconds;
        var plain = Found();
        Assert.Equal(detected, plain.At, 0.06);
        Assert.Equal(1, plain.Shades);
        var with = Found(("Beguiling Shades", 1));
        // A second without detection, then it starts anew; no second Shade is there to give.
        Assert.Equal(plain.At + 1 + (1 - InstanceSessionPoe2.DetectionStart) * InstanceSessionPoe2.DetectionSeconds, with.At, 0.08);
        Assert.Equal(0, with.Shades);
        SupportProof.Of("Beguiling Shades", "support_sacrificial_shades_detection_immunity_ms");
    }

    // One melee attack with so much Darkness: what it dealt, and what Darkness and Rage it left at once.
    static (double Damage, int Darkness, int Rage) Attack(int darkness, bool hidden, (string, int)[] supports, params (string, int)[] stats)
    {
        var s = With(Strike, 1, supports, [Plain(205)], stats);
        _ = s.GainDarkness(darkness, 1).Count();
        Assert.Equal(supports.Length == 0 ? 0 : darkness, s.CurrentDarkness);
        if (hidden) _ = s.EnterStealth(1).Count();
        var c = s.MonsterCell(0, 1);
        s.Handle(PresetWorldPoe2.UseOn(Slot(), s.MonsterId(0), c.X, c.Y), 1);
        var left = (s.CurrentDarkness, s.CurrentRage);
        for (double t = 1.02; t < 4 && Lost(s, 0) == 0; t += 1 / 60.0) s.Tick(t);
        return (Lost(s, 0), left.CurrentDarkness, left.CurrentRage);
    }

    [Fact]
    public void Dark_Torture_pays_thirty_Darkness_to_attack_as_from_Stealth()
    {
        if (!Ready) return;
        (string, int)[] torture = [("Dark Torture", 1)];
        var plain = Attack(0, false, []);
        Assert.True(plain.Damage > 0);
        // All of it or nothing.
        var poor = Attack(29, false, torture);
        Assert.Equal((29, 1.0), (poor.Darkness, Math.Round(poor.Damage / plain.Damage, 3)));
        // 2 % more for each of the 30, which count as 21.
        var paid = Attack(30, false, torture);
        Assert.Equal(0, paid.Darkness);
        Assert.Equal(1.42, paid.Damage / plain.Damage, 0.01);
        Assert.Equal(1.42, Attack(30, true, torture).Damage / plain.Damage, 0.01);
        // It is Ambushing.
        (string, int) ambushing = ("ambushing_skill_damage_+%", 100);
        Assert.Equal(1.0, Attack(29, false, torture, ambushing).Damage / plain.Damage, 0.01);
        Assert.Equal(2 * 1.42, Attack(30, false, torture, ambushing).Damage / plain.Damage, 0.02);
        SupportProof.Of("Dark Torture", "support_dark_torture_darkness_cost", "skill_count_as_consuming_darkness_amount_+%_final");
    }

    [Fact]
    public void Inner_Rage_turns_the_Darkness_consumed_into_Rage()
    {
        if (!Ready) return;
        Assert.Equal(0, Attack(0, true, []).Rage);
        Assert.Equal((0, 20), (Attack(20, true, [("Inner Rage", 1)]).Darkness, Attack(20, true, [("Inner Rage", 1)]).Rage));
        Assert.Equal((20, 0), (Attack(20, false, [("Inner Rage", 1)]).Darkness, Attack(20, false, [("Inner Rage", 1)]).Rage));
        // As it counts: 30 % less with Dark Torture.
        Assert.Equal(21, Attack(30, false, [("Inner Rage", 1), ("Dark Torture", 1)]).Rage);
        SupportProof.Of("Inner Rage", "support_deaths_fury_gain_x%_of_darkness_consumed_as_rage");
    }

    // One turn of a Sand Disk under the monster.
    static InstanceSessionPoe2 Turn((string, int)[] supports, int armour)
    {
        var s = With(Disk, 1, supports, [Plain(205, armour)]);
        var use = WornStats.Call(s, "TriggeredUse", Slot(), Gem(Disk), 1.0, 0, false, null, null);
        Assert.NotNull(use);
        WornStats.Call(s, "MakeDisks", use, 0, (205, 200), 0.0, 1.0);
        s.Tick(1.001);
        Assert.True(Lost(s, 0) > 0);
        return s;
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(40, 2843)]
    public void Eroding_Sands_makes_Sand_Disks_break_armour(int level, int amount)
    {
        if (!Ready) return;
        int Broken(params (string, int)[] supports) =>
            ((IReadOnlyDictionary<int, int>)SkillsEastWorldPoe2.Field(Turn(supports, 1_000_000), "_armourBroken")!).GetValueOrDefault(0);
        Assert.Equal(0, Broken());
        Assert.Equal(3 * amount, Broken(("Eroding Sands", level)));   // three times as much from a normal monster
        SupportProof.At("Eroding Sands", level, ["support_sand_disk_break_X_armour_on_hit"]);
    }

    [Fact]
    public void Sandstorm_adds_three_tenths_as_lightning_to_Sand_Disks()
    {
        if (!Ready) return;
        double Dealt(params (string, int)[] supports) => Lost(Turn(supports, 0), 0);
        Assert.Equal(1.3, Dealt(("Sandstorm", 1)) / Dealt(), 0.01);
        SupportProof.Of("Sandstorm", "sand_disk_non_skill_physical_damage_%_to_gain_as_lightning", "supported_sand_disks_are_imbued_with_lightning");
    }
}
