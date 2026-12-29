using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Cross Slash's two gouges and its shockwave from a Marked enemy.</summary>
public class CrossSlashPoe2Tests : SkillSurveyKitPoe2
{
    // The gouges cross at (214, 200) and lie 37.5 degrees to either side of the way to the east.
    static InstanceSessionPoe2 Slash(int level, bool marked, Action<InstanceSessionPoe2, double>? each, params (int X, int Y)[] at)
    {
        var s = Equipped($"Cross Slash:{level}", null, ["Sniper's Mark"], [.. at.Select(c => Still(c.X, c.Y, Many))]);
        if (marked) { s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(1), s.MonsterId(0), at[0].X, at[0].Y), 0.1); s.Handle(Release, 0.12); }
        To(s, 0.13, 1.5);
        Assert.Equal(marked, s.MonsterDebuffs(0, 1.5).Contains("SnipersMarkPlayer"));
        s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 14, 0), 1.5);
        s.Handle(Release, 1.52);
        if (each is null) To(s, 1.53, 4);
        else for (double t = 1.53; t < 4; t += 0.01) { s.Tick(t); each(s, t); }
        return s;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Each_gouge_hits_whom_it_crosses(int level)
    {
        if (!PresetWorldPoe2.Ready) return;
        // At the crossing; on one arm each; between the arms ahead; past the end of an arm.
        var s = Slash(level, false, null, (214, 200), (238, 218), (238, 182), (246, 200), (260, 236));
        double Lost(int i) => Many - s.MonsterLife(i);
        Assert.InRange(Lost(0) / Lost(1), 1.6, 2.4);   // "Enemies can be Hit separately by both gouges"
        Assert.InRange(Lost(2) / Lost(1), 0.8, 1.2);
        Assert.Equal((0, 0), (Lost(3), Lost(4)));
    }

    // An Ice Fragment of Escape Shot that lies there for long.
    static void Lay(InstanceSessionPoe2 s, (int X, int Y) cell, double now)
    {
        object use = Call(s, "TriggeredUse", InstanceGemsPoe2.GemSkillId(0), PresetWorldPoe2.Gems.Triggered("EscapeShotIceFragmentPlayer")!, now)!;
        var list = (System.Collections.IList)Field(s, "_fragments")!;
        var group = list.GetType().GetGenericArguments()[0];
        var flights = (System.Collections.IList)Activator.CreateInstance(group.GetProperty("Flights")!.PropertyType)!;
        flights.Add(Activator.CreateInstance(flights.GetType().GetGenericArguments()[0], cell, now));     // it has landed
        list.Add(Activator.CreateInstance(group, use, flights, now + 100));
    }

    // When and how much the monsters lost after the gouges, with one fragment lying there.
    static List<(int Monster, double At, int Life)> Pulled(int level, (int X, int Y) fragment, params (int X, int Y)[] at)
    {
        var lost = new List<(int, double, int)>();
        int[]? life = null;
        Slash(level, false, (s, t) =>
        {
            if (life is null) { Lay(s, fragment, t); life = [.. at.Select((_, i) => s.MonsterLife(i))]; }
            for (int i = 0; i < at.Length; i++)
                if (s.MonsterLife(i) is var now && now != life[i]) { lost.Add((i, t, life[i] - now)); life[i] = now; }
        }, at);
        return lost;
    }

    // "Fragments will be pulled into the location where the gouges cross and explode immediately": within 70 of (214, 200).
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_second_gouge_pulls_fragments_through_the_crossing(int level)
    {
        if (!PresetWorldPoe2.Ready) return;
        // He at the crossing is hit by both gouges, and by the fragment with the second.
        var near = Pulled(level, (214, 240), (214, 200));
        var far = Pulled(level, (214, 275), (214, 200));
        Assert.Equal((3, 2), (near.Count, far.Count));
        Assert.Equal(far.Select(l => l.Life), near.Take(2).Select(l => l.Life));
        Assert.InRange(near[2].At - near[1].At, 0, 0.03);
        // Without an enemy on its way it comes down 20 to 50 past the crossing and goes off 1.1 s after the gouge; he stands beside that way.
        var past = Assert.Single(Pulled(level, (214, 240), (224, 165)));
        Assert.InRange(past.At - far[1].At, 1.07, 1.13);
        Assert.Empty(Pulled(level, (214, 275), (224, 165)));
    }

    // One that meets an enemy before the crossing goes off there.
    [Fact]
    public void A_pulled_fragment_goes_off_at_the_first_enemy_on_its_way()
    {
        if (!PresetWorldPoe2.Ready) return;
        var second = Pulled(20, (214, 275), (214, 200))[1].At;
        var hit = Assert.Single(Pulled(20, (214, 260), (214, 235)));
        Assert.InRange(hit.At - second, -0.03, 0.03);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_marked_enemy_hit_by_both_sends_out_a_shockwave_and_uses_the_mark_up(int level)
    {
        if (!PresetWorldPoe2.Ready) return;
        (int, int)[] at = [(214, 200), (232, 200)];   // the second lies between the arms, within the shockwave's 24
        var (with, without) = (Slash(level, true, null, at), Slash(level, false, null, at));
        Assert.Equal(Many, without.MonsterLife(1));
        Assert.True(with.MonsterLife(1) < Many);
        Assert.DoesNotContain("SnipersMarkPlayer", with.MonsterDebuffs(0, 4));
        Assert.Equal(1, with.Charges(ChargeTypePoe2.Frenzy, 4));
    }

    // Predator's Mark, which Pounce lays, does what it does at a death: a wolf, two for a unique one, though the marked lives.
    [Theory]
    [InlineData(MonsterRarity.Normal, 1)]
    [InlineData(MonsterRarity.Unique, 2)]
    public void It_calls_the_wolves_of_Predators_Mark(MonsterRarity rarity, int wolves)
    {
        if (!PresetWorldPoe2.Ready) return;
        const string Predator = "WolfPounceMarkPlayer";
        var s = Equipped("Cross Slash:20", null, ["Pounce"], Still(214, 200, Many, rarity));
        int Wolves() => s.MinionIds.Count(id => s.MinionVariety(id)?.Contains("/Wolves/") == true);
        s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(1), s.MonsterId(0), 214, 200), 0.6);
        s.Handle(Release, 0.62);
        To(s, 0.63, 3);
        Assert.True(s.MonsterDebuffs(0, 3).Contains(Predator) && Wolves() == 0, $"{string.Join(",", s.MonsterDebuffs(0, 3))}, {Wolves()} wolves");
        // Back to where both gouges cross on it.
        s.Arrange("tp", 3, "200", "200");
        To(s, 3.01, 3.5);
        s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 14, 0), 3.5);
        s.Handle(Release, 3.52);
        To(s, 3.53, 6);
        Assert.True(s.MonsterLife(0) > 0 && !s.MonsterDebuffs(0, 6).Contains(Predator) && Wolves() == wolves, $"life {s.MonsterLife(0)}, {string.Join(",", s.MonsterDebuffs(0, 6))}, {Wolves()} wolves");
    }
}
