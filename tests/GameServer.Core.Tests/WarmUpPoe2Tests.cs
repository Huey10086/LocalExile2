using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The pack the server kills for itself at its start (PORTING-POE2.md, "The pause when a pack dies").</summary>
public class WarmUpPoe2Tests
{
    // Measures, checks nothing: what each use takes in a process that has run nothing before (PROBE_WARM_OUT, alone in its run).
    [Fact]
    public void Probe_what_a_use_takes_from_cold()
    {
        if (!PresetWorldPoe2.Ready || Environment.GetEnvironmentVariable("PROBE_WARM_OUT") is not { Length: > 0 } path) return;
        var lines = new List<string>();
        for (int round = 0; round < 14; round++)
        {
            var took = new List<(double Ms, int Sheets)>();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            Poe2WarmUp.Run(PresetWorldPoe2.WarmUp, rounds: 1, used: (ms, sheets) => took.Add((ms, sheets)));
            lines.Add(FormattableString.Invariant($"round {round} {clock.Elapsed.TotalSeconds:0.00} s, {took.Count} uses: ") + string.Join(" ", took.Select(t => FormattableString.Invariant($"{t.Ms:0.0} ({t.Sheets} sheets)"))));
            Thread.Sleep(int.TryParse(Environment.GetEnvironmentVariable("PROBE_WARM_PAUSE"), out int ms) ? ms : 0);
        }
        File.WriteAllLines(path, lines);
    }

    /// <summary>A use held the session, and with it every message behind it, for 40 ms: it made the character's sheet anew each time it asked,
    /// 35 times. Three are left: before, between and after the changes the use itself makes to what the sheet reads.</summary>
    [Fact]
    public void A_skill_use_does_not_make_the_sheet_anew_each_time_it_asks()
    {
        if (!PresetWorldPoe2.Ready) return;
        var made = new List<int>();
        Poe2WarmUp.Run(PresetWorldPoe2.WarmUp, rounds: 1, used: (_, sheets) => made.Add(sheets));
        Assert.NotEmpty(made);
        Assert.All(made, n => Assert.InRange(n, 0, 3));
    }

    [Fact]
    public void The_warm_up_kills_its_packs_with_what_a_death_sends_and_the_same_every_time()
    {
        if (!PresetWorldPoe2.Ready) return;
        (int Died, List<string> Sent) Run()
        {
            var sent = new List<string>();
            int died = Poe2WarmUp.Run(PresetWorldPoe2.WarmUp, sent: messages => sent.AddRange(messages.Select(Convert.ToHexString)));
            return (died, sent);
        }
        var (first, second) = (Run(), Run());
        Assert.Equal(24, first.Died);
        // Its own seeded generators: nothing is drawn from the ones the players' sessions share.
        Assert.Equal(first.Sent, second.Sent);
        // The living ones came round the wall and struck the player.
        Assert.Contains(first.Sent, m => m.StartsWith("01CF" + InstanceSessionPoe2.DefaultPlayerId.ToString("X8"), StringComparison.Ordinal));
        Assert.Contains(first.Sent, m => m.StartsWith(InstanceCombatPoe2.StatsUpdateId.ToString("X4"), StringComparison.Ordinal));
    }
}
