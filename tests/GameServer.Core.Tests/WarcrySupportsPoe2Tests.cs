using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>A warcry's cooldown, what bypasses it, and the supports of warcries with the real gem data
/// (InstanceSessionPoe2.WarcrySupports.cs).</summary>
public class WarcrySupportsPoe2Tests
{
    static bool Ready => PresetWorldPoe2.Ready && Protocol.Poe2Build.Is100;
    static Poe2Gems.Gem Gem(string name) => PresetWorldPoe2.Gems.Gems.First(g => g.Name == name);
    static uint Cry => InstanceGemsPoe2.GemSkillId(0);

    static InstanceSessionPoe2 World(string cry, string[] supports, int monsters = 1, MonsterRarity rarity = MonsterRarity.Normal, int away = 210)
    {
        List<SavedGem> gems = [new(Gem(cry).Hash, 20, 0), .. supports.Select((n, k) => new SavedGem(Gem(n).Hash, 1, 0, k))];
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Warrior, gems, [.. Enumerable.Range(0, monsters).Select(k => new Poe2Monster(
            "Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 60,
            new MonsterObjectPoe2(away, 200 + k, 100_000_000, MonsterObjectPoe2.BaseComponents) { Rarity = rarity }) { LevelStats = new(60, 1000, 0, 0, 0, 0, 0) })]);
        s.Arrange("mana", 0.01, "on");
        s.CombatRules = true;
        s.Tick(0.1);
        return s;
    }

    static bool Uses(InstanceSessionPoe2 s, double t)
    {
        s.Tick(t);
        return s.Handle(PresetWorldPoe2.UseAt(Cry, 5, 0), t).Count > 0;
    }

    static double Rage(InstanceSessionPoe2 s) => (int)typeof(InstanceSessionPoe2).GetField("_rage", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(s)!;
    static void GiveRage(InstanceSessionPoe2 s, int amount, double t) => WornStats.Set(s, "_rage", amount);

    [Fact]
    public void A_warcry_has_its_cooldown_and_an_endurance_charge_bypasses_it()
    {
        if (!Ready) return;
        var s = World("Infernal Cry", []);
        Assert.True(Uses(s, 1));
        Assert.False(Uses(s, 5));
        s.GainCharges(ChargeTypePoe2.Endurance, 2, 5);
        Assert.True(Uses(s, 5));
        Assert.Equal(1, s.Charges(ChargeTypePoe2.Endurance, 5));
        Assert.True(Uses(s, 7));
        Assert.Equal(0, s.Charges(ChargeTypePoe2.Endurance, 7));
        // The 8 s began again with the last of them.
        Assert.False(Uses(s, 14.9));
        s.GainCharges(ChargeTypePoe2.Endurance, 1, 15.1);
        Assert.True(Uses(s, 15.1));
        Assert.Equal(1, s.Charges(ChargeTypePoe2.Endurance, 15.1));      // free again: none taken
    }

    [Fact]
    public void A_warcry_without_a_bypass_type_waits()
    {
        if (!Ready) return;
        var s = World("Whispers of the Damned", []);
        s.GainCharges(ChargeTypePoe2.Endurance, 2, 0.5);
        Assert.True(Uses(s, 1));
        Assert.False(Uses(s, 5));
        Assert.True(Uses(s, 7.1));
        Assert.Equal(2, s.Charges(ChargeTypePoe2.Endurance, 7.1));
    }

    [Theory]
    [InlineData("Enraged Warcry I", 20)]
    [InlineData("Enraged Warcry II", 15)]
    public void Enraged_warcry_takes_rage_instead(string support, int rage)
    {
        if (!Ready) return;
        var s = World("Infernal Cry", [support]);
        s.GainCharges(ChargeTypePoe2.Endurance, 2, 0.5);
        Assert.True(Uses(s, 1));
        WornStats.Set(s, "_rageHeldUntil", 100.0);                      // none lost meanwhile
        GiveRage(s, rage - 1, 2);
        Assert.False(Uses(s, 2));                                       // the charges do not count any more
        GiveRage(s, rage + 3, 2);
        Assert.True(Uses(s, 2));
        Assert.Equal(3, Rage(s));
        Assert.Equal(2, s.Charges(ChargeTypePoe2.Endurance, 2));
        SupportProof.Of(support, InstanceSessionPoe2.RageBypassStat);
    }

    [Theory]
    [InlineData(3, 4)]        // some power, less than 5: the least
    [InlineData(10, 8)]
    [InlineData(14, 8)]
    public void Raging_cry_gives_rage_for_the_power_counted(int monsters, int rage)
    {
        if (!Ready) return;
        var (plain, s) = (World("Infernal Cry", [], monsters), World("Infernal Cry", ["Raging Cry"], monsters));
        Assert.True(Uses(plain, 1) && Uses(s, 1));
        Assert.Equal((0, rage), (Rage(plain), Rage(s)));
        var alone = World("Infernal Cry", ["Raging Cry"], 0);
        Uses(alone, 1);
        Assert.Equal(0, Rage(alone));
        SupportProof.Of("Raging Cry", "warcry_grant_X_rage_per_5_power");
    }

    [Theory]
    [InlineData(MonsterRarity.Normal, 30)]
    [InlineData(MonsterRarity.Magic, 26)]      // 25.5
    [InlineData(MonsterRarity.Rare, 21)]
    [InlineData(MonsterRarity.Unique, 15)]
    public void Exposing_cry_lowers_the_elemental_resistances_of_what_it_hits(MonsterRarity rarity, int lower)
    {
        if (!Ready) return;
        var (plain, s) = (World("Seismic Cry", [], rarity: rarity), World("Seismic Cry", ["Exposing Cry"], rarity: rarity));
        Assert.True(Uses(plain, 1) && Uses(s, 1));
        Assert.True(plain.MonsterLife(0) < 100_000_000);
        foreach (var element in new[] { Poe2SkillKinds.Element.Fire, Poe2SkillKinds.Element.Cold, Poe2SkillKinds.Element.Lightning })
        {
            double without = plain.MonsterTakenMore(0, element, 1.5);
            Assert.Equal(without + lower / 100.0, s.MonsterTakenMore(0, element, 1.5), 6);
            Assert.Equal(without + lower / 100.0, s.MonsterTakenMore(0, element, 5.9), 6);
            Assert.Equal(without, s.MonsterTakenMore(0, element, 6.1), 6);
        }
        foreach (var other in new[] { Poe2SkillKinds.Element.Physical, Poe2SkillKinds.Element.Chaos })
            Assert.Equal(plain.MonsterTakenMore(0, other, 1.5), s.MonsterTakenMore(0, other, 1.5), 6);
        Assert.Contains("exposure_fire", s.BuffsOn(s.MonsterId(0)));
        SupportProof.Of("Exposing Cry", "all_exposure_on_hit_for_duration_ms");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_cry_that_beats_a_boss_does_not_expose_him(bool beaten)
    {
        if (!Ready) return;
        var s = World("Seismic Cry", ["Exposing Cry"], rarity: MonsterRarity.Unique);
        s.OverrideBoss("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", new() { Immobile = true, CannotDie = true, Phases = [new("one") { Moves = [] }] });
        WornStats.Call(s, "ArriveBosses");
        if (beaten) WornStats.SetMonsterLife(s, 0, 5);
        Assert.True(Uses(s, 1));
        Assert.Equal((beaten, beaten ? 0 : 15), (s.MonsterLife(0) == 1, s.MonsterExposure(0, Poe2DamageType.Fire, 1.5)));
    }

    [Fact]
    public void A_warcry_without_a_hit_exposes_nothing()
    {
        if (!Ready) return;
        var s = World("Infernal Cry", ["Exposing Cry"]);
        Uses(s, 1);
        Assert.Equal(0, s.MonsterExposure(0, Poe2DamageType.Fire, 1.5));
    }

    [Fact]
    public void A_warcrys_area_takes_its_supports()
    {
        if (!Ready) return;
        // Corrupting Cry I has 30 % less area: sqrt(0.7) of the radius of 40 (36.8 cells).
        int away = 200 + (int)(InstanceSessionPoe2.AreaCells(40) - 2);
        var (plain, less) = (World("Infernal Cry", [], away: away), World("Infernal Cry", ["Corrupting Cry I"], away: away));
        Uses(plain, 1); Uses(less, 1);
        Assert.Equal((1, 0), (plain.EmpoweredAttacks, less.EmpoweredAttacks));
        var close = World("Infernal Cry", ["Corrupting Cry I"], away: 200 + (int)(InstanceSessionPoe2.AreaCells(40) * Math.Sqrt(0.7) - 2));
        Uses(close, 1);
        Assert.Equal(1, close.EmpoweredAttacks);
    }
}
