using System.Globalization;
using System.Text.RegularExpressions;
using GameServer.Core.Protocol.Instance;
using GameServer.Data.Terrain;
using GameServer.Data.Terrain.Generation;
using Xunit;
using Cell = (int X, int Y);
using Rect = (int X, int Y, int Right, int Bottom);

namespace GameServer.Gateway.Tests;

/// <summary>How large the arenas of Act 1 are, against the radius that resets the fight (BossArenaPoe2.RadiusCells, the server's own
/// choice): the table "How large the arenas are" of Agents/docs/poe2-act1-bosses.md.</summary>
public sealed partial class Act1BossPlacesPoe2Tests
{
    /// <summary>The ground of a boss's arena that can be walked to from him.</summary>
    /// <param name="Held">The part of it a player keeps while the room's force field is up; null in a room without one.</param>
    sealed record Arena(string Boss, string Room, Cell At, bool Named, HashSet<Cell> Ground, HashSet<Cell>? Held)
    {
        public double Farthest => Ground.Max(c => Distance(c, At));
        public double? FarthestHeld => Held?.Max(c => Distance(c, At));
    }

    // The client's own extent of an arena, a line at the end of its room's file: "hide_teleports" x y right bottom "type" …
    static readonly Regex Sector = new("^\"[^\"]*\" (-?\\d+) (-?\\d+) (-?\\d+) (-?\\d+) \"Metadata/MiscellaneousObjects/SectorDisableInstantTeleports\\d?\"", RegexOptions.IgnoreCase);

    // Candlemass's room file has no such line and holds more than his chapel. Cut where the two corridors to its front hall begin: ours.
    const string Chapel = "chapel_02.arm";
    static readonly Rect ChapelHall = (0, 243, 298, 436);

    // The cells joined to the open one nearest to a boss (the Devourer waits in the wall).
    static HashSet<Cell> Joined(byte[] walk, int width, int height, Cell boss, Func<Cell, bool> within)
    {
        bool Open(Cell c) => c.X >= 0 && c.Y >= 0 && c.X < width && c.Y < height && walk[c.Y * width + c.X] >= 1 && within(c);
        const int near = 60;
        var start = (from dx in Enumerable.Range(-near, 2 * near + 1) from dy in Enumerable.Range(-near, 2 * near + 1)
                     select (X: boss.X + dx, Y: boss.Y + dy)).Where(Open).MinBy(c => Distance(c, boss));
        Assert.True(Open(start), $"no open ground near {boss}");
        var seen = new HashSet<Cell> { start };
        var next = new Queue<Cell>(seen);
        while (next.TryDequeue(out var c))
            foreach (Cell n in (Cell[])[(c.X + 1, c.Y), (c.X - 1, c.Y), (c.X, c.Y + 1), (c.X, c.Y - 1)])
                if (Open(n) && seen.Add(n)) next.Enqueue(n);
        return seen;
    }

    string Text(string path) => TerrainText.Decode(bundles.File(path) ?? throw new FileNotFoundException(path));

    List<Arena> Arenas(string area, uint seed)
    {
        var level = bundles.Generate(area, seed);
        var arenas = new List<Arena>();
        foreach (var boss in Bosses(area, ServerLevelsPoe2.From(level), []))
        {
            Cell at = (boss.X, boss.Y);
            // His room: the one with a named point at his cell.
            var room = level.Rooms.First(r => level.Points.Any(p => p.Room == r.Path && (p.X, p.Y) == at && (p.Ground.X, p.Ground.Y) == (r.X, r.Y)));
            Rect Turned(Rect r)
            {
                var (a, b) = (Orientation.Map(room.Code, r.X, r.Y, room.Width, room.Height), Orientation.Map(room.Code, r.Right, r.Bottom, room.Width, room.Height));
                return (room.X + Math.Min(a.X, b.X), room.Y + Math.Min(a.Y, b.Y), room.X + Math.Max(a.X, b.X), room.Y + Math.Max(a.Y, b.Y));
            }
            var named = TerrainText.Lines(Text(room.Path)).Select(l => Sector.Match(l.Trim())).Where(m => m.Success)
                .Select(m => { int V(int g) => int.Parse(m.Groups[g].Value, CultureInfo.InvariantCulture); return Turned((V(1), V(2), V(3), V(4))); }).ToList();
            var ground = named.Count > 0 ? named
                : [Turned(room.Path.EndsWith(Chapel, StringComparison.OrdinalIgnoreCase) ? ChapelHall : (0, 0, room.Width - 1, room.Height - 1))];
            bool In(Cell c) => ground.Any(r => c.X >= r.X && c.X <= r.Right && c.Y >= r.Y && c.Y <= r.Bottom);

            HashSet<Cell>? held = null;
            var fields = level.Objects.Where(o => o.Type == InstanceSessionPoe2.BossForceFieldDoor && o.Room == room.Path).ToList();
            if (fields.Count > 0)
            {
                byte[] shut = [.. level.Walk];
                foreach (var f in fields)
                    Walkability.Close(new(f.Type, DoodadHull.Load(Text, f.Model!)!, new PlacedDoodad(f.Model!, f.X, f.Y, f.Rotation, f.Pose?.Scale ?? 1, f.Pose?.Mirror ?? false)),
                        shut, null, level.Width, level.Height);
                held = Joined(shut, level.Width, level.Height, at, In);
            }
            arenas.Add(new(boss.Type, room.Path, at, named.Count > 0, Joined(level.Walk, level.Width, level.Height, at, In), held));
        }
        return arenas;
    }

    // The longest way across, in 360 directions: a later form's radius counts from where the form before it turned, which may be anywhere.
    static double Across(IReadOnlyCollection<Cell> ground)
    {
        var edge = Enumerable.Range(0, 360).Select(d => d * Math.PI / 180).Select(a => ground.MaxBy(c => c.X * Math.Cos(a) + c.Y * Math.Sin(a))).Distinct().ToList();
        return edge.Max(a => edge.Max(b => Distance(a, b)));
    }

    /// <summary>The farthest cell of each arena from its boss, on seeds 1 to 3. The radii are printed and not checked: a better reset
    /// changes them, not the rooms.</summary>
    /// <param name="named">Whether the room's file names the arena's extent; without it the whole room file is measured.</param>
    /// <param name="held">The farthest cell with the force field up; 0 in a room without one.</param>
    [LocalWorldTheory]
    [InlineData("G1_1", Act1BossScripts.Miller, false, 271, 275, 0)]
    [InlineData("G1_2", Act1BossScripts.Beira, false, 176, 176, 0)]
    [InlineData("G1_3", Act1BossScripts.Devourer, true, 187, 187, 0)]
    [InlineData("G1_4", Act1BossScripts.Brambleghast, true, 108, 108, 0)]
    [InlineData("G1_5", Act1BossScripts.RustKing, false, 82, 179, 0)]
    [InlineData("G1_6", Act1BossScripts.RottenDruid, true, 185, 185, 177)]
    [InlineData("G1_7", Act1BossScripts.Lachlann, true, 146, 146, 146)]
    [InlineData("G1_8", Act1BossScripts.Draven, true, 118, 118, 118)]
    [InlineData("G1_9", Act1BossScripts.Asinia, true, 109, 110, 110)]
    [InlineData("G1_11", Act1BossScripts.Crowbell, true, 403, 404, 0)]
    [InlineData("G1_12", Act1BossScripts.KingInTheMists, true, 128, 128, 0)]
    [InlineData("G1_13_2", Act1BossScripts.Executioner, true, 227, 231, 231)]
    [InlineData("G1_15", Act1BossScripts.Candlemass, false, 155, 155, 0)]
    [InlineData("G1_15", Act1BossScripts.Geonor, true, 93, 93, 0)]
    public void The_farthest_cell_of_an_arena(string area, string boss, bool named, int least, int most, int held)
    {
        var arenas = Enumerable.Range(1, 3).SelectMany(seed => Arenas(area, (uint)seed).Where(a => a.Boss == boss).Select(a => (Seed: seed, Arena: a))).ToList();
        double? radius = InstanceSessionPoe2.BossScripts.Find(boss)?.Arena?.RadiusCells;
        foreach (var (seed, a) in arenas)
        {
            int w = a.Ground.Max(c => c.X) - a.Ground.Min(c => c.X) + 1, h = a.Ground.Max(c => c.Y) - a.Ground.Min(c => c.Y) + 1;
            output.WriteLine(FormattableString.Invariant(
                $"{area} seed {seed} {a.Room.Split('/')[^1]}: {Math.Max(w, h)} x {Math.Min(w, h)}, {a.Ground.Count} cells, farthest {a.Farthest:0.0} (field up {a.FarthestHeld:0.0}), across {Across(a.Ground):0.0}, radius {radius}, beyond it {100.0 * a.Ground.Count(c => Distance(c, a.At) > radius) / a.Ground.Count:0} %"));
        }
        Assert.Equal(area == "G1_5" ? 9 : 3, arenas.Count);
        Assert.All(arenas, a => Assert.Equal(named, a.Arena.Named));
        Assert.Equal((least, most), ((int)Math.Round(arenas.Min(a => a.Arena.Farthest)), (int)Math.Round(arenas.Max(a => a.Arena.Farthest))));
        Assert.Equal(held, (int)Math.Round(arenas.Max(a => a.Arena.FarthestHeld ?? 0)));
    }

    // Live 2026-12-28 (client 1.0.1): with the field up a player who walked at it stopped at y 854 to 855.
    [LocalWorldFact]
    public void The_ground_ends_at_Dravens_field_where_a_player_was_stopped()
    {
        var draven = Assert.Single(Arenas("G1_8", 1));
        Assert.Equal((931, 755), draven.At);
        Assert.Equal(855, draven.Held!.Max(c => c.Y));
        Assert.True(draven.Ground.Max(c => c.Y) > 855);
    }

    // Live 2026-12-28 (client 1.0.1, radius 75): the fight started again with the player standing at the first cell and went on for 94 s
    // with him at the second. Both are inside the extent that the client names.
    [LocalWorldFact]
    public void The_Brambleghast_began_again_with_the_player_inside_his_arena()
    {
        var arena = Assert.Single(Arenas("G1_4", 1));
        Assert.Equal((610, 542), arena.At);
        Assert.True(arena.Named);
        Assert.Contains((573, 467), arena.Ground);
        Assert.Contains((599, 482), arena.Ground);
        Assert.Equal((84, 61), ((int)Math.Round(Distance((573, 467), arena.At)), (int)Math.Round(Distance((599, 482), arena.At))));
    }
}
