using System.Diagnostics;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>What the speeds under a condition cost: a pack of twenty that attacks a player who walks to and fro through it.</summary>
public class ConditionalSpeedLoadPoe2Tests(Xunit.Abstractions.ITestOutputHelper output)
{
    static readonly byte[] East = Convert.FromHexString("00630080B400000000"), West = Convert.FromHexString("006300BF4C00000000");
    const double Seconds = 30;

    sealed record Load(int Messages, long Bytes, Dictionary<int, (int Count, long Bytes)> ById, double AverageMs, double WorstMs, int Changes, InstanceSessionPoe2 Session,
        Dictionary<uint, int>[] Client);

    static Load Run(IReadOnlyDictionary<string, int> stats)
    {
        var scene = PlayerStatBenchPoe2.Plain with
        {
            Name = "pack", Weapon = PlayerStatBenchPoe2.BaseOf(6), Foe = new(5, SwingMs: 1200), Foes = 20, Also = "FireballPlayer",
            Stats = new Dictionary<string, int> { ["base_maximum_life"] = 1_000_000 },
        };
        var (s, at) = PlayerStatBenchPoe2.Enter(scene, stats, "LightningArrowPlayer");
        var ids = new Dictionary<int, (int, long)>();
        // The player's three stat lists as the client has them: what it entered with, then each update.
        var client = Enumerable.Range(0, 3).Select(_ => s.Sheet.Stats.GroupBy(x => x.Key).ToDictionary(g => g.Key, g => g.Last().Value)).ToArray();
        int messages = 0, changes = 0, east = 0;
        long bytes = 0;
        double total = 0, worst = 0;
        double speed = 0;
        int ticks = (int)(Seconds * 30);
        for (int k = 1; k <= ticks; k++)
        {
            double t = at + k / 30.0;
            if (k % 45 == 1) s.Handle(east++ % 2 == 0 ? East : West, t);
            if (k % 30 == 10) { var c = s.MonsterCell(1, t); s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(1), c.X, c.Y), t); }
            var watch = Stopwatch.StartNew();
            var sent = s.Tick(t);
            double ms = watch.Elapsed.TotalMilliseconds;
            if (k > 60) { total += ms; worst = Math.Max(worst, ms); }
            foreach (var m in sent)
            {
                messages++; bytes += m.Length;
                int id = m[0] << 8 | m[1];
                if (id == InstanceCombatPoe2.StatsUpdateId && m[2] == s.PlayerId >> 24 && (uint)(m[3] << 16 | m[4] << 8 | m[5]) == (s.PlayerId & 0xffffff))
                    foreach (var (key, value) in GearSpiritPoe2Tests.StatsOf(m)) client[m[13] switch { 0x40 => 1, 0x41 => 2, _ => 0 }][key] = value;
                var (n, b) = ids.GetValueOrDefault(id);
                ids[id] = (n + 1, b + m.Length);
            }
            double now = s.PlayerState("number_of_enemies_in_close_range", t);
            if (now != speed) { changes++; speed = now; }
        }
        return new(messages, bytes, ids, total / (ticks - 60), worst, changes, s, client);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void AConditionThatCountsEnemiesDoesNotFloodTheClient()
    {
        var none = new Dictionary<string, int>();
        var conditions = new Dictionary<string, int>
        {
            ["attack_speed_+%_per_enemy_in_close_range"] = 3, ["attack_speed_+%_if_have_been_hit_recently"] = 10, ["cast_speed_+%_when_on_full_life"] = 10,
            ["attack_speed_+%_while_surrounded"] = 10,
        };
        (_, _) = (Run(none), Run(conditions));   // warm: what is compiled at its first use is not measured
        var without = Run(none);
        var with = Run(conditions);
        foreach (var (name, l) in new[] { ("without", without), ("with", with) })
        {
            output.WriteLine($"{name}: {l.Messages / Seconds:F1} messages/s, {l.Bytes / Seconds:F0} bytes/s, tick {l.AverageMs:F3} ms on average, {l.WorstMs:F2} at worst, {l.Changes} changes of the number in reach");
            foreach (var (id, (n, b)) in l.ById.OrderByDescending(i => i.Value.Bytes).Take(8)) output.WriteLine($"   0x{id:x4}: {n / Seconds:F2}/s, {b / Seconds:F0} bytes/s, {b / n} each");
        }
        Assert.True(with.Changes > 10, "the pack does not come and go");
        // One record update a change at most, and of the sheet only what changed (whole, it was 136 bytes each).
        var records = with.ById[0x2f9];
        Assert.InRange(records.Count, 10, with.Changes + 20);
        var sheet = with.ById[InstanceCombatPoe2.StatsUpdateId];
        Assert.True(sheet.Bytes < 60 * sheet.Count, $"{sheet.Bytes / sheet.Count} bytes for a changed stat");
        // Nothing old stays on the client.
        Assert.All(with.Session.Sheet.Stats, stat => Assert.All(with.Client, list => Assert.Equal((stat.Key, stat.Value), (stat.Key, list.GetValueOrDefault(stat.Key)))));
    }
}
