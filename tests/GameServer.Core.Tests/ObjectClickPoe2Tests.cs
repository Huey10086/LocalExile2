using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The walk to a clicked stash, NPC, chest, portal and waypoint (PORTING-POE2.md, "The walk to a clicked object").</summary>
public class ObjectClickPoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static readonly (int X, int Y) Player = (200, 200), At = (280, 200);
    static readonly string[] Plain = ["Positioned", "BaseEvents", "Animated", "MinimapIcon", "InteractionAction"];

    static byte[] Click(uint id) => [.. BitConverter.GetBytes(InstanceSkillsPoe2.UseSkillId).Reverse(),
        .. Convert.FromHexString("002000C2660400FF08" + id.ToString("X8") + At.X.ToString("X8") + At.Y.ToString("X8"))];

    static byte[] MoveWest => Convert.FromHexString("006300BF4C00000000");

    static (InstanceSessionPoe2 Session, uint Id) Session(string kind, Func<int, int, bool>? open = null)
    {
        ServerObjectPoe2[] objects = kind switch
        {
            "stash" => [new(ServerObjectPoe2.StashPath, At.X, At.Y, Plain)],
            "stash and npc" => [new(ServerObjectPoe2.StashPath, At.X, At.Y, Plain), new("Metadata/NPC/Four_Act1/Somebody", 120, 200, [.. Plain, "NPC"])],
            "npc" => [new("Metadata/NPC/Four_Act1/Somebody", At.X, At.Y, [.. Plain, "NPC"])],
            "small npc" => [new("Metadata/NPC/Four_Act1/Somebody", At.X, At.Y, [.. Plain, "NPC"]) { Interaction = new(2, 10) }],
            "waypoint" => [new("Metadata/MiscellaneousObjects/Waypoint", At.X, At.Y, Plain)],
            _ => [],
        };
        ChestObjectPoe2[] chests = kind == "chest" ? [Poe2Chests.Of(new("Metadata/Chests/MossyChest11",
            ["Positioned", "BaseEvents", "Animated", "Chest", "Stats", "ObjectMagicProperties", "InteractionAction"], "m.ao", "Chest", 25, Drops: 10), At.X, At.Y)] : [];
        string who = "ObjectClick" + Guid.NewGuid();
        ushort area = Poe2Areas.ById("G1_2")!.Hash, town = Poe2Areas.ById("G1_town")!.Hash;
        if (kind == "portal") Poe2TownPortals.Set(who, new(area, 7, At.X, At.Y, town));
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: Player.X, GridY: Player.Y, Life: 100, Mana: 30), walkSpeed: 10, random: new Random(3),
            area: Poe2Areas.ById("G1_2"), serverObjects: objects, chests: chests, walkable: open)
            { TownPortalOn = kind == "portal", PortalCharacter = who, PortalInstance = 7 };
        if (open is not null) s.WalkArea = new Poe2Pathfinder.Area(400, 400, (x, y) => open(x, y) ? 255 : 0);
        s.Handle(AreaGenerated, 0);
        s.Tick(0);
        return (s, kind switch { "portal" => s.TownPortal!.Value.Id, "chest" => s.ChestId(0), _ => s.ServerObjectId(0) });
    }

    // Ticks until the server answers the arrival; when it did, and every cell on the way.
    static (double? Used, List<(int X, int Y)> Cells) Run(InstanceSessionPoe2 s, double until, double from = 0)
    {
        List<(int X, int Y)> cells = [];
        for (double t = from; t <= until; t += 1 / 30.0)
        {
            int sent = s.Tick(t).Count;
            bool used = s.TownPortal is null ? sent > 0 : s.LeavingTo is not null;   // the portal is listed again meanwhile
            var cell = s.Walk.Cell(t);
            if (cells.Count == 0 || cells[^1] != cell) cells.Add(cell);
            if (used) return (t, cells);
        }
        return (null, cells);
    }

    public static TheoryData<string> Kinds => ["stash", "npc", "small npc", "waypoint", "chest", "portal"];

    // The larger of object_size + 13 and the distance override, the size again less one, and in 1.0 the player's 4.
    static int Range(string kind) => (Protocol.Poe2Build.Is100 ? 4 : 0) + kind switch
    {
        "stash" => 16 + 3 - 1, "npc" => 17 + 4 - 1, "small npc" => 15 + 2 - 1, "waypoint" => 18 + 5 - 1, "chest" => 14 + 1 - 1, _ => 20 + 1 - 1,
    };

    [Theory, MemberData(nameof(Kinds))]
    public void The_walk_ends_at_the_clients_range(string kind)
    {
        var (s, id) = Session(kind);
        Assert.Equal([InstanceSkillsPoe2.ActionStarted(s.PlayerId, Player.X, Player.Y, At.X, At.Y, InstanceNpcsPoe2.InteractSkillId, 0x0400, id, sequence: 0x8001)], s.Handle(Click(id), 0));

        var (used, cells) = Run(s, 12);

        Assert.Equal((At.X - Range(kind), At.Y), cells[^1]);
        Assert.InRange(used!.Value, (80 - Range(kind)) / 10.0, (80 - Range(kind)) / 10.0 + 0.05);
    }

    [Theory, MemberData(nameof(Kinds))]
    public void The_walk_goes_round_closed_ground(string kind)
    {
        static bool Open(int x, int y) => x is < 230 or > 234 || y > 240;
        var (s, id) = Session(kind, Open);
        s.Handle(Click(id), 0);

        var (used, cells) = Run(s, 30);

        Assert.NotNull(used);
        Assert.All(cells, c => Assert.True(Open(c.X, c.Y), $"{c} is closed"));
        Assert.Contains(cells, c => c.Y > 240);
    }

    [Theory, MemberData(nameof(Kinds))]
    public void What_cannot_be_reached_is_not_used(string kind)
    {
        var (s, id) = Session(kind, (x, _) => x < 230);
        s.Handle(Click(id), 0);

        var (used, cells) = Run(s, 20);

        Assert.Null(used);
        Assert.All(cells, c => Assert.True(c.X < 230));
    }

    [Theory, MemberData(nameof(Kinds))]
    public void A_direction_key_ends_the_walk_where_it_is(string kind)
    {
        var (s, id) = Session(kind);
        s.Handle(Click(id), 0);
        Assert.Null(Run(s, 2).Used);

        s.Handle(MoveWest, 2);

        Assert.InRange(s.Walk.Cell(2).X, 219, 221);
        Assert.Null(Run(s, 12, 2).Used);
    }

    [Fact]
    public void A_click_on_another_object_ends_the_first_walk()
    {
        var (s, stash) = Session("stash and npc");
        uint npc = s.ServerObjectId(1);
        s.Handle(Click(stash), 0);
        Assert.Null(Run(s, 1).Used);

        s.Handle(Click(npc), 1);
        for (double t = 1; t < 20; t += 1 / 30.0)
            foreach (var m in s.Tick(t)) Assert.NotEqual(InstanceWaypointsPoe2.OpenUi(1, stash)[..2], m[..2]);

        Assert.Equal(npc, s.TalkingTo);
        Assert.InRange(s.Walk.Cell(20).X, 136, 146);
    }
}
