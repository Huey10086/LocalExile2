using System.Text.Json;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit;
using Cell = (int X, int Y);

namespace GameServer.Gateway.Tests;

/// <summary>The Riverbank from the start to the Miller with every class, on the generated levels of the installed 1.0
/// bundles: the two tutorial chests, and coming back at each step (<see cref="Poe2TutorialChests"/>).</summary>
[Collection("Private campaign")]
public sealed class TutorialChestsPoe2Tests(LocalBundles bundles) : IClassFixture<LocalBundles>
{
    sealed class LocalWorldFactAttribute : FactAttribute { public LocalWorldFactAttribute() => Skip = RealWorldPoe2Tests.SkipReason; }
    sealed class LocalWorldTheoryAttribute : TheoryAttribute { public LocalWorldTheoryAttribute() => Skip = RealWorldPoe2Tests.SkipReason; }

    static string Stage(string path) => LocalStage.Of(path);

    static readonly string[] ObjectTypes =
    [
        "Str/StrFour", "Int/IntFour", "Dex/DexFour", "StrDex/StrDexFour", "DexInt/DexIntFour", "StrInt/StrIntFour",
        "Str/StrFourb", "Int/IntFourb", "Dex/DexFourb", "StrDex/StrDexFourb", "DexInt/DexIntFourb", "StrInt/StrIntFourb",
    ];

    // What Auth keeps of a character between two entries, and what the Gateway keeps of the area instance.
    sealed class Save
    {
        public IReadOnlyList<string> Flags = [];
        public IReadOnlyList<Core.Accounts.SavedItem> Items = [];
        public IReadOnlyList<int> Opened = [];
    }

    [LocalWorldFact]
    public void The_off_hand_items_are_the_Characters_rows()
    {
        var items = Poe2Items.Load(Stage(Poe2Items.DefaultPath));
        using var rows = JsonDocument.Parse(File.ReadAllText(Stage("data/poe2/client-tables/Characters.json")));
        foreach (var c in rows.RootElement.EnumerateArray())
        {
            int row = c.TryGetProperty("_row", out var r) ? r.GetInt32() : 0;
            var column = c.GetProperty("StartingWeapon");
            string? given = Poe2TutorialChests.OffhandItems.GetValueOrDefault(row);
            Assert.Equal(column.ValueKind == JsonValueKind.Number ? column.GetInt32() : null, given is null ? null : (int?)items[given].Row);
        }
    }

    static bool[] Reached(ServerLevelsPoe2.AreaData layout, Cell from)
    {
        var seen = new bool[layout.Width * layout.Height];
        var queue = new Queue<Cell>([from]);
        seen[from.Y * layout.Width + from.X] = true;
        while (queue.TryDequeue(out var c))
            foreach (var n in new Cell[] { (c.X + 1, c.Y), (c.X - 1, c.Y), (c.X, c.Y + 1), (c.X, c.Y - 1) })
                if (layout.Walkable!(n.X, n.Y) && !seen[n.Y * layout.Width + n.X])
                {
                    seen[n.Y * layout.Width + n.X] = true;
                    queue.Enqueue(n);
                }
        return seen;
    }

    // An entry into the area, as the Gateway makes it from the save.
    static InstanceSessionPoe2 Enter(Save save, ServerLevelsPoe2.AreaData layout, Cell at, byte classRow, bool newInstance)
    {
        var items = Items.Value;
        var gems = Gems.Value;
        string type = "Metadata/Characters/" + ObjectTypes[classRow];
        string? gem = items.Values.FirstOrDefault(t => t.Hash == gems.StartingGem(type)!.Hash)?.Id;
        if (newInstance) save.Opened = [];
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(at.X, at.Y, 100, ClassRow: classRow), objectType: type, itemTypes: items,
            chests: [.. layout.Points.Select(p => Poe2TutorialChests.Of(Chests.Value, p.Name, p.X, p.Y, p.Angle, classRow, gem, new HashSet<string>(save.Flags)))
                .OfType<ChestObjectPoe2>()],
            openedChests: save.Opened, onChests: list => save.Opened = [.. list], walkable: layout.Walkable, gemTable: gems,
            quests: Quests.Value, area: Poe2Areas.ById("G1_1"),
            questFlags: save.Flags, onQuestFlags: f => save.Flags = [.. f], items: save.Items, onItems: list => save.Items = [.. list]);
        s.Handle(Convert.FromHexString("009A000000000000000000"), 0);
        return s;
    }

    static readonly Lazy<IReadOnlyDictionary<string, Poe2Items.ItemType>> Items = new(() => Poe2Items.Load(Stage(Poe2Items.DefaultPath)));
    static readonly Lazy<Poe2Chests.Table> Chests = new(() => Poe2Chests.Load(Stage(Poe2Chests.DefaultPath)));
    static readonly Lazy<Poe2Quests> Quests = new(() => Poe2Quests.Load(Stage(Poe2Quests.DefaultPath)));
    static readonly Lazy<Poe2Gems> Gems = new(() => Poe2Gems.Load(Stage(Poe2Gems.DefaultPath)));

    static byte[] Click(uint id, int x, int y) => Convert.FromHexString($"01A5002000C2660400FF08{id:X8}{x:X8}{y:X8}");

    [LocalWorldTheory]
    [InParts(4)]
    public void Every_class_walks_from_the_start_to_the_Miller_and_has_each_chests_item_once(int part, int parts)
    {
        foreach (uint seed in InPartsAttribute.Of(Enumerable.Range(1, 50).Select(n => (uint)n), part, parts))
        {
            var layout = ServerLevelsPoe2.From(bundles.Generate("G1_1", seed));
            var start = layout.Points.Single(p => p.Name == "default1" && p.Room.EndsWith("/entrance_intro.arm", StringComparison.OrdinalIgnoreCase));
            var reached = Reached(layout, (start.X, start.Y));
            bool Near(int x, int y) => Enumerable.Range(-4, 9).Any(dx => Enumerable.Range(-4, 9).Any(dy => reached[(y + dy) * layout.Width + x + dx]));
            var boss = Assert.Single(layout.Points, p => p.Name == "mapboss");
            Assert.True(reached[boss.Y * layout.Width + boss.X], $"seed {seed}: the Miller");
            foreach (string name in new[] { Poe2TutorialChests.Offhand, Poe2TutorialChests.SkillGem })
            {
                var chest = Assert.Single(layout.Points, p => p.Name == name);
                Assert.True(Near(chest.X, chest.Y), $"seed {seed}: {name}");
            }

            for (byte classRow = 0; classRow < 12; classRow++)
            {
                // Seed by seed another kind of character: a new one, and one that has been here before the chests were served.
                var save = new Save { Flags = seed % 2 == 0 ? ["SamuelZombieAttackSeen", "SamuelDyingWords"] : [] };
                var probe = Enter(save, layout, (start.X, start.Y), classRow, newInstance: true);
                // The first gems of the Marauder (0) and the Templar (5), two classes 1.0 does not offer, are "[DNT-UNUSED]"
                // items the item table leaves out.
                int expected = (Poe2TutorialChests.OffhandItems.ContainsKey(classRow) ? 1 : 0) + (classRow is 0 or 5 ? 0 : 1);
                Assert.Equal(expected, probe.Chests.Count);
                for (int i = 0; i < probe.Chests.Count; i++)
                {
                    var at = probe.Chests[i];
                    string item = at.QuestDrop!;
                    uint hash = Items.Value[item].Hash;
                    // Opened, and left without the item: closed again, in the same instance and in a new one.
                    foreach (bool newInstance in new[] { false, true, false })
                    {
                        var left = Enter(save, layout, (at.GridX, at.GridY), classRow, newInstance);
                        Assert.False(left.Chests[i].Opened, $"seed {seed} class {classRow} {item}");
                        left.Handle(Click(left.ChestId(i), at.GridX, at.GridY), 1);
                        left.Tick(5);
                        Assert.Equal(hash, Assert.Single(left.GroundItems).Value.Item.TypeHash);
                    }
                    // Taken.
                    var s = Enter(save, layout, (at.GridX, at.GridY), classRow, newInstance: false);
                    s.Handle(Click(s.ChestId(i), at.GridX, at.GridY), 1);
                    s.Tick(5);
                    var (id, ground) = Assert.Single(s.GroundItems);
                    s.Handle(Click(id, ground.GridX, ground.GridY), 6);
                    s.Tick(10);
                    Assert.Single(s.MainInventory, e => e.Item.TypeHash == hash);
                    // Back again: open, and the item is not given a second time, also once it is gone.
                    foreach (bool newInstance in new[] { false, true })
                    {
                        var back = Enter(save, layout, (start.X, start.Y), classRow, newInstance);
                        Assert.True(back.Chests[i].Opened);
                        Assert.Single(back.MainInventory, e => e.Item.TypeHash == hash);
                        Assert.Empty(back.Handle(Click(back.ChestId(i), at.GridX, at.GridY), 1));
                    }
                }
            }
        }
    }
}
