using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using GameServer.Data.Terrain.Generation;
using Xunit;
using Xunit.Abstractions;

namespace GameServer.Gateway.Tests;

/// <summary>From a late boss's record to its script and its place, on the local build: Act 4, an interlude, a trial and a
/// pinnacle arena (Agents/docs/poe2-late-bosses.md). Named after <see cref="RealWorldPoe2Tests"/> so its filter runs both.</summary>
[Collection("Private campaign")]
public sealed class RealWorldPoe2TestsLateBosses(ITestOutputHelper output, LocalBundles bundles) : IClassFixture<LocalBundles>
{
    static string? NoStage => RealWorldPoe2Tests.SkipReason;

    sealed class LocalWorldFactAttribute : FactAttribute { public LocalWorldFactAttribute() => Skip = NoStage; }
    sealed class LocalWorldTheoryAttribute : TheoryAttribute { public LocalWorldTheoryAttribute() => Skip = NoStage; }

    // install_data.py --late-bosses adds bosses-late.json to the private stage.
    sealed class LateRecordsTheoryAttribute : TheoryAttribute
    {
        public LateRecordsTheoryAttribute() => Skip = NoStage
            ?? (LocalStage.Has(Poe2BossesLate.DefaultPath) ? null : "The stage has no bosses-late.json. See Agents/docs/poe2-late-bosses.md.");
    }

    public enum Made { Yes, WithTheSwitch, NoVariety }

    const string M = "Metadata/Monsters/";

    /// <summary>Seed 1. <paramref name="points"/> are the room points named after a map boss; only "mapboss" is a place for
    /// one, with the boss room's minimap icon.</summary>
    [LocalWorldTheory]
    [InlineData("G4_7", M + "Bird2/MutantBird2NOUltimatum", "mapboss", true, Made.Yes)]
    [InlineData("G4_4_2", M + "YamaBoss/YamaBoss", "mapboss", true, Made.WithTheSwitch)]
    [InlineData("G6_2", M + "Asala/AsalaDreamBoss", "mapboss", true, Made.Yes)]
    [InlineData("G3_10", M + "Ultimatum/ChimeraUltimatumBoss__", "mapboss4", false, Made.Yes)]
    [InlineData("MapUberBoss_Monolith", M + "AtlasBosses/DemonClawBoss/DemonClawBoss", "mapboss", true, Made.NoVariety)]
    public void A_late_boss_needs_a_known_point_and_a_variety_the_server_can_write(string area, string boss, string points, bool placed, Made made)
    {
        var level = bundles.Generate(area, 1);
        Assert.Equal([points], level.Points.Select(p => p.Name).Where(n => n.StartsWith("mapboss", StringComparison.Ordinal)).Distinct());
        // The places the Gateway's Poe2BossObjects offers.
        IReadOnlyList<Poe2Areas.PlacedObject> objects = [.. level.Objects.Select(ServerLevelsPoe2.ToArea)];
        var spots = level.Points.Where(p => p.Name == "mapboss").Select(p => (p.X, p.Y, p.Angle))
            .Concat(objects.Where(o => o.Type.EndsWith("BossRoomMinimapIcon", StringComparison.Ordinal)).Select(o => (o.X, o.Y, o.Rotation)));
        var log = new List<string>();
        var bosses = Poe2Bosses.Load(LocalStage.Of(Poe2Bosses.DefaultPath));
        Assert.Contains(bosses.InArea(area), b => b.Id == boss);
        var all = bosses.Place(area, objects, spots, new HashSet<string>(), log.Add);
        Assert.Equal(placed ? 1 : 0, all.Count(o => o.Type == boss));
        Assert.Contains(log, l => placed ? l.StartsWith("boss ", StringComparison.Ordinal) : l.StartsWith("no spot for ", StringComparison.Ordinal) && l.Contains(boss, StringComparison.Ordinal));

        var varieties = Poe2Monsters.Load(LocalStage.Of(Poe2Monsters.DefaultPath));
        Assert.Equal(made != Made.NoVariety, varieties.ContainsKey(boss));
        var notes = new List<string>();
        bool before = MonsterObjectPoe2.AllowNoDataExtras;
        try
        {
            // A boss with a component of the bosses alone is made only with Game_POE2_BOSSES=1.
            MonsterObjectPoe2.AllowNoDataExtras = false;
            var without = Poe2Monsters.InArea([new(boss, null, null, 10, 10, 0)], varieties, 50,
                Poe2Monsters.LoadLevels(LocalStage.Of(Poe2Monsters.DefaultLevelsPath)), notes);
            Assert.Equal(made == Made.Yes ? 1 : 0, without.Count);
            if (made == Made.WithTheSwitch) Assert.Contains("not written", Assert.Single(notes), StringComparison.Ordinal);
            notes.Clear();

            MonsterObjectPoe2.AllowNoDataExtras = true;   // as with Game_POE2_BOSSES=1
            var monsters = Poe2Monsters.InArea([new(boss, null, null, 10, 10, 0)], varieties, 50,
                Poe2Monsters.LoadLevels(LocalStage.Of(Poe2Monsters.DefaultLevelsPath)), notes);
            Assert.Equal(made == Made.NoVariety ? 0 : 1, monsters.Count);
        }
        finally { MonsterObjectPoe2.AllowNoDataExtras = before; }
        if (made != Made.NoVariety) Assert.Empty(notes);
        output.WriteLine($"{area} {level.Width}x{level.Height}: {string.Join("; ", log)}; {made} {string.Join("; ", notes)}");
    }

    /// <summary>With the late records each of the samples gets a late script; without them the moves of bosses.json.</summary>
    [LateRecordsTheory]
    [InlineData(M + "Bird2/MutantBird2NOUltimatum", 3, "EAAMutantBirdVomitPeck")]
    [InlineData(M + "YamaBoss/YamaBoss", 4, "MeleeAtAnimationSpeedChaos")]
    [InlineData(M + "Asala/AsalaDreamBoss", 1, "MAASAsalaSwordCombo")]
    [InlineData(M + "Ultimatum/ChimeraUltimatumBoss__", 1, "GAChimeraBossGroundslam")]
    [InlineData(M + "AtlasBosses/DemonClawBoss/DemonClawBoss", 2, "MPSDemonClawBossFireball")]
    public void A_late_boss_gets_the_script_of_its_record(string boss, int phases, string move)
    {
        var registry = new BossRegistryPoe2();
        InstanceSessionPoe2.RegisterLate(registry, Poe2BossesLate.Load(LocalStage.Of(Poe2BossesLate.DefaultPath)));
        var script = registry.Find(boss)!;
        Assert.Equal(phases, script.Phases.Count);
        Assert.All(script.Phases, p => Assert.NotEmpty(p.Moves));
        Assert.Contains(script.Phases[0].Moves, m => m.Effect == move);
        var fallback = BossScriptPoe2.FromData(Poe2Bosses.Load(LocalStage.Of(Poe2Bosses.DefaultPath)).Find(boss)!);
        Assert.NotEmpty(Assert.Single(fallback.Phases).Moves);
        output.WriteLine($"{boss.Split('/')[^1]}: moves per phase {string.Join(", ", script.Phases.Select(p => p.Moves.Count))}; bosses.json alone {fallback.Phases[0].Moves.Count}, first {fallback.Phases[0].Moves[0].Effect}");
    }

    // The bosses of Acts 4 and 5 that nobody can walk up to when the area is entered: whether one is placed, and the reason.
    static readonly Dictionary<string, (bool Placed, string Why)> NotWalkedTo = new(StringComparer.OrdinalIgnoreCase)
    {
        [M + "KaruiChieftain/KaruiCaptainBoss_2"] = (false, "the second form of Tavakai's fight, which comes where the first stood"),
        [M + "KaruiChieftain/KaruiCaptainBoss_3"] = (false, "the third form of Tavakai's fight, which comes where the first stood"),
        [M + "PrimordialBlightBoss/PrimordialBlightBoss"] = (false, "the second form of the Heart of the Blight's fight"),
        [M + "ImperialGraveyardKnight/ImperialGraveyardKnight"] = (false, "no room of G5_8_1 names a place for him: boss_yard.arm has no mapboss point and no BossRoomMinimapIcon"),
        [M + "SirenMonster/SirenBoss"] = (true, "bossman_new.arm puts her in the middle of a pool closed to walking, 42 cells from the ring of ground around it"),
    };

    static readonly string[] LateBossAreas = ["G4_1_1", "G4_1_2", "G4_2_2", "G4_3_1", "G4_3_2", "G4_4_2", "G4_5_2", "G4_7", "G4_8b", "G4_10", "G4_11_2",
        "G5_1", "G5_2", "G5_3_1", "G5_3_2", "G5_4", "G5_5", "G5_6", "G5_7", "G5_8_1", "G5_8_2", "G5_11", "G5_13", "G5_14", "G5_15", "G5_16"];

    public static TheoryData<string, uint> LateBossLevels()
    {
        var data = new TheoryData<string, uint>();
        foreach (string area in LateBossAreas)
            foreach (uint seed in new uint[] { 1, 2 }) data.Add(area, seed);
        return data;
    }

    [LocalWorldFact]
    public void Every_boss_area_of_Acts_4_and_5_is_walked()
    {
        var table = Poe2Bosses.Load(LocalStage.Of(Poe2Bosses.DefaultPath));
        Assert.Equal(LateBossAreas.Order(StringComparer.Ordinal), table.All.SelectMany(b => b.Areas).Select(a => a.Area)
            .Where(a => a.StartsWith("G4_", StringComparison.Ordinal) || a.StartsWith("G5_", StringComparison.Ordinal)).Distinct().Order(StringComparer.Ordinal));
        Assert.All(NotWalkedTo.Keys, id => Assert.NotNull(table.Find(id)));
    }

    /// <summary>From where a character enters, through the area's own doors, to where the two bodies touch: the least any melee attack
    /// reaches (<see cref="Poe2ClientReach.InRange"/>). It is the walk map's way; closed doors and force fields are not on it.</summary>
    [LocalWorldTheory]
    [MemberData(nameof(LateBossLevels))]
    public void A_melee_character_can_walk_up_to_the_boss(string id, uint seed)
    {
        Program.UsePoe2LaterActs(ServerLevelsPoe2.ReadGameFile);
        try
        {
            var area = Poe2Areas.ById(id)!;
            var layout = ServerLevelsPoe2.From(bundles.Generate(id, seed));
            var (exits, objects) = Program.Poe2Layout("test", area.Hash, seed, layout);
            var table = Poe2Bosses.Load(LocalStage.Of(Poe2Bosses.DefaultPath));
            var varieties = Poe2Monsters.Load(LocalStage.Of("data/poe2/monster-varieties-later.json"));
            var log = new List<string>();
            var placed = Program.Poe2PlaceBosses(table, id, objects, layout, new HashSet<string>(), log.Add);
            var regions = Walked(layout.Walkable!, Program.Poe2Spawn("test", 0xc0ffee09, area.Hash, exits, objects, layout.Walkable, layout.Points), exits);

            var failures = new List<string>();
            foreach (var boss in table.InArea(id))
            {
                int reach = varieties[boss.Id].Body.TargetingSize + 1 + Poe2ClientReach.Player.Size;
                string line = $"{id} seed {seed}: {boss.Name} ({boss.Id.Split('/')[^1]})";
                var at = placed.SingleOrDefault(o => string.Equals(o.Type, boss.Id, StringComparison.OrdinalIgnoreCase));
                bool reached = false;
                if (at is null) line += " is not placed";
                else
                {
                    double Off((int X, int Y) c) => Math.Sqrt(Math.Pow(c.X - at.X, 2) + Math.Pow(c.Y - at.Y, 2));
                    var (from, steps) = regions.MinBy(r => r.Steps.Keys.Min(Off));
                    double off = steps.Keys.Min(Off);
                    reached = off <= reach;
                    line += $" at ({at.X}, {at.Y}), reach {reach}: " + (reached ? $"{steps.Where(c => Off(c.Key) <= reach).Min(c => c.Value)} steps from {from}"
                        : $"the nearest ground walked to from {from} is {off:0.#} cells away");
                }
                bool listed = NotWalkedTo.TryGetValue(boss.Id, out var gap);
                output.WriteLine(line + (listed ? $" [{gap.Why}]" : ""));
                if (listed ? reached || gap.Placed != at is not null : !reached) failures.Add(line + (listed ? $", but is listed: {gap.Why}" : ""));
            }
            Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures.Concat(log)));
        }
        finally
        {
            Poe2Areas.ServeLaterActs([]);
            (Poe2Travel.Enabled, Poe2Travel.Current) = (false, null);
        }
    }

    // The ground walked to from the arrival, then from the end of each of the area's own doors that stands on it, with the steps
    // (up, down, left, right) to each cell. A door that waits for something names it.
    static List<(string From, Dictionary<(int X, int Y), int> Steps)> Walked(Func<int, int, bool> walkable, (int X, int Y) arrival, IReadOnlyList<AreaTransitionObjectPoe2> exits)
    {
        var regions = new List<(string From, Dictionary<(int X, int Y), int> Steps)>();
        var seen = new HashSet<(int X, int Y)>();
        var starts = new Queue<(string From, (int X, int Y) Cell)>([($"the arrival ({arrival.X}, {arrival.Y})", arrival)]);
        while (starts.TryDequeue(out var start))
        {
            if (!walkable(start.Cell.X, start.Cell.Y) || !seen.Add(start.Cell)) continue;
            var steps = new Dictionary<(int X, int Y), int> { [start.Cell] = 0 };
            var next = new Queue<(int X, int Y)>([start.Cell]);
            while (next.TryDequeue(out var c))
                foreach (var n in new[] { (X: c.X + 1, c.Y), (X: c.X - 1, c.Y), (c.X, Y: c.Y + 1), (c.X, Y: c.Y - 1) })
                    if (walkable(n.X, n.Y) && seen.Add(n)) { steps[n] = steps[c] + 1; next.Enqueue(n); }
            regions.Add((start.From, steps));
            foreach (var door in exits)
            {
                if (door.InAreaTarget is not { } to || !steps.ContainsKey(InstanceSessionPoe2.ExitTrigger(door.GridX, door.GridY, walkable))) continue;
                string waits = (door.OpenFlag ?? door.OpenedBy?.Split('/')[^1]) is { } key ? $" (opens with {key})" : "";
                starts.Enqueue(($"the door at ({door.GridX}, {door.GridY}){waits}", InstanceSessionPoe2.ExitTrigger(to.X, to.Y, walkable)));
            }
        }
        Assert.NotEmpty(regions);   // the arrival is on open ground
        return regions;
    }
}
