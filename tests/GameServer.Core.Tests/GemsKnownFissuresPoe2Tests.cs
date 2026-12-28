using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;
using static GameServer.Core.Tests.WarriorWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Upheaval, Seismic Upheaval and Kaom's Madness (base_number_of_additional_fissures) on the skills whose fissures RequirementSupportsPoe2Tests
/// does not have. The player stands at (200, 200).</summary>
public class GemsKnownFissuresPoe2Tests
{
    const string Cry = "InfernalCryPlayer";

    static readonly (string? Support, int More, double Share)[] Each = [(null, 0, 1), ("Upheaval", 1, 0.8), ("Seismic Upheaval", 2, 0.6), ("Kaom's Madness", 3, 0.8)];

    static (int X, int Y) At(double degrees, int away) =>
        (200 + (int)Math.Round(away * Math.Cos(degrees * Math.PI / 180)), 200 + (int)Math.Round(away * Math.Sin(degrees * Math.PI / 180)));

    static void Proven(string? support)
    {
        if (support is not null) SupportProof.Of(support, "base_number_of_additional_fissures", "support_additional_fissures_damage_+%_final");
    }

    // One straight ahead, and one 30, -30, 60 and -60 degrees to the side: each further fissure strikes one more of them.
    [Theory]
    [InlineData("EarthshatterPlayer")]
    [InlineData("SunderPlayer")]
    public void Each_further_fissure_of_a_slam_goes_thirty_degrees_to_the_side(string skill)
    {
        if (!Ready) return;
        double plain = 0;
        foreach (var (support, more, share) in Each)
        {
            var monsters = new[] { 0.0, 30, -30, 60, -60 }.Select(a => At(a, 34)).Select(c => Still(c.X, c.Y)).ToList();
            var s = Fight(skill, 20, 0, monsters, support: support);
            s.ClipMoves = false;    // the turns alone: a slam strikes from where its clip has carried him (ClipMovesPoe2Tests)
            var lost = Hits(s, 1, 6, monsters.Count, aim: (34, 0)).GroupBy(h => h.Monster).ToDictionary(g => g.Key, g => g.First().Life);
            Assert.Equal(Enumerable.Range(0, 1 + more), lost.Keys.Order());
            if (support is null) plain = lost[0];
            Assert.InRange(lost[0], plain * share * 0.98, plain * share * 1.02);
            Proven(support);
        }
    }

    // Volcanic Fissure's branch, so what lies there is counted.
    [Fact]
    public void Volcanic_Fissure_opens_more_molten_fissures()
    {
        if (!Ready) return;
        foreach (var (support, more, _) in Each)
        {
            var s = Fight("VolcanicFissurePlayer", 20, 0, [Still(300, 300)], support: support);
            Hits(s, 1, 4, 1, aim: (34, 0));
            Assert.Equal(1 + more, s.MoltenFissures(4));
            Proven(support);
        }
    }

    // A warcry shatters the hammer into five Molten Fissures and the further ones, evenly all round.
    [Fact]
    public void Forge_Hammer_shatters_into_more_fissures()
    {
        if (!Ready) return;
        foreach (var (support, more, _) in Each)
        {
            var s = Fight("ForgeHammerPlayer", 20, 0, [Still(300, 300)], support: support, others: (Cry, 1));
            Hits(s, 1, 4, 1, aim: (25, 0));
            Assert.True(s.HammerLodged(4));
            Hits(s, 4, 7, 1, aim: (1, 0), slot: 1);
            Assert.Equal(5 + more, s.MoltenFissures(7));
            Proven(support);
        }
    }

    // Each pound opens so many, no two of them nearer than the client allows.
    [Fact]
    public void Fury_of_the_Mountain_opens_more_with_each_pound()
    {
        if (!Ready) return;
        foreach (var (support, more, _) in Each)
        {
            var s = Fight(MountainFuryPoe2.Effect, 20, 0, [Still(300, 300)], support: support);
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 30, 0), 1);
            int first = 0;
            for (double t = 1.01; t < 6 && first == 0; t += 0.01) { s.Tick(t); first = s.MoltenFissures(t); }
            Assert.Equal(1 + more, first);
            Proven(support);
        }
    }

    // Entangle's have one start and one aim; the gem's limit counts each.
    [Fact]
    public void Entangle_opens_more_fissures()
    {
        if (!Ready) return;
        foreach (var (support, more, _) in Each)
        {
            if (support == "Kaom's Madness") continue;      // asks for a slam
            var s = Fight("EntanglePlayer", 20, 0, [Still(300, 300)], support: support);
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 30, 0), 1);
            s.Handle(Convert.FromHexString("01AC00"), 1.02);
            for (double t = 1.03; t < 3.5; t += 0.02) s.Tick(t);
            Assert.Equal(1 + more, s.VineFissures.Count);
            Proven(support);
        }
    }
}
