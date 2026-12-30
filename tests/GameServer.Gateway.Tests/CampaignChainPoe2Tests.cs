// Opt in with LE2_STAGE, as RealWorldPoe2Tests: reads the stage's data and the installation's bundles, starts no client.
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using GameServer.Data.Terrain.Generation;
using Xunit;
using Xunit.Abstractions;
using Cell = (int X, int Y);

namespace GameServer.Gateway.Tests;

/// <summary>
/// The campaign from Act 2 to the end of Act 6 played over the stage's data (LocalStage.Of): the levels as the Gateway makes them, and
/// what a player can do in them (walk, take an open way, talk, click, come near a marker, kill a boss, use an item) with
/// the flags it has, until nothing new happens. The steps are the main quests' own (QuestStates). A step whose flags never
/// come is given to the player, so that what comes after it is played too, and listed: it stops the campaign when no later
/// step came without it, else only the quest tracker misses it.
/// </summary>
[Collection("Private campaign")]
public sealed class CampaignChainPoe2Tests(ITestOutputHelper output, LocalBundles bundles) : IClassFixture<LocalBundles>
{
    sealed class LocalWorldFactAttribute : FactAttribute { public LocalWorldFactAttribute() => Skip = RealWorldPoe2Tests.SkipReason; }

    // Quest rows in the order they are played: those of the horn's three parts and of the three dreams stand where the
    // step of the quest around them asks for them (from the step with that order on).
    static readonly (int Quest, int From, int To)[] Chain =
    [
        (16, 99, 0), (17, 99, 18), (18, 99, 0), (19, 99, 0), (20, 99, 0), (17, 17, 0), (26, 99, 0), (31, 99, 0), (44, 99, 0),
        (118, 99, 22), (115, 99, 0), (116, 99, 0), (117, 99, 0), (118, 21, 0),
        // Side quests in areas the main ones do not enter: the Trial of the Ancestors (G4_4_1 to G4_4_3; not its row for a
        // character of Cruel difficulty, nor 539, one of three rows by the island Matiki is freed on first) and the three chieftains' tests.
        (43, 99, 22), (43, 20, 2), (43, 0, 0), (87, 99, 0), (88, 99, 0), (89, 99, 0),
        // The Runeseeker's torn maps (G4_13): from the first piece Dannig has to the pin of Plunder's Point.
        (42, 40, 40), (42, 35, 35), (42, 30, 30), (42, 25, 25), (42, 21, 21),
    ];

    [LocalWorldFact]
    public async Task The_campaign_can_be_played_from_Act_2_to_the_Ziggurat_Refuge()
    {
        bool extras = MonsterObjectPoe2.AllowNoDataExtras;
        try
        {
            MonsterObjectPoe2.AllowNoDataExtras = true;     // Game_POE2_BOSSES=1, as the server is played
            output.WriteLine(Program.UsePoe2LaterActs(bundles.Read));
            output.WriteLine(Program.UsePoe2Endgame(bundles.Read));
            var run = new Playthrough(bundles, 1);
            var broken = await run.Play(Chain);
            foreach (var step in broken) run.Log.Add($"BROKEN {step.Line}");
            Assert.Empty(Changes(broken, CampaignBrokenStepsPoe2.Known));
        }
        finally
        {
            MonsterObjectPoe2.AllowNoDataExtras = extras;
            Poe2Areas.ServeLaterActs([]);
            (Poe2Travel.Current, Poe2Travel.Enabled) = (null, false);
            Poe2Areas.ServeEndgame([]);
            Poe2Endgame.Reset();
            (Poe2Endgame.Rules, Poe2Endgame.Enabled) = (null, false);
        }
    }

    /// <summary>The Well of Souls as the player comes to it: from the Mastodon Badlands through the Lightless Passage, by ways and
    /// markers alone. The first quests of Act 2 only, for the desert's gates.</summary>
    [LocalWorldFact]
    public async Task The_Well_of_Souls_is_reached_from_the_Mastodon_Badlands()
    {
        bool extras = MonsterObjectPoe2.AllowNoDataExtras;
        try
        {
            MonsterObjectPoe2.AllowNoDataExtras = true;
            output.WriteLine(Program.UsePoe2LaterActs(bundles.Read));
            var run = new Playthrough(bundles, 1);
            var broken = await run.Play([(16, 99, 0), (17, 99, 18), (18, 99, 0), (19, 99, 0), (93, 4, 0)]);
            Assert.Empty(broken.Select(b => b.Line));
            Assert.True(run.CanUse("Abyss_Hub", Poe2Benches.WellOfSoulsPath));
            // The quest's last steps, which only the client's league quest flags tell apart.
            Assert.True(run.Flags.IsSupersetOf(["EnteredLightlessPassage", "EnteredWellOfSouls", "Visited-AbyssIntro", "Visited-AbyssHub"]));
        }
        finally
        {
            MonsterObjectPoe2.AllowNoDataExtras = extras;
            Poe2Areas.ServeLaterActs([]);
            (Poe2Travel.Current, Poe2Travel.Enabled) = (null, false);
        }
    }

    sealed record Broken(int Row, IReadOnlyList<string> Missing, string Line);

    // What the known list does not say of the broken steps, and what it says of a step that works now.
    static List<string> Changes(IReadOnlyList<Broken> broken, IReadOnlyList<CampaignBrokenStepsPoe2.Step> known) =>
    [
        .. broken.Where(b => !b.Missing.All(f => known.Any(k => k.Row == b.Row && k.Missing.Contains(f)))).Select(b => $"newly broken: {b.Line}"),
        .. known.SelectMany(k => k.Missing.Where(f => !broken.Any(b => b.Row == k.Row && b.Missing.Contains(f)))
            .Select(f => $"works now, take it out of CampaignBrokenStepsPoe2: [{k.Row}] {f}")),
    ];

    [Fact]
    public void The_known_broken_steps_can_only_get_fewer()
    {
        CampaignBrokenStepsPoe2.Step[] known = [new(1, ["A", "B"]), new(2, ["C"])];
        Assert.Empty(Changes([new(1, ["A", "B"], "one"), new(2, ["C"], "two")], known));
        Assert.Equal(["newly broken: three"], Changes([new(1, ["A", "B"], "one"), new(2, ["C"], "two"), new(3, ["D"], "three")], known));
        Assert.Equal(["works now, take it out of CampaignBrokenStepsPoe2: [1] B"], Changes([new(1, ["A"], "one"), new(2, ["C"], "two")], known));
    }

    /// <summary>What was done, line by line, in the file LE2_CHAIN_REPORT names while the test runs.</summary>
    sealed class Report
    {
        readonly string? path;
        readonly System.Diagnostics.Stopwatch time = System.Diagnostics.Stopwatch.StartNew();

        public Report(string? path)
        {
            this.path = path is { Length: > 0 } ? path : null;
            if (this.path is not null) File.WriteAllText(this.path, "");
        }

        public void Add(string line)
        {
            if (path is not null) File.AppendAllText(path, $"{time.Elapsed.TotalSeconds,6:0} {line}\n");
        }
    }

    sealed class Playthrough
    {
        static readonly int ItemReach = InstanceSessionPoe2.ItemReach;

        const int ClickReach = 40, FightReach = 60, WayReach = InstanceSessionPoe2.ExitReach + InstanceSessionPoe2.MaxExitTriggerShift;

        readonly ClientScripts scripts;
        // The chain's flags in order, where each stands in it, and the first the player has not had.
        readonly List<string> order = [];
        readonly Dictionary<string, int> stepOf = new(StringComparer.Ordinal);
        int next;

        readonly HashSet<string> flags = new(StringComparer.Ordinal);
        readonly Dictionary<string, Place> places = [];
        readonly Queue<(string From, string To)> arrivals = new();
        readonly Poe2Quests quests = Poe2Quests.Load(LocalStage.Of(Poe2Quests.DefaultPath));
        readonly IReadOnlyDictionary<string, Poe2ServerObjects.ObjectType> types;
        readonly Poe2Bosses bosses = Poe2Bosses.Load(LocalStage.Of(Poe2Bosses.DefaultPath));
        readonly IReadOnlySet<string> killFlags;
        readonly ServerLevelsPoe2 levels;
        readonly uint seed;
        readonly IReadOnlyDictionary<string, (string[] Any, string? And)> pins;
        public readonly Report Log = new(Environment.GetEnvironmentVariable("LE2_CHAIN_REPORT"));

        /// <summary>An area the player has been in: its level, its ways, and the cells reached so far.</summary>
        sealed class Place(Poe2Areas.Area area, ServerLevelsPoe2.AreaData layout, IReadOnlyList<AreaTransitionObjectPoe2> exits,
            IReadOnlyList<Poe2Areas.PlacedObject> objects, ServerObjectPoe2[] served)
        {
            public readonly Poe2Areas.Area Area = area;
            public readonly ServerLevelsPoe2.AreaData Layout = layout;
            public readonly IReadOnlyList<AreaTransitionObjectPoe2> Exits = exits;
            public readonly IReadOnlyList<Poe2Areas.PlacedObject> Objects = objects;
            public readonly ServerObjectPoe2[] Served = served;
            public readonly HashSet<string> Openers = new(StringComparer.OrdinalIgnoreCase), Killed = new(StringComparer.OrdinalIgnoreCase);
            public readonly HashSet<int> Taken = [];
            public readonly HashSet<string> Mapped = [];
            /// <summary>The quest items lying in the area: the item type and its cell.</summary>
            public readonly List<(string Item, int X, int Y)> Ground = [];
            public required Poe2Bosses.Spots Spots { get; init; }
            public required IReadOnlyDictionary<string, string> Forms { get; init; }
            public required IReadOnlyList<Poe2QuestObjects.Trigger> Triggers { get; init; }
            public required IReadOnlyList<Poe2Areas.PlacedObject> Chests { get; init; }
            public HashSet<Poe2Areas.PlacedObject> Opened { get; } = [];
            public required IReadOnlyList<Poe2ArenaTests.Placed> Tests { get; init; }
            public required IReadOnlyList<Poe2Monster> Foes { get; init; }
            readonly bool[] reached = new bool[layout.Width * layout.Height];
            readonly Dictionary<(int, int, int), int> near = [];   // the last look: -1 reached, else at how many entries it was not
            int entries;

            public bool Enter(Cell at)
            {
                var walk = Layout.Walkable!;
                if (!walk(at.X, at.Y) || reached[at.Y * Layout.Width + at.X]) return false;
                entries++;
                var next = new Queue<Cell>([at]);
                reached[at.Y * Layout.Width + at.X] = true;
                while (next.TryDequeue(out var c))
                    foreach (var (x, y) in new Cell[] { (c.X + 1, c.Y), (c.X - 1, c.Y), (c.X, c.Y + 1), (c.X, c.Y - 1) })
                        if (walk(x, y) && !reached[y * Layout.Width + x]) { reached[y * Layout.Width + x] = true; next.Enqueue((x, y)); }
                return true;
            }

            public bool Reaches(int x, int y, int radius)
            {
                if (near.TryGetValue((x, y, radius), out int seen) && (seen < 0 || seen == entries)) return seen < 0;
                bool found = false;
                for (int cy = Math.Max(0, y - radius); cy <= Math.Min(Layout.Height - 1, y + radius) && !found; cy++)
                    for (int cx = Math.Max(0, x - radius); cx <= Math.Min(Layout.Width - 1, x + radius) && !found; cx++)
                        found = reached[cy * Layout.Width + cx] && (cx - x) * (cx - x) + (cy - y) * (cy - y) <= radius * radius;
                near[(x, y, radius)] = found ? -1 : entries;
                return found;
            }
        }

        public Playthrough(LocalBundles bundles, uint seed)
        {
            this.seed = seed;
            scripts = new(bundles.Read);
            levels = new(ServerLevelsPoe2.Mode.Prefer, "data/no-captures", bundles.Generate, _ => { });
            types = Poe2QuestObjects.Merge(Poe2ServerObjects.WithLater(Poe2ServerObjects.Load(LocalStage.Of(Poe2ServerObjects.DefaultPath)),
                Poe2ServerObjects.LoadLater(LocalStage.Of(Poe2ServerObjects.LaterPath)), false, []), Poe2QuestObjects.Load(LocalStage.Of(Poe2QuestObjects.DefaultPath)));
            killFlags = Poe2LaterQuests.KillFlagsOf(bosses.All);
            pins = Pins(bundles.Read);
        }

        public async Task<List<Broken>> Play((int Quest, int From, int To)[] chain)
        {
            var byRow = quests.Definitions.Values.ToDictionary(d => d.Row);
            var steps = chain.SelectMany(c => byRow[c.Quest].States.Where(s => s.Order <= c.From && s.Order >= c.To).OrderByDescending(s => s.Order)
                .Select(s => (Quest: byRow[c.Quest].Name, Step: s))).ToList();
            foreach (string flag in steps.SelectMany(s => s.Step.Present).Where(f => stepOf.TryAdd(f, order.Count))) order.Add(flag);
            foreach (var done in quests.Definitions.Values.Where(d => d.Act == 1).SelectMany(d => d.States).SelectMany(s => s.Present)) flags.Add(done);
            arrivals.Enqueue(("G1_town", "G2_1"));
            await Settle();
            // A boss drop can be across the arena until the local transition is taken (Mektul).
            // Report only items still unreachable once every available interaction has settled, before giving any missing state.
            foreach (var p in places.Values)
                foreach (var (item, x, y) in p.Ground)
                    if (!p.Reaches(x, y, ItemReach)) Log.Add($"  {p.Area.Id}: {item.Split('/')[^1]} falls at ({x}, {y}), OUT OF REACH");

            var broken = new List<Broken>();
            foreach (var (quest, step) in steps)
            {
                var missing = step.Present.Where(f => !flags.Contains(f) && !had.Contains(f) && !dropped.Contains(f)).ToList();
                if (missing.Count == 0) continue;
                string line = $"{quest} [{step.Row}] \"{step.Message}\": {string.Join(", ", missing)}";
                foreach (string flag in missing.Where(f => f.StartsWith("Visited-", StringComparison.Ordinal)))
                    if (Poe2Areas.ById(AreaOf(flag)) is { } area)
                    {
                        line += $" (not reached: {string.Join("; ", WaysTo(area.Id))})";
                        arrivals.Enqueue((area.Connections.FirstOrDefault(places.ContainsKey) ?? "", area.Id));
                    }
                Log.Add($"*** {line}");
                int had1 = order.Count(f => flags.Contains(f) || had.Contains(f)), were = places.Count;
                Set(missing, "given");
                await Settle();
                // What came with it, beside itself.
                int came = order.Count(f => flags.Contains(f) || had.Contains(f)) - had1 - missing.Count(stepOf.ContainsKey);
                broken.Add(new(step.Row, missing, $"{(came > 0 ? $"STOPS {came,3} later steps" : "tracker only")}: {line}"));
                Log.Add($"*** {broken[^1].Line}");
            }
            foreach (var area in Poe2Areas.LaterActs.Where(a => a.Id.StartsWith('G') && a.Act is >= 2 and <= 6 && !places.ContainsKey(a.Id)))
                Log.Add($"area never reached: {area.Id}: {string.Join("; ", WaysTo(area.Id))}");
            return broken;
        }

        // The World panel's pin of each area (MapPins, 1.0's 0x102-byte rows: WorldArea +0x08, QuestFlags1 +0x38, one of which
        // shows the pin, QuestFlags2 +0x4c, by which an area's own pin is told from its markers' NEVER_SET, QuestFlag1 +0x6c):
        // a town's connection or a caravan stop can only be picked once its pin shows.
        static Dictionary<string, (string[], string?)> Pins(Func<string, byte[]?> read)
        {
            var areas = Poe2Campaign.WorldAreas(read("Data/Balance/WorldAreas.datc64")!);
            var names = Poe2Campaign.QuestFlags(read("Data/Balance/QuestFlags.datc64")!);
            var t = new RawDat(read("Data/Balance/MapPins.datc64")!);
            Assert.Equal(0x102, t.RowSize);
            var pins = new Dictionary<string, (string[], string?)>(StringComparer.Ordinal);
            for (int r = 0; r < t.Count; r++)
                if (t.Ref(r, 0x08) is >= 0 and var area && !t.RefList(r, 0x4c).Select(f => names[f]).Contains(NpcTalk.NeverSet))
                    pins.TryAdd(areas[area].Id, ([.. t.RefList(r, 0x38).Select(f => names[f])], t.Ref(r, 0x6c) is >= 0 and var and ? names[and] : null));
            return pins;
        }

        public IReadOnlySet<string> Flags => flags;

        /// <summary>Whether the player has come within reach of an object of the type in the area.</summary>
        public bool CanUse(string area, string type) => places.TryGetValue(area, out var place)
            && place.Objects.Any(o => o.Type == type && place.Reaches(o.X, o.Y, ClickReach));

        bool Shown(string area) => !pins.TryGetValue(area, out var pin) || pin.Any.Any(flags.Contains) && (pin.And is null || flags.Contains(pin.And));

        string AreaOf(string flag) => Poe2Areas.LaterActs.FirstOrDefault(a => quests.EnteredFlags(a.Id).Contains(flag))?.Id ?? "";

        // Why nothing led there: the ways of the areas the player has been in.
        IEnumerable<string> WaysTo(string id)
        {
            ushort hash = Poe2Areas.ById(id)!.Hash;
            var ways = places.Values.SelectMany(p => p.Exits.Where(e => e.DestinationHash16 == hash && e.InAreaTarget is null)
                .Select(e => $"{p.Area.Id} ({e.GridX}, {e.GridY}) opens by {e.OpenFlag ?? e.OpenedBy ?? "nothing"}, "
                    + $"{(e.Open(flags, p.Openers) ? "open" : "closed")}, {(p.Reaches(e.GridX, e.GridY, WayReach) ? "reached" : "cut off")}")).ToList();
            ways.AddRange(places.Values.Where(p => p.Area.Connections.Contains(id)).SelectMany(p => p.Objects.Where(o => o.Scripted)
                .Select(o => $"{p.Area.Id} {o.Type.Split('/')[^1]} {o.Way} ({o.X}, {o.Y}) only by a script")));
            return ways.Count > 0 ? ways : [$"no way from {string.Join(", ", places.Values.Where(p => p.Area.Connections.Contains(id)).Select(p => p.Area.Id))}"];
        }

        // As the server has them with Game_POE2_LATER_ACTS on.
        readonly IReadOnlyDictionary<string, Poe2Monsters.Variety> varieties = Poe2Monsters.WithLater(
            Poe2Monsters.Load(LocalStage.Of(Poe2Monsters.DefaultPath)), Poe2Monsters.Load(LocalStage.Of(Poe2Monsters.LaterPath)));
        readonly IReadOnlyList<Poe2Monsters.LevelStats> stats = Poe2Monsters.LoadLevels(LocalStage.Of(Poe2Monsters.DefaultLevelsPath));
        readonly Poe2MonsterRarity.Table affixes = Poe2MonsterRarity.Load(LocalStage.Of(Poe2MonsterRarity.DefaultPath));
        readonly HashSet<string> had = new(StringComparer.Ordinal);   // flags that went again (an item handed over)

        readonly HashSet<string> dropped = new(StringComparer.Ordinal);   // flags a way took back, which another gives again (G3InThePast)

        bool Set(IEnumerable<string?> set, string by)
        {
            var added = Poe2LaterQuests.WithImplied(set.OfType<string>().Where(f => f != NpcTalk.NeverSet)).Where(f => !had.Contains(f) && flags.Add(f)).ToList();
            added.AddRange(Poe2QuestTriggers.Implied(flags).Concat(Poe2LaterQuests.Counted(flags)).Where(f => !had.Contains(f)).ToList().Where(flags.Add));
            if (added.Count == 0) return false;
            added.AddRange(Poe2QuestTriggers.Implied(flags).Where(flags.Add));   // counted ones, as the session's SetQuestFlags
            Log.Add($"{by}: {string.Join(", ", added)}");
            foreach (string item in added.SelectMany(quests.QuestItemsUsedBy).Concat(added.Select(f => Poe2LaterQuests.HandedOver.GetValueOrDefault(f)).OfType<string>()).ToList())
                if (quests.QuestItemOf(item) is { } quest && flags.Remove(quest.Held)) had.Add(quest.Held);
            return true;
        }

        async Task Settle()
        {
            do
            {
                while (arrivals.TryDequeue(out var way)) await Arrive(way.From, way.To);
                while (Once()) { }
            } while (arrivals.Count > 0);
        }

        async Task Arrive(string from, string to)
        {
            if (Poe2Areas.ById(to) is not { } area) { Log.Add($"  {from} → {to}: not served"); return; }
            if (!places.TryGetValue(to, out var place))
            {
                uint seed = await levels.PlayableSeed(to, this.seed);   // as the session: G4_11_1b's seed 1 has no level
                var layout = await levels.Load(to, seed);
                Log.Add($"  {to} generated, seed {seed}");
                if (layout.Objects is null || layout.Walkable is null) { Log.Add($"  {to}: NOT GENERATED"); return; }
                var (exits, objects) = Program.Poe2Layout("chain", area.Hash, seed, layout);
                IReadOnlyList<Poe2Areas.PlacedObject> all = Poe2Areas.WithTileNpcs([.. objects, .. layout.QuestTiles, .. Poe2QuestObjects.SummonedAllies(objects)], layout.TileNpcs);
                var notes = new List<string>();
                var served = Poe2ServerObjects.InArea(all, types, notes);
                foreach (string note in notes) Log.Add($"  {to}: {note}");
                var forms = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var boss in bosses.InArea(to))
                    if (InstanceSessionPoe2.BossScripts.Find(boss.Id)?.NextVariety is { } next) forms[next] = boss.Id;
                places[to] = place = new(area, layout, exits, all, [.. served])
                {
                    Spots = bosses.SpotsOf(to, layout.Bosses, all, [.. layout.Points.Select(q => new Poe2Bosses.RoomPoint(q.Name, q.X, q.Y, q.Angle, q.Room))]),
                    Chests = [.. Poe2QuestObjects.ChestsIn(Program.Poe2QuestChestPlaces(layout))],
                    Tests = Poe2ArenaTests.In(to, all), Foes = [.. Program.Poe2ArenaTestMonsters("chain", to, all, 50, new Random(1), varieties, stats, affixes)], Forms = forms, Triggers = [.. Poe2QuestMarkers.Triggers(all.Concat(layout.QuestMarkers).DistinctBy(o => (o.Type, o.X, o.Y)))],
                };
                var questChests = place.Chests.Select(c => c.Type).ToHashSet(StringComparer.OrdinalIgnoreCase);
                foreach (var kind in all.Where(o => !o.Type.StartsWith("Metadata/Monsters/", StringComparison.Ordinal) || o.Type.Contains("/NPC/")).GroupBy(o => o.Type))
                    Log.Add($"  {to} has {kind.Key} {string.Join(" ", kind.Select(o => $"({o.X}, {o.Y})").Distinct().Take(4))}{(types.ContainsKey(kind.Key) ? "" : questChests.Contains(Poe2QuestObjects.ChestSpawners.GetValueOrDefault(kind.Key, kind.Key)) ? " quest chest" : " not served")}");
            }
            var points = place.Layout.Points.Select(p => new Poe2Bosses.RoomPoint(p.Name, p.X, p.Y, p.Angle, p.Room)).ToList();
            // As Poe2Spawn has it: a way that ends at a point of its own.
            string? landing = Poe2ScriptedWays.ComesBeforeTheZiggurat(to, flags) ? Poe2ScriptedWays.BeforeTheZiggurat : null;
            var at = landing is not null && points.Where(q => q.Name == landing && place.Layout.Walkable!(q.X, q.Y)).Select(q => ((int X, int Y)?)(q.X, q.Y)).FirstOrDefault() is { } own ? own
                : (Poe2Areas.ById(from) is { } came ? Poe2Areas.Arrival(came.Hash, place.Exits, place.Objects, place.Layout.Walkable, points) : null)
                ?? Poe2Travel.FallbackArrival(place.Objects, place.Exits, place.Layout.Walkable);
            if (at is null || !place.Enter(at.Value)) { if (at is null) Log.Add($"  {from} → {to}: NO ARRIVAL"); }
            else Log.Add($"   {from} → {to} at {at}");
            // MissedDelayedFlags on a new session finishes Cedrus' directions when leaving mid-dialogue.
            if (flags.Contains("CedrusIntroductionInterrogationSeen"))
                Set([Poe2QuestObjects.TownDirections], "reload after interrogation");
            Set(quests.EnteredFlags(to), $"enter {to}");
            // The server gives a player what the area requires (Poe2LaterQuests.Granted). Here nothing comes that way: a flag
            // not reached before is a missing step.
            if (Poe2LaterQuests.Granted(quests, area, killFlags).Where(f => !flags.Contains(f) && !had.Contains(f)).ToList() is { Count: > 0 } missing)
                Log.Add($"  {to} entered without {string.Join(", ", missing)}");
        }

        // The people whose dialogue a script opened, by type name.
        readonly HashSet<string> opened = [];

        /// <summary>Something the player can do now: the flags it sets, and what else it does (an area entered, a point used).</summary>
        sealed record Deed(string By, IReadOnlyList<string> Sets, Action? Also = null);

        // One new thing done, or false: the one that brings the earliest open step, before one that brings none, before one that
        // runs ahead (its flags can close a dialogue an earlier step needs).
        bool Once()
        {
            Deed? best = null;
            var rank = (Class: 3, At: int.MaxValue);
            foreach (var deed in Used().Concat(places.Values.ToList().SelectMany(p => Items(p).Concat(Talk(p)).Concat(Click(p)).Concat(Chests(p)).Concat(Markers(p)).Concat(ArenaTests(p)).Concat(Bosses(p)).Concat(Ways(p)))))
            {
                var set = Poe2LaterQuests.WithImplied(deed.Sets.Where(f => f != NpcTalk.NeverSet)).Where(f => !flags.Contains(f) && !had.Contains(f)).ToList();
                if (set.Count == 0 && deed.Also is null) continue;
                int at = set.Select(f => stepOf.GetValueOrDefault(f, int.MaxValue)).DefaultIfEmpty(int.MaxValue).Min();
                var r = (Class: at == int.MaxValue ? 1 : at <= next ? 0 : 2, At: at);
                if (r.CompareTo(rank) < 0) (best, rank) = (deed, r);
                if (rank.Class == 0) break;
            }
            if (best is null) return false;
            if (best.Sets.Count == 0) Log.Add(best.By);
            best.Also?.Invoke();
            Set(best.Sets, best.By);
            while (next < order.Count && (flags.Contains(order[next]) || had.Contains(order[next]))) next++;
            return true;
        }

        IEnumerable<Deed> Used() =>
            from item in questItems ??= [.. itemTypes.Keys.Select(quests.QuestItemOf).OfType<Poe2Quests.QuestItem>()]
            // Trial keys are spent by the actual encounter, not right-clicked as quest consumables.
            where flags.Contains(item.Held) && item is { Used: not null, Script.Length: > 0 }
                && item.Script != "grant_quest_flag_trigger_npc_audio" && item.Held != "UltimatumQuestKeyHeld"
            select new Deed($"use {item.Held}", [item.Used!, .. new[] { item.Reward }.OfType<string>()]);
        List<Poe2Quests.QuestItem>? questItems;

        string[] Held(string? item) => item is not null && quests.QuestItemOf(item) is { } quest && !quests.HadItem(item, flags) ? [quest.Held] : [];

        // The held flag comes with the item, and the item from the ground: it falls where the session drops it, once, and only a
        // player who gets near enough takes it.
        readonly IReadOnlyDictionary<string, Poe2Items.ItemType> itemTypes = Poe2Items.Load(LocalStage.Of(Poe2Items.DefaultPath));

        void Drop(Place p, string? item, int x, int y)
        {
            if (item is null || quests.HadItem(item, flags) || places.Values.Any(q => q.Ground.Any(g => g.Item == item))
                || quests.QuestItemOf(item) is { } quest && had.Contains(quest.Held)) return;
            if (!itemTypes.ContainsKey(item)) { Log.Add($"  {p.Area.Id}: {item} IS NO ITEM TYPE, nothing falls"); return; }
            p.Ground.Add((item, x, y));
        }

        IEnumerable<Deed> Items(Place p) =>
            from g in p.Ground.ToList()
            where p.Reaches(g.X, g.Y, ItemReach)
            select new Deed($"{p.Area.Id} pick up {g.Item.Split('/')[^1]}", [.. Held(g.Item)], () => p.Ground.Remove(g));

        IEnumerable<Deed> Talk(Place p)
        {
            foreach (var o in p.Served.Where(o => o.IsNpc))
            {
                var now = o.ForFlags(flags);
                if (!now.Present(flags) || !p.Reaches(o.GridX, o.GridY, ClickReach)
                    || (!scripts.Clickable(now) || Poe2NpcTargets.Clickable(now) == false || !scripts.Allowed(o.TypePath, flags)) && !opened.Contains(o.TypePath.Split('/')[^1])) continue;
                string who = $"{p.Area.Id} {o.TypePath.Split('/')[^1]}";
                yield return new($"{who} met", [.. new[] { quests.NpcMetFlag(o.NpcRow) }.OfType<string>(), .. Poe2QuestMarkers.InteractFlags(o.TypePath, flags)]);
                if (o.TypePath == Poe2Travel.MapTable)   // it opens the World panel, no options
                {
                    yield return new($"{who} opened", [Poe2Travel.MapTableSeen]);
                    continue;
                }
                // A row without a line is no option to choose; the server runs some of them at the click, and starts an unheard talk
                // by itself (the Hooded One before the cocoons: his row has a TalkDialogue).
                foreach (var talk in o.Talks.Values.Where(t => t.Available(flags, p.Area.Id) && (t.Text != "" || t.RunsAtOnce || t.Voiced && t.Unheard(flags))))
                {
                    var set = talk.StartFlags.Concat(talk.DelayedFlags.Select(d => d.Flag)).Concat(talk.FinishFlags).ToList();
                    if (Poe2ScriptedWays.ActivatesLift(talk.Script)) set.Add(Poe2ScriptedWays.LiftFlag);
                    if (quests.Offer(talk.Offer) is { Rewards.Count: > 0 } offer && (offer.Taken is null || !flags.Contains(offer.Taken)))
                    {
                        set.AddRange(offer.Rewards.SelectMany(r => Held(r.Item)));
                        if (offer.Taken is { } taken) set.Add(taken);
                        else set.AddRange((talk.Excludes ?? []).Where(f => f.EndsWith("RewardTaken", StringComparison.Ordinal)));
                    }
                    // The script opens this dialogue, or another one, again by itself.
                    if (Poe2QuestTriggers.TriggeredInteraction(talk.Script) is { } triggered)
                    {
                        yield return new($"{who} #{talk.Index} \"{talk.Text}\"", set, opened.Contains(triggered.Npc) ? null : () => opened.Add(triggered.Npc));
                        continue;
                    }
                    Action? travel = Poe2QuestTriggers.AreaTransition(talk.Script) is { } to && Poe2Areas.ById(to) is not null && !p.Mapped.Contains(to)
                        ? () => { p.Mapped.Add(to); arrivals.Enqueue((p.Area.Id, to)); } : null;
                    yield return new($"{who} #{talk.Index} \"{talk.Text}\"", set, travel);
                }
            }
        }

        // The use objects the client's script did not let the player click when they were first wanted, for the report.
        readonly HashSet<string> hidden = [];

        IEnumerable<Deed> Click(Place p)
        {
            for (int n = 0; n < p.Served.Length; n++)
            {
                int i = n;
                var o = p.Served[i].ForFlags(flags);
                if (!Poe2QuestObjects.IsUseObject(o.TypePath) || !o.Present(flags) || !p.Reaches(o.GridX, o.GridY, ClickReach)
                    || !scripts.Allowed(o.TypePath, flags)) continue;
                if (!scripts.Clickable(o))
                {
                    if (hidden.Add(o.TypePath)) Log.Add($"  {p.Area.Id}: {o.TypePath.Split('/')[^1]} is NOT TARGETABLE, states {string.Join(", ", o.StateDefaults.Select(s => $"{s.Name} {o.State(s.Name)}"))}, transition {o.TransitionState}");
                    continue;
                }
                string by = $"{p.Area.Id} click {o.TypePath.Split('/')[^1]}";
                if (Poe2QuestObjects.Summons.GetValueOrDefault(o.TypePath) is { } summon)
                {
                    int ally = Poe2QuestObjects.AllyOf(p.Served, i);
                    if (ally < 0 || !p.Served[ally].AwaitsSummon || !Poe2QuestObjects.CanSummon(o, flags)) continue;
                    yield return new(by, summon.Flag is { } flag ? [flag] : [], () => p.Served[ally] = Poe2QuestObjects.Summoned(p.Served[i], p.Served[ally]).Ally);
                    continue;
                }
                if (Poe2QuestObjects.Uses.GetValueOrDefault(o.TypePath) is not { } use || !use.Requires.All(flags.Contains) || use.Excludes.Any(flags.Contains)) continue;
                // MovePlayerToTelepad: the scene after the Beast ends on the beach.
                if (o.Talks.Values.Select(t => Poe2QuestTriggers.MoveToTelepad(t.Script)).FirstOrDefault(m => m is not null) is { } move)
                {
                    if (!p.Layout.Telepads.TryGetValue(move.Telepad, out var pad)) continue;
                    var at = InstanceSessionPoe2.ExitTrigger(pad.X, pad.Y, p.Layout.Walkable);
                    yield return new($"{by} → {at}", [.. use.Sets, Poe2QuestObjects.MovedToBeach, Poe2QuestObjects.FinalCinematicSeen],
                        p.Openers.Contains(o.TypePath) ? null : () => { p.Openers.Add(o.TypePath); p.Enter(at); });
                    continue;
                }
                if (o.TypePath == Poe2QuestObjects.RisuCage && Array.FindIndex(p.Served, r => r.TypePath == Poe2QuestObjects.Risu) is >= 0 and var risu)
                {
                    yield return new(by, [], p.Openers.Contains(o.TypePath) ? null : () => { p.Openers.Add(o.TypePath); p.Served[risu] = p.Served[risu].WithHeldState("freed", 1); });
                    continue;
                }
                yield return new(by, [.. use.Sets, .. use.Drop is { } fallen && Poe2QuestTriggers.DroppedFlags.TryGetValue(fallen, out var fell) ? [fell] : Array.Empty<string>()], p.Openers.Contains(o.TypePath) ? null : () => { p.Openers.Add(o.TypePath); Drop(p, use.Drop, o.GridX, o.GridY); });
            }
        }

        IEnumerable<Deed> Markers(Place p) =>
            from t in p.Triggers
            where t.Requires.All(flags.Contains) && !t.Excludes.Any(flags.Contains) && p.Reaches(t.X, t.Y, t.Radius)
            select new Deed($"{p.Area.Id} marker ({t.X}, {t.Y})", t.Later is { } later ? [.. t.Sets, later.Flag] : t.Sets);

        // A quest chest is opened by a click and drops its item where it stands.
        IEnumerable<Deed> Chests(Place p) =>
            from c in p.Chests
            let chest = Poe2QuestObjects.Chests[c.Type]
            where c.Type != Poe2QuestObjects.RafeStash || flags.Contains(Poe2QuestObjects.NearRafeStash)
            where !p.Opened.Contains(c) && !chest.DoneFlags.Any(f => flags.Contains(f) || had.Contains(f)) && p.Reaches(c.X, c.Y, ClickReach)
            select new Deed($"{p.Area.Id} open {c.Type.Split('/')[^1]}", chest.Flags, () => { p.Opened.Add(c); Drop(p, chest.Drop, c.X, c.Y); });

        // A test is fought in reach of its controller; its monsters are placed as the Gateway does.
        IEnumerable<Deed> ArenaTests(Place p) =>
            from t in p.Tests
            where t.Test.Starts(flags) && p.Reaches(t.X, t.Y, Poe2ArenaTests.Radius)
                && p.Foes.Where(f => f.ArenaWave!.Value.Controller == (t.X, t.Y)).ToList() is var foes
                && Enumerable.Range(0, t.Test.Waves.Length).All(w => foes.Count(f => f.ArenaWave!.Value.Wave == w) == t.Test.Waves[w].Count)
                && foes.All(f => p.Reaches(f.Object.GridX, f.Object.GridY, FightReach))
            select new Deed($"{p.Area.Id} test {t.Test.Controller.Split('_')[^1]}, {Poe2ArenaTests.Spawns(p.Area.Id, p.Objects).Where(s => s.Test == t).Max(s => (int)Math.Sqrt((s.At.X - t.X) * (s.At.X - t.X) + (s.At.Y - t.Y) * (s.At.Y - t.Y)))} cells wide",
                [.. t.Test.Started, t.Test.Passed], () =>
                {
                    Drop(p, t.Test.Drop, t.X, t.Y);
                    if (Poe2ArenaTests.TotemOf(p.Served, t) is >= 0 and var totem) p.Served[totem] = Poe2ArenaTests.Finished(p.Served[totem], t.Test);
                });

        // The flags a boss's fight and death set.
        IEnumerable<string> Death(Poe2Bosses.Boss boss)
        {
            var kills = new[] { boss.KillFlag }.OfType<string>().Concat(InstanceSessionPoe2.BossScripts.Find(boss.Id)?.KillFlags ?? []).ToList();
            return [.. Poe2QuestTriggers.SeenFor(kills), .. Poe2LaterQuests.SeenFlags(boss.Id), .. kills, .. Poe2LaterQuests.KillFlags(boss.Id)];
        }

        IEnumerable<Deed> Bosses(Place p)
        {
            foreach (var o in bosses.Place(p.Area.Id, p.Objects, p.Spots, p.Killed, null, p.Forms))
            {
                if (bosses.Find(o.Type) is not { } boss || p.Killed.Contains(o.Placement ?? o.Type) || !p.Reaches(o.X, o.Y, FightReach)) continue;
                // The Hooded One comes for each weapon piece: the player hears him before the next one's fight.
                if (Poe2QuestObjects.PieceMentors.Any(m => Poe2LaterQuests.Bosses.GetValueOrDefault(boss.Id)?.Kill.Contains(m.Killed) == true)
                    && Poe2QuestObjects.PieceMentors.Any(m => flags.Contains(m.Summoned) && !flags.Contains(m.SeenBefore))) continue;
                // A boss of several forms is dead with its last one (OnBossKilled reports none before).
                var forms = new List<Poe2Bosses.Boss> { boss };
                while (p.Forms.FirstOrDefault(f => string.Equals(f.Value, forms[^1].Id, StringComparison.OrdinalIgnoreCase)).Key is { } next && bosses.Find(next) is { } later) forms.Add(later);
                var loot = Poe2Bosses.LootCell(boss.Id, (o.X, o.Y), (o.X, o.Y), Poe2Bosses.LootPlaces(p.Objects, p.Exits), p.Layout.Walkable, ItemReach);
                yield return new($"{p.Area.Id} boss {boss.Id.Split('/')[^1]}", [.. forms.SelectMany(Death)],
                    () =>
                    {
                        p.Killed.Add(o.Placement ?? o.Type);
                        foreach (var form in forms)
                        {
                            p.Killed.Add(form.Id);
                            p.Openers.Add(form.Id);
                            Drop(p, Poe2LaterQuests.BossQuestItems.GetValueOrDefault(form.Id), loot.X, loot.Y);
                            Drop(p, Poe2LaterQuests.BossRewardItems.GetValueOrDefault(form.Id), loot.X, loot.Y);
                            // Mirror ChaosTrialKeyDrop, never award a clear or the points in a route simulation.
                            if (Program.TrialRoutesEnabled && p.Area.Id == Poe2ChaosTrial.Wetlands && form.Id == Poe2ChaosTrial.Chimera &&
                                !flags.Contains(Poe2ChaosTrial.Cleared) && !flags.Contains("AscendancyPoints2") && !flags.Contains("AscendancyDevice2Used"))
                                Drop(p, Poe2ChaosTrial.Key, loot.X, loot.Y);
                        }
                    });
            }
        }

        IEnumerable<Deed> Ways(Place p)
        {
            for (int n = 0; n < p.Exits.Count; n++)
            {
                int i = n;
                var e = p.Exits[i];
                if (p.Taken.Contains(i) || !e.Open(flags, p.Openers) || !p.Reaches(e.GridX, e.GridY, WayReach)) continue;
                var way = Poe2ScriptedWays.Of(p.Area.Id, e);
                // Out of the past only when the tracker sends the player back (QuestStates 234 "Use the Gateway").
                if (way?.Drops?.Contains("G3InThePast") == true && !flags.Contains("A3CataclysmStop")) continue;
                if (e.InAreaTarget is { } target)
                {
                    var at = InstanceSessionPoe2.ExitTrigger(target.X, target.Y, p.Layout.Walkable);
                    yield return new($"-- {p.Area.Id} ({e.GridX}, {e.GridY}) → {at} within", way?.Sets ?? [], () => { p.Taken.Add(i); p.Enter(at); flags.ExceptWith(way?.Drops ?? []); dropped.UnionWith(way?.Drops ?? []); });
                }
                else if (Poe2Areas.ByHash(e.DestinationHash16) is { Act: > 1 } to)
                {
                    // Walk to the reachable door marker before queuing the crossing. Otherwise Visited-G5_11
                    // outranks it and the player seemingly returns to the Estates between departure and arrival.
                    // If the marker is missing or unreachable, leave the crossing and its diagnostic intact.
                    if (p.Area.Id == "G5_10" && to.Id == "G5_11" && !flags.Contains("ElwynianDoorSequenceSeen") &&
                        Markers(p).Any(m => m.Sets.Contains("ElwynianDoorSequenceSeen"))) continue;
                    yield return new($"-- {p.Area.Id} ({e.GridX}, {e.GridY}) → {to.Id}", places.ContainsKey(to.Id) ? [] : quests.EnteredFlags(to.Id),
                        () => { p.Taken.Add(i); arrivals.Enqueue((p.Area.Id, to.Id)); });
                }
            }
            // The World panel from a town, and the caravan's Desert Map.
            if (!p.Area.Town) yield break;
            // The client's pins move the caravan only on the panel that the Desert Map opens (0x98 mode 1).
            if (p.Area.Id == Poe2Travel.Current?.Town && !p.Served.Any(o => o.TypePath == Poe2Travel.MapTable && o.IsNpc
                && o.Present(flags) && p.Reaches(o.GridX, o.GridY, ClickReach) && scripts.Allowed(o.TypePath, flags) && flags.Contains(Poe2Travel.MapTableSeen))) yield break;
            // Elsewhere a pin without its waypoint is only known to be taken in the port's mode 3, which the captains' Set Sail opens.
            if (p.Area.Id != Poe2Travel.Current?.Town && !p.Served.Any(o => o.IsNpc && o.ForFlags(flags) is var now && now.Present(flags)
                && p.Reaches(o.GridX, o.GridY, ClickReach) && scripts.Clickable(now) && scripts.Allowed(o.TypePath, flags)
                && o.Talks.Values.Any(t => t.Available(flags, p.Area.Id) && Poe2Screens.Parse(t.Script) is { Kind: InstanceWaypointsPoe2.WorldPanelUi, B: 3 }))) yield break;
            foreach (string to in p.Area.Connections.Where(c => Poe2Areas.ById(c) is { Act: > 1 } && Shown(c) && !p.Mapped.Contains(c)))
            {
                string? stop = Poe2Travel.Current is { } caravan && p.Area.Id == caravan.Town ? caravan.Serving(to)?.QuestFlag : null;
                yield return new($"-- {p.Area.Id} map → {to}", [.. places.ContainsKey(to) ? [] : quests.EnteredFlags(to), .. stop is null ? Array.Empty<string>() : [stop]],
                    () => { p.Mapped.Add(to); arrivals.Enqueue((p.Area.Id, to)); });
            }
            // The client's own change of stop, with the horn: the caravan goes, the player stays aboard.
            if (flags.Contains(Poe2Travel.SandstormStopFlag))
                foreach (var stop in Poe2Travel.Current?.Stops ?? [])
                    if (Poe2Travel.StaysAboard(p.Area, stop.Index) is { } aboard) yield return new($"-- {p.Area.Id} caravan to {aboard.Area}", [aboard.QuestFlag!]);
        }
    }

    /// <summary>
    /// Whether the client lets the player click an object as the server creates it, by the type's own client script (.ot and
    /// what it extends): the create events of its states, its transition and its construction, for their Enable- and
    /// DisableTargetable. A NPC the script hides until a state the server never sets cannot be spoken to.
    /// </summary>
    sealed class ClientScripts(Func<string, byte[]?> read)
    {
        readonly Dictionary<string, List<(string Event, string Body)>> known = new(StringComparer.OrdinalIgnoreCase);

        readonly Dictionary<string, List<string>> required = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Whether the client's own flag condition of a click holds: required_quest_flag of the type's Targetable or
        /// InteractionAction.</summary>
        public bool Allowed(string type, IReadOnlySet<string> flags)
        {
            if (!required.TryGetValue(type, out var needs))
                required[type] = needs = [.. Text(type) is { } text ? Required.Matches(text).Select(m => m.Groups[1].Value) : []];
            return needs.All(flags.Contains);
        }

        public bool Clickable(ServerObjectPoe2 o)
        {
            var events = Events(o.TypePath);
            if (events.Count == 0) return true;
            bool on = true;
            void Run(string name) { foreach (var (_, body) in events.Where(e => e.Event == name)) Do(body); }
            void Do(string body)
            {
                for (int i = 0; i < body.Length;)
                {
                    var m = Command.Match(body, i);
                    if (!m.Success) return;
                    i = m.Index + m.Length;
                    if (m.Groups[1].Value == "EnableTargetable") on = true;
                    else if (m.Groups[1].Value == "DisableTargetable") on = false;
                    else
                    {
                        // IfState( name, value, { then }, { else } ): the branch that holds; both are passed over after it.
                        // if( GetState( name ) > value ) { then } else { else }: the blocks stand after the condition.
                        bool plain = m.Groups[4].Success;
                        int end = plain ? Closing(body, body.IndexOf('{', i), '{', '}') + 1 : Closing(body, body.IndexOf('(', m.Index), '(', ')');
                        if (plain && Else.Match(body, end) is { Success: true } otherwise) end = Closing(body, otherwise.Index + otherwise.Length - 1, '{', '}') + 1;
                        end = Math.Min(end, body.Length);
                        string call = body[i..end];
                        int then = call.IndexOf('{'), thenEnd = then < 0 ? -1 : Closing(call, then, '{', '}');
                        int other = thenEnd < 0 ? -1 : call.IndexOf('{', thenEnd);
                        bool holds = plain ? o.State(m.Groups[4].Value) > int.Parse(m.Groups[5].Value)
                            : o.State(m.Groups[2].Value) == int.Parse(m.Groups[3].Value);
                        if (holds) { if (thenEnd > 0) Do(call[(then + 1)..thenEnd]); }
                        else if (other >= 0) Do(call[(other + 1)..Closing(call, other, '{', '}')]);
                        i = end;
                    }
                }
            }
            Run("on_wake");
            if (o.Components.Contains("Transitionable"))
            {
                string to = o.TransitionState == 2 ? "transitioned" : "untransitioned";
                Run($"create_{to}");
                Run($"on_or_create_{to}");
            }
            foreach (var (name, _) in o.StateDefaults)
            {
                Run($"create_state_{name}_{o.State(name)}");
                Run($"on_or_create_state_{name}_{o.State(name)}");
            }
            Run("on_construction_complete");
            return on;
        }

        static readonly System.Text.RegularExpressions.Regex Command = new(@"(?<![\w.])(?:(EnableTargetable|DisableTargetable)\(\s*\)|IfState\(\s*(\w+)\s*,\s*(\d+)\s*,|if\s*\(\s*GetState\(\s*(\w+)\s*\)\s*>\s*(\d+)\s*\))"),
            Else = new(@"\G\s*else\s*\{"), Required = new(@"\brequired_quest_flag\s*=\s*""(\w+)"""),
            Event = new(@"\b((?:on|create)_\w+)\s*=\s*\{"), Extends = new(@"^\s*extends\s+""([^""]+)""", System.Text.RegularExpressions.RegexOptions.Multiline),
            Comment = new(@"/\*.*?\*/|//[^\n]*", System.Text.RegularExpressions.RegexOptions.Singleline);

        static int Closing(string text, int open, char up, char down)
        {
            int depth = 0;
            for (int i = open; i < text.Length; i++)
                if (text[i] == up) depth++;
                else if (text[i] == down && --depth == 0) return i;
            return text.Length;
        }

        string? Text(string type) => read(type + ".ot") is not { } data ? null
            : Comment.Replace(data is [0xff, 0xfe, ..] ? System.Text.Encoding.Unicode.GetString(data) : System.Text.Encoding.UTF8.GetString(data), "");

        List<(string Event, string Body)> Events(string type)
        {
            if (known.TryGetValue(type, out var list)) return list;
            known[type] = list = [];
            if (Text(type) is not { } text) return list;
            foreach (System.Text.RegularExpressions.Match e in Extends.Matches(text))
                if (e.Groups[1].Value != "nothing") list.AddRange(Events(e.Groups[1].Value));
            foreach (System.Text.RegularExpressions.Match m in Event.Matches(text))
                list.Add((m.Groups[1].Value, text[(m.Index + m.Length)..Closing(text, m.Index + m.Length - 1, '{', '}')]));
            return list;
        }
    }
}
