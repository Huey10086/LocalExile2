using GameServer.Core.Protocol.Instance;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;

namespace GameServer.Core.Tests;

/// <summary>Nodes of the tree whose text is no single amount: the stat given as a made node gives it, in a fight.</summary>
public class PassiveNodesPoe2Tests
{
    static bool Ready => PresetWorldPoe2.Ready;

    [Theory]
    [InlineData("Spell Echo", 1)]
    [InlineData("Zarokh's Refrain", 3)]
    public void Mystic_Avalanche_cascades_the_last_echo_to_both_sides(string support, int echoes)
    {
        if (!Ready) return;
        (int X, int Y)[] cells = [.. from x in Enumerable.Range(-18, 37) from y in Enumerable.Range(-18, 37) where (x, y) != (0, 0) select (x * 5, y * 5)];
        // How often each monster is hit half a second, a second ... after the first hit.
        List<int[]> Hits(bool node)
        {
            var scene = new Bench.Scene("grid", Supports: [support], Targets: [.. cells.Select(c => new Bench.Target(200 + c.X, 200 + c.Y))]);
            var (s, t) = Bench.Enter(scene, node ? new Dictionary<string, int> { ["cascadable_spells_final_echo_also_cascades_to_sides"] = 1 } : null, "IceNovaPlayer");
            Bench.UseGem(s, t);
            var life = cells.Select((_, i) => s.MonsterLife(i)).ToArray();
            double first = double.NaN;
            var hits = Enumerable.Range(0, echoes + 2).Select(_ => new int[cells.Length]).ToList();
            for (double end = t + 5; t < end;)
            {
                t = Bench.Play(s, t, t + 0.02);
                for (int i = 0; i < cells.Length; i++)
                {
                    if (s.MonsterLife(i) >= life[i]) continue;
                    if (double.IsNaN(first)) first = t;
                    int n = (int)Math.Round((t - first) / 0.5);
                    if (n < hits.Count) hits[n][i]++;
                    life[i] = s.MonsterLife(i);
                }
            }
            return hits;
        }
        var (plain, with) = (Hits(false), Hits(true));
        for (int n = 0; n < echoes; n++) Assert.Equal(plain[n], with[n]);          // the cast and the echoes before the last
        Assert.All(with[echoes + 1], h => Assert.Equal(0, h));
        // With the last echo, whoever it does not reach is reached on two sides, each as far from the middle as the other.
        var more = cells.Where((_, i) => plain[echoes][i] == 0 && with[echoes][i] > 0).ToHashSet();
        Assert.True(more.Count > 40, $"{more.Count}");
        Assert.True(more.Count(c => more.Contains((-c.X, -c.Y))) >= more.Count * 0.85);
        Assert.All(plain[echoes].Zip(with[echoes]), p => Assert.True(p.First == 0 || p.Second > 0));
        // A line through the middle has them on both sides: none lies across the axis.
        var far = more.MaxBy(c => c.X * c.X + c.Y * c.Y);
        double length = Math.Sqrt(far.X * far.X + far.Y * far.Y), across = more.Max(c => Math.Abs(c.X * far.Y - c.Y * far.X) / length), along = more.Max(c => Math.Abs(c.X * far.X + c.Y * far.Y) / length);
        Assert.True(along > across * 1.4, $"{along} along, {across} across");
    }
}
