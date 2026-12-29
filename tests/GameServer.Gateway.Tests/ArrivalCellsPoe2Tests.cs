using System.Reflection;
using System.Text;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit.Abstractions;
using Cell = (int X, int Y);

namespace GameServer.Gateway.Tests;

/// <summary>Where a player appears in every campaign area, whichever way it comes: by each connection, from an area without a way
/// back, by the waypoint, at a login, over the ways inside the area and beside each checkpoint. LE2_ARRIVALS names a file for the
/// whole list, LE2_ARRIVAL_SEEDS how many seeds of each area are looked at.</summary>
[Collection("Private campaign")]
public sealed class ArrivalCellsPoe2Tests(ITestOutputHelper output, LocalBundles bundles) : IClassFixture<LocalBundles>
{
    sealed class LocalWorldTheoryAttribute : TheoryAttribute { public LocalWorldTheoryAttribute() => Skip = RealWorldPoe2Tests.SkipReason; }

    // The room points at which an arrival may stand on ground of its own without a way on. Only what lands within KnownReach of the point passes.
    // From each of them a town portal can be opened (Poe2TownPortals.TownFor); nothing else is served that leads on, unless told here.
    const int KnownReach = 30;
    static readonly (string Area, string Point, string Room, string Why)[] Known =
    [
        ("G3_9", "telepad2", "3_9/Rooms/Unique/boss.arm", "Mektul's arena, down the lift; its room places no way up"),
        ("G3_9", "telepad2", "3_9/Rooms/Unique/boss_flip.arm", "the same, mirrored"),
        ("G4_11_1a", "telepad", "4_11_1a/Rooms/Unique/entrance_01.arm", "the village where the row boat lands: all that the level places stands there"),
        ("G4_13", "checkpoint1", "SubArea_Kalguur/Rooms/Unique/entrance_act4.arm", "the Deserted Post: its door is the expedition's, which is not served, so nobody comes to this checkpoint"),
        ("G4_13", "checkpoint2", "SubArea_Kalguur/Rooms/Unique/end_act4.arm", "the same"),
        ("G6_6_1", "checkpoint5", "6_6_1/Rooms/Unique/landmark_01.arm", "bellyofthebeast_01.dgr places its landmark_void rooms without an edge; in 2 of 12 seeds this one touches no other ground, so nobody comes to its checkpoint"),
        ("G6_6_2", "telepad", "6_6_2/Rooms/Unique/boss_part2.arm", "the Beast's last arena: with it dead the Hooded One takes the player to the beach"),
        ("G6_7", "telepad", "6_7/Rooms/Unique/ziggurat_entrance_01.arm", "no ground at all, but no area leads to this one (WorldAreas \"[DNT] Endgame Transition\")"),
    ];

    [LocalWorldTheory]
    [InParts(9)]
    public async Task Every_arrival_is_on_ground_that_leads_on(int part, int parts)
    {
        string? file = Environment.GetEnvironmentVariable("LE2_ARRIVALS") is { Length: > 0 } named ? named : null;
        if (file is not null && part > 0) return;        // the first part writes the whole
        string typesAt = LocalStage.Of(Poe2ServerObjects.DefaultPath);
        int seeds = int.TryParse(Environment.GetEnvironmentVariable("LE2_ARRIVAL_SEEDS"), out int n) ? n : 1;
        var types = Poe2ServerObjects.Load(typesAt);
        var beside = typeof(InstanceSessionPoe2).GetMethod("Beside", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var list = new StringBuilder();
        var bad = new List<string>();
        try
        {
            output.WriteLine(Program.UsePoe2LaterActs(bundles.Read));
            var levels = new ServerLevelsPoe2(ServerLevelsPoe2.Mode.Prefer, typesAt + ".none", bundles.Generate, _ => { });
            uint ticket = 900_000;
            foreach (var area in InPartsAttribute.Of(Poe2Areas.Act1.Concat(Poe2Areas.LaterActs), part, parts, whole: file is not null))
                for (uint first = 1; first <= seeds; first++)
                {
                    uint seed = await levels.PlayableSeed(area.Id, first);
                    var layout = await levels.Load(area.Id, seed);
                    if (layout.Walkable is not { } walkable || layout.Objects is null) { list.AppendLine($"{area.Id}\t{seed}\tNOT GENERATED"); continue; }
                    var (exits, objects) = Program.Poe2Layout("arrivals", area.Hash, seed, layout);
                    var ground = Ground(layout.Cells!, layout.Width, layout.Height);
                    int largest = ground.Sizes.Max();
                    // What stands on a piece of ground and lets a player go on from it.
                    var ways = exits.Select(e => (Name: "exit " + (Poe2Areas.ByHash(e.DestinationHash16)?.Id ?? "?"), At: InstanceSessionPoe2.ExitTrigger(e.GridX, e.GridY, walkable))).ToList();
                    // The caravan's exits are made for each player, by where it is parked.
                    ways.AddRange(Poe2Travel.CaravanDoors(area, objects).Select(d => ("caravan " + d.Destination, InstanceSessionPoe2.ExitTrigger(d.Door.X, d.Door.Y, walkable))));
                    bool KnownPlace(Cell at) => layout.Points?.Any(p => Math.Max(Math.Abs(p.X - at.X), Math.Abs(p.Y - at.Y)) <= KnownReach
                        && Known.Any(k => k.Area == area.Id && k.Point == p.Name && p.Room.EndsWith(k.Room, StringComparison.OrdinalIgnoreCase))) == true;
                    void Arrives(string how, Cell at)
                    {
                        int piece = at.X >= 0 && at.Y >= 0 && at.X < layout.Width && at.Y < layout.Height ? ground.Piece[at.Y * layout.Width + at.X] : -1;
                        int size = piece < 0 ? 0 : ground.Sizes[piece];
                        var on = ways.Where(w => piece >= 0 && ground.Piece[w.At.Y * layout.Width + w.At.X] == piece).Select(w => w.Name).Distinct();
                        string line = $"{area.Id}\t{seed}\t{how}\t{at.X},{at.Y}\t{size}\t{largest}\t{string.Join(", ", on)}";
                        list.AppendLine(line);
                        if (size == 0 || size < largest && !on.Any()) { if (!KnownPlace(at)) bad.Add(line); }
                    }
                    Cell Spawn(Poe2Areas.Transfer? came)
                    {
                        ticket++;
                        if (came is not null) Poe2Areas.CameFrom[ticket] = came;
                        return Program.Poe2Spawn("arrivals", ticket, area.Hash, exits, objects, walkable, layout.Points);
                    }
                    Arrives("login", Spawn(null));
                    foreach (string id in area.Connections.Distinct())
                        if (Poe2Areas.ById(id) is { } from) Arrives("from " + id, Spawn(new(from.Hash)));
                    Arrives("from nowhere known", Spawn(new(1)));
                    if (Poe2Areas.WaypointArrival(objects, walkable) is not null) Arrives("waypoint", Spawn(new(1, ByWaypoint: true)));
                    foreach (var e in exits.Where(e => e.InAreaTarget is not null))
                        Arrives($"inside from {e.GridX},{e.GridY}", InstanceSessionPoe2.ExitTrigger(e.InAreaTarget!.Value.X, e.InAreaTarget.Value.Y, walkable));
                    var served = Poe2ServerObjects.InArea(objects, types, []);
                    var session = new InstanceSessionPoe2(new(0, 0, 100), area: area, walkable: walkable, exits: exits, serverObjects: served);
                    foreach (var c in served.Where(o => o.IsCheckpoint))
                        foreach (var (dx, dy) in new[] { (100, 0), (-100, 0), (0, 100), (0, -100) })
                            Arrives($"checkpoint {c.GridX},{c.GridY} seen from {dx},{dy}", (Cell)beside.Invoke(session, [c, (c.GridX + dx, c.GridY + dy)])!);
                }
        }
        finally
        {
            Poe2Areas.ServeLaterActs([]);
            (Poe2Travel.Current, Poe2Travel.Enabled) = (null, false);
        }
        if (file is not null) File.WriteAllText(file, list.ToString());
        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }

    // The pieces of joined walkable ground: each cell's piece (-1: blocked) and the pieces' sizes.
    static (int[] Piece, List<int> Sizes) Ground(byte[] cells, int w, int h)
    {
        var walkable = InstanceSessionPoe2.Walkable(cells, w, h)!;
        var piece = new int[w * h];
        Array.Fill(piece, -1);
        var sizes = new List<int>();
        var next = new Stack<Cell>();
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                if (piece[y * w + x] >= 0 || !walkable(x, y)) continue;
                int size = 0;
                piece[y * w + x] = sizes.Count;
                next.Push((x, y));
                while (next.TryPop(out var c))
                {
                    size++;
                    foreach (var (nx, ny) in ((int, int)[])[(c.X + 1, c.Y), (c.X - 1, c.Y), (c.X, c.Y + 1), (c.X, c.Y - 1)])
                        if (nx >= 0 && ny >= 0 && nx < w && ny < h && piece[ny * w + nx] < 0 && walkable(nx, ny))
                        {
                            piece[ny * w + nx] = sizes.Count;
                            next.Push((nx, ny));
                        }
                }
                sizes.Add(size);
            }
        return (piece, sizes);
    }
}
