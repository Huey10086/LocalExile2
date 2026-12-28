using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit.Abstractions;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Where the player's attacks leave him at a monster that lives and at one that dies on the way, against the real client's numbers of
/// 2026-12-27: a monster 8 and 32 cells off along both axes (11.3 and 45.3 cells), killed a quarter second into the attack or not at all.</summary>
public class MovesAtTargetsPoe2Tests(ITestOutputHelper output)
{
    // As the lab's: a body of size 5, which stands still.
    static Poe2Monster Still(int x, int y, int life = Many)
    {
        var plain = SkillsEastWorldPoe2.Still(x, y, life);
        return plain with { Variety = new Poe2Monsters.Variety(plain.VarietyId, 1736, [.. MonsterObjectPoe2.BaseComponents], MovementSpeed: 0, ObjectSize: 3, SecondarySize: 5, TargetingSize: 5) };
    }

    static bool HasClips => Has(PresetWorldPoe2.Clips.HasGlides, "player-clips.json does not say where a clip carries the player: run scripts/re/poe2/player_clips.py");

    static double Off((int X, int Y) a, (int X, int Y) b) => Math.Sqrt((double)(a.X - b.X) * (a.X - b.X) + (double)(a.Y - b.Y) * (a.Y - b.Y));

    // When his walk into range ends; second 1 without one.
    static double Arrives(InstanceSessionPoe2 s) => Field(s, "_approach") is { } way ? (double)way.GetType().GetProperty("Arrive")!.GetValue(way)! : 1;

    // One use at the first monster at second 1, which dies at a time of its own or so long after his walk into range; where he is at the end,
    // and his cells on the way.
    static ((int X, int Y) End, List<(int X, int Y)> Way) Use(InstanceSessionPoe2 s, bool dies, double until = 5, double diesAt = 1.25, double? afterArrival = null)
    {
        s.ClipMoves = s.AllGlides = true;
        var at = s.MonsterCell(0, 1);
        s.Handle(PresetWorldPoe2.UseOn(Skill, s.MonsterId(0), at.X, at.Y), 1);
        if (afterArrival is { } after) diesAt = Arrives(s) + after;
        s.Handle(Release, 1.005);
        bool killed = !dies;
        var way = new List<(int X, int Y)> { s.PlayerCellAt(1) };
        for (double t = 1.01; t < until; t += 0.01)
        {
            if (!killed && t >= diesAt)
            {
                ((System.Collections.IList)Field(s, "_monsterLife")!)[0] = 0;
                killed = true;
            }
            s.Tick(t);
            if (s.PlayerCellAt(t) is var cell && cell != way[^1]) way.Add(cell);
        }
        return (s.PlayerCellAt(until), way);
    }

    // Pounce's flight ends before the first living body: 0 cells and 33.9 in the client; to a dead one's place and past it, 64.
    [Theory]
    [InlineData(8, false, 0, 1.5)]
    [InlineData(32, false, 33.9, 1.5)]
    [InlineData(32, true, 64, 3)]
    public void Pounce_stops_at_a_living_body(int off, bool dies, double wanted, double slack)
    {
        if (!Ready || !HasClips) return;
        var (end, way) = Use(InFight("WolfPouncePlayer", 1, 1, Still(200 + off, 200 + off)), dies);
        output.WriteLine($"{Off(way[0], end):0.0} cells");
        Assert.InRange(Off(way[0], end), wanted - slack, wanted + slack);
        Assert.All(way.Zip(way.Skip(1)), w => Assert.InRange(Off(w.First, w.Second), 0, 5));
    }

    // A body on the way that is not the target stops it too; Leap Slam, which has no such test, flies over it.
    [Fact]
    public void Only_Pounce_is_stopped_by_who_stands_between()
    {
        if (!Ready || !HasClips) return;
        var pounce = Use(InFight("WolfPouncePlayer", 1, 1, Still(232, 232), Still(216, 216)), false);
        var leap = Use(InFight("LeapSlamPlayer", 1, 1, Still(232, 232), Still(216, 216)), false);
        Assert.InRange(Off((200, 200), pounce.End), 9, 13);
        Assert.InRange(Off((200, 200), leap.End), 40, 52);
    }

    // A leap that lands on its target ends there, 11.3 cells away in the client; on the place of a dead one the clip runs on.
    [Theory]
    [InlineData("LeapSlamPlayer")]
    [InlineData("MoltenCrashPlayer")]
    public void A_leap_does_not_run_on_from_a_living_target(string id)
    {
        if (!Ready || !HasClips) return;
        var (living, dead) = (Use(InFight(id, 1, 1, Still(208, 208)), false).End, Use(InFight(id, 1, 1, Still(208, 208)), true).End);
        output.WriteLine($"{id}: living {Off((200, 200), living):0.0}, dead {Off((200, 200), dead):0.0}");
        Assert.InRange(Off((200, 200), living), 10, 12.8);
        Assert.True(Off((200, 200), dead) > Off((200, 200), living), $"{dead}");
    }

    // It is still a blow at its target.
    [Fact]
    public void Pounce_strikes_from_where_it_was_stopped()
    {
        if (!Ready || !HasClips) return;
        var s = InFight("WolfPouncePlayer", 1, MiddleDice, Still(232, 232));
        var life = (System.Collections.IList)Field(s, "_monsterLife")!;
        int full = (int)life[0]!;
        Use(s, false);
        Assert.True((int)life[0]! < full, "no blow");
    }

    // Beside its target Whirling Slash turns on the spot; from afar it glides, how far goes by the attack's speed (18.4 cells in the lab).
    [Theory]
    [InlineData(8, 0, 0.5)]
    [InlineData(32, 22, 10)]
    public void Whirling_Slash_does_not_leave_who_stands_beside_him(int off, double wanted, double slack)
    {
        if (!Ready || !HasClips) return;
        var (end, _) = Use(InFight("WhirlingSlashPlayer", 1, 1, Still(200 + off, 200 + off)), false);
        output.WriteLine($"{Off((200, 200), end):0.0} cells");
        Assert.InRange(Off((200, 200), end), wanted - slack, wanted + slack);
    }

    // Walked up to a monster that is dead when he arrives, he only stops there and is free at once (the real client's, all seven); had it lived, he
    // would have swung.
    [Theory]
    [InlineData("BoneshatterPlayer")]
    [InlineData("TempestFlurryPlayer")]
    [InlineData("ArmourBreakerPlayer")]
    [InlineData("ChannelledBloodiedBladePlayer")]
    [InlineData("ShadowExtractionPlayer")]
    [InlineData("EarthquakePlayer")]
    [InlineData("MeleeQuarterstaffPlayer")]
    public void An_attack_whose_target_is_dead_on_arrival_is_not_made(string id)
    {
        if (!Ready || !HasClips) return;
        var s = InFight(id, 1, 1, Still(232, 232));
        var (end, way) = Use(s, true, until: 1.02);      // to look at the way he takes
        var approach = Field(s, "_approach");
        Assert.NotNull(approach);
        var stop = ((int X, int Y))approach.GetType().GetProperty("Stop")!.GetValue(approach)!;
        double arrives = Arrives(s);
        s = InFight(id, 1, 1, Still(232, 232));
        (end, way) = Use(s, true, afterArrival: -0.05);
        double free = (double)Field(s, "_attackFreeAt")!;
        output.WriteLine($"{id}: ends at {end}, {Off(end, (232, 232)):0.0} from it, arrives {arrives:0.00}, free {free:0.00}");
        Assert.Equal(stop, end);
        Assert.InRange(free, 1, arrives + 0.02);
    }

    // One he had come into range of when it died goes on: its action plays already.
    [Theory]
    [InlineData("FallingThunderPlayer")]
    [InlineData("PrimalStrikesPlayer")]
    [InlineData("FangsOfFrostPlayer")]
    [InlineData("BoneshatterPlayer")]
    [InlineData("IceStrikePlayer")]
    public void An_attack_under_way_goes_on_when_its_target_dies(string id)
    {
        if (!Ready || !HasClips) return;
        var dead = Use(InFight(id, 1, 1, Still(232, 232)), true, afterArrival: 0.05).End;
        var living = Use(InFight(id, 1, 1, Still(232, 232)), false).End;
        output.WriteLine($"{id}: {Off((200, 200), dead):0.0} cells, at a living one {Off((200, 200), living):0.0}");
        Assert.InRange(Off((200, 200), dead), Off((200, 200), living) - 3, Off((200, 200), living) + 8);
    }

    // Gathering Storm: the client dashed its whole way, the server stayed.
    [Fact]
    public void A_channel_let_go_after_its_target_died_goes_to_where_it_fell()
    {
        if (!Ready || !HasClips) return;
        var dead = Use(InFight("GatheringStormPlayer", 1, 1, Still(232, 232)), true).End;
        output.WriteLine($"{Off((200, 200), dead):0.0} cells");
        Assert.True(Off((200, 200), dead) > 30, $"{dead}");
    }

    // The palms dash at their clip's dash_start, 0.35 s in: not to a dead target.
    [Theory]
    [InlineData("KillingPalmPlayer", 29.7)]
    [InlineData("ShatteringPalmPlayer", 26.9)]
    [InlineData("StaggeringPalmPlayer", 29.7)]
    [InlineData("HandOfChayulaPlayer", 26.9)]
    public void A_strike_does_not_dash_to_a_dead_target(string id, double far)
    {
        if (!Ready || !HasClips) return;
        var (dead, living) = (Use(InFight(id, 1, 1, Still(232, 232)), true).End, Use(InFight(id, 1, 1, Still(232, 232)), false).End);
        output.WriteLine($"{id}: dead {Off((200, 200), dead):0.0}, living {Off((200, 200), living):0.0}");
        Assert.Equal((200, 200), dead);
        Assert.InRange(Off((200, 200), living), far, far + 6);     // this one does not come towards him, as the lab's did
    }

    // Another enemy within 20 cells of the aimed cell takes the dead one's place (read in the client); one farther off does not.
    [Theory]
    [InlineData(8, true)]
    [InlineData(-8, true)]
    [InlineData(18, false)]
    public void The_dash_goes_to_another_enemy_near_the_dead_one(int beside, bool goes)
    {
        if (!Ready || !HasClips) return;
        var s = InFight("StaggeringPalmPlayer", 1, MiddleDice, Still(232, 232), Still(232 + beside, 232 - beside));
        var life = (System.Collections.IList)Field(s, "_monsterLife")!;
        int full = (int)life[1]!;
        var (end, _) = Use(s, true);
        output.WriteLine($"ends at {end}, life {life[1]} of {full}");
        Assert.Equal(goes, (int)life[1]! < full);
        if (goes) Assert.InRange(Off(end, (232 + beside, 232 - beside)), 5, 20);
        else Assert.Equal((200, 200), end);
    }
}
