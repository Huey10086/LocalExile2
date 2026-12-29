using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit;

namespace GameServer.Core.Tests;

/// <summary>Arctic Howl: it freezes what is primed, and empowers attacks and allies with cold only when something is frozen.</summary>
public class ArcticHowlPoe2Tests
{
    const int Life = 4000;         // its freeze threshold too, without the variety's poise in the test data

    static bool Ready => PresetWorldPoe2.Ready
        && Howl is { } howl && howl.At(20)?.Combat?.Sets?[0].Stats?.ContainsKey("wolf_warcry_empowered_attack_cold_damage_min_per_5_power_up_to_cap") == true;

    static Poe2Gems.Gem? Howl => PresetWorldPoe2.Gems.Gems.FirstOrDefault(g => g.Name == "Arctic Howl" && g.Kind == Poe2Gems.SkillKind);

    // Arctic Howl, a slam and a cold spell, a talisman in hand; one monster of a low freeze threshold beside the player.
    static InstanceSessionPoe2 World(int level = 20, string? support = null)
    {
        SavedGem Gem(string name, int level, int slot) => new(PresetWorldPoe2.Gems.Gems.First(g => g.Name == name && g.Kind == Poe2Gems.SkillKind).Hash, level, slot);
        List<Poe2Monster> monsters = [new("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 20,
            new MonsterObjectPoe2(208, 200, Life, MonsterObjectPoe2.BaseComponents) { Rarity = MonsterRarity.Normal })];
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Warrior,
            [Gem("Arctic Howl", level, 0), Gem("Furious Slam", 1, 1), Gem("Ice Nova", 3, 2),
                .. support is null ? Array.Empty<SavedGem>() : [new SavedGem(PresetWorldPoe2.Gems.Gems.First(g => g.Name == support).Hash, 1, 0, 0)]], monsters);
        s.StunBar = s.GroundEffectsEnabled = true;
        s.Arrange("wear", 0.01, PresetWorldPoe2.Items.Values.Where(t => t.Wieldable == 26 && Poe2Items.IsGearBase(t) && Item.CanSerialize(t.Components))
            .OrderBy(t => t.DropLevel).ThenBy(t => t.Row).First().Id);
        SceneSetup.SecondTalisman(s, 0, 0.01);     // the howl is the wolf's, Furious Slam the bear's
        s.Arrange("mana", 0.01, "on");
        return s;
    }

    static double Use(InstanceSessionPoe2 s, byte slot, double at, double seconds, Func<double, bool>? until = null)
    {
        var to = s.MonsterCell(0, at);       // Ice Nova knocks it back: stay beside it
        s.Arrange("tp", at, $"{to.X - 8}", $"{to.Y}");
        s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(slot), 5, 0), at);
        s.Handle(Convert.FromHexString("01AC00"), at + 0.05);
        double t = at + 0.05;
        for (; t < at + seconds; t += 1 / 30.0)
        {
            s.Tick(t);
            if (until?.Invoke(t) == true) break;
        }
        return t;
    }

    // Ice Novas until the monster is primed for freeze; when that is.
    static double Prime(InstanceSessionPoe2 s)
    {
        double t = 1;
        while (!s.MonsterPrimedForFreeze(0, t) && t < 60) t = Use(s, 2, t, 1.2, at => s.MonsterPrimedForFreeze(0, at)) + 0.02;
        Assert.True(s.MonsterPrimedForFreeze(0, t));
        Assert.False(s.IsMonsterFrozen(0, t));
        return t;
    }

    // The client names the player's own object with her cell: the action stays there. At twice the cell the client starts none.
    [Fact]
    public void On_herself_the_howl_is_aimed_at_her_own_cell()
    {
        if (!Ready) return;
        var s = World();
        var (x, y) = s.Walk.Cell(1);
        var sent = s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), InstanceSessionPoe2.DefaultPlayerId, x, y), 1);
        string action = Convert.ToHexString(Assert.Single(sent, m => m[0] == 0x01 && m[1] == 0xc8));
        string cell = $"{0x8000 | x:X4}{0x8000 | y:X4}";
        Assert.Contains(cell + cell, action);
    }

    // 186 to 279 cold at the last level, 5 to 8 at the first, less resistance or more by armour.
    [Theory]
    [Trait("Confirms", "WolfArcticHowlPlayer")]
    [InlineData(1, 4, 10)]
    [InlineData(20, 150, 320)]
    public void Without_a_frozen_monster_it_hurts_but_empowers_nothing(int level, int least, int most)
    {
        if (!Ready) return;
        var s = World(level);
        Use(s, 0, 1, 1);
        Assert.InRange(Life - (double)s.MonsterLife(0), least, most);
        Assert.False(s.IsMonsterFrozen(0, 2));
        Assert.Equal(0, s.EmpoweredAttacks);
    }

    [Theory]
    [Trait("Confirms", "WolfArcticHowlPlayer")]
    [InlineData(1, 0)]           // 4 to 5 more: less than a slam's own spread
    [InlineData(20, 80)]         // 121 to 186 more
    public void It_freezes_a_primed_monster_and_empowers_a_slam_with_cold_and_chilled_ground(int level, int more)
    {
        if (!Ready) return;
        double plain = 0;
        {
            var s = World(level);
            Use(s, 1, 1, 3);
            plain = Life - (double)s.MonsterLife(0);
            Assert.True(plain > 0);
            Assert.Empty(s.GroundEffectsNow);
        }
        var w = World(level);
        double t = Use(w, 0, Prime(w), 1) + 0.02;
        Assert.True(w.IsMonsterFrozen(0, t));
        int empowered = w.EmpoweredAttacks;
        Assert.True(empowered > 0);
        double before = w.MonsterLife(0);
        w.PlaceMonster(0, (208, 200), t);                                                         // the Ice Novas pushed it away
        Use(w, 1, t, 3, _ => w.MonsterLife(0) < before);
        Assert.Equal(empowered - 1, w.EmpoweredAttacks);
        if (more > 0) Assert.True(before - w.MonsterLife(0) >= plain + more, $"{before - w.MonsterLife(0)} {plain}");
        Assert.Contains(w.GroundEffectsNow, g => g.Type == "ChilledGround" && g.Ends > 0);
    }

    // A boss that cannot die, primed for freeze: the howl that beats him lays nothing on what still stands there.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_howl_that_beats_a_boss_neither_freezes_nor_exposes_him(bool beaten)
    {
        if (!Ready) return;
        var s = World(support: "Exposing Cry");
        s.BonusPlayerStats["warcries_debilitate_enemies_for_1_second"] = 1;
        s.OverrideBoss("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", new() { Immobile = true, CannotDie = true, Phases = [new("one") { Moves = [] }] });
        WornStats.Call(s, "ArriveBosses");
        double t = Prime(s);
        if (beaten) WornStats.SetMonsterLife(s, 0, 5);
        bool debilitated = false;       // for a second from the howl
        t = Use(s, 0, t, 1, at => { debilitated |= s.MonsterDebilitated(0, at); return false; }) + 0.02;
        Assert.Equal(beaten, s.MonsterLife(0) == 1);
        Assert.Equal(!beaten, s.IsMonsterFrozen(0, t));
        Assert.Equal(!beaten, s.MonsterExposure(0, Poe2DamageType.Cold, t) > 0);
        Assert.Equal(!beaten, debilitated);
        Assert.Equal(!beaten, s.EmpoweredAttacks > 0);
    }
}
