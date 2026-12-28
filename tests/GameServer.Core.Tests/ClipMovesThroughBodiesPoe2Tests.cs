using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>
/// The trial Game_POE2_CLIP_PASS (off): bodies stop a clip's move only until a part of it has come to no cell; then it goes through them
/// (Poe2ClipMove.PassesAfterPause). The places are the lab's of 2026-12-27: the client's exact places of Jamanra, not its cells.
/// </summary>
public class ClipMovesThroughBodiesPoe2Tests
{
    private const int Size = 6, Totem = 4;

    private static string Table(string name) => PresetWorldPoe2.Table(name);

    // Triple Slash and the Corruption Totem play one clip, the Dash another. (seconds, x, y of him.)
    [Theory]
    [InlineData("double_dash_01", 450, 2723, 458, 2714, 0, 0, new[] { 0.2, 448, 2725, 0.4, 448, 2725, 0.6, 449, 2724, 0.8, 451, 2721, 1.0, 452, 2720, 1.2, 453, 2718,
        1.4, 461, 2707, 1.6, 465, 2701, 1.8, 465, 2700, 2.0, 465, 2701, 2.2, 464, 2702 })]
    [InlineData("triple_slash_01", 449, 2724, 457, 2715, 460, 2722, new[] { 0.6, 449, 2724, 1.0, 449, 2724, 1.4, 450, 2723, 1.6, 450, 2723, 1.8, 453, 2719, 2.0, 459, 2712,
        2.2, 460, 2710, 2.4, 460, 2710, 2.6, 460, 2710, 2.8, 460, 2710, 3.0, 461, 2709, 3.2, 461, 2709, 3.4, 464, 2705, 3.6, 467, 2701, 3.8, 468, 2700, 4.0, 468, 2700,
        4.2, 468, 2700, 4.4, 468, 2700, 4.6, 465, 2704, 4.8, 461, 2710, 5.0, 459, 2712, 5.2, 456, 2716, 5.4, 453, 2720 })]
    [InlineData("triple_slash_01", 454, 2167, 440, 2181, 435, 2188, new[] { 0.6, 454, 2167, 1.0, 454, 2167, 1.4, 453, 2168, 1.6, 453, 2168, 1.8, 448, 2173, 2.0, 441, 2180,
        2.2, 439, 2182, 2.4, 439, 2182, 2.6, 439, 2182, 2.8, 439, 2182, 3.0, 439, 2182, 3.2, 438, 2183, 3.4, 433, 2188, 3.6, 430, 2191, 3.8, 429, 2192, 4.0, 429, 2192,
        4.2, 429, 2192, 4.4, 428, 2193, 4.6, 431, 2190, 4.8, 435, 2186, 5.0, 437, 2184, 5.2, 441, 2180, 5.4, 444, 2177 })]
    public void Jamanra_goes_through_her_where_the_client_shows_it(string name, int x, int y, int herX, int herY, int totemX, int totemY, double[] track)
    {
        if (!File.Exists(Table("animation-clips.json"))) return;
        var clips = Poe2AnimationClips.Load(Table("animation-clips.json"));
        if (clips.ClipOf("Metadata/Monsters/PerennialKing/PerennialKingHuman.ao", name) is not { } clip) return;
        var bodies = new List<Poe2Pathfinder.Body> { new(herX, herY, Poe2ClientReach.Player.Size) };
        if (totemX != 0) bodies.Add(new(totemX, totemY, Totem));
        var run = new Poe2ClipMove(clip, (x, y), (herX, herY), 1.15) { Passes = true, Touch = Size + Poe2ClientReach.Player.Size };
        var apart = new List<double>();
        double at = 0;
        for (int k = 0; k < track.Length; k += 3)
        {
            for (; at < track[k] - 1e-9; at += 1 / 60.0)
                run.Step(1 / 60.0, (herX, herY), (here, there, stops) => stops == "Terrain" || Poe2Bodies.WalkUntilBlocked([here, there], Size, bodies)[^1] == there);
            apart.Add(Math.Sqrt(Math.Pow(run.Cell.X - track[k + 1], 2) + Math.Pow(run.Cell.Y - track[k + 2], 2)));
        }
        string text = string.Join(" ", apart.Select(a => a.ToString("0.0")));
        // (Stopped at her as before he was 11 to 16 cells away in the mean and 24 to 30 at the most.)
        Assert.True(apart.Average() <= 6 && apart.Max() <= 14, text);
    }

    // Count Geonor's thrust, pushed one cell by her Wind Dancer (look-join-mid11-hits1, 2026-12-27; the client's cells, seconds of the action).
    // Once the push came with the thrust and took its 7 cells away, once 40 ms before it, and he went ahead from the pushed cell.
    [Theory]
    [InlineData(2493, 286, 1.463, 2492, 286, new[] { 1.55, 2492, 286, 1.7, 2492, 286, 1.8, 2491, 287, 2.1, 2491, 287, 2.3, 2492, 286, 2.5, 2491, 286, 2.76, 2491, 286 })]
    [InlineData(2500, 282, 1.417, 2499, 283, new[] { 1.45, 2499, 283, 1.55, 2500, 282, 1.7, 2500, 282, 1.8, 2499, 283 })]
    public void A_push_takes_the_place_of_the_clips_way(int x, int y, double pushedAt, int toX, int toY, double[] track)
    {
        if (!File.Exists(Table("animation-clips.json"))) return;
        var clips = Poe2AnimationClips.Load(Table("animation-clips.json"));
        if (clips.ClipOf("Metadata/Monsters/Baron/Phase2/BaronPhase2.ao", "ice_stab_01") is not { BodyMoves.Length: > 0 } clip) return;
        (int X, int Y) her = (2508, 276);
        var run = new Poe2ClipMove(clip, (x, y), her, 1.15) { Touch = Size + Poe2ClientReach.Player.Size };
        bool pushed = false, over = false;
        double until = pushedAt + Poe2Knockback.Seconds;
        int k = 0;
        for (double at = 0; k < track.Length; at += 1 / 120.0)
        {
            if (at >= track[k])
            {
                var cell = pushed && !over ? (toX, toY) : run.Cell;
                Assert.True(Math.Max(Math.Abs(cell.Item1 - track[k + 1]), Math.Abs(cell.Item2 - track[k + 2])) <= 1, $"{at:0.00} s: {cell}");
                k += 3;
            }
            pushed |= at >= pushedAt;
            if (pushed && !over && at < until && run.Wait(1 / 120.0, her)) continue;
            if (pushed && !over) run.PushedTo((toX, toY));
            over |= pushed;
            run.Step(1 / 120.0, her, (here, there, stops) => stops == "Terrain"
                || Poe2Bodies.WalkUntilBlocked([here, there], Size, [new(her.X, her.Y, Poe2ClientReach.Player.Size)])[^1] == there);
        }
        Assert.True(over);
    }

    // Ahead, a stand or not, and ahead again through somebody 30 cells away; the ground stops it either way.
    [Theory]
    [InlineData(true, false, true)]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    public void Only_a_part_that_goes_nowhere_lets_a_move_through(bool stands, bool wall, bool through)
    {
        double[][] path = stands ? [[0, 0], [200, 50], [600, 50], [2000, 800]] : [[0, 0], [200, 50], [600, 300], [2000, 800]];
        var run = new Poe2ClipMove(new(2000, Moves: [new(0, 2000, "Everything", path)]), (100, 100), (150, 100), 1) { Passes = true };
        for (int k = 0; k < 130; k++)
            run.Step(1 / 60.0, (150, 100), (here, there, stops) => stops == "Terrain" ? !wall || there.X < 130
                : Poe2Bodies.WalkUntilBlocked([here, there], Size, [new(130, 100, 2)])[^1] == there);
        Assert.Equal(through, run.Cell.X > 138);     // beyond him; slower than the clip from the first cell in his body on
        Assert.True(through || run.Cell.X <= 130, $"{run.Cell}");
    }
}
