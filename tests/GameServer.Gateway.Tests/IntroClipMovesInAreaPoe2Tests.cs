using GameServer.Core.World;
using GameServer.Data.Terrain.Generation;
using Xunit;
using Xunit.Abstractions;

namespace GameServer.Gateway.Tests;

/// <summary>The Queen of Filth bathes in a pool out of anybody's reach; her entrance's own moves must end on the floor of her room.</summary>
[Collection("Private campaign")]
public sealed class IntroClipMovesInAreaPoe2Tests(ITestOutputHelper output, LocalBundles bundles) : IClassFixture<LocalBundles>
{
    sealed class LocalWorldTheoryAttribute : TheoryAttribute { public LocalWorldTheoryAttribute() => Skip = RealWorldPoe2Tests.SkipReason; }

    const double Scale = 1.9;       // MonsterVarieties ModelSizeMultiplier 190, ObjectSize 5
    const int ObjectSize = 5;

    /// <summary>Every boss of the campaign whose entrance carries him, in his own room: he ends on ground, and not outside of it.</summary>
    [LocalWorldTheory]
    [InlineData(1)]
    public void Every_entrance_ends_on_the_ground_of_its_room(uint seed)
    {
        var clips = Poe2AnimationClips.Load(LocalStage.Of(Poe2AnimationClips.DefaultPath));
        var table = Poe2Bosses.Load(LocalStage.Of(Poe2Bosses.DefaultPath));
        var known = new Dictionary<string, Poe2Monsters.Variety>();
        foreach (string file in (string[])["monster-varieties.json", "monster-varieties-later.json", "monster-varieties-endgame.json"])
            if (Path.Combine(Path.GetDirectoryName(LocalStage.Of(Poe2Bosses.DefaultPath))!, file) is var path && File.Exists(path))
                foreach (var (id, v) in Poe2Monsters.Load(path)) known.TryAdd(id, v);
        var off = new List<string>();
        int measured = 0;
        Program.UsePoe2LaterActs(bundles.Read);
        try
        {
            foreach (var (id, v) in known)
            {
                if (table.Find(id) is not { } boss || clips.VarietyOf(id)?.Stance is null or "" or "stance1" || clips.KeyLengthMs(id, "ChangeToStance1") is not { } ms
                    || clips.Played(id, "ChangeToStance1", 0xffff, null, ms / 1000.0) is not { } played || clips.ClipOf(played.Ao, played.Clip) is not { } clip
                    || clip is not { BodyMoves.Length: > 0 } and not { Root.Length: > 1 } || clip.BodyMoves?.Any(m => m.ToTarget || m.Stops == "LeapOver") == true) continue;
                foreach (string area in boss.Areas.Select(a => a.Area).Where(a => a[0] == 'G').Distinct())
                {
                    ServerLevelsPoe2.AreaData level;
                    try { level = ServerLevelsPoe2.From(bundles.Generate(area, seed)); }
                    catch (Exception e) when (e is InvalidOperationException or InvalidDataException) { output.WriteLine($"{boss.Name} {area}: not generated ({e.Message})"); continue; }
                    var walk = Poe2Pathfinder.Area.FromGrid(level.Cells!, level.Width, level.Height);      // (5, the highest, is no limit)
                    var (_, objects) = Program.Poe2Layout("local-test", Poe2Areas.ById(area)?.Hash ?? 0, seed, level);
                    var spots = table.SpotsOf(area, level.Bosses, objects, [.. level.Points.Select(p => new Poe2Bosses.RoomPoint(p.Name, p.X, p.Y, p.Angle, p.Room))]);
                    foreach (var o in table.Place(area, objects, spots, new HashSet<string>()).Where(o => o.Type == id))
                    {
                        double facing = o.Rotation - Math.PI / 2;
                        int Floor((int X, int Y) c) => c.X < 0 || c.Y < 0 || c.X >= level.Width || c.Y >= level.Height ? -1 : level.Cells![c.Y * level.Width + c.X];
                        var move = new Poe2ClipMove(clip, (o.X, o.Y), (o.X + (int)Math.Round(Math.Cos(facing) * 150), o.Y + (int)Math.Round(Math.Sin(facing) * 150)),
                            v.ModelSizeMultiplier > 0 ? v.ModelSizeMultiplier / 100.0 : 1);
                        move.Step(played.Seconds, (o.X, o.Y), (_, there, stops) => stops is not ("Everything" or "Terrain") || walk.Walk(there.X, there.Y) >= v.ObjectSize + 1);
                        string line = $"{boss.Name} {area}: ({o.X}, {o.Y}) floor {Floor((o.X, o.Y))} rotation {o.Rotation:0.00} -> ({move.Cell.X - o.X}, {move.Cell.Y - o.Y}) floor {Floor(move.Cell)}";
                        output.WriteLine(line);
                        measured++;
                        if (Floor(move.Cell) <= 0) off.Add(line);
                    }
                }
            }
        }
        finally { Poe2Areas.ServeLaterActs([]); }
        Assert.True(measured > 0);
        Assert.True(off.Count == 0, string.Join("\n", off));
    }

    [LocalWorldTheory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void The_Queen_of_Filth_comes_out_of_her_pool(uint seed)
    {
        const string queen = "Metadata/Monsters/QueenOfFilth/QueenofFilfthBoss_";
        var clips = Poe2AnimationClips.Load(LocalStage.Of(Poe2AnimationClips.DefaultPath));
        var played = clips.Played(queen, "ChangeToStance1", 0xffff, null, 13.766)!.Value;
        var clip = clips.ClipOf(played.Ao, played.Clip)!;
        var level = ServerLevelsPoe2.From(bundles.Generate("G3_11", seed));
        var at = level.Points.Single(p => p.Name == "force:mapboss");
        Assert.False(level.Walkable!(at.X, at.Y));
        double facing = at.Angle - Math.PI / 2;
        var move = new Poe2ClipMove(clip, (at.X, at.Y), (at.X + (int)Math.Round(Math.Cos(facing) * 150), at.Y + (int)Math.Round(Math.Sin(facing) * 150)),
            Scale);
        move.Step(played.Seconds, (at.X, at.Y), (_, there, stops) => stops is not ("Everything" or "Terrain")
            || Poe2Pathfinder.Area.FromGrid(level.Cells!, level.Width, level.Height).Walk(there.X, there.Y) >= ObjectSize + 1);
        output.WriteLine($"seed {seed}: ({at.X}, {at.Y}) angle {at.Angle:0.00} -> {move.Cell}, floor {level.Cells![move.Cell.Y * level.Width + move.Cell.X]}");
        Assert.True(level.Walkable(move.Cell.X, move.Cell.Y), $"she ends at {move.Cell}, which is no floor");
    }
}
