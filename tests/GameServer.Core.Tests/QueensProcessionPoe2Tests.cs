using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>The Ritualist's Devotion to the King, "Grants Skill: Queen's Procession" (InstanceSessionPoe2.QueensProcession.cs). The player
/// rolls east from (200, 200) at 1 s with the dodge key held, along a row of enemies, and sprints out of the roll.</summary>
public class QueensProcessionPoe2Tests
{
    const string Queen = "QueensProcessionReservationPlayer", Stacks = "accumulated_locusts_stacks";
    static readonly byte[] East = Convert.FromHexString("00630080B400000000"), South = Convert.FromHexString("0063000080B4000000"), Stop = Convert.FromHexString("0063000000000000");
    static readonly byte[] Roll = Convert.FromHexString("01A500000001030400FF0000000007FFFFFFE8");
    static readonly double Radius = 35 * 23 / 25.0;

    static Poe2Monster[] Row(int count) => [.. Enumerable.Range(0, count).Select(k => Still(230 + 20 * k, 206))];

    static InstanceSessionPoe2 World(int level, Poe2Monster[] monsters, bool on = true, int life = 100_000)
    {
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, Accounts.CharacterClass.Warrior, on ? [new(Gem(Queen).Hash, level, 0)] : [], monsters, new Random(1 + Seed),
            made: new Dictionary<string, int> { ["base_maximum_life"] = life });
        s.Arrange("wear", 0.01, SpiritKitPoe2.Mace);
        s.StunMessages = true;
        s.WalkArea = new Poe2Pathfinder.Area(3000, 460, (_, _) => 255);
        for (double t = 0.1; t < 1; t += 0.02) s.Tick(t);
        return s;
    }

    sealed record Seen(List<(double At, int Monster, int Life)> Hits, List<(double At, int Life)> Own, List<(double At, int Count)> Stacks, double From, double To);

    static Seen Play(InstanceSessionPoe2 s, int monsters, double until, double stop = double.NaN, Action<double>? each = null)
    {
        var seen = new Seen([], [], [], 0, 0);
        double from = 0, to = 0;
        int[] life = [.. Enumerable.Range(0, monsters).Select(s.MonsterLife)];
        int own = s.PlayerLife, stacks = 0;
        s.Handle(East, 1);
        s.Handle(Roll, 1);
        for (int k = 101; k <= until * 100; k++)
        {
            double t = k / 100.0;
            if (t >= stop) { s.Handle(Stop, t); stop = double.NaN; }
            each?.Invoke(t);
            s.Tick(t);
            if (s.Sprinting) { if (from == 0) from = t; to = t; }
            for (int i = 0; i < monsters; i++)
            {
                if (s.MonsterLife(i) < life[i]) seen.Hits.Add((t, i, life[i] - s.MonsterLife(i)));
                life[i] = s.MonsterLife(i);
            }
            if (s.PlayerLife < own) seen.Own.Add((t, own - s.PlayerLife));
            own = s.PlayerLife;
            if (s.SwarmsAdvance != stacks) seen.Stacks.Add((t, stacks = s.SwarmsAdvance));
        }
        return seen with { From = from, To = to };
    }

    [Fact]
    public void The_swarm_hits_all_around_every_three_tenths_of_a_second_of_the_sprint()
    {
        if (!Ready) return;
        var s = World(1, Row(12));
        var at = new Dictionary<double, int>();
        var seen = Play(s, 12, 4, each: t => at[t] = s.Walk.Cell(t).X);
        var beats = seen.Hits.Select(h => h.At).Distinct().ToList();
        Assert.True(beats.Count >= 6);
        Assert.InRange(beats[0] - seen.From, 0.29, 0.32);
        Assert.All(beats.Zip(beats.Skip(1)), b => Assert.InRange(b.Second - b.First, 0.28, 0.32));
        Assert.All(beats, b => Assert.InRange(b, seen.From, seen.To + 0.011));
        foreach (double b in beats)
            for (int i = 0; i < 12; i++)
            {
                double far = Math.Sqrt(Math.Pow(230 + 20 * i - at[b], 2) + 36);
                if (far < Radius - 2) Assert.Contains(seen.Hits, h => h.At == b && h.Monster == i);
                if (far > Radius + 6) Assert.DoesNotContain(seen.Hits, h => h.At == b && h.Monster == i);
            }
        var none = Play(World(1, Row(12), on: false), 12, 4);
        Assert.True(none.To > none.From);
        Assert.Empty(none.Hits);
        Assert.Empty(none.Own);
    }

    // 21 % of the weapon's damage at level 1 and 65 % at level 20, 2 % more for each Swarm's Advance; two Impales of 90 % (30 %, 200 % more).
    [Theory]
    [Trait("Confirms", "QueensProcessionReservationPlayer")]
    [InlineData(1, 0.21)]
    [InlineData(20, 0.65)]
    public void Its_hit_has_the_weapons_damage_and_impales_twice(int level, double share)
    {
        if (!Ready) return;
        double Mean(bool first)
        {
            var hits = new List<double>();
            for (Seed = 1; Seed <= 25; Seed++)
            {
                var seen = Play(World(level, Row(20)), 20, 5);
                foreach (var h in seen.Hits)
                {
                    int stacks = seen.Stacks.LastOrDefault(x => x.At < h.At).Count;
                    if (first ? stacks == 0 : stacks >= 5) hits.Add(first ? h.Life : h.Life / (1 + 0.02 * stacks));
                }
            }
            Seed = 0;
            return hits.Average();
        }
        double one = Mean(true), later = Mean(false);
        Assert.InRange(one / (WeaponMean(SpiritKitPoe2.Mace) * share), 0.85, 1.3);
        Assert.InRange(later / one, 0.93, 1.07);

        var s = World(level, Row(1));
        double low = PresetWorldPoe2.Items[SpiritKitPoe2.Mace].Weapon!.MinimumDamage * share * 0.9, high = PresetWorldPoe2.Items[SpiritKitPoe2.Mace].Weapon!.MaximumDamage * share * 0.9;
        int before = 0;
        Play(s, 1, 2.2, each: t => { if (before == 0) before = s.MonsterImpales(0, t).Count; });
        Assert.Equal(2, before);
        Assert.InRange(s.MonsterImpales(0, 2.2)[0], Math.Floor(low), Math.Ceiling(high * 1.3) + 1);
    }

    [Theory]
    [Trait("Confirms", "QueensProcessionReservationPlayer")]
    [InlineData(1, 12, 19)]
    [InlineData(20, 79, 118)]
    public void He_is_hit_once_each_time_the_swarm_hits_and_gains_a_stack(int level, int least, int most)
    {
        if (!Ready) return;
        var s = World(level, Row(12));
        var seen = Play(s, 12, 4);
        var beats = seen.Hits.Select(h => h.At).Distinct().ToList();
        Assert.Equal(beats, seen.Own.Select(o => o.At));
        Assert.All(seen.Own, o => Assert.InRange(o.Life, least, most));
        Assert.Equal(beats.Select((b, k) => (b, k + 1)), seen.Stacks.Where(x => x.Count > 0));
        Assert.True(s.Sprinting);
        Assert.Contains(Stacks, s.BuffsOn(s.PlayerId));
        // Nobody there: no damage and no stack.
        var alone = Play(World(level, [Still(200, 400)]), 1, 4);
        Assert.Empty(alone.Own);
        Assert.Empty(alone.Stacks);
    }

    [Fact]
    public void The_stacks_and_the_build_up_stay_until_four_seconds_after_the_sprint()
    {
        if (!Ready) return;
        var s = World(1, Row(12));
        var share = new List<(double At, double Share)>();
        var seen = Play(s, 12, 14, stop: 4, each: t => share.Add((t, s.PlayerStunShare)));
        var gone = Assert.Single(seen.Stacks, x => x.Count == 0);
        Assert.InRange(gone.At - seen.To, 3.98, 4.04);
        Assert.DoesNotContain(Stacks, s.BuffsOn(s.PlayerId));
        double built = share.Last(x => x.At <= seen.To).Share;
        Assert.True(built > 0);
        Assert.Equal(built, share.Last(x => x.At < gone.At).Share, 6);
    }

    static readonly Poe2Monsters.Attack Small = new(20, 20, 2000, 7, 21391, 26777);

    static void Struck(InstanceSessionPoe2 s, double t)
    {
        var damage = typeof(InstanceSessionPoe2).GetMethod("DamagePlayer", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .Invoke(s, [Small, t, -1, false, null]);
        WornStats.Call(s, "DamageCarryingStun", damage);
    }

    [Fact]
    public void Another_hit_does_not_fell_him_while_he_sprints_but_his_own_do_in_the_end()
    {
        if (!Ready) return;
        bool Falls(bool on)
        {
            var s = World(1, [Still(200, 400)], on);
            Play(s, 1, 2.5);
            Assert.True(s.Sprinting);
            Struck(s, 2.51);
            return s.PlayerStunned(2.52);
        }
        Assert.True(Falls(false));
        Assert.False(Falls(true));

        var own = World(40, Row(100), life: 5000);
        double fell = 0;
        var seen = Play(own, 100, 14, each: t => { if (fell == 0 && own.PlayerHeavyStunned(t)) fell = t; });
        Assert.True(fell > 0);
        Assert.InRange(fell - seen.Own.Last(o => o.At < fell).At, 0, 0.02);
        Assert.False(own.Sprinting);
    }

    // From the node, and the flag the client's sprint reads (0x141eef2b1) among the player's stats.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_node_grants_it(bool node)
    {
        if (!Ready) return;
        var s = PresetWorldPoe2.WithTree(Accounts.CharacterClass.Huntress, node ? [38813] : [], monsters: Row(12));
        s.Arrange("wear", 0.01, SpiritKitPoe2.Mace);
        s.WalkArea = new Poe2Pathfinder.Area(3000, 460, (_, _) => 255);
        for (double t = 0.1; t < 1; t += 0.02) s.Tick(t);
        Assert.Equal(node ? 1 : 0, s.PlayerObject.Stats!.Where(x => x.Key == 0x6943u).Select(x => x.Value).SingleOrDefault());
        Assert.Equal(node, Play(s, 12, 2.5).Hits.Count > 0);
    }

    // The roll's distance and the sprint's turn: 0.5 m on the roll, 300 degrees a second for the sprint's 150.
    [Fact]
    public void The_client_is_told_and_the_roll_goes_further()
    {
        if (!Ready) return;
        int End(bool on)
        {
            var s = World(1, [Still(200, 400)], on);
            s.Handle(PresetWorldPoe2.UseAt(Poe2StartingSkills.DodgeRollId, 60, 0), 1);
            s.Handle(Convert.FromHexString("01AC00"), 1.02);
            for (double t = 1.02; t < 2.6; t += 0.02) s.Tick(t);
            return s.Walk.Cell(2.6).X;
        }
        Assert.InRange(End(true) - End(false), 4, 6);

        double Turned(bool on)
        {
            var s = World(1, [Still(200, 400)], on);
            Play(s, 1, 2.5);
            var from = s.Walk.Cell(2.5);
            s.Handle(South, 2.5);
            for (double t = 2.51; t < 3.2; t += 0.01) s.Tick(t);
            return s.Walk.Cell(3.2).X - from.X;
        }
        Assert.InRange(Turned(true) / Turned(false), 0.4, 0.62);      // half the circle
    }
}
