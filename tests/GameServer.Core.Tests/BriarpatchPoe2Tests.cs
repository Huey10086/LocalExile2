using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.Tests;

/// <summary>Briarpatch (InstanceSessionPoe2.Briarpatch.cs).</summary>
public class BriarpatchPoe2Tests(Xunit.Abstractions.ITestOutputHelper output) : SpiritKitPoe2
{
    [Theory]
    [Trait("Confirms", "BriarpatchPlayer")]
    [InlineData(1, 9)]
    [InlineData(20, 256)]
    public void Briarpatch_stores_one_percent_of_the_physical_attack_damage(int level, int most)
    {
        if (!Ready) return;
        var s = Fight("RollingSlamPlayer", 1, "BriarpatchPlayer", level);
        DealtPhysical(s, 400, 1);
        Assert.Equal(4, s.BriarpatchStored, 6);
        DealtPhysical(s, 400, 1, 0.5);                      // half of it physical
        Assert.Equal(6, s.BriarpatchStored, 6);
        DealtPhysical(s, 1_000_000, 1);
        Assert.Equal(most, s.BriarpatchStored, 6);

        // The player's own attack: what the monster lost, all of it physical.
        s = Fight("RollingSlamPlayer", 1, "BriarpatchPlayer", level);
        int lost = Use(s, Slot(0), 1);
        Assert.True(lost > 0);
        Assert.Equal(Math.Min(most, lost / 100.0), s.BriarpatchStored, 0.02);
        s = Fight("RollingSlamPlayer", 1, null, level);
        Use(s, Slot(0), 1);
        Assert.Equal(0, s.BriarpatchStored);
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [Trait("Confirms", "BriarpatchPlayer")]
    [InlineData(1, 9)]
    [InlineData(20, 256)]
    public void The_thorny_ground_deals_the_stored_damage_once_to_what_stands_still(int level, int most)
    {
        if (!Ready) return;
        int plain = 0, critical = 0;
        for (int k = 0; k < 60; k++)
        {
            var s = Fight("RollingSlamPlayer", 1, "BriarpatchPlayer", level, monsters: [Still(205, 100_000_000), Still(290, 100_000_000)]);
            s.GroundEffectsEnabled = true;
            WornStats.SkipRolls(s, k);
            DealtPhysical(s, 1_000_000, 1);
            WornStats.Call(s, "GrowBriar", (205, 200), 1.0);
            Assert.Equal(0, s.BriarpatchStored);
            var patch = Assert.Single(s.GroundEffectsNow, g => g.Type == "Briarpatch");
            Assert.Equal(7, patch.Ends, 6);
            Run(s, 1, 6.9);
            int lost = 100_000_000 - s.MonsterLife(0);
            Assert.Equal(100_000_000, s.MonsterLife(1));
            if (Math.Abs(lost - most) <= Math.Max(1, most * 0.02)) plain++;
            else { critical++; Assert.InRange(lost, most * 1.9, most * 2.1 + 1); }
            Run(s, 6.9, 7.3);
            Assert.DoesNotContain(s.GroundEffectsNow, g => g.Type == "Briarpatch");
        }
        output.WriteLine($"{plain} plain, {critical} critical");
        Assert.True(plain > 40);
    }

    // "Overgrown Thorny Ground deals damage 50% more frequently and expires 50% slower": from its beginning, or for what is left of it.
    [Theory]
    [Trait("Confirms", "BriarpatchPlayer")]
    [InlineData("ChilledGround", 0.9, 7, false)]
    [InlineData("Oasis", 0.9, 13, false)]
    [InlineData("Oasis", 4, 10, false)]
    [InlineData("ChilledGround", 0.9, 7, true)]
    [InlineData("Oasis", 0.9, 13, true)]
    [InlineData("Oasis", 4, 10, true)]
    public void Overgrown_thorny_ground_hurts_more_often_and_stays_longer(string ground, double laid, double ends, bool toAndFro)
    {
        if (!Ready) return;
        var s = Fight("RollingSlamPlayer", 1, "BriarpatchPlayer", 20, monsters: [Still(228, 100_000_000)]);
        (s.GroundEffectsEnabled, s.GroundObjects) = (true, true);
        DealtPhysical(s, 1_000_000, 1);
        void Lay() => s.LayGround(new(ground, 0, (225, 200), 20, 60, Hostile: false, Dot: [], Key: "test"), laid);
        if (laid < 1) Lay();
        WornStats.Call(s, "GrowBriar", (225, 200), 1.0);
        var hits = new List<double>();
        double gone = 0;
        int life = s.MonsterLife(0), k = 0;
        for (double t = 1; t < 14; t += 1 / 30.0)
        {
            if (laid > 1 && t >= laid) { Lay(); laid = 0; }
            // It never stands still: to and fro between two cells (the ground, which looks each quarter of a second, often finds it
            // where it was at the last hit), or 13 cells over the patch, ten a second, again and again.
            s.MonsterWalkOf(0).Place((toAndFro ? 228 + k++ % 2 : 222 + k++ / 3 % 13, 200), t);
            s.Tick(t);
            if (s.MonsterLife(0) < life) hits.Add(t);
            life = s.MonsterLife(0);
            if (s.GroundEffectsNow.Any(g => g.Type == "Briarpatch")) gone = t;
        }
        output.WriteLine(string.Join(" ", hits.Select(t => t.ToString("0.00"))));
        Assert.InRange(gone, ends - 0.1, ends + 0.05);
        double Often(double from, double to) => hits.Count(t => t >= from && t < to) / (to - from);
        Assert.InRange(Often(4.5, 6.5), ends == 7 ? 1.5 : 2.5, ends == 7 ? 2.01 : 3.01);
        if (ends == 10) Assert.InRange(Often(1.5, 3.5), 1.5, 2.01);
    }

    [Fact]
    [Trait("Confirms", "BriarpatchPlayer")]
    public void The_thorny_ground_hurts_what_moves_over_it_at_most_twice_a_second()
    {
        if (!Ready) return;
        (List<double> Hits, int Patches) Walk(string? spirit)
        {
            var s = Fight("RollingSlamPlayer", 1, spirit, 20, monsters: SkillsEastWorldPoe2.Attacker(250, 200, 100_000_000));
            s.GroundEffectsEnabled = true;
            DealtPhysical(s, 1_000_000, 1);
            WornStats.Call(s, "GrowBriar", (225, 200), 1.0);
            int patches = s.GroundEffectsNow.Count(g => g.Type == "Briarpatch");
            List<double> hits = [];
            int life = s.MonsterLife(0);
            for (double t = 1; t < 7; t += 1 / 30.0)
            {
                s.Tick(t);
                if (s.MonsterLife(0) < life) hits.Add(t);
                life = s.MonsterLife(0);
            }
            return (hits, patches);
        }
        var (with, one) = Walk("BriarpatchPlayer");
        output.WriteLine(string.Join(" ", with.Select(t => t.ToString("0.00"))));
        Assert.Equal(1, one);
        Assert.True(with.Count >= 2);
        Assert.All(with.Zip(with.Skip(1)), p => Assert.True(p.Second - p.First > 0.49));
        var (without, none) = Walk(null);
        Assert.Equal((0, 0), (without.Count, none));
    }

    [Theory]
    [Trait("Confirms", "BriarpatchPlayer")]
    [InlineData("BriarpatchPlayer", 1)]
    [InlineData(null, 0)]
    public void A_spell_grows_one_patch_every_eight_seconds(string? spirit, int patches)
    {
        if (!Ready) return;
        var s = Fight("IceNovaPlayer", 1, spirit, 20);
        s.GroundEffectsEnabled = true;
        int Patches(double at) => s.GroundEffectsNow.Count(g => g.Type == "Briarpatch" && at < g.Ends);
        DealtPhysical(s, 1_000_000, 1);
        Use(s, Slot(0), 1);
        Assert.Equal(patches, Patches(3.4));
        DealtPhysical(s, 1_000_000, 5);
        Use(s, Slot(0), 5.5, 2.4);                          // too early: what is stored stays
        Assert.Equal(patches * 256, s.BriarpatchStored, 6);
        Assert.Equal(0, Patches(8));
        Use(s, Slot(0), 10, 2);
        Assert.Equal(patches, Patches(12));
        Assert.Equal(0, s.BriarpatchStored);
    }
}
