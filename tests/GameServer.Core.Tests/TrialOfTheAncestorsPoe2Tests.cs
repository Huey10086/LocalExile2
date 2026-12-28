using System.Text.Json;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The Trial of the Ancestors, off Act 4's main road: Matiki, the Eye of Hinekora and the Halls of the Dead. The types and flags are server-objects-later.json's and quest-objects.json's.</summary>
public class TrialOfTheAncestorsPoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static byte[] Click(uint id) => Convert.FromHexString("01A5" + "00" + "2000C266" + "0400" + "FF" + "08" + id.ToString("X8") + "000000D2" + "000000C8");

    const string Coin = "Metadata/Items/QuestItems/Gallows/Act4/BlankTattoo1";
    static readonly Dictionary<string, Poe2Items.ItemType> Types = new() { [Coin] = new(Coin, 1, "BlankTattoo1", 0x5000, 1, 1, 1, 1, ["Base", "Quest"]) };

    static readonly Poe2Quests Quests = new(
        ["G4_4_2_TawhoasTrialStarted", "G4_4_2_TawhoasTrialCompleted", "BlankTattoo1Held", "BlankTattoo1Given", "NavaliFirstGreetingSeen",
            "HinekoraEyeBarrierUnlocked", "NavaliCorpseActivated", "G4_1_2GoblinGiantBossKilled", "KaruiElderFreedVolcanicWarrens", "KaruiElderFreed",
            "G4_3_2SirenBossKilled", "BlankTattoo4Held", "HallsOfDeadContinueForward", "A4Tattoo4Used", "Tattoo4Used"], [],
        questItems: new Dictionary<string, Poe2Quests.QuestItem> { [Coin] = new("BlankTattoo1Held", "BlankTattoo1Given") });

    static Poe2ServerObjects.ObjectType Object(string id, params (string Name, int Value)[] states) =>
        new(id, ["Positioned", "Animated", "BaseEvents", "InteractionAction", "Transitionable", "StateMachine"],
            SharedStates: [.. states.Select(s => new[] { JsonSerializer.SerializeToElement(s.Name), JsonSerializer.SerializeToElement(s.Value) })]);

    static InstanceSessionPoe2 Session(string[] flags, IReadOnlyList<ServerObjectPoe2> objects, IReadOnlyList<Poe2Monster>? monsters = null, params Poe2ArenaTests.Placed[] tests)
    {
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 50000, Mana: 30, ClassRow: 6), walkSpeed: 100, itemTypes: Types,
            serverObjects: objects, monsters: monsters, questFlags: flags, quests: Quests, area: new("G4_4_2", 0x5a11, 50, [], Act: 4), random: new Random(3))
            { LaterActsTravel = true, ArenaTests = tests };
        session.Handle(AreaGenerated, 0);
        return session;
    }

    static readonly Poe2ArenaTests.Test Tawhoa = Poe2ArenaTests.All.Single(t => t.Passed == "G4_4_2_TawhoasTrialCompleted");

    // Tawhoa's test 'cells' to the player's right: two monsters at the first kind of spawner, one at the second, the rare one.
    static InstanceSessionPoe2 Arena(int cells, params string[] flags)
    {
        var level = new Poe2Monsters.LevelStats(50, 158, 29.93, 100, 0, 0, 0);
        var controller = (200 + cells, 200);
        Poe2Monster Foe(int wave, int y)
        {
            var v = new Poe2Monsters.Variety(Tawhoa.Waves[wave].Variety, (ushort)(2700 + wave), [.. MonsterObjectPoe2.BaseComponents, "StateMachine"], AttackSpeed: 1650, MaximumAttackDistance: 6,
                SharedStates: ["totem_spawner", "visible"], MovementSpeed: 30, ObjectSize: 3, MaxAgroRange: 60, AttackEffect: 7, AttackLevels: [[1, 700, 800]]);
            var attack = Poe2Monsters.AttackOf(v, level);
            return new(v.Id, v.Row, 50, new MonsterObjectPoe2(230 + cells, y, 1000, v.Components, SharedStates: v.SharedStates), v, level, attack) { Dormant = true, ArenaWave = (controller, wave) };
        }
        // The other two tests' totems are of the same type: the nearest one is this test's.
        var totem = Object(Tawhoa.TotemType, ("visuals", 0), ("becomenpc", 0));
        var placed = new Poe2ArenaTests.Placed(Tawhoa, controller.Item1, 200, null);
        return Session(flags, Poe2ArenaTests.WithPassed([Poe2ServerObjects.Of(totem, 900, 900), Poe2ServerObjects.Of(totem, 215 + cells, 200)], [placed], flags.ToHashSet()),
            [Foe(0, 180), Foe(0, 190), Foe(1, 200), Foe(2, 210)], placed);
    }

    static void Kill(InstanceSessionPoe2 session, int monster, double now) =>
        _ = session.DamageMonsterQuietly(monster, 1_000_000, now).ToList();

    static int[] Awake(InstanceSessionPoe2 session) => [.. Enumerable.Range(0, 4).Where(k => !session.IsDormant(k) && session.MonsterLife(k) > 0)];

    [Fact]
    public void A_test_brings_its_waves_one_after_the_other_and_ends_with_the_coin_and_the_totem()
    {
        var session = Arena(cells: 20);
        session.Tick(1);
        Assert.Contains("G4_4_2_TawhoasTrialStarted", session.QuestFlags);
        Assert.Equal(1, session.ServerObjects[1].State("visuals"));
        Assert.Equal(0, session.ServerObjects[0].State("visuals"));
        Assert.Equal([0, 1], Awake(session));
        // Drawn, and then without the fade: a fallen Karui is created unseen.
        Assert.Equal(1, session.CurrentObject(0).State("visible"));
        session.Tick(2.5);
        Assert.Equal(2, session.CurrentObject(0).State("visible"));
        Assert.Equal(0, session.CurrentObject(2).State("visible"));

        Kill(session, 0, 5);
        session.Tick(5.1);
        Assert.Equal([1], Awake(session));
        Kill(session, 1, 6);
        session.Tick(6.1);
        Assert.Equal([2], Awake(session));
        Kill(session, 2, 10);
        session.Tick(10.1);
        Assert.Equal([3], Awake(session));
        Assert.DoesNotContain("G4_4_2_TawhoasTrialCompleted", session.QuestFlags);
        Assert.DoesNotContain(session.GroundItems.Values, g => g.Item.TypeHash == Types[Coin].Hash);

        Kill(session, 3, 20);
        session.Tick(20.1);
        Assert.Contains("G4_4_2_TawhoasTrialCompleted", session.QuestFlags);
        var coin = Assert.Single(session.GroundItems.Values, g => g.Item.TypeHash == Types[Coin].Hash);
        Assert.InRange(coin.GridX, 200, 240);
        Assert.Equal((2, 1), (session.ServerObjects[1].State("visuals"), session.ServerObjects[1].State("becomenpc")));
        Assert.Equal((0, 0), (session.ServerObjects[0].State("visuals"), session.ServerObjects[0].State("becomenpc")));
        session.Tick(60);
        Assert.Empty(Awake(session));
    }

    [Fact]
    public void A_test_waits_for_the_player_and_does_not_come_again()
    {
        var far = Arena(cells: Poe2ArenaTests.Radius + 5);
        far.Tick(1);
        Assert.Empty(Awake(far));
        Assert.DoesNotContain("G4_4_2_TawhoasTrialStarted", far.QuestFlags);

        var passed = Arena(20, "G4_4_2_TawhoasTrialStarted", "G4_4_2_TawhoasTrialCompleted");
        passed.Tick(1);
        Assert.Empty(Awake(passed));
        Assert.Equal((2, 1), (passed.ServerObjects[1].State("visuals"), passed.ServerObjects[1].State("becomenpc")));
    }

    [Fact]
    public void A_tests_monsters_stand_at_the_spawners_of_its_own_room()
    {
        const string room = "Metadata/Terrain/Gallows/Act4/4_4_2/Rooms/TOTA_Arena_01.arm";
        Poe2Areas.PlacedObject At(string type, int x, string? of = room) => new(type, null, of, x, 100, 0);
        var wave = Tawhoa.Waves[0];
        var spawns = Poe2ArenaTests.Spawns("G4_4_2", [At(Tawhoa.Controller, 100), .. Enumerable.Range(1, 8).Reverse().Select(i => At(wave.Spawner, 100 + 10 * i)), At(wave.Spawner, 101, "elsewhere.arm")]).ToList();
        Assert.Equal([110, 120, 130, 140, 150], spawns.Select(s => s.At.X));
        Assert.All(spawns, s => Assert.Equal((wave.Variety, 0), (s.At.Type, s.Wave)));
        Assert.Empty(Poe2ArenaTests.In("G4_4_1", [At(Tawhoa.Controller, 100)]));
    }

    [Fact]
    public void The_well_opens_the_barrier_and_gives_the_weapons_back()
    {
        var well = Object(Poe2QuestObjects.WellOfPassing, ("usable", 0), ("used", 0));
        var early = Session([], [Poe2ServerObjects.Of(well, 210, 200)]);
        _ = (List<byte[]>)[.. early.Handle(Click(early.ServerObjectId(0)), 1), .. early.Tick(2)];
        Assert.DoesNotContain("HinekoraEyeBarrierUnlocked", early.QuestFlags);

        var session = Session(["NavaliFirstGreetingSeen"], [Poe2ServerObjects.Of(well, 210, 200)]);
        List<byte[]> sent = [.. session.Handle(Click(session.ServerObjectId(0)), 1), .. session.Handle(InstanceCombatPoe2Tests.Release, 1), .. session.Tick(2)];
        Assert.Contains("HinekoraEyeBarrierUnlocked", session.QuestFlags);
        byte[] hash = Convert.FromHexString(InstanceGealPoe2.NameHash("ShowWeapons").ToString("X8"));
        bool Shows(IEnumerable<byte[]> messages) => messages.Any(m => m is [0x02, 0xba, ..] && m.AsSpan().IndexOf(hash) >= 0);
        sent.AddRange(session.Tick(5.5));
        Assert.False(Shows(sent));
        Assert.True(Shows(session.Tick(7.5)));
        Assert.False(Shows(session.Tick(20)));
    }

    [Fact]
    public void Matiki_is_freed_by_the_cage_once_its_guard_is_dead_and_only_in_one_place()
    {
        var cage = Object(Poe2QuestObjects.ElderCage, ("open", 0), ("interactable", 0));
        InstanceSessionPoe2 Clicked(params string[] flags)
        {
            var s = Session(flags, [Poe2ServerObjects.Of(cage, 210, 200)]);
            _ = (List<byte[]>)[.. s.Handle(Click(s.ServerObjectId(0)), 1), .. s.Handle(InstanceCombatPoe2Tests.Release, 1), .. s.Tick(2)];
            return s;
        }
        Assert.DoesNotContain("KaruiElderFreedVolcanicWarrens", Clicked().QuestFlags);
        Assert.Contains("KaruiElderFreedVolcanicWarrens", Clicked("G4_1_2GoblinGiantBossKilled").QuestFlags);
        Assert.DoesNotContain("KaruiElderFreedVolcanicWarrens", Clicked("G4_1_2GoblinGiantBossKilled", "KaruiElderFreed").QuestFlags);
    }

    [Fact]
    public void Yamas_coin_leads_further_and_its_tattoo_completes_the_trial()
    {
        Assert.Contains("HallsOfDeadContinueForward", Poe2LaterQuests.WithImplied(["BlankTattoo4Held"]));
        Assert.Contains("Tattoo4Used", Poe2LaterQuests.WithImplied(["A4Tattoo4Used"]));
    }
}
