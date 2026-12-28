using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit.Abstractions;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>The way of a leap: the clip's run-up, through the air until the clip's landing, and what the clip moves after it.</summary>
public class LeapWaysPoe2Tests(ITestOutputHelper output)
{
    const double UnitsPerCell = 250 / 23.0;

    // Recorded in the real client on 2026-12-27, aimed 61 cells away on open ground: how far he was at the landing and at the end.
    [Theory]
    [InlineData("LeapSlamPlayer", 59.4, 63.6)]
    [InlineData("MoltenCrashPlayer", 60.8, 63.6)]
    [InlineData("ThunderousLeapPlayer", 60.8, 69.3)]
    [InlineData("WolfPouncePlayer", 59.4, 78.5)]
    [InlineData("VaultingImpactPlayer", 36.8, 50.9)]
    public void He_flies_evenly_and_ends_as_the_real_client(string id, double landing, double end)
    {
        if (!Ready || !Has(PresetWorldPoe2.Clips.HasMoveEnds, "player-clips.json does not say how the client takes the movements")) return;
        var s = InFight(id, 1, 1);
        s.ClipMoves = true;
        s.Handle(PresetWorldPoe2.UseAt(Skill, 61, 0), 1);
        s.Handle(Release, 1.02);
        var (_, start, seconds) = s.LastPlayerAction!.Value;
        int? Stance(string hand) => (byte?)Call(s, hand)?.GetType().GetProperty("Stance")!.GetValue(Call(s, hand));
        string of = ((GameServer.Core.Accounts.Poe2Classes.Row)Call(s, "get_ClassRow")!).ObjectType;
        var moves = PresetWorldPoe2.Clips.Movement(of, id, Stance("get_MainHand"), Stance("get_OffHand"), seconds)!.Value.Moves;
        double up = start + moves[0].To, lands = start + moves[^1].From;
        var ways = new List<(double At, int X)>();
        for (double t = 1.01; t < start + seconds + 0.5; t += 0.01) { s.Tick(t); ways.Add((t, s.PlayerCellAt(t).X - 200)); }
        int At(double t) => ways.MinBy(w => Math.Abs(w.At - t)).X;
        output.WriteLine($"{id}: {seconds:0.000} s, run-up {At(up + 0.02)}, half way {At((up + lands) / 2)}, landing {At(lands + 0.02)}, end {ways[^1].X}");
        Assert.InRange(At(lands + 0.02), landing - 2, landing + 2);
        Assert.InRange(ways[^1].X, end - 2.5, end + 2.5);
        Assert.InRange(At(up + 0.02), -moves[0].Y / UnitsPerCell - 1.5, -moves[0].Y / UnitsPerCell + 3.5);
        Assert.InRange(At((up + lands) / 2), (landing - moves[0].Y / UnitsPerCell) / 2 - 3, (landing - moves[0].Y / UnitsPerCell) / 2 + 3);
        Assert.All(ways.Zip(ways.Skip(1)), w => Assert.InRange(w.Second.X - w.First.X, 0, 4));
    }

    // The blow comes with the landing, not before.
    [Theory]
    [InlineData("LeapSlamPlayer")]
    [InlineData("ThunderousLeapPlayer")]
    public void He_strikes_when_he_lands(string id)
    {
        if (!Ready || !Has(PresetWorldPoe2.Clips.HasMoveEnds, "player-clips.json does not say how the client takes the movements")) return;
        var s = InFight(id, 1, MiddleDice, Still(240, 200));
        s.ClipMoves = true;
        s.Handle(PresetWorldPoe2.UseAt(Skill, 40, 0), 1);
        s.Handle(Release, 1.02);
        var life = (System.Collections.IList)Field(s, "_monsterLife")!;
        int full = (int)life[0]!;
        for (double t = 1.01; t < 5; t += 0.01)
        {
            s.Tick(t);
            if ((int)life[0]! == full) continue;
            Assert.InRange(s.PlayerCellAt(t).X, 237, 243);
            return;
        }
        Assert.Fail("no blow");
    }
}
