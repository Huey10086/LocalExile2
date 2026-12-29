using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit;

namespace GameServer.Core.Tests;

[Collection(SharedState.Name)]
public class MonsterPacksPoe2Tests : SharedState
{
    static readonly IReadOnlyList<Poe2MonsterPacks.Pack> Wolves =
        [new("G1-rottenwolf", 2, 4, [("Metadata/Monsters/Wolves/RottenWolf1_", 1)])];

    // An open 400 × 400 area, with a wall at x 200.
    static bool Open(int x, int y) => x is >= 0 and < 400 && y is >= 0 and < 400 && x != 200;

    [Fact]
    public void Packs_spread_over_open_ground_away_from_the_arrival_with_their_members_together()
    {
        var placed = Poe2MonsterPacks.Place(Wolves, Open, 400, 400, 159_600, [(50, 50)], new Random(3));

        Assert.InRange(placed.Count, 2 * Poe2MonsterPacks.MinimumPacks, 4 * 13);
        Assert.All(placed, o =>
        {
            Assert.Equal("Metadata/Monsters/Wolves/RottenWolf1_", o.Type);
            Assert.True(Open(o.X, o.Y) && Open(o.X + 1, o.Y) && Open(o.X - 1, o.Y), $"({o.X}, {o.Y}) against the wall");
            Assert.True(Math.Pow(o.X - 50, 2) + Math.Pow(o.Y - 50, 2) >= Math.Pow(Poe2MonsterPacks.ClearOfArrival - Poe2MonsterPacks.PackRadius - 1, 2));
        });
        Assert.Equal(placed.Count, placed.Select(o => (o.X, o.Y)).Distinct().Count());
    }

    // Recorded on the official server, 28 Dec, 1.0.1: the farthest member lay 17.6 cells from the middle, no two closer than 6, the middles 16 apart.
    [Fact]
    public void A_packs_members_lie_as_far_apart_as_recorded()
    {
        IReadOnlyList<Poe2MonsterPacks.Pack> five = [new("five", 5, 5, [("a", 1)])];
        static double Far((int X, int Y) a, (int X, int Y) b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));
        List<double> pairs = [];
        for (int seed = 0; seed < 20; seed++)
        {
            var placed = Poe2MonsterPacks.Place(five, Open, 400, 400, 159_600, [(50, 50)], new Random(seed));
            foreach (var pack in placed.Chunk(5))
                for (int i = 0; i < pack.Length; i++)
                    for (int j = 0; j < i; j++) pairs.Add(Far((pack[i].X, pack[i].Y), (pack[j].X, pack[j].Y)));
        }
        pairs.Sort();
        Assert.True(pairs[0] >= Poe2MonsterPacks.MembersApart, $"two members {pairs[0]} apart");
        Assert.InRange(pairs[^1], 35, 2 * Poe2MonsterPacks.SpreadRadius + 1);
        Assert.InRange(pairs[pairs.Count / 2], 17, 23);
    }

    // The wall splits the area; the arrival is left of it.
    [Fact]
    public void Packs_on_the_reached_ground_stay_on_the_arrivals_side_unless_a_way_leads_over()
    {
        (int Cells, int Left, int Right) Spread(params ((int, int), (int, int))[] ways)
        {
            var reached = Poe2MonsterPacks.Reached(Open, 400, 400, (50, 50), ways, out int cells);
            Assert.False(reached(-1, 0) || reached(400, 0) || reached(200, 50));
            var placed = Poe2MonsterPacks.Place(Wolves, reached, 400, 400, cells, [(50, 50)], new Random(3));
            return (cells, placed.Count(o => o.X < 200), placed.Count(o => o.X > 200));
        }
        Assert.NotEqual(0, Poe2MonsterPacks.Place(Wolves, Open, 400, 400, 159_600, [(50, 50)], new Random(3)).Count(o => o.X > 200));

        var alone = Spread();
        Assert.Equal((80_000, 0), (alone.Cells, alone.Right));
        Assert.True(alone.Left > 0);
        Assert.Equal(alone, Spread(((300, 300), (350, 350))));   // a way that starts beyond the wall is never taken
        Assert.Equal(alone, Spread(((-5, 200), (200, 200))));    // an end off the ground stands for the nearest cell, here left of the wall
        var both = Spread(((300, 300), (350, 350)), ((-5, 200), (203, 200)));
        Assert.Equal(159_600, both.Cells);
        Assert.True(both.Left > 0 && both.Right > 0);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(6)]
    public void No_member_starts_inside_anothers_body(int size)
    {
        IReadOnlyList<Poe2MonsterPacks.Pack> many = [new("many", 11, 11, [("a", 1)])];
        var placed = Poe2MonsterPacks.Place(many, Open, 400, 400, 159_600, [(50, 50)], new Random(3), sizeOf: _ => size);

        Assert.Equal(0, placed.Count % 11);
        for (int i = 0; i < placed.Count; i++)
            for (int j = 0; j < i; j++)
                Assert.False(Poe2Bodies.Blocks((placed[i].X, placed[i].Y), size, new(placed[j].X, placed[j].Y, size)));
    }

    const string Imp = "Metadata/Monsters/Urchins/MeleeUrchin1", Hag = "Metadata/Monsters/Hags/UrchinHag1",
        Werewolf = "Metadata/Monsters/Werewolves/WerewolfPack1", Prowler = "Metadata/Monsters/Werewolves/WerewolfProwler1";

    // G1-urchinshag (Clearfell): 1-4 imps, a Vile Hag leading 75 % of them, one more Hag in every pack.
    static readonly Poe2MonsterPacks.Pack Imps = new("G1-urchinshag", 1, 4, [(Imp, 50)], 1,
        new(75, 1, [Hag]), [(Hag, 1)]);

    [Fact]
    public void A_pack_has_its_leader_at_its_chance_and_its_additional_members()
    {
        int led = 0;
        for (int seed = 0; seed < 1000; seed++)
        {
            List<string> m = [];
            Under(Poe2MonsterPacks.AdditionalRule.One, () => m = Poe2MonsterPacks.Members(Imps, new Random(seed)));
            Assert.InRange(m.Count(v => v == Imp), 1, 4);
            int hags = m.Count(v => v == Hag);
            Assert.InRange(hags, 1, 2);
            if (hags == 2) led++;
        }
        Assert.InRange(led, 700, 800);
        Poe2MonsterPacks.Extras = false;
        try { Assert.All(Enumerable.Range(0, 50), seed => Assert.DoesNotContain(Hag, Poe2MonsterPacks.Members(Imps, new Random(seed)))); }
        finally { Poe2MonsterPacks.Extras = true; }
    }

    static void Under(Poe2MonsterPacks.AdditionalRule rule, Action check)
    {
        var before = Poe2MonsterPacks.Additions;
        Poe2MonsterPacks.Additions = rule;
        try { check(); }
        finally { Poe2MonsterPacks.Additions = before; }
    }

    // G2-marakethskeleton (The Halani Gates): 3-6 skeletons, Arbalest 5 and Golemancer 1 in AdditionalCounts.
    static readonly Poe2MonsterPacks.Pack Skeletons = new("G2-marakethskeleton", 3, 6, [("skeleton", 1)], 1, null, [("arbalest", 5), ("golemancer", 1)]);

    // The area's own number (WorldAreas +_44 / 100): packs are added until there are as many.
    [Theory]
    [InlineData(80)]
    [InlineData(235)]
    public void An_area_gets_as_many_monsters_as_its_row_says(int monsters)
    {
        var pack = new Poe2MonsterPacks.Pack("test", 3, 6, [("wolf", 1)]);
        int placed = Poe2MonsterPacks.Place([pack], (x, y) => x >= 0 && y >= 0 && x < 1500 && y < 1500, 1500, 1500, 1500 * 1500, [], new Random(3), monsters: monsters).Count;
        Assert.InRange(placed, monsters, monsters + 5);
    }

    [Theory]
    [InlineData(null, Poe2MonsterPacks.AdditionalRule.None)]
    [InlineData("1", Poe2MonsterPacks.AdditionalRule.One)]
    [InlineData("all", Poe2MonsterPacks.AdditionalRule.All)]
    [InlineData(" One ", Poe2MonsterPacks.AdditionalRule.One)]
    [InlineData("none", Poe2MonsterPacks.AdditionalRule.None)]
    public void The_setting_names_the_rule_and_none_is_the_default(string? setting, Poe2MonsterPacks.AdditionalRule rule) =>
        Assert.Equal(rule, Poe2MonsterPacks.RuleOf(setting));

    [Fact]
    public void One_additional_member_is_drawn_by_weight_and_a_fixed_seed_keeps_everything_else()
    {
        List<(int Pack, string Type, int X, int Y)> Run(int seed, List<bool>? companions = null)
        {
            var packOf = new List<int>();
            var placed = Poe2MonsterPacks.Place([Skeletons, .. Wolves], Open, 400, 400, 159_600, [], new Random(seed), packOf, companions: companions);
            Assert.Equal(placed.Count, packOf.Count);
            return [.. placed.Zip(packOf, (o, p) => (p, o.Type, o.X, o.Y))];
        }
        int arbalests = 0, golemancers = 0;
        for (int seed = 0; seed < 120; seed++)
        {
            List<(int Pack, string Type, int X, int Y)> all = [];
            Under(Poe2MonsterPacks.AdditionalRule.All, () => all = Run(seed));
            Under(Poe2MonsterPacks.AdditionalRule.One, () =>
            {
                var one = Run(seed);
                Assert.Equal(all.Where(one.Contains), one);                       // the same monsters at the same places, some left out
                Assert.Equal(all.Where(m => m.Type is not ("arbalest" or "golemancer")), one.Where(m => m.Type is not ("arbalest" or "golemancer")));
                Assert.All(one.GroupBy(m => m.Pack).Where(g => g.Any(m => m.Type == "skeleton")), g => Assert.Single(g, m => m.Type != "skeleton"));
                arbalests += one.Count(m => m.Type == "arbalest");
                golemancers += one.Count(m => m.Type == "golemancer");
            });
            Under(Poe2MonsterPacks.AdditionalRule.None, () =>
            {
                Assert.Equal(all.Where(m => m.Type is not ("arbalest" or "golemancer")), Run(seed));
                var drawn = new List<bool>();
                Assert.Equal(Run(seed, drawn).Where((_, i) => drawn[i]).Select(m => m.Type != "skeleton"), drawn.Where(d => d));
            });
        }
        Assert.InRange(golemancers / (double)(arbalests + golemancers), 0.12, 0.21);   // 1 of 6
    }

    [Fact]
    public void Without_random_members_the_drawn_one_is_the_pack_and_the_dice_stay_the_same()
    {
        var golem = new Poe2MonsterPacks.Pack("G1-mudgolem", 0, 0, [("golem", 1)], 3, null, [("golem", 1)], Upgrade: false);
        foreach (var rule in Enum.GetValues<Poe2MonsterPacks.AdditionalRule>())
            Under(rule, () =>
            {
                var random = new Random(4);
                Assert.Equal(["golem"], Poe2MonsterPacks.Members(golem, random, 77));
                Assert.Equal(rule switch { Poe2MonsterPacks.AdditionalRule.All => 6, Poe2MonsterPacks.AdditionalRule.One => 1, _ => 0 },
                    Poe2MonsterPacks.Members(Skeletons, random, 77).Count(m => m != "skeleton"));
                var same = new Random(4);
                same.Next(0, 1);
                for (int i = same.Next(3, 7); i > 0; i--) same.Next(1);
                Assert.Equal(same.Next(), random.Next());
            });
    }

    // Over every row of the tables: All grows packs beyond any size they name, One adds one at most.
    [Fact]
    public void Every_row_has_one_additional_member_at_most_under_one_and_none_under_none()
    {
        string[] files = [.. new[] { "monster-packs.json", "monster-packs-later.json", "monster-packs-endgame.json" }.Select(PresetWorldPoe2.Table)];
        if (!files.All(File.Exists)) return;
        var rows = files.SelectMany(p => Poe2MonsterPacks.Load(p).Values.SelectMany(v => v)).DistinctBy(p => p.Id).ToList();
        Assert.InRange(rows.Count(r => r.Additional is not null), 400, rows.Count);
        foreach (var row in rows)
        {
            int Size(Poe2MonsterPacks.AdditionalRule rule) { int n = 0; Under(rule, () => n = Poe2MonsterPacks.Members(row, new Random(9), 5).Count); return n; }
            int extra = row.Additional?.Sum(a => a.Count) ?? 0, all = Size(Poe2MonsterPacks.AdditionalRule.All), own = all - extra;
            Assert.Equal(own + Math.Min(1, extra), Size(Poe2MonsterPacks.AdditionalRule.One));
            Assert.Equal(own == 0 ? Math.Min(1, extra) : own, Size(Poe2MonsterPacks.AdditionalRule.None));
        }
    }

    // MonsterPacks row 67, G1-mudgolem (the Mud Burrow): MinCount and MaxCount 0, one additional Mud Simulacrum.
    [Fact]
    public void A_row_without_random_members_is_its_additional_ones_alone()
    {
        const string Golem = "Metadata/Monsters/MudGolem/MudGolemWet1";
        var row = new Poe2MonsterPacks.Pack("G1-mudgolem", 0, 0, [(Golem, 1)], 3, null, [(Golem, 1)], Upgrade: false);
        Assert.All(Enumerable.Range(0, 50), seed => Assert.Equal([Golem], Poe2MonsterPacks.Members(row, new Random(seed))));

        var packOf = new List<int>();
        var placed = Poe2MonsterPacks.Place([row], Open, 400, 400, 159_600, [], new Random(3), packOf);
        Assert.True(placed.Count >= Poe2MonsterPacks.MinimumPacks);
        Assert.Equal(packOf.Count, packOf.Distinct().Count());            // one to a pack
    }

    [Fact]
    public void Rows_are_picked_by_their_weight_in_the_area_and_reported()
    {
        // The Grelwood's werewolf pack weighs 15, the lone prowler 10.
        var packs = new List<Poe2MonsterPacks.Pack>
        {
            new("G1-werewolfpack", 2, 5, [(Werewolf, 100)], 15, null, [(Prowler, 1)]),
            new("G1-werewolfprowler", 1, 1, [(Prowler, 100)], 10, new(25, 1, [Prowler]), [(Prowler, 1)], Upgrade: false),
        };
        var rows = new List<Poe2MonsterPacks.Pack>();
        var packOf = new List<int>();
        for (int seed = 0; seed < 30; seed++)
            Poe2MonsterPacks.Place(packs, Open, 400, 400, 159_600, [], new Random(seed), packOf, rows);
        double share = rows.Count(r => r.Id == "G1-werewolfpack") / (double)rows.Count;
        Assert.InRange(share, 0.52, 0.68);                                // 15 / 25
        Assert.Contains(rows, r => !r.Upgrade);
    }

    [Fact]
    public void Old_pack_files_load_with_the_defaults()
    {
        string path = Path.Combine(Path.GetTempPath(), $"monster-packs-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, """
            {"G1_2":[{"id":"a","min":1,"max":4,"entries":[["X",1]]},
              {"id":"b","min":1,"max":4,"entries":[["Y",1]],"weight":3,"upgrade":false,
               "leader":{"chance":75,"count":1,"varieties":["Z"]},"additional":[["Z",1]]}]}
            """);
        try
        {
            var packs = Poe2MonsterPacks.Load(path)["G1_2"];
            Assert.Equal((1, true, null), (packs[0].Weight, packs[0].Upgrade, packs[0].Leader));
            Assert.Equal((3, false), (packs[1].Weight, packs[1].Upgrade));
            Assert.Equal(new[] { "Z" }, packs[1].Leader!.Varieties);
            Assert.Equal([("Z", 1)], packs[1].Additional!);
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_member_with_a_Preload_or_a_ControlZone_needs_no_boss_switch_on_1_0(bool bosses)
    {
        static Poe2Monsters.Variety Variety(string name, params string[] added) =>
            new($"Metadata/Monsters/Test/{name}", 1, [.. MonsterObjectPoe2.BaseComponents, .. added]);
        Poe2Monsters.Variety[] all = [Variety("Plain"), Variety("Wolf", "Preload"), Variety("Lurker", "ControlZone"),
            Variety("Banner", "StateMachine", "Preload", "ControlZone"), Variety("Tower", "Preload", "LimitedLifespan"), Variety("Chest", "Chest")];
        Poe2MonsterPacks.Pack pack = new("Mixed", 1, 1, [(all[0].Id, 1)], Additional: [.. all.Skip(1).Select(v => (v.Id, 1))]);
        var members = Poe2MonsterPacks.Place([], Open, 400, 400, 159_600, [], new Random(1));
        Under(Poe2MonsterPacks.AdditionalRule.All, () => members = Poe2MonsterPacks.Place([pack], Open, 400, 400, 159_600, [], new Random(1)));   // one of each kind
        var notes = new List<string>();
        MonsterObjectPoe2.AllowNoDataExtras = bosses;

        var monsters = Poe2Monsters.InArea(members, all.ToDictionary(v => v.Id), 2, [], notes);

        int packs = members.Count / all.Length;
        int made = 1 + 3 + (bosses ? 1 : 0);          // the tower only with the switch, the chest never
        Assert.Equal(all.Take(made).Select(v => (v.Id, packs)).Order(), monsters.GroupBy(m => m.VarietyId).Select(g => (g.Key, g.Count())).Order());
        Assert.Equal(members.Count - monsters.Count, notes.Count);
        Assert.Equal((12, 13), (monsters.First(m => m.VarietyId == all[1].Id).Object.ComponentIndex("Preload"),
            monsters.First(m => m.VarietyId == all[3].Id).Object.ComponentIndex("Preload")));
    }

    [Fact]
    public void No_packs_without_any()
    {
        Assert.Empty(Poe2MonsterPacks.Place([], Open, 400, 400, 159_600, [], new Random(3)));
    }

    [Fact]
    public void A_corridor_too_small_for_the_pack_ends_and_keeps_the_arrival_clear()
    {
        // A corridor 9 wide, open from 0 to 400; the arrival's circle leaves only its last cells.
        const int height = 9;
        foreach (int left in new[] { 30, 12 })
        {
            int width = 50 + Poe2MonsterPacks.ClearOfArrival + left;
            bool Corridor(int x, int y) => x >= 0 && x < width && y is >= 0 and < height;
            var packs = new List<Poe2MonsterPacks.Pack> { new("G1-rottenwolf", 40, 40, [("wolf", 1)]) };
            List<Poe2Areas.PlacedObject> Place(int seed) => Poe2MonsterPacks.Place(packs, Corridor, width, height, width * height, [(50, 4)], new Random(seed), sizeOf: _ => 3);
            int least = int.MaxValue;
            for (int seed = 0; seed < 20; seed++)
            {
                var placed = Place(seed);
                least = Math.Min(least, placed.Count);
                Assert.Equal(placed.Select(o => (o.X, o.Y)), Place(seed).Select(o => (o.X, o.Y)));
                Assert.All(placed, o =>
                {
                    Assert.True(Corridor(o.X, o.Y));
                    Assert.True(Math.Abs(o.X - 50) > Poe2MonsterPacks.ClearOfArrival - 40 * 3, $"{o.X}");
                });
                for (int i = 0; i < placed.Count; i++) for (int j = 0; j < i; j++) Assert.False(Poe2Bodies.Blocks((placed[i].X, placed[i].Y), 3, new(placed[j].X, placed[j].Y, 3)));
            }
            Assert.InRange(least, 0, 40 * Poe2MonsterPacks.MinimumPacks - 1);      // fewer than asked for: the rest is left out
        }
    }
}
