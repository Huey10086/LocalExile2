using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.Tests;

// Fortress (InstanceSessionPoe2.Spells.cs, SpellWall), against the same wall without it.
public class FortressPoe2Tests : SkillSurveyKitPoe2
{
    // A wall aimed 40 cells away: which of the monsters at these offsets from the aim lose life within the time, and how much.
    static int[] WallHits(string wall, string? support, (int X, int Y)[] at, double seconds)
    {
        var gem = GemNamed(wall);
        List<SavedGem> gems = [new(gem.Hash, 20, 0)];
        if (support is not null) gems.Add(new(GemNamed(support).Hash, 1, 0, 0));
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, ClassOf(gem), gems, [.. at.Select(p => Still(240 + p.X, 200 + p.Y, Many))], new Middle(0.5));
        s.CombatRules = true;
        s.CombatRandom = new Middle(0.999);
        for (double t = 0.02; t < 0.5; t += Frame) s.Tick(t);
        s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 40, 0), 0.5);
        s.Handle(Release, 0.52);
        for (double t = 0.53; t < 0.5 + seconds; t += Frame) s.Tick(t);
        return [.. at.Select((_, i) => Many - s.MonsterLife(i))];
    }

    // The wall's length, doubled, makes a circle of 2 x length / 2 pi cells round the aim.
    [Theory]
    [InlineData("Fortress I", 0.6)]
    [InlineData("Fortress II", 0.7)]
    public void Fortress_lays_the_wall_round_the_aim(string support, double hits)
    {
        if (!HitSupports) return;
        int length = WallLength("Flame Wall"), r = (int)Math.Round(length / Math.PI), d = (int)Math.Round(length / Math.PI / Math.Sqrt(2)), end = length / 2 - 2;
        (int X, int Y)[] at = [(0, 0), (r, 0), (-r, 0), (0, r), (0, -r), (d, d), (0, end)];
        var plain = WallHits("Flame Wall", null, at, 2.5);
        Assert.Equal([true, false, false, true, true, false, true], plain.Select(x => x > 0));
        var with = WallHits("Flame Wall", support, at, 2.5);
        Assert.Equal([false, true, true, true, true, true, false], with.Select(x => x > 0));
        // Hits only: the explosion of a Frost Wall's crystal by a place that lies on both.
        int length2 = WallLength("Frost Wall");
        int struck = Burst(null, (int)Math.Round(length2 / Math.PI)), less = Burst(support, (int)Math.Round(length2 / Math.PI));
        Assert.True(struck > 0);
        Assert.Equal(hits, less / (double)struck, 0.02);
        SupportProof.Of(support, "wall_is_created_in_a_circle_instead", "wall_maximum_length_+%");
    }

    // Ahn's Citadel: 65 % longer, from the aim on along the aim.
    [Fact]
    public void Ahns_Citadel_lays_the_wall_away_from_the_caster()
    {
        if (!HitSupports) return;
        const string support = "Ahn's Citadel", wall = "Flame Wall";
        int length = WallLength(wall), whole = (int)(length * 1.65);
        (int X, int Y)[] at = [(1, 0), (length, 0), (whole - 1, 0), (whole + 6, 0), (-8, 0), (0, length / 2 - 2)];
        const double seconds = 2.5;
        Assert.Equal([true, false, false, false, false, true], WallHits(wall, null, at, seconds).Select(x => x > 0));
        Assert.Equal([true, true, true, false, false, false], WallHits(wall, support, at, seconds).Select(x => x > 0));
        var pieces = FlameWallPiecePoe2.Line((240, 200), (340, 200), 100);
        Assert.Equal((11, (240, 200), (340, 200)), (pieces.Distinct().Count(), pieces[0], pieces[^1]));
        SupportProof.Of(support, "wall_is_created_along_a_fissure_instead", "wall_maximum_length_+%");
    }

    // Its Ice Crystals stand in one row from the aim on, 65 % longer than the wall is; without it they stand across.
    [Fact]
    public void Ahns_Citadel_sets_the_crystals_of_a_Frost_Wall_away_from_the_caster()
    {
        if (!HitSupports) return;
        List<(int X, int Y)> Crystals(params string[] supports)
        {
            var gem = GemNamed("Frost Wall");
            List<SavedGem> gems = [new(gem.Hash, 20, 0), .. supports.Select((n, k) => new SavedGem(GemNamed(n).Hash, 1, 0, (byte)k))];
            var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, ClassOf(gem), gems, [], new Middle(0.5));
            s.CombatRules = true;
            for (double t = 0.02; t < 0.5; t += Frame) s.Tick(t);
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 40, 0), 0.5);
            s.Handle(Release, 0.52);
            for (double t = 0.53; t < 3.5; t += Frame) s.Tick(t);
            return [.. s.FrostWallCrystals.Select(o => o.Cell)];
        }
        int length = WallLength("Frost Wall"), whole = (int)(length * 1.65);
        var plain = Crystals();
        Assert.All(plain, c => Assert.Equal(240, c.X));
        var row = Crystals("Ahn's Citadel");
        Assert.All(row, c => Assert.Equal(200, c.Y));
        Assert.Equal((240, 240 + whole), (row.Min(c => c.X), row.Max(c => c.X)));
        Assert.Equal(1 + 2 * (whole / InstanceSessionPoe2.FrostWallStep), row.Count);
    }

    [Fact]
    public void The_pieces_of_a_fortress_stand_on_its_circle()
    {
        var pieces = FlameWallPiecePoe2.Circle((200, 200), (240, 200), 100);
        Assert.Equal(11, pieces.Distinct().Count());
        Assert.Equal((256, 200), pieces[0]);
        Assert.All(pieces, p => Assert.InRange(Math.Sqrt((p.X - 240) * (p.X - 240) + (p.Y - 200) * (p.Y - 200)), 15, 17));
    }
}
