using GameServer.Core.Accounts;
using System.Reflection;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Devour: a corpse or a cullable enemy, eaten where she stands or after a leap; nothing on a healthy one.</summary>
public class DevourPoe2Tests
{
    const string Effect = "WyvernDevourPlayer";
    const int Hurt = 1000;      // a 200th of Life and less: in culling range

    static object Field(InstanceSessionPoe2 s, string name) =>
        typeof(InstanceSessionPoe2).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(s)!;

    static InstanceSessionPoe2 World(int level, params (int X, int Y, int Left)[] monsters)
    {
        var s = Fight(Effect, level, [.. monsters.Select(m => Still(m.X, m.Y))], CharacterClass.Druid);
        s.CombatRules = true;       // life regenerates only with them
        var life = (IList<int>)Field(s, "_monsterLife");
        for (int i = 0; i < monsters.Length; i++) life[i] = monsters[i].Left;
        WornStats.Set(s, "_playerLife", 1);
        return s;
    }

    static int Restores(int level) => Gem(Effect).At(level)!.Combat!.Sets![0].Stats["wyvern_devour_life_restoration"];
    static bool Acts(List<(double At, byte[] Message)> sent) => sent.Any(m => m.Message[0] == 0x01 && m.Message[1] == 0xc8);

    [Fact]
    public void A_healthy_monster_is_no_target()
    {
        if (!Ready) return;
        var s = World(1, (212, 200, Life));
        Assert.False(Acts(Use(s, 1, 3, 12, target: 0)));
        Assert.Equal(Life, s.MonsterLife(0));
        Assert.Equal(Poe2ShapeShiftForm.Human, s.Form);
    }

    // Clicked on a healthy enemy beside a corpse the action names the corpse: on the enemy the client does not start it (live 2026-12-28).
    [Fact]
    public void Beside_a_healthy_monster_its_action_is_on_the_corpse()
    {
        if (!Ready) return;
        var s = World(1, (212, 200, Life), (213, 201, 0));
        var action = Convert.ToHexString(Use(s, 1, 1.1, 12, target: 0).Single(m => m.Message[0] == 0x01 && m.Message[1] == 0xc8).Message);
        Assert.Contains(s.MonsterId(1).ToString("X8"), action);
        Assert.DoesNotContain(s.MonsterId(0).ToString("X8"), action);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_near_enemy_in_culling_range_is_eaten_without_a_leap_or_a_slam(int level)
    {
        if (!Ready) return;
        var s = World(level, (212, 200, Hurt), (214, 200, Life));
        var from = s.Walk.Cell(1);
        Assert.True(Acts(Use(s, 1, 4, 12, target: 0)));
        Assert.Equal(0, s.MonsterLife(0));
        Assert.Equal(Life, s.MonsterLife(1));
        Assert.Equal(from, s.Walk.Cell(4));
        Assert.Equal(1, s.Charges(ChargeTypePoe2.Power, 4));
        Assert.Equal(Poe2ShapeShiftForm.Wyvern, s.Form);
        Assert.InRange(s.PlayerLife - 1, Restores(level) - 1, Restores(level));
    }

    // Its slam is an area of a melee skill: a melee hit (Rage I: "Gain 3 Rage on Melee Hit").
    [Theory]
    [InlineData("SupportRagePlayer", 3)]
    [InlineData(null, 0)]
    public void The_slam_of_its_leap_gains_the_Rage_of_a_melee_hit(string? support, int rage)
    {
        if (!Ready) return;
        var s = SkillsEastWorldPoe2.Supported([Effect], support, 1, 1, Still(236, 200));
        ((IList<int>)Field(s, "_monsterLife"))[0] = Hurt;
        Assert.True(Acts(Use(s, 1, 2.5, 36, target: 0)));
        Assert.Equal(0, s.MonsterLife(0));
        Assert.Equal(rage, s.CurrentRage);
    }

    [Theory]
    [InlineData(1, 8)]
    [InlineData(20, 55)]
    public void It_costs_its_mana_when_it_starts(int level, int mana)
    {
        if (!Ready) return;
        int Spent(int left)
        {
            var s = World(level, (212, 200, left));
            s.Arrange("mana", 0.5, "off");
            int before = s.PlayerMana;
            s.Handle(PresetWorldPoe2.UseOn(Slot(), s.MonsterId(0), 212, 200), 1);
            return before - s.PlayerMana;
        }
        Assert.Equal(mana, Spent(Hurt));
        Assert.Equal(0, Spent(Life));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_far_corpse_is_leapt_to_and_two_more_near_it_are_eaten(int level)
    {
        if (!Ready) return;
        var s = World(level, (250, 200, 0), (253, 200, 0), (250, 204, 0), (246, 200, 0), (247, 203, Life));
        Use(s, 1, 4, 50, target: 0);
        Assert.InRange(s.Walk.Cell(4).X, 243, 244);          // 6.44 cells before it
        Assert.True(s.MonsterLife(4) < Life);
        Assert.Equal(3, s.Charges(ChargeTypePoe2.Power, 4));
        Assert.InRange(s.PlayerLife - 1, 3 * Restores(level) - 1, 3 * Restores(level));
        Assert.Equal(3, ((ICollection<int>)Field(s, "_usedCorpses")).Count);
    }

    [Fact]
    public void Beyond_sixty_cells_it_does_not_start()
    {
        if (!Ready) return;
        var s = World(1, (261, 200, 0));
        Assert.False(Acts(Use(s, 1, 3, 61, target: 0)));
    }
}
