using System.Buffers.Binary;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Haemorrhage's ruptured bleeding and explosion and Perforate's drill (InstanceSessionPoe2.BloodyStrikes.cs) with the real game data.</summary>
public class BloodyStrikesPoe2Tests
{
    static InstanceSessionPoe2 Duelist(string effect, int level, params Poe2Monster[] monsters) => Fight(effect, level, monsters, CharacterClass.Duelist);

    // One use towards +x; every loss of a monster's life with its time.
    static List<(double At, double Lost)>[] Strike(InstanceSessionPoe2 s, double until, int monsters, double from = 1)
    {
        var lost = Enumerable.Range(0, monsters).Select(_ => new List<(double, double)>()).ToArray();
        var life = Enumerable.Range(0, monsters).Select(i => (double)s.MonsterLife(i)).ToArray();
        s.Handle(PresetWorldPoe2.UseAt(Slot(), 10, 0), from);
        s.Handle(Release, from + 0.02);
        for (double t = from + 1 / 60.0; t < until; t += 1 / 60.0)
        {
            s.Tick(t).ToList();
            for (int i = 0; i < monsters; i++)
                if (s.MonsterLife(i) < life[i]) { lost[i].Add((t, life[i] - s.MonsterLife(i))); life[i] = s.MonsterLife(i); }
        }
        return lost;
    }

    // "Hitting a Bleeding target Ruptures Bleeding equal to 200% of Physical Hit damage dealt": as much of its time is gone, and its
    // whole damage stays the same. The strike and its explosion are the hit; only the strike ruptures.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Haemorrhage_ruptures_twice_its_physical_damage_of_the_bleeding(int level)
    {
        if (!Ready) return;
        const double Rate = 20_000, Seconds = 8;
        var plain = Strike(Duelist("HaemorrhagePlayer", level, Still(204, 200)), 12, 1)[0];
        Assert.Single(plain);                                   // no bleeding: one hit, no explosion
        var s = Duelist("HaemorrhagePlayer", level, Still(204, 200));
        s.BleedMonster(0, Rate, Seconds, 1);
        double end = 0;
        var before = (double)s.MonsterLife(0);
        s.Handle(PresetWorldPoe2.UseAt(Slot(), 10, 0), 1);
        s.Handle(Release, 1.02);
        for (double t = 1 + 1 / 60.0; t < 12; t += 1 / 60.0)
        {
            s.Tick(t).ToList();
            if (end == 0 && !s.HasBuff(s.MonsterId(0), "bleeding", t) && s.MonsterSpellDot(0) == 0) end = t;
        }
        double hits = before - s.MonsterLife(0) - Rate * Seconds;       // the strike and the explosion
        double ruptured = (1 + Seconds - end) * Rate;
        Assert.True(hits > 0, $"{hits}");
        Assert.InRange(ruptured, plain[0].Lost * 0.4 * 2 - Rate * 0.12, hits * 2 + Rate * 0.12);
        Assert.True(hits > plain[0].Lost, $"{hits} {plain[0].Lost}");
    }

    // No more than what is left of it, all of it within 0.1 seconds.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_small_bleeding_is_gone_at_once(int level)
    {
        if (!Ready) return;
        var s = Duelist("HaemorrhagePlayer", level, Still(204, 200));
        s.BleedMonster(0, 0.25, 8, 1);
        var lost = Strike(s, 6, 1)[0];
        double strike = lost.First(l => l.Lost > 1).At;
        Assert.All(lost, l => Assert.True(l.At <= strike + 0.13, $"{l}"));
        Assert.InRange(lost.Where(l => l.At > strike).Sum(l => l.Lost), 1, 2);
        Assert.False(s.HasBuff(s.MonsterId(0), "bleeding", strike + 0.2));
    }

    // "Hitting a Bleeding target causes its blood to erupt in an explosion": radius 1.4 metres round the target, for the others too; an
    // explosion's own hit on a bleeding one sets off no further one.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_blood_of_a_bleeding_target_explodes_once(int level)
    {
        if (!Ready) return;
        int radius = (int)InstanceSessionPoe2.AreaCells(14);
        Poe2Monster[] row = [Still(236, 200), Still(236 + radius, 200), Still(236 + 2 * radius, 200)];
        var plain = Strike(Duelist("HaemorrhagePlayer", level, row), 4, 3);
        Assert.Single(plain[0]);
        Assert.All(plain.Skip(1), Assert.Empty);
        var s = Duelist("HaemorrhagePlayer", level, row);
        for (int i = 0; i < 3; i++) s.BleedMonster(i, 0.001, 8, 1);
        var lost = Strike(s, 4, 3);
        Assert.NotEmpty(lost[0]);
        Assert.Single(lost[1]);
        Assert.Empty(lost[2]);
        Assert.True(s.HasBuff(s.MonsterId(1), "bleeding", 4));          // the explosion ruptures nothing
        Assert.False(s.HasBuff(s.MonsterId(0), "bleeding", 4));
    }

    // "The Final Strike drills forward, causing rapid additional Hits that inflict Bleeding": every 0.15 seconds, for the 0.8 it moves.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Perforates_final_strike_drills_on(int level)
    {
        if (!Ready) return;
        double length = InstanceSessionPoe2.AreaCells(32), start = 74.25 / InstanceSessionPoe2.UnitsPerCell, way = InstanceSessionPoe2.DrillWay(1);
        Assert.Equal(36, way, 6);
        int near = 200 + (int)(start + way) + 2, far = 200 + (int)(start + way + length) - 1;
        var monsters = new[] { Still(near, 200), Still(far, 200), Still(far + 6, 200), Still(near, 212) };
        var s = Fight("PerforatePlayer", level, monsters, CharacterClass.Duelist, others: ["ChannelledBloodiedBladePlayer"]);
        s.AllGlides = false;     // the set-up's own clip would carry him away from the scene
        Use(s, 1, 4, 10, hold: 9, slot: 1);
        s.AllGlides = true;
        Assert.NotNull(s.StanceBuff(4));
        List<double>[] hits = [[], [], [], []];
        var life = Enumerable.Range(0, 4).Select(i => (double)s.MonsterLife(i)).ToArray();
        bool bled = false;
        double most = 0;
        byte[] target = InstanceSkillsPoe2.ActionHit(s.PlayerId, s.MonsterId(0), 0, 0, sequence: null)[16..^7];
        s.Handle(PresetWorldPoe2.UseAt(Slot(), 10, 0), 4);
        s.Handle(Release, 4.02);
        for (double t = 4 + 1 / 60.0; t < 7; t += 1 / 60.0)
        {
            if (s.Tick(t).ToList().Any(m => BinaryPrimitives.ReadUInt16BigEndian(m) == InstanceSkillsPoe2.ActionHitId && m.AsSpan(0, m.Length - 7).EndsWith(target))) hits[0].Add(t);
            for (int i = 1; i < 4; i++) if (s.MonsterLife(i) < life[i]) { hits[i].Add(t); life[i] = s.MonsterLife(i); }
            bled |= s.HasBuff(s.MonsterId(0), "bleeding", t);
            most = Math.Max(most, s.MonsterSpellDot(0));
        }
        Assert.InRange(hits[0].Count, 3, 6);
        Assert.All(hits[0].Zip(hits[0].Skip(1)), p => Assert.InRange(p.Second - p.First, 0.149, 0.17));
        Assert.True(bled && most > 0);
        Assert.NotEmpty(hits[1]);
        Assert.Empty(hits[2]);
        Assert.Empty(hits[3]);
    }

    // The first strikes have no drill.
    [Fact]
    public void Only_the_final_strike_has_the_drill()
    {
        if (!Ready) return;
        Assert.Empty(Strike(Duelist("PerforatePlayer", 1, Still(235, 200)), 3, 1)[0]);
    }
}
