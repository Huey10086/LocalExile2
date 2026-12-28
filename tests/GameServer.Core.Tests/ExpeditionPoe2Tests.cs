using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The explosives of Plunder's Point: the ruleset messages' bytes as the client's readers and writers have them, and the chain a
/// player places and takes back.</summary>
public class ExpeditionPoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static string Hex(byte[] b) => Convert.ToHexString(b);
    static string Le(int v) => Convert.ToHexString(BitConverter.GetBytes(v));
    static byte[] Place(int x, int y) => Convert.FromHexString("0310" + "00" + "0001" + "000B" + "00" + "00" + Le(x) + Le(y) + "0F");
    static readonly byte[] TakeBack = Convert.FromHexString("0310" + "00" + "0001" + "0003" + "02" + "00" + "0E");
    static bool Ready => PresetWorldPoe2.Ready && Types.ContainsKey(Poe2Expedition.Explosive);
    static IReadOnlyDictionary<string, Poe2ServerObjects.ObjectType> Types => Poe2QuestObjects.Load(PresetWorldPoe2.Table("quest-objects.json"));

    static InstanceSessionPoe2 Session(bool on = true)
    {
        var types = Types;
        return new(new PlayerObjectPoe2(GridX: 1000, GridY: 1000, Life: 100), walkSpeed: 30,
            serverObjects: [Poe2ServerObjects.Of(types[Poe2Expedition.Detonator], 1000, 1000)], area: Poe2Areas.ById("G4_13"),
            walkable: (x, y) => x is > 0 and < 3000 && y is > 0 and < 3000 && x != 1050)
        { ExplosivesOn = on, ExplosiveObject = Poe2ServerObjects.Of(types[Poe2Expedition.Explosive], 0, 0), QuestObjectsOn = true };
    }

    [Fact]
    public void The_messages_are_as_the_client_reads_them()
    {
        Assert.Equal("0020" + "00" + "33" + "00000001", Hex(InstanceExpeditionPoe2.AddRuleset(51, 1)));
        Assert.Equal("030F" + "00" + "01" + "0011" + "08" + Le(1) + Le(2) + Le(3) + Le(4), Hex(InstanceExpeditionPoe2.Bounds(1, (1, 2), (3, 4))));
        Assert.Equal("030F" + "00" + "01" + "001F" + "00" + "01" + "01" + Le(5) + Le(6) + "0000" + Le(7) + Le(8) + "0F" + "01" + Le(7) + Le(8),
            Hex(InstanceExpeditionPoe2.State(1, (5, 6), (7, 8), 15, [(7, 8)])));
        Assert.Equal("030F" + "00" + "01" + "0015" + "01" + "01" + "0000" + Le(7) + Le(8) + "01" + Le(7) + Le(8), Hex(InstanceExpeditionPoe2.Placements(1, (7, 8), [(7, 8)])));
        Assert.Equal(new InstanceExpeditionPoe2.Input(1, 0, (1100, 1000)), InstanceExpeditionPoe2.ReadInput(Place(1100, 1000)));
        Assert.Equal(new InstanceExpeditionPoe2.Input(1, 0, null), InstanceExpeditionPoe2.ReadInput(TakeBack));
        Assert.Null(InstanceExpeditionPoe2.ReadInput(Place(1, 1)[..^1]));
        Assert.Null(InstanceExpeditionPoe2.ReadInput([3, 0x10]));
        // The 1.0 client's own numbers.
        Assert.Equal([0x25, 0x336, 0x337], new[] { InstanceExpeditionPoe2.AddRulesetId, InstanceExpeditionPoe2.RulesetDataId, InstanceExpeditionPoe2.RulesetInputId }
            .Select(id => (int)Poe2WireIds.Client100.ToWire(id)));
    }

    [Fact]
    public void A_chain_is_placed_and_taken_back()
    {
        if (!Ready) return;
        var session = Session();
        session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        var sent = session.Handle(Place(1100, 1000), 1);
        Assert.Equal([(1100, 1000)], session.Explosives);
        Assert.Contains(sent, m => m.SequenceEqual(InstanceExpeditionPoe2.Placements(1, (1100, 1000), [(1100, 1000)])));
        Assert.Equal(1, session.ServerObject(0).State("explosives_placed"));

        // Refused: within 20 cells, over 180 from the end of the chain, on no ground. The client gets the chain as it is.
        foreach (var (x, y) in new[] { (1120, 1000), (1100, 1181), (1050, 1000) })
            Assert.Equal(Hex(InstanceExpeditionPoe2.Placements(1, (1100, 1000), [(1100, 1000)])), Hex(Assert.Single(session.Handle(Place(x, y), 2))));
        // From the end of the chain, no longer from the detonator.
        session.Handle(Place(1280, 1000), 3);
        Assert.Equal([(1100, 1000), (1280, 1000)], session.Explosives);

        session.Handle(TakeBack, 4);
        Assert.Equal([(1100, 1000)], session.Explosives);
        session.Handle(TakeBack, 5);
        session.Handle(TakeBack, 6);
        Assert.Empty(session.Explosives);
        Assert.Equal(0, session.ServerObject(0).State("explosives_placed"));
    }

    [Fact]
    public void No_more_than_the_player_has()
    {
        if (!Ready) return;
        var session = Session();
        session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        for (int k = 1; k <= Poe2Expedition.Explosives + 2; k++) session.Handle(Place(1000, 1000 + 25 * k), k);
        Assert.Equal(Poe2Expedition.Explosives, session.Explosives.Count);
    }

    [Fact]
    public void The_ruleset_comes_before_the_detonator_and_its_state_after()
    {
        if (!Ready) return;
        var session = Session();
        var sent = session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds).Concat(session.Tick(0)).Select(Hex).ToList();
        int rules = sent.IndexOf(Hex(InstanceExpeditionPoe2.AddRuleset(51, 1))), detonator = sent.FindIndex(m => m.StartsWith(Hex(InstanceProtocolPoe2.CreateObject(0x1001, 0, [])[..6]), StringComparison.Ordinal)),
            state = sent.IndexOf(Hex(InstanceExpeditionPoe2.State(1, (1000, 1000), (1000, 1000), 15, [])));
        Assert.True(rules >= 0 && rules < detonator && detonator < state, $"{rules} {detonator} {state}");
    }

    [Fact]
    public void Nothing_with_the_switch_off()
    {
        if (!Ready) return;
        var session = Session(on: false);
        var sent = session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        Assert.DoesNotContain(sent, m => m[0] == 3 && m[1] == 0x0f || m[0] == 0 && m[1] == 0x20);
        session.Handle(Place(1100, 1000), 1);
        Assert.Empty(session.Explosives);
        Assert.DoesNotContain(Poe2Expedition.Detonator, Poe2QuestObjects.Merge(new Dictionary<string, Poe2ServerObjects.ObjectType>(), Types, explosives: false).Keys);
        Assert.Contains(Poe2Expedition.Detonator, Poe2QuestObjects.Merge(new Dictionary<string, Poe2ServerObjects.ObjectType>(), Types, explosives: true).Keys);
    }

    // A marker 100 and one 280 cells to the right of the detonator, and a chest 100 below it: the first has two monsters, the second one.
    static readonly Poe2Expedition.Target[] Targets = [new(1100, 1000, Poe2Expedition.Kind.Monsters), new(1280, 1000, Poe2Expedition.Kind.Elite), new(1000, 1100, Poe2Expedition.Kind.Chest)];
    static readonly Poe2ServerObjects.ObjectType Wall = new(Poe2Expedition.Wall, ["Positioned", "BaseEvents", "Animated", "StateMachine"], SharedStates: [[System.Text.Json.JsonSerializer.SerializeToElement("expedition_detonated"), System.Text.Json.JsonSerializer.SerializeToElement(0)]]);

    static InstanceSessionPoe2 Dig(params string[] flags)
    {
        var level = new Poe2Monsters.LevelStats(53, 158, 29.93, 100, 0, 0, 0);
        Poe2Monster Foe(int target, int y)
        {
            var v = new Poe2Monsters.Variety(Poe2Expedition.Fodder[0].Entries[0].Variety, 525, [.. MonsterObjectPoe2.BaseComponents, "StateMachine"], AttackSpeed: 1650, MaximumAttackDistance: 6,
                SharedStates: ["emerge", "effect", "invisfix"], MovementSpeed: 30, ObjectSize: 3, MaxAgroRange: 60, AttackEffect: 7, AttackLevels: [[1, 700, 800]]);
            return new(v.Id, v.Row, 53, new MonsterObjectPoe2(Targets[target].X, y, 1000, v.Components, SharedStates: v.SharedStates), v, level, Poe2Monsters.AttackOf(v, level)) { Dormant = true, Buried = target };
        }
        var types = Types;
        var chest = new ChestObjectPoe2(Poe2Expedition.Chest, 1000, 1100, ["Positioned", "BaseEvents", "Animated", "Chest", "StateMachine"])
            { States = [("encounter", 0), ("sink", 0)], Buried = 2 };
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 1000, GridY: 1005, Life: 50000), walkSpeed: 30, random: new Random(3),
            serverObjects: [Poe2ServerObjects.Of(types[Poe2Expedition.Detonator], 1000, 1000), Poe2ServerObjects.Of(Wall, 1500, 1000)], area: Poe2Areas.ById("G4_13"),
            walkable: (x, y) => x is > 0 and < 3000 && y is > 0 and < 3000, monsters: [Foe(0, 998), Foe(0, 1002), Foe(1, 1000)], chests: [chest], questFlags: flags)
        {
            ExplosivesOn = true, ExplosiveObject = Poe2ServerObjects.Of(types[Poe2Expedition.Explosive], 0, 0), QuestObjectsOn = true, ExpeditionTargets = Targets,
            MarkerObject = Poe2ServerObjects.Of(types[Poe2Expedition.Explosive] with { Id = Poe2Expedition.Marker }, 0, 0),
        };
        return session;
    }

    static int Created(IEnumerable<byte[]> sent, string type) => sent.Count(m => Hex(m).StartsWith("02F7", StringComparison.Ordinal) && Hex(m).Contains(InstanceEntities.ObjectTypeHash(type).ToString("X8"), StringComparison.Ordinal));

    static List<byte[]> Click(InstanceSessionPoe2 session, double now)
    {
        List<byte[]> sent = [.. session.Handle(Convert.FromHexString($"{InstanceSkillsPoe2.UseSkillId:X4}002000C2660408FF08{session.ServerObjectId(0):X8}{1000:X8}{1000:X8}"), now)];
        for (double t = now; t < now + 0.45; t += 0.05) sent.AddRange(session.Tick(t));
        return sent;
    }

    [Fact]
    public void The_detonator_waits_for_dannig_and_for_an_explosive()
    {
        if (!Ready) return;
        var session = Dig();
        session.Handle(AreaGenerated, 0);
        session.Handle(Place(1100, 1010), 1);
        Click(session, 2);
        Assert.DoesNotContain(Poe2Expedition.Detonated, session.QuestFlags);
        session = Dig(Poe2Expedition.Briefed);
        session.Handle(AreaGenerated, 0);
        Click(session, 2);
        Assert.DoesNotContain(Poe2Expedition.Detonated, session.QuestFlags);
    }

    [Fact]
    public void The_explosives_go_off_in_order_and_what_they_reach_wakes()
    {
        if (!Ready) return;
        var session = Dig(Poe2Expedition.Briefed);
        List<byte[]> entered = [.. session.Handle(AreaGenerated, 0), .. session.Tick(0)];
        Assert.Equal(3, Created(entered, Poe2Expedition.Marker));
        Assert.Equal(0, Created(entered, Poe2Expedition.Chest));            // under its marker
        session.Handle(Place(1010, 1080), 1);                               // 22 cells from the chest
        session.Handle(Place(1100, 1036), 2);                               // 36 from the first marker, 90 from the chest
        var sent = Click(session, 3);
        Assert.Contains(Poe2Expedition.Detonated, session.QuestFlags);
        Assert.Contains(Poe2Expedition.Primed, session.QuestFlags);
        Assert.Contains(sent, m => m.SequenceEqual(InstanceExpeditionPoe2.Closed(1, (1000, 1000))));
        Assert.Equal((1, 1), (session.ServerObject(0).State("activated"), session.ServerObject(1).State("expedition_detonated")));
        Assert.Empty(session.Unearthed);

        List<byte[]> first = [], second = [];
        for (double t = 3.45; t < 3.95; t += 0.05) first.AddRange(session.Tick(t));
        Assert.Equal([2], session.Unearthed);
        Assert.Equal(1, Created(first, Poe2Expedition.Chest));
        Assert.Equal(1, session.Chests[0].States[0].Value);
        for (double t = 3.95; t < 4.45; t += 0.05) second.AddRange(session.Tick(t));
        Assert.Equal([0, 2], session.Unearthed.Order());
        Assert.Equal([false, false, true], new[] { 0, 1, 2 }.Select(session.IsDormant));
        // Not drawn when it is made, then the dust.
        Assert.Equal((1, 1), (session.CurrentObject(0).State("emerge"), session.CurrentObject(0).State("effect")));

        // No more to place, and done when those two are dead: the one no blast reached does not count.
        session.Handle(Place(1150, 1000), 4.5);
        Assert.Equal(2, session.Explosives.Count);
        session.Tick(6);
        Assert.Equal(2, session.Chests[0].States[0].Value);
        Assert.DoesNotContain(Poe2Expedition.Complete, session.QuestFlags);
        _ = session.DamageMonsterQuietly(0, 1_000_000, 6).ToList();
        session.Tick(6.1);
        Assert.DoesNotContain(Poe2Expedition.Complete, session.QuestFlags);
        _ = session.DamageMonsterQuietly(1, 1_000_000, 6.2).ToList();
        session.Tick(6.3);
        Assert.Contains(Poe2Expedition.Complete, session.QuestFlags);
    }

    [Fact]
    public void After_the_detonation_nothing_is_buried_any_more()
    {
        if (!Ready) return;
        var session = Dig(Poe2Expedition.Briefed, Poe2Expedition.Detonated);
        List<byte[]> entered = [.. session.Handle(AreaGenerated, 0), .. session.Tick(0)];
        Assert.Equal(0, Created(entered, Poe2Expedition.Marker));
        Assert.Equal((1, 1), (session.ServerObject(0).State("activated"), session.ServerObject(1).State("expedition_detonated")));
        session.Tick(1);
        Assert.Contains(Poe2Expedition.Complete, session.QuestFlags);       // left in the middle: the step does not hang
    }

    [Fact]
    public void The_targets_lie_apart_on_ground_the_detonator_leads_to()
    {
        // Open ground with a wall across it: nothing lies behind the wall.
        static bool Ground(int x, int y) => x is > 0 and < 1600 && y is > 0 and < 1600 && x != 1200;
        var targets = Poe2Expedition.Bury((800, 800), Ground, 1600, 1600, new Random(5));
        Assert.Equal(targets, Poe2Expedition.Bury((800, 800), Ground, 1600, 1600, new Random(5)));
        foreach (var (kind, count) in Poe2Expedition.Buried) Assert.Equal(count, targets.Count(t => t.Kind == kind));
        Assert.All(targets, t => Assert.True(Ground(t.X, t.Y) && t.X < 1200));
        for (int a = 0; a < targets.Count; a++)
            for (int b = 0; b < a; b++)
                Assert.True(Math.Sqrt(Math.Pow(targets[a].X - targets[b].X, 2) + Math.Pow(targets[a].Y - targets[b].Y, 2)) >= Poe2Expedition.BetweenCells);
        var random = new Random(1);
        for (int k = 0; k < 50; k++)
        {
            Assert.InRange(Poe2Expedition.Under(new(800, 800, Poe2Expedition.Kind.Monsters), Ground, random).Count(), 2, 4);
            Assert.Equal(2, Poe2Expedition.Under(new(800, 800, Poe2Expedition.Kind.Elite), Ground, random).Count());
        }
        Assert.Empty(Poe2Expedition.Under(new(800, 800, Poe2Expedition.Kind.Chest), Ground, random));
    }

    [Fact]
    public void A_blast_reaches_37_cells()
    {
        Assert.True(Poe2Expedition.InBlast((0, 0), (37, 0)));
        Assert.False(Poe2Expedition.InBlast((0, 0), (37, 1)));
    }
}
