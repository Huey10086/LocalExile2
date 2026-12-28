using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>The Lightning Arrow Deadeye's rules: what counts as a skill use for Tailwind, which copies a tornado takes in again, and the
/// arrow that cannot chain while its beams do.</summary>
[Collection(SharedState.Name)]
public class DeadeyeUsesPoe2Tests
{
    const string Arrow = "LightningArrowPlayer", Poison = "PoisonBurstArrowPlayer", Tornado = "TornadoShotPlayer", Vortex = "BlazingVortexPlayer";

    static uint Second => InstanceGemsPoe2.GemSkillId(1);

    // "Gain Tailwind on Skill use": an attack, a spell, a curse, a mark and Barrage alike, one stack each.
    [Theory]
    [InlineData(Arrow)]
    [InlineData(Tornado)]
    [InlineData("BarragePlayer")]
    [InlineData("FrostBombPlayer")]
    [InlineData("SparkPlayer")]
    [InlineData("DespairPlayer")]
    [InlineData("VoltaicMarkPlayer")]
    public void Every_kind_of_skill_use_gives_one_tailwind(string gem)
    {
        if (!Ready) return;
        int After(bool node)
        {
            var s = InFight([Poison, gem], 5, 1, Still(225, 200));
            s.RefusesClientEnders = false;
            if (node) s.BonusPlayerStats["gain_tailwind_stack_on_skill_use"] = 1;
            Use(s, 1, 1.3, target: 0, skill: Second);
            return s.Tailwind;
        }
        Assert.Equal((0, 1), (After(false), After(true)));
    }

    // What a copy forks into is a copy too: one arrow takes one of the tornado's hits, whatever its copies strike.
    [Theory]
    [InlineData(1, 5)]
    [InlineData(20, 8)]
    public void An_arrow_takes_one_of_a_tornados_hits_also_when_its_copies_fork(int level, int allowed)
    {
        if (!Ready) return;
        var ring = Ring();
        bool forked = false;
        for (int seed = 1; seed <= 10; seed++)
        {
            var s = Supported([Poison, Tornado], "SupportForkPlayer", level, seed, ring);
            Use(s, 1, 3, x: 25, skill: Second);
            Assert.Equal(allowed, Assert.Single(s.Tornados).HitsLeft);
            var lives = Lives(s, ring.Length);
            Use(s, 3, 4.5, x: 25);
            forked |= !lives.SequenceEqual(Lives(s, ring.Length));
            Assert.Equal(allowed - 1, Assert.Single(s.Tornados).HitsLeft);
        }
        Assert.True(forked);
    }

    // "Copied Projectiles can be copied by other Vortices": of the eight vortices of a use, which stand close to one another, one takes in
    // what another sends out, and each still ends after its three. A second use's eight take the place of the first's.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_vortexs_copies_are_copied_by_other_vortices(int level)
    {
        if (!Ready) return;
        for (int seed = 1; seed <= 5; seed++)
        {
            var s = InFight([Poison, Vortex], level, seed, Still(225, 260));
            Use(s, 1, 9.5, x: 25, skill: Second);
            var first = s.Tornados[^1].Cell;
            int one = s.Tornados.Count;
            Assert.Equal(8, one);
            int before = s.Tornados.Sum(t => t.HitsLeft);
            Use(s, 9.5, 11, x: first.X - 200, y: first.Y - 200);
            Assert.InRange(before - s.Tornados.Sum(t => t.HitsLeft), 2, before);
            Use(s, 11.5, 13.5, x: 25, skill: Second);
            Assert.Equal(8, s.Tornados.Count);
        }
    }

    // The vortex a copy came from does not take it in: alone, it loses one hit for one arrow.
    [Fact]
    public void A_vortex_does_not_copy_its_own_copies()
    {
        if (!Ready) return;
        var ring = Ring();
        for (int seed = 1; seed <= 10; seed++)
        {
            var s = Supported([Poison, Vortex], "SupportForkPlayer", 20, seed, ring);
            Use(s, 1, 3, x: 25, skill: Second);
            var tornados = (System.Collections.IList)Field(s, "_tornados")!;
            while (tornados.Count > 1) tornados.RemoveAt(tornados.Count - 1);
            var (cell, _, hits) = Assert.Single(s.Tornados);
            Use(s, 3, 4.5, x: cell.X - 200, y: cell.Y - 200);
            Assert.Equal(hits - 1, Assert.Single(s.Tornados).HitsLeft);
        }
    }

    // Chain: the arrow itself "cannot chain", its beams chain once more than their two times.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Lightning_Arrow_with_Chain_gives_the_chain_to_its_beams_alone(int level)
    {
        if (!Ready) return;
        int step = (int)(InstanceSessionPoe2.AreaCells(32) * 0.8);
        // The one struck, four in a row that only a beam from one to the next reaches, and one in the arrow's way within a chain's reach.
        Poe2Monster[] scene = [Still(215, 200), .. Enumerable.Range(1, 4).Select(k => Still(215, 200 + k * step)), Still(255, 200)];
        int[] Struck(string? support) => [.. Use(Supported([Arrow], support, level, 1, scene), 1, 3, target: 0, monsters: 6).Select(l => l.Monster).Distinct().Order()];
        Assert.Equal([0, 1, 2, 3], Struck(null));
        Assert.Equal([0, 1, 2, 3, 4], Struck("SupportChainPlayer"));
    }

    // Off the arrow's way and too close together to fly through: only copies reach them.
    static Poe2Monster[] Ring() => [.. Enumerable.Range(0, 60).Select(k => (X: 225 + (int)Math.Round(25 * Math.Cos(k * Math.PI / 30)), Y: 200 + (int)Math.Round(25 * Math.Sin(k * Math.PI / 30))))
        .Where(c => Math.Abs(c.Y - 200) > 8).Select(c => Still(c.X, c.Y))];

    static int[] Lives(InstanceSessionPoe2 s, int count) => [.. Enumerable.Range(0, count).Select(i => (int)s.MonsterLife(i))];
}
