using System.Buffers.Binary;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using GameServer.Core.Protocol;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Soulrend: "Fire a Piercing Projectile that seeks out enemies", twice more by itself.</summary>
public class SoulrendPoe2Tests
{
    const int Big = 10_000_000;

    static InstanceSessionPoe2 World(int level, bool seeks, params (int X, int Y)[] monsters)
    {
        var s = Fight("SoulrendPlayer", level, [.. monsters.Select(m => Still(m.X, m.Y, Big, level: 1))], CharacterClass.Witch);
        (s.CombatRules, s.CombatRandom, s.SoulrendSeeks) = (true, new ItemWorldPoe2.Always(0.9999), seeks);
        s.BonusPlayerStats["critical_strike_chance_+%"] = -100;
        return s;
    }

    // Its hits on a monster: what it loses at once, apart from the damage over time.
    static List<double> Hits(InstanceSessionPoe2 s, int i, double until, double least, List<byte[]>? sent = null)
    {
        var hits = new List<double>();
        uint id = Slot(0);
        sent?.AddRange(s.Handle(PresetWorldPoe2.UseAt(id, 25, 0), 1));
        if (sent is null) s.Handle(PresetWorldPoe2.UseAt(id, 25, 0), 1);
        s.Handle(Release, 1.02);
        double before = Lost(s, i, Big);
        for (double t = 1.03; t < until; t += 0.005)
        {
            foreach (var m in s.Tick(t)) sent?.Add(m);
            double lost = Lost(s, i, Big);
            if (lost - before >= least) hits.Add(lost - before);
            before = lost;
        }
        return hits;
    }

    static (int Min, int Max) Chaos(int level) => Gem("SoulrendPlayer").At(level)!.Combat!.Sets!.First(x => x.Set == 0).Damage["chaos"];

    [Theory]
    [InlineData(10)]
    [InlineData(20)]
    public void It_fires_three_times_and_each_goes_through(int level)
    {
        if (!Ready) return;
        double least = Chaos(level).Min * 0.8;
        Assert.Equal(3, Hits(World(level, false, (220, 200), (228, 200)), 0, 3, least).Count);
        Assert.Equal(3, Hits(World(level, false, (220, 200), (228, 200)), 1, 3, least).Count);
    }

    // "Debuffs of the same type do not stack - only the copy with the strongest effect applies" (KeywordPopups Debuff): the three hits
    // leave one debuff, as strong as the first one's and longer by the time between them.
    [Fact]
    public void Its_three_hits_leave_one_debuff()
    {
        if (!Ready) return;
        var s = World(20, false, (220, 200));
        s.Handle(PresetWorldPoe2.UseAt(Slot(0), 25, 0), 1);
        s.Handle(Release, 1.02);
        var rates = new List<double>();
        for (double t = 1.03; t < 4; t += 0.005) { s.Tick(t); rates.Add(s.MonsterSpellDot(0)); }
        double one = rates.First(r => r > 0);
        Assert.Equal(one, rates.Max(), 6);
        Assert.InRange(rates.Count(r => r > 0) * 0.005, Gem("SoulrendPlayer").Effect.Sets![1].Stats["base_skill_effect_duration"] / 1000.0 + 0.01, 2.5);
    }

    // The client counts its repeats by the skill's record (0x141d8305b).
    [Fact]
    public void Its_record_has_its_repeats()
    {
        if (!Ready) return;
        var record = InstanceGemsPoe2.Skill(Gem("SoulrendPlayer"), 20, 0)!;
        Assert.Contains((0x463eu, 2), record.RecordStats!);
    }

    [Theory]
    [InlineData(false, 222, 210, false)]
    [InlineData(true, 222, 210, true)]
    [InlineData(true, 222, 190, true)]
    [InlineData(true, 200, 235, false)]        // further than it looks
    public void It_turns_to_an_enemy_beside_its_way_only_when_it_seeks(bool seeks, int x, int y, bool struck)
    {
        if (!Ready) return;
        var s = World(20, seeks, (x, y));
        var sent = new List<byte[]>();
        Assert.Equal(struck ? 3 : 0, Hits(s, 0, 4, Chaos(20).Min * 0.8, sent).Count);
        var told = sent.Where(m => BinaryPrimitives.ReadUInt16BigEndian(m) == InstanceSkillsPoe2.DetachedActionEventId).Select(m => m[24..]).ToList();
        if (!seeks) Assert.Empty(told);
        if (!struck) return;
        // One direction for each of the three, to the monster's side.
        Assert.Equal([2, 3, 4], told.Select(d => (int)d[5]).Distinct().Order());
        Assert.All(told, d => Assert.Equal((7, 1, 1), (d.Length, (int)BinaryPrimitives.ReadUInt16LittleEndian(d), (int)d[4])));
        Assert.Equal(y > 200, told[0][6] is > 64 and < 128);
        Assert.Equal(y < 200, told[0][6] < 64);
    }

    // The client drops the direction of a projectile it has not made yet: the first goes into the first of its frames that begins after the release.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]         // no work between the beats
    public void The_first_direction_waits_for_the_clients_projectile(bool dueWork)
    {
        if (!Ready) return;
        var s = World(20, true, (226, 214));
        var clock = new Poe2FrameClock(1);
        s.FramesReach = () => clock.WorldEnd;
        var told = new List<(byte Clone, double Begins)>();
        var releases = new List<double>();
        void Take(IReadOnlyList<byte[]> sent, double begins) =>
            told.AddRange(sent.Where(m => BinaryPrimitives.ReadUInt16BigEndian(m) == InstanceSkillsPoe2.DetachedActionEventId).Select(m => (m[29], begins)));
        clock.Flush(1, s.Handle(PresetWorldPoe2.UseAt(Slot(0), 25, 0), 1));
        clock.Flush(1.02, s.Handle(Release, 1.02));
        double beat = 1.033;
        for (double t = 1.021; t < 4;)
        {
            double next = dueWork && s.PlayerDueAt(t) is { } due && due < beat ? Math.Max(due, t + 1e-6) : beat;
            bool tick = next == beat;
            if (s.ReleasesBy(next)) releases.Add(next);
            var sent = tick ? s.Tick(next) : s.DueTick(next);
            if (!tick && clock.WorldEnd < next - 0.002) Take(sent, next - 0.002); else Take(sent, clock.WorldEnd);
            if (tick) { clock.End(next); beat += 0.033; } else clock.Flush(next, sent);
            t = next;
        }
        var each = told.GroupBy(x => x.Clone).Select(g => g.First().Begins).Order().ToList();
        Assert.Equal((3, 3), (each.Count, releases.Count));
        // The release's own time is at most a tick before the call that runs it.
        for (int k = 0; k < 3; k++) Assert.InRange(each[k] - releases[k], dueWork ? -1e-6 : -0.033, dueWork ? 0.034 : 0.033 + 1e-6);
    }

    // It has pierced the first and goes on to the next, far enough on that each of the three, at its own speed, has turned by then.
    [Fact]
    public void It_seeks_the_next_after_the_one_it_pierced()
    {
        if (!Ready) return;
        (int, int)[] two = [(218, 200), (240, 210)];
        double least = Chaos(20).Min * 0.8;
        Assert.Empty(Hits(World(20, false, two), 1, 4, least));
        Assert.Equal(3, Hits(World(20, true, two), 1, 4, least).Count);
    }

    [Fact]
    public void A_direction_is_a_share_of_the_full_turn_from_up()
    {
        Assert.Equal([0, 64, 128, 191], new[] { (0, -5), (5, 0), (0, 5), (-5, 0) }.Select(d => (int)InstanceSessionPoe2.SeekDirection(d.Item1, d.Item2)));
        Assert.Equal([1, 0, 0x34, 0x12, 1, 3, 64], InstanceSkillsPoe2.SoulrendDirection(0x1234, 3, 64).Select(b => (int)b));
    }
}
