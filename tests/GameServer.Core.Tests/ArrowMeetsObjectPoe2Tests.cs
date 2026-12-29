using System.Collections;
using System.Globalization;
using GameServer.Core.Protocol.Instance;
using Xunit.Abstractions;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>An arrow meets a rod, a crystal of ice or a tornado in its way when it touches it, not at the next beat (InstanceSessionPoe2.FrameSync.cs).</summary>
[Collection(SharedState.Name)]
public sealed class ArrowMeetsObjectPoe2Tests(ITestOutputHelper output) : IDisposable
{
    readonly bool _onBeats = InstanceSessionPoe2.ArrowsOnBeats;
    public void Dispose() => InstanceSessionPoe2.ArrowsOnBeats = _onBeats;

    const double Beat = InstanceSessionPoe2.FrameMs / 1000.0, Shot = 4;
    const string Arrow = "LightningArrowPlayer";

    // When the arrow's flight ends at what stands some 40 cells ahead: by a tick every tenth of a millisecond, or woken as the Gateway's frame loop is.
    static double? Ends(string placed, double phase, bool gateway)
    {
        var s = InFight([Arrow, placed], 1, 1, Still(320, 200));
        Use(s, 1, Shot, x: 40, skill: InstanceGemsPoe2.GemSkillId(1));
        List<(int X, int Y)> stands = placed switch
        {
            "LightningRodPlayer" => [.. s.LightningRods.Select(r => r.Cell)],
            "FrostWallPlayer" => [.. s.FrostWallCrystals.Select(o => o.Cell)],
            _ => [.. ((IEnumerable)Field(s, "_tornados")!).Cast<object>().Select(o => ((int, int))o.GetType().GetProperty("Cell")!.GetValue(o)!)],
        };
        Assert.True(stands.Count > 0, $"{placed} left nothing");
        // Straight at what stands nearest to the middle: a rod is one cell wide.
        var (x, y) = stands.MinBy(c => Math.Abs(c.X - 240) + Math.Abs(c.Y - 200));
        var flying = (IList)Field(s, "_skillProjectiles")!;
        flying.Clear();
        double t = Shot, beat = Shot + phase, ran = double.NegativeInfinity;
        s.Handle(PresetWorldPoe2.UseAt(Skill, x - 200, y - 200), t);
        s.Handle(Release, t + 0.0001);
        object? arrow = null;
        while (t < Shot + 3)
        {
            if (!gateway) s.Tick(t += 0.0001);
            else if (s.PlayerDueAt(t) is { } due && due > ran && due < beat) { t = ran = Math.Max(t, due); s.DueTick(t); }
            else { t = ran = beat; beat += Beat; s.Tick(t); }
            if (arrow is null && flying.Count > 0) arrow = flying[0];
            else if (arrow is not null && !flying.Contains(arrow)) return t;
        }
        return null;
    }

    [Theory]
    [InlineData("LightningRodPlayer")]
    [InlineData("FrostWallPlayer")]
    [InlineData("TornadoShotPlayer")]
    public void An_arrow_meets_what_stands_in_its_way_when_it_touches_it(string placed)
    {
        if (!Ready) return;
        InstanceSessionPoe2.ArrowsOnBeats = false;
        double touch = Assert.NotNull(Ends(placed, 0, gateway: false));
        var late = new List<double>();
        foreach (double phase in new[] { 0.001, 0.008, 0.015, 0.022, 0.029 })
            late.Add((Assert.NotNull(Ends(placed, phase, gateway: true)) - touch) * 1000);
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{placed}: met {(touch - Shot) * 1000:0.0} ms after the use; by the Gateway's wakes {string.Join(", ", late.Select(l => l.ToString("+0.0;-0.0", CultureInfo.InvariantCulture)))} ms"));
        // Half a cell of the flight (1.67 ms at the slowest arrow's speed) is the server's own step, a tenth of a millisecond this test's.
        Assert.All(late, l => Assert.InRange(l, -0.2, 0.5 / (3260 * 0.092) * 1000 + 0.1));
    }
}
