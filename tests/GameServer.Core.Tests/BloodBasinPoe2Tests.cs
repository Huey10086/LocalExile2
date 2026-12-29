using System.Text.Json;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The Blood Basin of G1_8 against the recording of 28 Dec 2026 (1.0.1): the component data are its bytes.</summary>
[Collection(SharedState.Name)]
public sealed class BloodBasinPoe2Tests : SharedState
{
    const string Amulet = "Metadata/Items/Amulets/FourAmulet1", Held = "ConquerorsReforgingHammerHeld";

    static readonly Dictionary<string, Poe2Items.ItemType> Types = new[] { Poe2BloodBasin.Hammer, Amulet }
        .Select((id, i) => new Poe2Items.ItemType(id, i + 1, id.Split('/')[^1], 0x7100u + (uint)i, 1, 1, 90, 1, ["Base"], 1)).ToDictionary(t => t.Id);
    static readonly Poe2Quests Quests = new([.. Poe2BloodBasin.Seen, .. Poe2BloodBasin.Used, .. Poe2BloodBasin.Killed, Held, "ConquerorsReforgingHammerUsed", Poe2BloodBasin.AmuletFlag], [],
        questItems: new Dictionary<string, Poe2Quests.QuestItem> { [Poe2BloodBasin.Hammer] = new(Held, "ConquerorsReforgingHammerUsed") });

    static JsonElement[][] States(params string[] names) => [.. names.Select(n => new[] { JsonSerializer.SerializeToElement(n), JsonSerializer.SerializeToElement(0) })];

    // The room round (200, 200): she stands 10 cells beside the basin, the coffin and the marker lie as in vampire_landmark.arm.
    static ServerObjectPoe2[] Room(int basinX = 210) =>
    [
        Poe2ServerObjects.Of(new(Poe2BloodBasin.Basin, ["Positioned", "BaseEvents", "Animated", "InteractionAction", "StateMachine", "MinimapIcon"],
            SharedStates: States("secret_activated", "drained", "landmark_revealed", "landmark_found", "complete")), basinX, 200),
        Poe2ServerObjects.Of(new(Poe2BloodBasin.Coffin, ["Positioned", "BaseEvents", "Animated", "StateMachine", "Preload"], SharedStates: States("activated")), basinX - 52, 200),
    ];

    static Poe2Monster Acolyte()
    {
        var level = new Poe2Monsters.LevelStats(8, 158, 29.93, 100, 0, 0, 0);
        var v = new Poe2Monsters.Variety(Poe2BloodBasin.Acolyte, 3494, MonsterObjectPoe2.BaseComponents, AttackSpeed: 1500, MaximumAttackDistance: 10, MovementSpeed: 0, ObjectSize: 3,
            MaxAgroRange: 5, AttackEffect: 7, AttackLevels: [[1, 700, 800]]);
        return new(v.Id, 3494, 8, new MonsterObjectPoe2(196, 200, 100, MonsterObjectPoe2.BaseComponents) { Rarity = MonsterRarity.Rare }, v, level, Poe2Monsters.AttackOf(v, level)) { Dormant = true };
    }

    static (InstanceSessionPoe2 S, HashSet<string> Flags) Enter(ServerObjectPoe2[]? room = null, params string[] flags) => Enter(null, room, flags);

    static (InstanceSessionPoe2 S, HashSet<string> Flags) Enter(Poe2AnimationClips? clips, ServerObjectPoe2[]? room, params string[] flags)
    {
        var known = flags.ToHashSet();
        var objects = room ?? Room();
        Poe2QuestObjects.Prepare(objects, known, Quests);
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 50000, Mana: 30, ClassRow: 6), walkSpeed: 100, itemTypes: Types,
            serverObjects: objects, monsters: [Acolyte()], questFlags: flags, quests: Quests, area: new("G1_8", 0x5a11, 8, []), random: new Random(3),
            onQuestFlags: f => known.UnionWith(f)) { AnimationClips = clips ?? Poe2AnimationClips.Shared };
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        return (s, known);
    }

    // A kind that waits in a stance of its own and has a clip that leads out of it.
    static Poe2AnimationClips Waiting(string variety, string stance, int number, int leaves) => Poe2AnimationClips.Parse("""
        {"animations":{},"fallbacks":{},"gaps":[],
         "rigs":{"p.ao":{"amd":"p.amd","clips":{"run":{"length":800,"events":{}},"end":{"length":LEAVES,"events":{}}}}},
         "varieties":{"KIND":{"aos":["p.ao"],"stance":"STANCE","stanceNumber":NUMBER,"skills":{},"slowToIdle":false,"usesAnimationLength":true,
          "acts":{"Run":{"pool":[{"clip":"run"}]},"ChangeToStance1":{"pool":[{"clip":"end"}]}}}}}
        """.Replace("KIND", variety, StringComparison.Ordinal).Replace("STANCE", stance, StringComparison.Ordinal)
        .Replace("NUMBER", $"{number}", StringComparison.Ordinal).Replace("LEAVES", $"{leaves}", StringComparison.Ordinal));

    static List<string> Run(InstanceSessionPoe2 s, double from, double to)
    {
        var sent = new List<string>();
        for (double t = from; t <= to + 1e-9; t += 0.01) sent.AddRange(s.Tick(t).Select(Convert.ToHexString));
        return sent;
    }

    static void Use(InstanceSessionPoe2 s, double now) => Assert.True(s.Arrange("use", now, "BloodBasinLandmark").Result.Ok);
    static ServerObjectPoe2 Basin(InstanceSessionPoe2 s) => s.ServerObjects.Single(o => o.TypePath == Poe2BloodBasin.Basin);
    static int Fallen(InstanceSessionPoe2 s, string id) => s.GroundItems.Values.Count(g => g.Item.TypeHash == Types[id].Hash);

    [Fact]
    public void The_scene_goes_as_recorded()
    {
        var (s, flags) = Enter();
        Run(s, 0.01, 0.1);
        Assert.Equal(1, Basin(s).State("landmark_revealed"));
        Assert.Superset(Poe2BloodBasin.Seen.ToHashSet(), flags);

        Use(s, 1);
        Assert.Equal(0, Basin(s).State("drained"));
        var drains = Run(s, 1.9, 2.0);
        Assert.Equal(1, Basin(s).State("drained"));
        Assert.Contains(drains, m => m.EndsWith("00000002" + "0300", StringComparison.Ordinal));          // InteractionAction: no more clicks
        Assert.Contains(drains, m => m.EndsWith("00000004" + "0501C404", StringComparison.Ordinal));      // MinimapIcon: G1_8_BloodBasinInactive
        Assert.Contains(Poe2BloodBasin.Used[0], flags);

        var opens = Run(s, 2.6, 2.7);
        Assert.Contains(opens, m => m.EndsWith("04C5" + "7477" + "00000000" + "01" + "00" + "00000000", StringComparison.Ordinal));   // "Who wakes me?"
        Assert.Equal((2, 1), (Basin(s).State("drained"), s.ServerObjects.Single(o => o.TypePath == Poe2BloodBasin.Coffin).State("activated")));

        Run(s, 4.5, 4.69);
        Assert.True(s.IsDormant(0));
        var stands = Run(s, 4.7, 5.4);
        Assert.False(s.IsDormant(0));
        // She acts 0.73 s after she came, not at once.
        string act = "01C8" + s.MonsterId(0).ToString("X8");
        Assert.DoesNotContain(stands, m => m.StartsWith(act, StringComparison.Ordinal));
        Assert.Contains(Run(s, 5.41, 5.9), m => m.StartsWith(act, StringComparison.Ordinal));

        _ = s.DamageMonsterQuietly(0, 1_000_000, 6).ToList();
        Run(s, 6.1, 6.3);
        Assert.Equal((1, 1), (Fallen(s, Poe2BloodBasin.Hammer), Fallen(s, Amulet)));
        Assert.Equal(1, Basin(s).State("complete"));
        Assert.Superset(Poe2BloodBasin.Killed.ToHashSet(), flags);
    }

    // Recorded once: the way out of her stance ran from her creation, and she acted when it was over.
    [Fact]
    public void She_leaves_her_waiting_stance_as_she_comes_and_not_later()
    {
        var (s, _) = Enter(Waiting(Poe2BloodBasin.Acolyte, "stance3", 2, 702), null);
        Use(s, 1);
        Assert.DoesNotContain(Run(s, 1, 4.69), m => m.Contains("200016C7", StringComparison.Ordinal));   // ChangeToStance1
        Assert.Single(Run(s, 4.7, 4.75), m => m.Contains("200016C7", StringComparison.Ordinal));
        Assert.DoesNotContain(Run(s, 4.76, 8), m => m.Contains("200016C7", StringComparison.Ordinal));
    }

    [Fact]
    public void The_basin_is_seen_from_38_cells()
    {
        var (far, _) = Enter(Room(239));
        Run(far, 0.01, 0.1);
        Assert.Equal(0, Basin(far).State("landmark_found"));
        var (near, _) = Enter(Room(237));
        Run(near, 0.01, 0.1);
        Assert.Equal(1, Basin(near).State("landmark_found"));
    }

    [Fact]
    public void With_the_hammer_had_it_is_over_and_nobody_comes()
    {
        var (s, _) = Enter(null, [.. Poe2BloodBasin.Seen, .. Poe2BloodBasin.Used, .. Poe2BloodBasin.Killed, Held]);
        Assert.Equal((2, 1), (Basin(s).State("drained"), Basin(s).State("complete")));
        Assert.True(Basin(s).CannotInteract);
        s.Arrange("use", 1, "BloodBasinLandmark");
        Run(s, 1, 6);
        Assert.True(s.IsDormant(0));
    }

    [Fact]
    public void Who_left_without_the_hammer_can_call_her_again_and_the_amulet_comes_once()
    {
        var (s, _) = Enter(null, [.. Poe2BloodBasin.Seen, .. Poe2BloodBasin.Used, .. Poe2BloodBasin.Killed, Poe2BloodBasin.AmuletFlag]);
        Assert.False(Basin(s).CannotInteract);
        Use(s, 1);
        Run(s, 1, 5);
        _ = s.DamageMonsterQuietly(0, 1_000_000, 6).ToList();
        Run(s, 6.1, 6.3);
        Assert.Equal((1, 0), (Fallen(s, Poe2BloodBasin.Hammer), Fallen(s, Amulet)));
    }

    // Recorded once: a burning pig of Ogham Village came when she was 69 cells from its spawner and ran 0.82 s later.
    [Theory]
    [InlineData(71, false)]
    [InlineData(69, true)]
    public void A_burning_pig_comes_from_70_cells_and_once(int cells, bool comes)
    {
        var pig = Acolyte() with { VarietyId = Poe2RoomSpawners.Pig, ComesAt = (Poe2RoomSpawners.PigComesAt, Poe2RoomSpawners.PigActsAfter) };
        pig = pig with { Object = pig.Object with { GridX = 200 + cells } };
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 50000, Mana: 30, ClassRow: 6), walkSpeed: 100, itemTypes: Types,
            monsters: [pig], area: new("G1_13_2", 0x5a12, 13, []), random: new Random(3));
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        Assert.True(s.IsDormant(0));
        Run(s, 0.01, 0.1);
        Assert.Equal(comes, !s.IsDormant(0));
        if (!comes) return;
        _ = s.DamageMonsterQuietly(0, 1_000_000, 0.2).ToList();
        Run(s, 0.3, 3);
        Assert.Equal(0, s.MonsterLife(0));
    }

    // Recorded once: it kept the stance it is made for, its charge, from its coming to its death.
    [Fact]
    public void A_burning_pig_keeps_the_stance_of_its_charge()
    {
        var clips = Waiting(Poe2RoomSpawners.Pig, "stance2", 1, 1200);
        var pig = Acolyte() with { VarietyId = Poe2RoomSpawners.Pig, ComesAt = (Poe2RoomSpawners.PigComesAt, Poe2RoomSpawners.PigActsAfter) };
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 50000, Mana: 30, ClassRow: 6), walkSpeed: 100, itemTypes: Types,
            monsters: [pig with { ComesWith = 0x105, Object = pig.Object with { GridX = 250 } }], area: new("G1_13_2", 0x5a12, 13, []), random: new Random(3)) { AnimationClips = clips };
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        var sent = Run(s, 0.01, 3);
        Assert.False(s.IsDormant(0));
        string act = "01C8" + s.MonsterId(0).ToString("X8");
        Assert.DoesNotContain(sent, m => m.StartsWith(act, StringComparison.Ordinal) && m.Contains("200016C7", StringComparison.Ordinal));   // ChangeToStance1
        // Recorded once: it is created in its walk-in (WalkEmergeExplodingPig), with no order for that.
        Assert.DoesNotContain(sent, m => m.StartsWith(act, StringComparison.Ordinal) && m.Contains("00000105", StringComparison.Ordinal));
        Assert.Contains("05010000", sent.First(m => m.StartsWith(InstanceProtocolPoe2.CreateObjectId.ToString("X4") + s.MonsterId(0).ToString("X8"), StringComparison.Ordinal)), StringComparison.Ordinal);
    }

    [Fact]
    public void The_pigs_are_those_of_the_level_s_spawners()
    {
        Poe2Areas.PlacedObject[] placed = [new(Poe2RoomSpawners.PigSpawner, "marker5.ao", null, 40, 50, 0), new(Poe2RoomSpawners.MudGolemSpawner + "01_02", null, null, 1, 2, 0)];
        var pig = Assert.Single(Poe2RoomSpawners.Pigs(placed));
        Assert.Equal((Poe2RoomSpawners.Pig, 40, 50), (pig.Type, pig.X, pig.Y));
        Assert.Single(Poe2RoomSpawners.In(placed));
        Poe2RoomSpawners.BurningPigs = false;
        Assert.Empty(Poe2RoomSpawners.Pigs(placed));
    }

    [Fact]
    public void Switched_off_it_is_scenery()
    {
        Poe2BloodBasin.Enabled = false;
        var (s, flags) = Enter();
        Run(s, 0.01, 0.1);
        Assert.Equal(0, Basin(s).State("landmark_found"));
        Assert.DoesNotContain(Poe2BloodBasin.Seen[0], flags);
        Assert.False(Poe2QuestObjects.IsUseObject(Poe2BloodBasin.Basin));
    }
}
