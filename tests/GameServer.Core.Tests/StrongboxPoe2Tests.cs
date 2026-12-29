using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit.Abstractions;

namespace GameServer.Core.Tests;

/// <summary>Strongboxes: what an area draws, the guards that come pack by pack, the items after the last, and what a visit
/// leaves (poe2-items-crafting.md, "Strongboxes"). On the real tables; without them a test checks nothing.</summary>
[Collection(SharedState.Name)]
public sealed class StrongboxPoe2Tests : IDisposable
{
    // As the server is played (Game_POE2_BOSSES=1): without it three groups have members it does not write.
    readonly bool _extras = MonsterObjectPoe2.AllowNoDataExtras;
    readonly ITestOutputHelper _output;
    // The tests of what a visit leaves kill pack by pack, so they wait for each (Game_POE2_STRONGBOX_TIMER=0); the recorded clock has its own.
    public StrongboxPoe2Tests(ITestOutputHelper output)
    {
        (_output, MonsterObjectPoe2.AllowNoDataExtras) = (output, true);
        (InstanceSessionPoe2.StrongboxTimer, Poe2DropCells.OneCell, InstanceSessionPoe2.DropsInTurn) = (false, false, false);
    }
    public void Dispose()
    {
        MonsterObjectPoe2.AllowNoDataExtras = _extras;
        (InstanceSessionPoe2.StrongboxTimer, Poe2DropCells.OneCell, InstanceSessionPoe2.DropsInTurn) = (true, true, true);
    }

    // Recorded on the official server, 28 Dec, 1.0.1, three boxes: the packs 0.8 to 1.3 s apart whatever was killed, the guards 12 to 78 cells
    // from the box, the items on one cell and 0.1 s apart after the last guard.
    [Fact]
    public void The_packs_come_by_the_clock_and_the_items_one_by_one_after_the_last_guard()
    {
        if (!Ready) return;
        (InstanceSessionPoe2.StrongboxTimer, Poe2DropCells.OneCell, InstanceSessionPoe2.DropsInTurn) = (true, true, true);
        var box = Box(5, rarities: [1]);
        List<Poe2Strongboxes.State> saved = [];
        var s = World(box, saved);
        s.DropFlight = true;
        int guards = box.Drawn.Sum(p => p.Members.Count), before = 0;
        s.Handle(Click(s), 0);
        List<double> came = [];
        double now = 0, opened = -1;
        for (; now < 30 && came.Count < box.Packs.Count; now += 0.02)
        {
            s.Tick(now);
            if (opened < 0 && s.Chests[0].Started) opened = now;
            if (Awake(s, guards) is var up && up > before) { came.Add(now); before = up; }
        }
        Assert.Equal(box.Packs.Count, came.Count);
        Assert.Equal(box.Packs.Sum(p => p.Members.Count), before);
        Assert.InRange(came[0] - opened, 0.38, 0.45);
        Assert.All(came.Zip(came.Skip(1), (a, b) => b - a), gap => Assert.InRange(gap, 0.78, 1.34));
        for (double end = now + 3; now < end; now += 0.05) s.Tick(now);
        Assert.Empty(OfBox(s));
        Assert.False(s.Chests[0].Opened);
        s.Arrange("killall", now);
        List<int> fell = [];
        for (double end = now + 3; now < end; now += 0.02)
            if (s.Tick(now).Count(m => s.StrongboxItems.Any(i => s.GroundItems.TryGetValue(i, out var g) && m.SequenceEqual(DropFlightPoe2Tests.Created(i, g, falling: true)))) is > 0 and var n) fell.Add(n);
        Assert.True(s.Chests[0].Opened);
        Assert.Equal(OfBox(s).Count, fell.Sum());
        Assert.All(fell, n => Assert.Equal(1, n));
        Assert.True(saved.Single().Done);
    }

    // The three recorded boxes (G1_8, G1_9, G1_13_1: 28 Dec, 1.0.1) had the Ezomytes' group; the later acts' areas name their own cultures.
    [Theory]
    [InlineData("G1_8", "1")]
    [InlineData("G1_9", "1")]
    [InlineData("G1_13_1", "1")]
    [InlineData("G2_3", "4")]
    [InlineData("G3_3", "2")]
    [InlineData("G4_2_1", "9")]
    [InlineData("G5_1", "12")]
    public void The_area_s_culture_says_which_guards_come(string area, string group)
    {
        if (!Ready) return;
        Poe2Strongboxes.ByCulture = true;
        var row = Table.Value.Areas[area];
        IEnumerable<string> Groups() => Enumerable.Range(0, 50).Select(seed => Poe2Strongboxes.Roll(Table.Value, Level, Weights, (230, 200), 0, new Random(seed), row)!.Group);
        Assert.All(Groups(), g => Assert.Equal(group, g));
        // Without the area's row, or without the switch, any group.
        Assert.True(Enumerable.Range(0, 50).Select(seed => Box(seed).Group).Distinct().Count() > 5);
        Poe2Strongboxes.ByCulture = false;
        Assert.True(Groups().Distinct().Count() > 5);
    }

    [Fact]
    public void Two_cultures_of_an_area_share_its_boxes_by_their_weights()
    {
        if (!Ready) return;
        Poe2Strongboxes.ByCulture = true;
        var row = new Poe2Strongboxes.AreaChance(100, 0, Weights) { Guards = [("4", 60), ("1", 40)] };
        var drawn = Enumerable.Range(0, 1000).Select(seed => Poe2Strongboxes.Roll(Table.Value, Level, Weights, (230, 200), 0, new Random(seed), row)!.Group).ToList();
        Assert.Equal(["1", "4"], drawn.Distinct().Order());
        Assert.InRange(drawn.Count(g => g == "4"), 540, 660);
    }

    static readonly bool Ready = PresetWorldPoe2.Ready && File.Exists(PresetWorldPoe2.Table("strongboxes.json")) && File.Exists(PresetWorldPoe2.Table("monster-packs-strongbox.json"));
    static readonly Lazy<IReadOnlyDictionary<string, Poe2Monsters.Variety>> Varieties = new(() => Poe2Monsters.Load(PresetWorldPoe2.Table("monster-varieties-strongbox.json")));
    static readonly Lazy<IReadOnlyList<Poe2Monsters.LevelStats>> Levels = new(() => Poe2Monsters.LoadLevels(PresetWorldPoe2.Table("default-monster-stats.json")));
    static readonly Lazy<Poe2Chests.Table> Chests = new(() => Poe2Chests.Load(PresetWorldPoe2.Table("chests.json")));
    static readonly List<string> LeftOut = [];
    static readonly Lazy<Poe2Strongboxes.Table> Table = new(() => Poe2Strongboxes.WithWorking(
        Poe2Strongboxes.Load(PresetWorldPoe2.Table("strongboxes.json"), PresetWorldPoe2.Table("monster-packs-strongbox.json")),
        id => Varieties.Value.GetValueOrDefault(id) is { } v && MonsterObjectPoe2.CanSerialize(v.Components) && (v.AttackEffect >= 0 || v.Ranged is not null), LeftOut));

    const int Level = 60;
    static readonly int[] Weights = [150, 89, 40, 21];

    static Poe2Strongboxes.Placed Box(int seed, int level = Level, int[]? rarities = null) =>
        Poe2Strongboxes.Roll(Table.Value, level, rarities ?? Weights, (230, 200), 0, new Random(seed))!;

    // The guards as the Gateway makes them (Program.Poe2StrongboxGuards), one cell for all: only a resurrection uses it.
    static List<Poe2Monster> Guards(Poe2Strongboxes.Placed box)
    {
        List<Poe2Monster> made = [];
        for (int p = 0; p < box.Drawn.Count; p++)
            foreach (string id in box.Drawn[p].Members)
                made.AddRange(Poe2Monsters.InArea([new(id, null, null, box.X + 6 + made.Count % 9, box.Y + made.Count / 9, 0)], Varieties.Value, Level, Levels.Value, [])
                    .Select(m => m with { Dormant = true, StrongboxGuard = (box.Number, p, made.Count) }));
        return made;
    }

    static InstanceSessionPoe2 World(Poe2Strongboxes.Placed box, List<Poe2Strongboxes.State> saved, params SavedItem[] items)
    {
        var row = Poe2Classes.Of(CharacterClass.Warrior);
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, Life: 1_000_000, Skills: Poe2StartingSkills.For(row, null)), random: new Random(3),
            monsters: Guards(box), chests: [Poe2Strongboxes.ObjectOf(box, Chests.Value)!], itemTypes: PresetWorldPoe2.Items, gemTable: PresetWorldPoe2.Gems,
            mods: PresetWorldPoe2.Mods, items: items, levelStarts: [.. Enumerable.Range(0, 100).Select(l => (uint)l * 40_000_000)])   // no level gained: it would give the character its own life for the million
        
        { StrongboxTable = Table.Value, StrongboxStates = [.. saved], OnStrongbox = state => { saved.RemoveAll(x => x.Box == state.Box); saved.Add(state); } };
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        return s;
    }

    static byte[] Click(InstanceSessionPoe2 s) => Convert.FromHexString("01A5" + "00" + "2000C266" + "0400" + "FF" + "08" + s.ChestId(0).ToString("X8") + "000000E6" + "000000C8");

    static List<byte[]> Run(InstanceSessionPoe2 s, double from, double to)
    {
        List<byte[]> sent = [];
        for (double t = from; t <= to; t += 0.05) sent.AddRange(s.Tick(t));
        return sent;
    }

    static List<WorldItemObjectPoe2> OfBox(InstanceSessionPoe2 s) => [.. s.StrongboxItems.Where(s.GroundItems.ContainsKey).Select(i => s.GroundItems[i])];

    static int Awake(InstanceSessionPoe2 s, int guards) => Enumerable.Range(0, guards).Count(i => !s.IsDormant(i) && s.MonsterLife(i) > 0);

    [Fact]
    public void Every_area_level_has_nine_kinds_and_all_groups_guard_them()
    {
        if (!Ready) return;
        foreach (int level in new[] { 14, 44, 45, 64, 65, 82 })
            Assert.Equal(9, Table.Value.Kinds.Count(k => level >= k.MinLevel && level <= k.MaxLevel));
        Assert.Equal(13, Table.Value.Groups.Count);
        // The one guard without an attack of its own is named, and no pack has it.
        Assert.Equal(["Metadata/Monsters/LeagueAbyss/Pit/Cocoons2Abyss_legs_inheritStrongbox"], LeftOut);
        Assert.All(Table.Value.Kinds, k => Assert.NotNull(Poe2Strongboxes.ObjectOf(Box(1) with { Kind = k }, Chests.Value)));
    }

    [Fact]
    public void Kinds_and_rarities_come_by_their_weights_and_the_packs_by_the_level()
    {
        if (!Ready) return;
        var boxes = Enumerable.Range(0, 4000).Select(n => Box(n)).ToList();
        int total = Table.Value.Kinds.Where(k => Level >= k.MinLevel && Level <= k.MaxLevel).Sum(k => k.Weight);
        foreach (var kind in boxes.GroupBy(b => b.Kind))
        {
            double expected = 4000.0 * kind.Key.Weight / total;
            Assert.InRange(kind.Count(), expected - 5 * Math.Sqrt(expected), expected + 5 * Math.Sqrt(expected));
        }
        for (int r = 0; r < 3; r++)
        {
            double expected = 4000.0 * Weights[r] / 279;
            Assert.InRange(boxes.Count(b => b.Rarity == r), expected - 5 * Math.Sqrt(expected), expected + 5 * Math.Sqrt(expected));
        }
        Assert.All(boxes.Where(b => b.Rarity == 0), b => Assert.InRange(b.Packs.Count, b.Kind.MinPacks, b.Kind.MaxPacks));
        Assert.All(boxes.Where(b => b.Kind.MinLevel == 45), b => Assert.Equal((5, 7), (b.Kind.MinPacks, b.Kind.MaxPacks)));
        Assert.All(boxes.Where(b => b.Rarity == 1), b => Assert.InRange(b.Mods.Count(m => m.Section == ModSection.Explicit), 1, 2));
        Assert.All(boxes.Where(b => b.Rarity == 2), b => Assert.InRange(b.Mods.Count(m => m.Section == ModSection.Explicit), 2, 6));
        // The modifier's packs come on top, in their rarity.
        Assert.All(boxes, b => Assert.Equal(b.Stat("number_of_additional_rare_packs_to_summon"), b.Packs.Count(p => p.Rarity == MonsterRarity.Rare)));
        // The implicit the client shows is the number drawn.
        Assert.All(boxes.Where(b => b.Rarity == 0), b => Assert.Contains(b.Packs.Count, Poe2Strongboxes.ObjectOf(b, Chests.Value)!.Mods[0].Values));
    }

    [Fact]
    public void An_area_gets_one_by_its_chance_clear_of_the_ways_in()
    {
        if (!Ready) return;
        int with = Enumerable.Range(0, 1000).Count(n => Poe2Strongboxes.InArea(Table.Value, "G2_3", 20, (x, y) => x > 0 && y > 0 && x < 500 && y < 500, 500, 500,
            [(100, 100)], [(300, 300)], new Random(n)) is { Count: > 0 } boxes && boxes.All(b => Math.Max(Math.Abs(b.X - 100), Math.Abs(b.Y - 100)) >= Poe2Strongboxes.ClearOfArrival));
        double expected = 10.0 * Table.Value.Areas["G2_3"].Chance;
        Assert.InRange(with, expected - 5 * Math.Sqrt(expected), expected + 5 * Math.Sqrt(expected));
        Assert.Empty(Poe2Strongboxes.InArea(Table.Value, "G1_town", 20, (_, _) => true, 500, 500, [], [], new Random(1)));
    }

    [Fact]
    public void Its_guards_come_pack_by_pack_away_from_the_player_and_its_items_after_the_last()
    {
        if (!Ready) return;
        var box = Box(5, rarities: [1]);
        List<Poe2Strongboxes.State> saved = [];
        var s = World(box, saved);
        s.DropFlight = true;
        List<byte[]> sent = [];
        int guards = box.Drawn.Sum(p => p.Members.Count);
        s.Handle(Click(s), 0);
        double now = 0;
        while (saved.Count == 0 && now < 10) Run(s, now, now += 0.1);
        double opened = now;
        Assert.True(s.Chests[0].Started);
        Assert.False(s.Chests[0].Opened);
        Assert.Empty(s.Handle(Click(s), now));                     // no second click
        Run(s, now, now += 1.5);
        Assert.Equal(0, Awake(s, guards));
        Run(s, now, now += 1);
        for (int p = 0; p < box.Packs.Count; p++)
        {
            Assert.Equal(box.Packs[p].Members.Count, Awake(s, guards));
            Assert.Empty(OfBox(s));                                // what a guard drops lies where it fell
            Assert.False(s.Chests[0].Opened);
            s.Arrange("killall", now);
            sent = Run(s, now, now += 0.5);
        }
        Assert.True(s.Chests[0].Opened);
        Assert.InRange(OfBox(s).Count, box.Kind.Items, 2 * box.Kind.Items + 8);
        Assert.All(s.GroundItems.Where(g => OfBox(s).Contains(g.Value)), g =>
            Assert.Contains(sent, m => m.SequenceEqual(DropFlightPoe2Tests.Created(g.Key, g.Value, falling: true))));
        Assert.Equal(s.GroundItems.Count, s.GroundItems.Values.Select(g => (g.GridX, g.GridY)).Distinct().Count());   // each on a cell of its own
        Assert.All(OfBox(s), g => Assert.True(Math.Pow(g.GridX - 230, 2) + Math.Pow(g.GridY - 200, 2) <= Poe2DropCells.Radius * Poe2DropCells.Radius));
        Assert.True(saved.Single().Done);
        int items = s.GroundItems.Count;
        Run(s, now, now += 5);
        Assert.Equal(items, s.GroundItems.Count);
        Assert.Empty(s.Handle(Click(s), now));
    }

    [Fact]
    public void Leaving_and_dying_neither_refill_the_box_nor_lose_its_items()
    {
        if (!Ready) return;
        var box = Box(5, rarities: [1]);
        List<Poe2Strongboxes.State> saved = [];
        var s = World(box, saved);
        int guards = box.Drawn.Sum(p => p.Members.Count), first = box.Packs[0].Members.Count, second = box.Packs[1].Members.Count;
        s.Handle(Click(s), 0);
        double now = 0;
        Run(s, now, now += 10);
        s.Arrange("killall", now);
        Run(s, now, now += 1);
        Assert.Equal(second, Awake(s, guards));
        s.Handle(Convert.FromHexString("006C0000"), now);          // Resurrect at Checkpoint
        Run(s, now, now += 1);
        Assert.Equal(second, Awake(s, guards));                    // the dead ones stay dead
        Assert.Equal(first, saved.Single().Killed.Count);

        var again = World(box, saved);                             // another visit: the first pack is not there again
        Assert.True(again.Chests[0].Started);
        Assert.Empty(again.Handle(Click(again), 0));
        now = 0;
        Run(again, now, now += 1);
        Assert.Equal(second, Awake(again, guards));
        for (int p = 1; p < box.Packs.Count; p++) { again.Arrange("killall", now); Run(again, now, now += 0.5); }
        Assert.NotEmpty(OfBox(again));

        var third = World(box, saved);                             // and one whose items came out stays empty
        Assert.True(third.Chests[0].Opened);
        Run(third, 0, 5);
        Assert.Equal(0, Awake(third, guards));
        Assert.Empty(third.GroundItems);
    }

    [Fact]
    public void Each_kind_gives_what_it_is_named_for()
    {
        if (!Ready) return;
        foreach (var kind in Table.Value.Kinds.Where(k => k.MinLevel == 65))
        {
            var context = new Poe2DropContext(80, Source: Poe2DropSource.Chest);
            var items = Poe2Drops.RollOnly(new(PresetWorldPoe2.Items, PresetWorldPoe2.Gems, PresetWorldPoe2.Mods), context, 60, Poe2Strongboxes.OnlyOf(kind), Poe2Strongboxes.GearOf(kind), new Random(4));
            var types = items.Select(i => PresetWorldPoe2.Items.Values.First(t => t.Hash == i.TypeHash)).ToList();
            Assert.Equal(60, types.Count);
            if (Poe2Strongboxes.GearOf(kind) is { } gear) Assert.All(types, t => Assert.True(gear(t), $"{kind.Type}: {t.Id}"));
            else if (Poe2Strongboxes.OnlyOf(kind) == Poe2Drops.Kind.Currency) Assert.All(types, t => Assert.Contains("/Currency/", t.Id));
        }
        // Ornate: improved rarity, Researcher's too; the plain one none.
        int Own(string name) => Enumerable.Range(0, 400).Select(n => Box(n)).First(b => b.Kind.Type.EndsWith(name, StringComparison.Ordinal)).KindRarity;
        Assert.Equal(0, Own("BasicStrongbox"));
        Assert.Equal(100, Own("OrnateStrongbox"));
    }

    const string Cur = "Metadata/Items/Currency/";

    static SavedItem Held(string id, int count = 1) =>
        new(1, 0, 0, PresetWorldPoe2.Items[Cur + id].Hash, (ushort)count);

    static int Left(InstanceSessionPoe2 s, string id) => s.MainInventory.Where(e => e.Item.TypeHash == PresetWorldPoe2.Items[Cur + id].Hash).Sum(e => e.Item.StackSize);

    static IReadOnlyList<byte[]> UseOn(InstanceSessionPoe2 s, string id, uint target, double now) => s.Handle(Convert.FromHexString("009200" + 1.ToString("X8")
        + s.MainInventory.First(e => e.Item.TypeHash == PresetWorldPoe2.Items[Cur + id].Hash).Id.ToString("X8") + target.ToString("X8")), now);

    static List<Poe2Strongboxes.Mod> Explicits(Poe2Strongboxes.Placed box) => [.. box.Mods.Where(m => m.Section == ModSection.Explicit).Select(m => Table.Value.Mods.Single(t => t.Hash == m.Hash))];

    // The rarities each currency takes are the client's own checks (0x142155f70 to 0x142156580).
    [Theory]
    [InlineData("CurrencyUpgradeToMagic", 0, 0, 1)]
    [InlineData("CurrencyAddModToMagic", 1, 1, 1)]
    [InlineData("CurrencyUpgradeMagicToRare", 1, 1, 2)]
    [InlineData("CurrencyUpgradeToRare", 0, 1, 2)]
    [InlineData("CurrencyAddModToRare", 2, 2, 2)]
    [InlineData("CurrencyRerollRare", 2, 2, 2)]
    [InlineData("CurrencyRemoveMod", 1, 2, -1)]
    [InlineData("CurrencyModValues", 1, 2, -1)]
    [InlineData("CurrencyCorrupt", 9, 9, -1)]
    [InlineData("CurrencyIdentification", 9, 9, -1)]
    [InlineData("CurrencyUpgradeRandomly", 9, 9, -1)]
    [InlineData("CurrencyAddEquipmentSocket", 9, 9, -1)]
    public void A_currency_works_on_a_box_as_the_client_checks_it(string id, int from, int to, int becomes)
    {
        if (!Ready) return;
        Assert.True(PresetWorldPoe2.Items.ContainsKey(Cur + id), id);
        int changed = 0;
        for (int seed = 0; seed < 400; seed++)
        {
            var box = Box(seed);
            // A rare box is drawn with all the server carries out (four families), so an Exalted Orb needs one gone first.
            if (id == "CurrencyAddModToRare" && box.Rarity == 2)
            {
                Assert.Null(Poe2Strongboxes.Use(Table.Value, box, Cur + id, 0, Level, new Random(seed), out string full));
                Assert.Equal("no modifier is left for it", full);
                box = Poe2Strongboxes.Use(Table.Value, box, Cur + "CurrencyRemoveMod", 0, Level, new Random(seed), out _)!;
            }
            var before = Explicits(box);
            var made = Poe2Strongboxes.Use(Table.Value, box, Cur + id, 0, Level, new Random(seed), out string why);
            if (box.Rarity < from || box.Rarity > to) { Assert.Null(made); Assert.NotEqual("", why); continue; }
            if (made is null) { Assert.Equal(id == "CurrencyRemoveMod" || id == "CurrencyModValues" ? "it has no modifier" : "no modifier is left for it", why); continue; }
            changed++;
            var after = Explicits(made);
            Assert.Equal(becomes < 0 ? box.Rarity : becomes, made.Rarity);
            int side = made.Rarity == 1 ? 1 : 3;
            Assert.All(after.GroupBy(m => m.Generation), g => Assert.InRange(g.Count(), 1, side));
            Assert.Equal(after.Count, after.SelectMany(m => m.Families).Distinct().Count());
            Assert.All(after, m => Assert.True(m.Works && m.Level <= Level));
            int kept = before.Intersect(after).Count();
            switch (id)
            {
                case "CurrencyUpgradeToMagic": Assert.Single(after); break;
                case "CurrencyAddModToMagic" or "CurrencyUpgradeMagicToRare" or "CurrencyAddModToRare": Assert.Equal((before.Count, before.Count + 1), (kept, after.Count)); break;
                case "CurrencyUpgradeToRare": Assert.InRange(after.Count, 2, 4); break;
                case "CurrencyRerollRare": Assert.Equal(before.Count, after.Count); Assert.InRange(kept, before.Count - 1, before.Count); break;
                case "CurrencyRemoveMod": Assert.Equal((before.Count - 1, before.Count - 1), (kept, after.Count)); break;
                default: Assert.Equal(before, after); break;
            }
            // The stats are its modifiers', the implicit stays, and the packs called follow while those drawn are the same.
            foreach (var stat in after.SelectMany(m => m.Stats).Select(x => x.Stat).Distinct())
                Assert.Equal(made.Mods.Where(m => m.Section == ModSection.Explicit).Sum(m => Table.Value.Mods.Single(t => t.Hash == m.Hash).Stats.Select((x, i) => x.Stat == stat ? m.Values[i] : 0).Sum()), made.Stat(stat));
            Assert.Equal(box.Mods.Where(m => m.Section != ModSection.Explicit), made.Mods.Where(m => m.Section != ModSection.Explicit));
            Assert.Same(box.Drawn, made.Drawn);
            foreach (var (rarity, stat) in new[] { (MonsterRarity.Magic, "number_of_additional_magic_packs_to_summon"), (MonsterRarity.Rare, "number_of_additional_rare_packs_to_summon") })
                Assert.Equal(made.Stat(stat), made.Packs.Count(p => p.Rarity == rarity));
            Assert.Equal(box.Drawn.Count(p => p.Extra == 0) + made.Stat("number_of_additional_normal_packs_to_summon"), made.Packs.Count(p => p.Rarity == MonsterRarity.Normal));
        }
        if (from < 9) Assert.True(changed > 20, $"{changed} boxes changed");
    }

    [Fact]
    public void A_greater_orb_brings_only_modifiers_of_its_level()
    {
        if (!Ready) return;
        int made = 0;
        for (int seed = 0; seed < 200; seed++)
            if (Poe2Strongboxes.Use(Table.Value, Box(seed, rarities: [1]), Cur + "CurrencyUpgradeToMagic2", 44, Level, new Random(seed), out _) is { } box)
            {
                made++;
                Assert.InRange(Explicits(box).Single().Level, 44, Level);
            }
        Assert.True(made > 0);
    }

    [Fact]
    public void An_orb_on_a_box_is_spent_shown_and_kept_and_the_guards_follow()
    {
        if (!Ready) return;
        var box = Box(5, rarities: [1]);
        List<Poe2Strongboxes.State> saved = [];
        var s = World(box, saved, Held("CurrencyUpgradeToRare", 60));
        uint id = s.ChestId(0);
        Assert.Empty(UseOn(s, "CurrencyUpgradeToRare", s.MonsterId(0), 0));      // nothing but a strongbox
        Assert.Equal(60, Left(s, "CurrencyUpgradeToRare"));
        var sent = UseOn(s, "CurrencyUpgradeToRare", id, 0);
        Assert.Equal(59, Left(s, "CurrencyUpgradeToRare"));
        Assert.Equal(InstanceProtocolPoe2.RemoveObject(id), sent[0]);
        Assert.Equal(s.Chests[0].Blob(), sent[1][^s.Chests[0].Blob().Length..]);
        Assert.Equal((2, 2), ((int)s.Chests[0].Rarity, (int)saved.Single().Now!.Rarity));
        Assert.False(saved.Single().Opened);
        Assert.Empty(UseOn(s, "CurrencyUpgradeToRare", id, 0));                  // it is rare now
        Assert.Equal(59, Left(s, "CurrencyUpgradeToRare"));

        var again = World(box, saved, Held("CurrencyUpgradeToRare", 1));
        Assert.Equal(s.Chests[0].Blob(), again.Chests[0].Blob());
        Assert.False(again.Chests[0].Started);
        var now = again.Chests[0].Strongbox!;
        again.Handle(Click(again), 0);
        double t = 0;
        Run(again, t, t += 6);
        Assert.True(again.Chests[0].Started);
        Assert.Empty(UseOn(again, "CurrencyUpgradeToRare", id, t));              // no currency once it is open
        Assert.Equal(1, Left(again, "CurrencyUpgradeToRare"));
        int came = 0;
        for (; !again.Chests[0].Opened && came < 40; came++) { again.Arrange("killall", t); Run(again, t, t += 0.5); }
        Assert.Equal(now.Packs.Count, came);
        Assert.True(saved.Single().Done);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_key_or_the_omen_gives_one_more_opening(bool key)
    {
        if (!Ready) return;
        var box = Box(5, rarities: [1]);
        List<Poe2Strongboxes.State> saved = [];
        SavedItem[] held = key ? [Held("StrongboxKey")] : [Held(Poe2Strongboxes.OmenOfSecretCompartments, 2)];
        var s = World(box, saved, held);
        if (!key) WornStats.SwitchOn(s, -InstanceSessionPoe2.ArrivalSeconds, held[0].TypeHash);
        int guards = box.Drawn.Sum(p => p.Members.Count);
        double t = 0;
        int Clear(InstanceSessionPoe2 of)
        {
            int packs = 0;
            for (Run(of, t, t += 6); !of.Chests[0].Opened && packs < 40; packs++) { of.Arrange("killall", t); Run(of, t, t += 0.5); }
            return packs;
        }
        // Named, as several of them compare the same thing at another time.
        static void Same<T>(string step, T expected, T actual) => Assert.True(EqualityComparer<T>.Default.Equals(expected, actual), $"{step}: {actual} instead of {expected}");
        if (key) UseOn(s, "StrongboxKey", s.ChestId(0), 0); else s.Handle(Click(s), 0);
        Same("packs of the first opening", box.Packs.Count, Clear(s));
        Same("keys or omens left", key ? 0 : 1, Left(s, key ? "StrongboxKey" : Poe2Strongboxes.OmenOfSecretCompartments));
        int first = OfBox(s).Count;
        Assert.InRange(first, box.Kind.Items, 100);
        Same("state after the first", (false, false, true, false), (saved.Single().Done, saved.Single().Opened, saved.Single().Keyed, saved.Single().Again));

        // Left before it closed: the other visit finds it closed, with one opening more and no items.
        double left = t;
        var other = World(box, [.. saved]);
        Assert.False(other.Chests[0].Started || other.Chests[0].Opened);
        t = 0;
        other.Handle(Click(other), 0);
        Same("packs on the other visit", box.Packs.Count, Clear(other));
        Assert.NotEmpty(OfBox(other));
        t = left;

        // Stayed: it closes, a second key is refused, a click calls the same guards, and that was the last time.
        var closing = Run(s, t, t += 3);
        Assert.Contains(closing, m => m.SequenceEqual(InstanceProtocolPoe2.RemoveObject(s.ChestId(0))));
        Assert.False(s.Chests[0].Started || s.Chests[0].Opened);
        Same("guards after it closed", 0, Awake(s, guards));
        if (key)
        {
            var second = World(box, [.. saved], Held("StrongboxKey"));
            Assert.Empty(UseOn(second, "StrongboxKey", second.ChestId(0), 0));
            Same("keys after the refusal", 1, Left(second, "StrongboxKey"));
        }
        s.Handle(Click(s), t);
        int before = s.PlayerLife, again = Clear(s);
        Assert.True(again == box.Packs.Count, $"{again} packs in the second opening; life {before} before it, {s.PlayerLife} after");
        Assert.True(OfBox(s).Count >= first + box.Kind.Items);
        Assert.True(saved.Single().Done);
        Run(s, t, t += 5);
        Assert.True(s.Chests[0].Opened);
        Assert.Empty(s.Handle(Click(s), t));
        if (!key) Same("omens after the second click", 1, Left(s, Poe2Strongboxes.OmenOfSecretCompartments));   // the second click took none
    }

    // The condition for the guards: no pause when they come (KillHitchPoe2Tests, whose limit for a pack's death is 12 MB).
    [Fact]
    public void A_pack_that_comes_and_the_ticks_after_it_allocate_little()
    {
        if (!Ready) return;
        long worst = 0;
        string at = "";
        for (int round = 0; round < 2; round++)                    // the second without what is made once
        {
            worst = 0;
            foreach (int seed in new[] { 5, 6, 7, 8 })
            {
                var box = Box(seed, rarities: [1]);
                var s = World(box, []);
                s.Handle(Click(s), 0);
                int guards = box.Drawn.Sum(p => p.Members.Count);
                for (double t = 0; t < 20; t += 0.033)
                {
                    int before = Awake(s, guards);
                    long start = GC.GetAllocatedBytesForCurrentThread();
                    s.Tick(t);
                    long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
                    if (bytes > worst) (worst, at) = (bytes, $"group {box.Group}, t {t:0.00}, {Awake(s, guards) - before} came");
                    if (Awake(s, guards) >= box.Packs[0].Members.Count && t % 1 < 0.033) s.Arrange("killall", t);
                }
            }
        }
        _output.WriteLine($"worst tick: {worst} bytes ({at})");
        Assert.True(worst < 2_000_000, $"{worst} bytes in one tick ({at})");
    }
}
