using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using GameServer.Data.Terrain.Generation;

namespace GameServer.Gateway.Tests;

public sealed partial class RealWorldPoe2Tests
{
    // Opt in with LE2_LATER_SEEDS=1,2 beside LE2_STAGE and Game_POE2_BUNDLES (Agents/docs/re/011-level-generation.md, "The later acts
    // as the Gateway serves them"). Use --filter FullyQualifiedName~Audit_later_areas --logger "console;verbosity=detailed".
    // LE2_LATER_AREAS=G4_12,G4_town takes some areas only, LE2_LATER_OUT names a file for the lines.
    sealed class LaterAuditFactAttribute : FactAttribute
    {
        public LaterAuditFactAttribute() => Skip = SkipReason ??
            (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("LE2_LATER_SEEDS"))
                ? "Set LE2_LATER_SEEDS to generate every later area." : null);
    }

    // Seed 1 stops the generator in both, in G4_11_1b at the cell where the client stops too (Agents/docs/re/011-level-generation.md): who
    // goes there is given the next seed, and the client builds that one. MapAsylum's own maps try five seeds of the Atlas before that.
    [LocalWorldTheory]
    [InlineData("G4_11_1b")]
    [InlineData("MapAsylum")]
    public async Task An_area_whose_seed_has_no_level_is_entered_on_the_next(string area)
    {
        using var manifest = OpenStage(out string stage);
        var levels = Levels(stage);
        Assert.Throws<InvalidOperationException>(() => bundles.Generate(area, 1));
        uint played = await levels.PlayableSeed(area, 1);
        Assert.Equal(2u, played);
        var level = await levels.Load(area, played);
        Assert.True(level.Cells!.Count(c => c > 0) > 10000);
    }

    [LaterAuditFact]
    public async Task Audit_later_areas_and_rescue_destinations()
    {
        using var manifest = OpenStage(out string stage);
        Assert.True(string.IsNullOrEmpty(Environment.GetEnvironmentVariable("Game_POE2_SPAWN")), "Unset Game_POE2_SPAWN for default arrivals.");
        Assert.True(string.IsNullOrEmpty(Environment.GetEnvironmentVariable("Game_POE2_ARRIVE")), "Unset Game_POE2_ARRIVE for default arrivals.");
        static string[] Listed(string name) => (Environment.GetEnvironmentVariable(name) ?? "")
            .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var seeds = Listed("LE2_LATER_SEEDS").Select(uint.Parse).Distinct().ToArray();
        Assert.InRange(seeds.Length, 1, 8);
        var requested = Listed("LE2_LATER_AREAS").ToHashSet(StringComparer.Ordinal);
        bool allAreas = requested.Count == 0;
        using var file = Environment.GetEnvironmentVariable("LE2_LATER_OUT") is { Length: > 0 } path ? new StreamWriter(path) : null;
        void Line(string line)
        {
            output.WriteLine(line);
            file?.WriteLine(line);
            file?.Flush();
        }
        var previous = (Areas: Poe2Areas.LaterActs.ToArray(), Poe2Travel.Current, Poe2Travel.Enabled);
        const uint ticket = 0x714c0000;
        Assert.False(Poe2Areas.CameFrom.ContainsKey(ticket));
        try
        {
            Line(Program.UsePoe2LaterActs(bundles.Read));
            var worldAreas = bundles.Read("Data/Balance/WorldAreas.datc64") ?? bundles.Read("Data/WorldAreas.datc64");
            Assert.NotNull(worldAreas);
            var table = Poe2Campaign.WorldAreas(worldAreas);
            foreach (var id in new[] { "G2_7", "G3_12", "P3_1" })
            {
                var row = table.FirstOrDefault(a => a.Id == id);
                Line($"HISTORICAL {id} served={Poe2Areas.ById(id) is not null} " +
                    (row is null ? "absent" : $"topologies={row.Topologies} campaign={Poe2Campaign.IsLaterCampaign(row)}"));
            }
            var areas = Poe2Areas.LaterActs.Where(a => allAreas || requested.Contains(a.Id))
                .OrderBy(a => a.Id, StringComparer.Ordinal).ToArray();
            Assert.Empty(requested.Except(areas.Select(a => a.Id)));
            Assert.NotEmpty(areas);
            var levels = Levels(stage);
            var rows = new Dictionary<(string Id, uint Seed), AreaAudit>();
            foreach (var area in areas)
                foreach (uint seed in seeds.Concat(seeds.Select(s => Poe2Areas.CampaignSeed(area.Hash, s))).Distinct())
                {
                    // Serial access to the shared terrain cache. Abort the audit if a generator hangs. A seed without a level is entered on the next.
                    uint served = await levels.PlayableSeed(area.Id, seed).WaitAsync(TimeSpan.FromSeconds(60));
                    var layout = await levels.Load(area.Id, served).WaitAsync(TimeSpan.FromSeconds(60));
                    Assert.NotEqual("capture", layout.Source);
                    var row = Inspect(area, layout, served, ticket);
                    Line($"AUDIT {seed} {area.Id} {row.Status} gates={row.Reachable}/{row.Gates}{(served == seed ? "" : $" served={served}")}"
                        + $" rescue={row.Rescue ?? "-"}{string.Concat(row.Faults.Select(f => $"; {f}"))}");
                    rows.Add((area.Id, seed), row);
                }
            // Auth can replace a problematic configured seed before it reaches the Gateway.
            // Show both the configured seeds' outcome and what an actual campaign ticket requests.
            foreach (uint seed in seeds)
            {
                var raw = areas.Select(a => rows[(a.Id, seed)]).ToArray();
                var campaign = areas.Select(a => rows[(a.Id, Poe2Areas.CampaignSeed(a.Hash, seed))]).ToArray();
                foreach (var area in areas.Where(a => Poe2Areas.CampaignSeed(a.Hash, seed) != seed))
                    Line($"OVERRIDE {area.Id} configured={seed} effective={Poe2Areas.CampaignSeed(area.Hash, seed)}");
                Line(Summary("raw", seed, raw));
                Line(Summary("campaign", seed, campaign));
                if (allAreas) Assert.Contains(campaign, r => r.Walkable);
            }
        }
        finally
        {
            Poe2Areas.ServeLaterActs(previous.Areas);
            Poe2Travel.Current = previous.Current;
            Poe2Travel.Enabled = previous.Enabled;
        }
    }

    static string Summary(string mode, uint seed, AreaAudit[] results)
    {
        string counts = string.Join(" ", results.GroupBy(r => r.Status).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => $"{g.Key}={g.Count()}"));
        return $"SUMMARY {mode} {seed} attempted={results.Length} walkable={results.Count(r => r.Walkable)} " +
            $"with-reachable-gate={results.Count(r => r.Reachable > 0)} {counts}";
    }

    /// <summary>A level as a new entry finds it: the exits to other areas the player can walk to from a login's arrival, the area's ways
    /// inside it taken, and by name what he cannot get to.</summary>
    internal sealed record AreaAudit(string Status, bool Walkable, int Reachable, int Gates, string? Rescue)
    {
        public IReadOnlyList<string> Faults { get; init; } = [];
    }

    // Default login with no previous transfer, quest progress or saved stop. Boats, town-panel travel and scripts are not gates.
    internal static AreaAudit Inspect(Poe2Areas.Area area, ServerLevelsPoe2.AreaData layout, uint seed, uint ticket)
    {
        var rescue = Program.Poe2LaterRescue("audit", area.Hash, layout);
        if (layout.Source == "none")
        {
            Assert.NotNull(rescue);
            Assert.NotEqual(area.Hash, rescue.Value);
            var town = Poe2Areas.ByHash(rescue.Value);
            Assert.True(town is { Town: true }, $"{area.Id} has no town to go back to");
            return new("missing-terrain", false, 0, 0, town.Id);
        }
        Assert.Null(rescue);
        Assert.Equal("generated", layout.Source);
        if (layout.Walkable is not { } walk || layout.Cells is null || !layout.Cells.Any(c => c != 0)) return new("empty-terrain", false, 0, 0, null);
        var (exits, objects) = Program.Poe2Layout("audit", area.Hash, seed, layout);
        exits = Program.Poe2CaravanExits("audit", ticket, null, area.Hash, objects, exits);
        var spawn = Program.Poe2Spawn("audit", ticket, area.Hash, exits, objects, walk, layout.Points);
        var gates = exits.Where(e => e.InAreaTarget is null && e.DestinationHash16 != area.Hash).ToArray();
        var served = area.Connections.Distinct().Select(Poe2Areas.ById).OfType<Poe2Areas.Area>().ToArray();
        List<string> faults = [.. served.Where(to => Poe2Travel.WayTo(area, to, exits, objects) is null).Select(to => $"no way to {to.Id}")];
        if (!walk(spawn.X, spawn.Y) || !(walk(spawn.X + 1, spawn.Y) || walk(spawn.X - 1, spawn.Y) || walk(spawn.X, spawn.Y + 1) || walk(spawn.X, spawn.Y - 1)))
            return new("unreachable-arrival", false, 0, gates.Length, null) { Faults = faults };

        List<Routes> From((int X, int Y) start)
        {
            List<Routes> on = [new(layout, start, [])];
            var ways = exits.Where(e => e.InAreaTarget is not null).ToList();
            for (int n = 0; n < on.Count; n++)
                foreach (var way in ways.Where(w => on[n].CanReachGate(w, walk)).ToList())
                {
                    ways.Remove(way);
                    var (x, y) = InstanceSessionPoe2.ExitTrigger(way.InAreaTarget!.Value.X, way.InAreaTarget.Value.Y, walk);
                    if (walk(x, y)) on.Add(new(layout, (x, y), []));
                }
            return on;
        }
        var ground = From(spawn);
        var cut = gates.Where(g => !ground.Any(r => r.CanReachGate(g, walk))).ToArray();
        faults.AddRange(cut.Select(g => $"the exit to {Poe2Areas.ByHash(g.DestinationHash16)?.Id} at ({g.GridX}, {g.GridY}) is cut off{((g.OpenFlag ?? g.OpenedBy) is { } opener ? $", opens with {opener}" : "")}"));
        Poe2Bosses.RoomPoint[] points = [.. layout.Points.Select(p => new Poe2Bosses.RoomPoint(p.Name, p.X, p.Y, p.Angle, p.Room))];
        foreach (var from in served)
        {
            if (Poe2Areas.Arrival(from.Hash, exits, objects, walk, points) is not { } at || ground.Any(r => r.CanReach(at, 0))) continue;
            var pocket = From(at);
            if (pocket.Any(r => r.CanReach(spawn, 0))) continue;   // a way out of it alone (the ladder up into G5_town)
            var there = objects.Concat(layout.TileNpcs).Concat(layout.QuestTiles).Where(o => pocket.Any(r => r.CanReach((o.X, o.Y), 10)))
                .Select(o => $"{o.Type.Split('/')[^1]} ({o.X}, {o.Y})").Distinct();
            faults.Add($"the arrival from {from.Id} at ({at.X}, {at.Y}) is cut off: {pocket.Sum(r => r.Cells)} cells with {string.Join(", ", there)}");
        }
        int reachable = gates.Length - cut.Length;
        return new(gates.Length == 0 ? "no-exit" : reachable == 0 ? "disconnected" : cut.Length > 0 ? "partial" : "connected",
            true, reachable, gates.Length, null) { Faults = faults };
    }
}
