using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>The player's hit that beats a boss who cannot die (the Risen King) lays nothing on what still stands there; each
/// case beside the same hit on him while he fights.</summary>
public class BossBeatenPoe2Tests
{
    static bool Data => Ready && Protocol.Poe2Build.Is100;

    internal static InstanceSessionPoe2 Boss(InstanceSessionPoe2 s, bool beaten)
    {
        foreach (string stat in new[] { "maim_on_hit_%", "spells_chance_to_hinder_on_hit_%" }) s.BonusPlayerStats[stat] = 100;
        s.BonusPlayerStats["inflict_impale_X_times_on_hit"] = 1;
        s.OverrideBoss("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", new() { Immobile = true, CannotDie = true, Phases = [new("one") { Moves = [] }] });
        Call(s, "ArriveBosses");
        if (beaten) SetLife(s, 0, 5);
        return s;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_attack_that_beats_a_boss_lays_nothing_on_him(bool beaten)
    {
        if (!Data) return;
        var s = Boss(InFight("GaleStrikePlayer", 20, 1, Still(206, 200)), beaten);      // Wind Blast dazes
        Use(s, 1, 3, monsters: 1);
        Assert.Equal(beaten, s.MonsterLife(0) == 1);
        Assert.Equal((!beaten, !beaten, !beaten), (s.MonsterDazed(0, 3), s.MonsterMaimed(0, 3) < 1, s.MonsterImpales(0, 3).Count > 0));
        if (beaten) Assert.Empty(s.BuffsOn(s.MonsterId(0)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_spell_that_beats_a_boss_lays_nothing_on_him(bool beaten)
    {
        if (!Data) return;
        var world = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Sorceress, [new(Gem("IceNovaPlayer").Hash, 10, 0)], [Still(206, 200)]);
        world.Arrange("mana", 0.01, "on");
        var s = Boss(world, beaten);
        Use(s, 1, 3, monsters: 1);
        Assert.Equal((beaten, !beaten), (s.MonsterLife(0) == 1, s.MonsterHindered(0, 3) < 1));
        if (beaten) Assert.Empty(s.BuffsOn(s.MonsterId(0)));
    }

    // Anvil's Weight.
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void A_hit_that_beats_a_boss_breaks_none_of_his_armour(bool spell, bool beaten)
    {
        if (!Data) return;
        var armoured = Still(206, 200) with { LevelStats = new(60, 1000, 0, 0, 0, 0, 1000) };
        var world = spell ? PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Sorceress, [new(Gem("IceNovaPlayer").Hash, 10, 0)], [armoured])
            : InFight("GaleStrikePlayer", 20, 1, armoured);
        world.Arrange("mana", 0.01, "on");
        world.BonusPlayerStats["armour_break_damage_%_dealt_as_armour_break"] = 100;
        var s = Boss(world, beaten);
        Use(s, 1, 3, monsters: 1);
        Assert.Equal((beaten, beaten), (s.MonsterLife(0) == 1, s.MonsterArmour(0, 3) == 1000));
        if (beaten) Assert.Empty(s.BuffsOn(s.MonsterId(0)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_blow_that_beats_a_boss_does_not_stun_him(bool beaten)
    {
        if (!Data) return;
        var s = Boss(InFight("GaleStrikePlayer", 20, 1, Still(206, 200, 1000)), false);
        Call(s, "DamageMonster", 0, beaten ? 100_000 : 999, 1.0, 500);
        Assert.Equal((1, !beaten), (s.MonsterLife(0), s.MonsterHeavyStunned(0, 1.1)));
    }
}
