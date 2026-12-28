using System.Reflection;
using System.Runtime.CompilerServices;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>What a stat depends on is also asked for the moment a volley, a grenade series or a bash lands, later than the session's
/// time. No reader may walk the player there: the next echo would put him ahead of the client (DirectionWalk.ThrowAhead).</summary>
public class StatsAheadPoe2Tests
{
    const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

    static object Of(string field, object? of = null) => typeof(InstanceSessionPoe2).GetField(field, Hidden)!.GetValue(of)!;

    [Fact]
    public void No_state_or_distance_walks_the_player_ahead()
    {
        if (!PresetWorldPoe2.Ready) return;
        Assert.True(DirectionWalk.ThrowAhead);
        var (s, t) = PlayerStatBenchPoe2.Enter(PlayerStatBenchPoe2.Plain with { Targets = [new(205), new(230)] }, new Dictionary<string, int>());
        var readers = new List<(string Name, Action Ask)>();
        double later = t + 0.3;
        foreach (var (name, state) in (IReadOnlyDictionary<string, Func<InstanceSessionPoe2, double, int>>)Of("PlayerStateOf")) readers.Add((name, () => state(s, later)));
        foreach (string table in (string[])["TargetDamage", "TargetCritical", "TargetCriticalChance", "TargetAdds"])
            foreach (ITuple row in (Array)Of(table))
                if (row[row.Length - 1] is Func<InstanceSessionPoe2, int, double, bool> when) readers.Add(($"{table} {row[0]}", () => when(s, 0, later)));
        Assert.True(readers.Count > 150, $"{readers.Count}");
        var stepping = typeof(InstanceSessionPoe2).GetField("_stepping", Hidden)!;
        var clock = typeof(InstanceSessionPoe2).GetField("observationTime", Hidden)!;
        var ahead = new List<string>();
        lock (Of("_lock", s))
        {
            stepping.SetValue(s, true);
            clock.SetValue(s, t);
            // The guard is awake: asking the walk itself throws.
            Assert.Throws<InvalidOperationException>(() => s.Walk.Cell(later));
            foreach (var (name, ask) in readers)
                try { ask(); }
                catch (InvalidOperationException e) when (e.Message.Contains("ahead")) { ahead.Add($"{name}: {e.Message}"); }
            stepping.SetValue(s, false);
        }
        Assert.True(ahead.Count == 0, string.Join("\n", ahead));
    }
}
