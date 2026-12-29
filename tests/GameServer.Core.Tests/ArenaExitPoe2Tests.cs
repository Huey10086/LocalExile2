using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The way on behind an arena in which the client shows no exit (InstanceSessionPoe2.ArenaExits.cs): Ogham Village's gate to the Manor.</summary>
public class ArenaExitPoe2Tests
{
    const ushort Manor = 0x6123;
    const string Animated = "Metadata/MiscellaneousObjects/AreaTransition_Animate", Gate = "Metadata/Terrain/Gallows/Act1/1_13/Rooms/Unique/exit_manor_02.arm";

    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static readonly byte[] WalkEast = Convert.FromHexString("00630080B400000000"), WalkWest = Convert.FromHexString("006300BF4C00000000"),
        Stop = Convert.FromHexString("0063000000000000");

    static AreaTransitionObjectPoe2 Exit(string area, string way) => Assert.Single(Poe2Areas.Exits(Poe2Areas.ById(area)!,
        [new(Animated, null, Gate, 250, 200, 0, Way: way)], [], roomTags: new Dictionary<string, string>()));

    // The gate at x 250, its ground up to 248 as the room has it; the player at `x`, his boss (none: 0) far to the west.
    static InstanceSessionPoe2 Village(int x, uint bossLife = 1000)
    {
        var variety = new Poe2Monsters.Variety(Act1BossScripts.Executioner, 1736, MonsterObjectPoe2.BaseComponents);
        Poe2Monster[] monsters = bossLife == 0 ? [] : [new(variety.Id, 1736, 13, new MonsterObjectPoe2(20, 200, bossLife, MonsterObjectPoe2.BaseComponents), variety, null, null)];
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: x, GridY: 200, Life: 100, Mana: 30), walkSpeed: 10, exits: [Exit("G1_13_2", "entrance2disabled")],
            monsters: monsters, walkable: (cx, _) => cx is >= 0 and <= 248);
        s.Handle(AreaGenerated, 0);
        s.Tick(0);
        return s;
    }

    // Walks from `from` on until the exit is taken or `seconds` are over; whether it was.
    static bool Walks(InstanceSessionPoe2 s, byte[] way, double from, double seconds)
    {
        s.Handle(way, from);
        for (double t = from; t <= from + seconds && s.LeavingTo is null; t += 0.05) s.Tick(t);
        if (s.LeavingTo is null) s.Handle(Stop, from + seconds);
        return s.LeavingTo is not null;
    }

    [Fact]
    public void Only_the_gate_to_the_Manor_is_such_a_way()
    {
        Assert.Equal(Act1BossScripts.Executioner, Exit("G1_13_2", "entrance2disabled").ArenaBoss);
        Assert.Equal(Manor, Exit("G1_13_2", "entrance2disabled").DestinationHash16);
        Assert.Null(Exit("G1_13_2", "entrance1").ArenaBoss);
        Assert.Null(Exit("G1_14", "entrance1").ArenaBoss);
    }

    // His death shows the gate (the test below): it is clicked then, and no step takes the player from his items.
    [Fact]
    public void The_gate_is_not_walked_through_on_the_visit_the_boss_stands_on()
    {
        var s = Village(220);
        Assert.False(Walks(s, WalkEast, 0, 4));           // into the gate during the fight
        Assert.True(s.Walk.Cell(4).X > 240);
        s._monsterLife[0] = 0;
        Assert.False(Walks(s, WalkWest, 5, 3));
        Assert.False(Walks(s, WalkEast, 8, 4));
    }

    // BossBase.ot, Life on_death: the client deletes the arena's hide_teleports sector with these two at 1.
    [Fact]
    public void The_boss_carries_the_states_that_end_his_arenas_sector_from_his_creation_on()
    {
        string[] shared = ["boss_life_bar", "arena_sector_id", "bb_visible", "am_final_boss_in_fight"];
        string[] components = [.. MonsterObjectPoe2.BaseComponents, "StateMachine"];
        var variety = new Poe2Monsters.Variety(Act1BossScripts.Executioner, 1736, components, shared);
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 220, GridY: 200, Life: 100, Mana: 30), walkSpeed: 10,
            monsters: [new(variety.Id, 1736, 13, new MonsterObjectPoe2(20, 200, 1000, components, SharedStates: shared), variety, null, null)], walkable: (_, _) => true);
        s.OverrideBoss(variety.Id, Act1BossScripts.ExecutionerScript);
        s.Handle(AreaGenerated, 0);

        var boss = s.CurrentObject(0);
        Assert.Equal((1, 1), (boss.State("arena_sector_id"), boss.State("am_final_boss_in_fight")));
        Assert.Superset(new HashSet<int> { 1, 3 }, boss.ServerSet.ToHashSet());
        Assert.DoesNotContain(2, boss.ServerSet);
    }

    // On a later visit the boss is not placed again (Poe2Bosses.Place).
    [Fact]
    public void The_gate_is_open_when_the_boss_was_killed_before() => Assert.True(Walks(Village(220, bossLife: 0), WalkEast, 0, 4));

    [Fact]
    public void Who_arrives_in_the_gate_stays_until_he_walks_in_again()
    {
        var s = Village(242, bossLife: 0);
        Assert.False(Walks(s, Stop, 0, 2));
        Assert.False(Walks(s, WalkWest, 2, 2));
        Assert.True(Walks(s, WalkEast, 4, 3));
    }
}
