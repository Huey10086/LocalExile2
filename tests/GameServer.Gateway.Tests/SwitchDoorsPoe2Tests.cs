using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using GameServer.Data.Terrain;
using GameServer.Data.Terrain.Generation;
using Xunit;

namespace GameServer.Gateway.Tests;

/// <summary>The ground under a shut secret door (Poe2SwitchDoors), and both pairs in the generated levels of G1_8.</summary>
[Collection("Private campaign")]
public sealed class SwitchDoorsPoe2Tests(LocalBundles bundles) : IClassFixture<LocalBundles>
{
    sealed class LocalWorldFactAttribute : FactAttribute { public LocalWorldFactAttribute() => Skip = RealWorldPoe2Tests.SkipReason; }

    const int Side = 230;

    static ServerObjectPoe2 Door(bool shut) => new(Poe2SwitchDoors.CryptDoor, 100, 100, ["Positioned", "Transitionable", "TriggerableBlockage"], Model: "door.ao") { Shut = shut };

    static readonly DoodadHull Hull = DoodadHull.Load(_ =>
        "version 2\nextends \"nothing\"\nHull\n{\n\tproj_tri = \"-4 -4 4 -4 4 4\"\n\tproj_tri = \"-4 -4 4 4 -4 4\"\n}\n", "door.ao")!;

    [Fact]
    public void A_shut_door_closes_walk_and_shots_and_opening_it_gives_every_cell_back()
    {
        var level = new ServerLevelsPoe2.AreaData("generated", [.. Enumerable.Repeat((byte)5, Side * Side)], Side, Side, [], new Dictionary<string, int>())
            { ShotCells = [.. Enumerable.Repeat((byte)5, Side * Side)] };
        var (closed, sent, doors) = Program.Poe2ClosedByDoors(level, [Door(shut: true)], _ => Hull, on: true);
        int at = 100 * Side + 100;
        Assert.Equal((0, 0), (closed.Cells![at], closed.ShotCells![at]));
        Assert.True(sent[0].Shut);
        Assert.All(level.Cells!, c => Assert.Equal(5, c));                      // the level's own grid serves other instances
        Assert.Single(doors).Open();
        Assert.Equal(level.Cells!, closed.Cells!);
        Assert.Equal(level.ShotCells!, closed.ShotCells!);

        // Nothing shut: the very same level.
        Assert.Same(level, Program.Poe2ClosedByDoors(level, [Door(shut: false)], _ => Hull, on: true).Layout);
        // A door the server cannot close is not sent as closed either.
        foreach (var (hull, on) in new (DoodadHull?, bool)[] { (null, true), (Hull, false) })
        {
            var open = Program.Poe2ClosedByDoors(level, [Door(shut: true)], _ => hull, on);
            Assert.Equal(level.Cells!, open.Layout.Cells!);
            Assert.False(open.Objects[0].Shut);
            Assert.Empty(open.Doors);
        }
    }

    [LocalWorldFact]
    public void Each_generated_mausoleum_has_both_pairs_and_its_crypt_door_closes_the_only_way()
    {
        var types = Poe2SwitchDoors.Pairs.SelectMany(p => new Poe2ServerObjects.ObjectType[]
        {
            new(p.Switch, ["Positioned", "BaseEvents", "Animated", "InteractionAction"]),
            new(p.Door, ["Positioned", "BaseEvents", "Animated", "Transitionable", "TriggerableBlockage"],
                p.StartsBlocked ? "Metadata/Terrain/Woods/GraveyardDungeons/Feature/Thick_Hidden_Door_01_door.ao" : null),
        }).ToDictionary(t => t.Id);
        for (uint seed = 1; seed <= 5; seed++)
        {
            var layout = ServerLevelsPoe2.From(bundles.Generate("G1_8", seed));
            var served = Poe2SwitchDoors.Served(Poe2ServerObjects.InArea([.. layout.QuestTiles], types, []), new HashSet<string>());
            Assert.Equal(Poe2SwitchDoors.Pairs.SelectMany(p => new[] { p.Switch, p.Door }).Order(), served.Select(o => o.TypePath).Order());

            var (closed, _, doors) = Program.Poe2ClosedByDoors(layout, served, m => DoodadHull.Load(p => bundles.File(p) is { } b ? TerrainText.Decode(b) : null, m), on: true);
            int Open(ServerLevelsPoe2.AreaData a) => Reached(a, served.Single(o => o.TypePath == Poe2SwitchDoors.CryptSwitch));
            int shut = Open(closed);
            Assert.InRange(Open(layout) - shut, 1000, 20000);                  // the room behind it, more than its own cells
            Assert.Single(doors).Open();
            Assert.Equal(Open(layout), Open(closed));

            // The tomb's way down leads to where only it leads.
            var exits = Poe2Areas.Exits(new("G1_8", 8, 8, ["G1_7", "G1_9"]), layout.Objects!, [], roomTags: layout.RoomTags, telepads: layout.Telepads);
            var down = Assert.Single(exits, e => e.OpenedBy == Poe2SwitchDoors.MausoleumSwitch);
            Assert.Equal(layout.Telepads[1], down.InAreaTarget);
        }
    }

    // The cells joined to the open cell nearest to an object.
    static int Reached(ServerLevelsPoe2.AreaData a, ServerObjectPoe2 from)
    {
        var cells = a.Cells!;
        int start = Enumerable.Range(0, cells.Length).Where(i => cells[i] != 0).MinBy(i => Math.Pow(i % a.Width - from.GridX, 2) + Math.Pow(i / a.Width - from.GridY, 2));
        var seen = new bool[cells.Length];
        var next = new Stack<int>([start]);
        seen[start] = true;
        int count = 0;
        while (next.TryPop(out int i))
        {
            count++;
            foreach (int n in new[] { i - 1, i + 1, i - a.Width, i + a.Width })
                if (n >= 0 && n < cells.Length && cells[n] != 0 && !seen[n]) { seen[n] = true; next.Push(n); }
        }
        return count;
    }
}
