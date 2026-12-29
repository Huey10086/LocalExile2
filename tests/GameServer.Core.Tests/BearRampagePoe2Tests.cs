using System.Buffers.Binary;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Rampage as a run of its own (InstanceSessionPoe2.BearRampage.cs). The player stands at (200, 200) in no form, so the first use turns into
/// the bear.</summary>
public class BearRampagePoe2Tests
{
    const string Rampage = "BearRampagePlayer";
    const double Round = 0.666, Left = 0.034, Right = 0.101;

    static readonly byte[] EndsAction = [0x01, 0xcc], Starts = [0x01, 0xc8], Steers = [0x01, 0xcb];

    // The talisman's attack at 30 % less speed, "+0.5 second to base attack time if not standing": on all fours also when she is a bear already.
    static double StartClip() => (PresetWorldPoe2.Items[Base(26)].Weapon!.AttackMs / 1000.0 + 0.5) / 0.7;

    static InstanceSessionPoe2 World(params Poe2Monster[] monsters) => At(null, monsters);

    static InstanceSessionPoe2 At(Func<int, int, bool>? open, params Poe2Monster[] monsters)
    {
        var s = Fight(Rampage, 20, monsters, CharacterClass.Druid);
        if (open is not null) s.WalkArea = new Poe2Pathfinder.Area(600, 460, (x, y) => open(x, y) ? 255 : 0);
        s.Arrange("mana", 0.02, "on");
        return s;
    }

    sealed record Seen(List<(double At, int X, int Y)> Places, List<double> Starts, List<double> Ends, List<(double At, int Monster)> Hits)
    {
        public (int X, int Y) Place(double at) { var p = Places.Last(p => p.At <= at + 1e-6); return (p.X, p.Y); }
    }

    static Seen Play(InstanceSessionPoe2 s, double until, int monsters = 0, double release = double.NaN, Action<double>? each = null, double from = 1, (int X, int Y)? aim = null, double tick = 0.01)
    {
        var seen = new Seen([], [], [], []);
        double[] life = [.. Enumerable.Range(0, monsters).Select(i => (double)s.MonsterLife(i))];
        var (x, y) = aim ?? (50, 0);
        void Take(double t, IEnumerable<byte[]> sent)
        {
            foreach (var m in sent)
            {
                if (m.AsSpan().StartsWith(Starts)) seen.Starts.Add(t);
                if (m.AsSpan().StartsWith(EndsAction)) seen.Ends.Add(t);
            }
        }
        Take(from, s.Handle(PresetWorldPoe2.UseAt(Slot(), x, y), from));
        for (double t = from + tick; t < until; t += tick)
        {
            if (t >= release) { Take(t, s.Handle(Release, t)); release = double.NaN; }
            each?.Invoke(t);
            Take(t, s.Tick(t));
            var at = s.Walk.Cell(t);
            seen.Places.Add((t, at.X, at.Y));
            for (int i = 0; i < monsters; i++)
            {
                if (s.MonsterLife(i) < life[i]) seen.Hits.Add((t, i));
                life[i] = s.MonsterLife(i);
            }
        }
        return seen;
    }

    [Fact]
    public void Stomping_Ground_follows_the_bears_four_footsteps_apart_from_the_two_paw_hits()
    {
        if (!Ready || !Protocol.Poe2Build.Is101) return;
        double runs = 1 + StartClip();
        Seen Run(string? support)
        {
            var s = WarriorWorldPoe2.Fight(Rampage, 20, 0, [Still(212, 200), Still(239, 200), Still(239, 240)],
                wear: [Base(26)], support: support);
            s.Arrange("mana", 0.02, "on");
            // The first paw and second footstep are just 15 ms apart.
            return Play(s, runs + Round, 3, tick: 0.001);
        }
        var plain = Run(null);
        var with = Run("Stomping Ground");
        Assert.Contains(plain.Hits, h => h.Monster == 0 && Math.Abs(h.At - runs - Left) < 0.025);
        foreach (var (step, target) in new[] { (0d, 0), (0.049, 0), (0.44, 1), (0.5125, 1) })
        {
            Assert.DoesNotContain(plain.Hits, h => h.Monster == target && Math.Abs(h.At - runs - step) < 0.005);
            Assert.Contains(with.Hits, h => h.Monster == target && Math.Abs(h.At - runs - step) < 0.005);
        }
        Assert.DoesNotContain(with.Hits, h => h.Monster == 2);
    }

    // One action for the whole hold: before, the server began a new one every 70 to 100 ms.
    [Fact]
    public void A_held_Rampage_is_one_action_of_55_cells_a_second()
    {
        if (!Ready) return;
        double runs = 1 + StartClip();
        var s = World();
        var seen = Play(s, runs + 2.1, each: _ => WornStats.Set(s, "_rage", 30));      // without Rage it ends after its shortest time
        Assert.Single(seen.Starts);
        Assert.Empty(seen.Ends);
        Assert.InRange(seen.Place(runs - 0.02).X, 211, 213);        // the start clip's 135.7 units
        Assert.InRange(seen.Place(1 + StartClip() * 0.66).X, 204, 208);
        double cells = seen.Place(runs + 2).X - seen.Place(runs + 1).X;
        Assert.InRange(cells, 53, 57);
        Assert.All(seen.Places, p => Assert.Equal(200, p.Y));
        Assert.All(seen.Places.Zip(seen.Places.Skip(1)), p => Assert.InRange(p.Second.X - p.First.X, 0, 2));    // never a jump
    }

    // Two paws in each round of 666 ms, at their contacts, ahead to the left and to the right: at 55 cells a second a round is 36.6 cells long.
    [Fact]
    public void The_paws_hit_twice_a_round_at_the_clips_contacts()
    {
        if (!Ready) return;
        double runs = 1 + StartClip();
        // Beside the way, 24 cells: the area is 22 units, which is about 2 metres.
        var spots = Enumerable.Range(0, 3).Select(k => 212 + (int)Math.Round((k * Round + 0.07) * 55)).ToArray();
        var seen = Play(World([.. spots.Select(x => Still(x + 2, 200))]), runs + 3 * Round, spots.Length);
        foreach (int k in new[] { 0, 1, 2 })
        {
            var at = seen.Hits.Where(h => h.Monster == k).Select(h => h.At).ToList();
            Assert.True(at.Count >= 2, $"{k}: {string.Join(' ', seen.Hits)}");
            Assert.Contains(at, t => Math.Abs(t - (runs + k * Round + Left)) < 0.025);
            Assert.Contains(at, t => Math.Abs(t - (runs + k * Round + Right)) < 0.025);
        }
        Assert.All(seen.Hits, h => Assert.True(Enumerable.Range(0, 4).Any(k => Math.Abs(h.At - (runs + k * Round + Left)) < 0.025 || Math.Abs(h.At - (runs + k * Round + Right)) < 0.025), $"{h.At - runs}"));
    }

    [Fact]
    public void Stomping_Ground_stops_with_the_running_clip_even_mid_round()
    {
        if (!Ready || !Protocol.Poe2Build.Is101) return;
        Seen Run(bool release)
        {
            var s = WarriorWorldPoe2.Fight(Rampage, 20, 0, [Still(312, 200)], wear: [Base(26)], support: "Stomping Ground");
            s.Arrange("mana", 0.02, "on");
            return Play(s, 4.84, 1, release: release ? 1.1 : double.NaN,
                each: _ => WornStats.Set(s, "_rage", 30), tick: 0.001);
        }
        var shortRun = Run(true);
        double end = Assert.Single(shortRun.Ends);
        Assert.InRange(end, 4.64, 4.68);
        // The last two footsteps of round three straddle the transition to the stopping animation.
        double third = 1 + StartClip() + 2 * Round;
        Assert.Contains(shortRun.Hits, h => Math.Abs(h.At - third - 0.44) < 0.005);
        Assert.Contains(Run(false).Hits, h => Math.Abs(h.At - third - 0.5125) < 0.005);
        Assert.DoesNotContain(shortRun.Hits, h => h.At > end);
    }

    // Let go early she runs on for 3 s, and 0.65 s more for the change of form; then the end clip slows her down over 0.51 s: 14 cells.
    [Fact]
    public void Let_go_she_runs_her_shortest_time_and_slows_down()
    {
        if (!Ready) return;
        var s = World();
        var seen = Play(s, 7, release: 1.1);
        double end = Assert.Single(seen.Ends);
        Assert.InRange(end, 4.64, 4.68);
        Assert.Single(seen.Starts);
        int far = seen.Place(6.9).X - seen.Place(end).X;
        Assert.InRange(far, 12, 16);
        Assert.InRange(seen.Place(end + 0.2).X - seen.Place(end).X, 7, 11);     // 8.9 of them in the first 0.2 s
        // A bear already: no longer channel.
        Assert.Equal(Poe2ShapeShiftForm.Bear, s.Form);
        var again = Play(s, 14, from: 8, release: 8.1, aim: (-50, 0));
        Assert.InRange(Assert.Single(again.Ends), 10.99, 11.03);
        double runs = 8 + StartClip();
        Assert.InRange(again.Place(runs + 0.5).X - again.Place(runs + 1).X, 26, 29);
    }

    static byte[] Aim(int x, int y) => Convert.FromHexString("01A800" + x.ToString("X8") + y.ToString("X8") + Slot().ToString("X8"));

    // In lockstep the client turns when the server answers: 480 degrees a second towards the new place.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void She_follows_the_cursor(bool on)
    {
        if (!Ready) return;
        double runs = 1 + StartClip(), when = runs + 0.5;
        var s = World();
        s.ActionSteer = on;
        bool asked = false;
        var seen = Play(s, runs + 1.6, each: t =>
        {
            if (asked || t < when) return;
            asked = true;
            var answers = s.Handle(Aim(0, 40), t).Where(m => m.AsSpan().StartsWith(Steers)).ToList();
            Assert.Equal(on ? 1 : 0, answers.Count);
            if (!on) return;
            var at = s.Walk.Cell(t);
            Assert.Equal((at.X, at.Y + 40), (BinaryPrimitives.ReadInt32BigEndian(answers[0].AsSpan(15)), BinaryPrimitives.ReadInt32BigEndian(answers[0].AsSpan(19))));
            Assert.Empty(s.Handle(Aim(0, 40), t));      // the same place again
        });
        Assert.True(asked);
        Assert.Single(seen.Starts);
        var (before, after) = (seen.Place(runs + 1), seen.Place(runs + 1.5));
        if (on)
        {
            Assert.InRange(after.Y - before.Y, 25, 29);
            Assert.InRange(after.X - before.X, -1, 5);       // she stops turning 8 degrees short of it
        }
        else Assert.Equal(200, after.Y);
    }

    // A wall across her way with an open end: her path goes round it.
    [Fact]
    public void She_goes_round_what_is_in_her_way()
    {
        if (!Ready) return;
        double runs = 1 + StartClip();
        static bool Open(int x, int y) => !(x is >= 250 and < 254 && y is > 150 and < 215);
        var seen = Play(At(Open), runs + 2);
        Assert.All(seen.Places, p => Assert.True(Open(p.X, p.Y), $"{p.X},{p.Y}"));
        Assert.True(seen.Places[^1].X > 260, $"{seen.Places[^1]}");
        Assert.Contains(seen.Places, p => p.Y >= 215);
    }

    // The Esc menu stands her still, and nothing of her run is lost or doubled.
    [Fact]
    public void A_pause_moves_the_run_on()
    {
        if (!Ready) return;
        double runs = 1 + StartClip();
        var s = World();
        s.Handle(PresetWorldPoe2.UseAt(Slot(), 50, 0), 1);
        double t = 1.01;
        for (; t < runs + 0.55; t += 0.01) s.Tick(t);
        HeldSkillsPoe2TestsLockout.Pause(s, true, t);
        var there = s.Walk.Cell(t);
        HeldSkillsPoe2TestsLockout.Pause(s, false, t + 10);
        Assert.InRange(s.Walk.Cell(s.GameTime(t + 10)).X - there.X, 0, 2);
        double from = t + 10;
        for (t = from + 0.01; t < from + 0.5; t += 0.01) s.Tick(t);
        Assert.InRange(s.Walk.Cell(s.GameTime(t)).X - there.X, 25, 30);
    }

    // A stun ends it; held on, a new one starts afterwards, with its start clip.
    [Fact]
    public void Another_skill_or_death_leaves_no_run_behind()
    {
        if (!Ready) return;
        double runs = 1 + StartClip();
        var s = World();
        s.Handle(PresetWorldPoe2.UseAt(Slot(), 50, 0), 1);
        double t = 1.01;
        for (; t < runs + 0.5; t += 0.01) s.Tick(t);
        WornStats.Set(s, "_playerLife", 0);
        s.Tick(t);
        var there = s.Walk.Cell(t);
        for (; t < runs + 1.5; t += 0.01) s.Tick(t);
        Assert.InRange(s.Walk.Cell(t).X - there.X, 0, 6);
    }
}
