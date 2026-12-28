using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;
using static GameServer.Core.Tests.WarriorWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>The fissures of Earthshatter and Volcanic Fissure (InstanceSessionPoe2.WarriorFissures.cs). The player stands at (200, 200).</summary>
public class WarriorFissuresPoe2Tests
{
    const string Earthshatter = "EarthshatterPlayer", Volcanic = "VolcanicFissurePlayer", Cry = "InfernalCryPlayer", Boneshatter = "BoneshatterPlayer", Earthquake = "EarthquakePlayer";

    static void Near(double expected, double actual, double part = 0.02) => Assert.InRange(actual, expected * (1 - part), expected * (1 + part));

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Earthshatters_fissure_hits_what_it_passes_and_ends_where_it_is_aimed(int level)
    {
        if (!Ready) return;
        var s = Fight(Earthshatter, level, 0, [Still(212, 200), Still(242, 200), Still(290, 200), Still(225, 230)]);
        var hits = Hits(s, 1, 5, 4, aim: (45, 0));
        Assert.Equal([0, 1], hits.Select(h => h.Monster));
        Near(hits[0].Life, hits[1].Life);
        Assert.InRange(hits[1].At - hits[0].At, 0.12, 0.24);        // 30 cells at 150 a second
        Assert.Equal(1, s.EarthenPillars(5));
        Assert.Equal(0, s.EarthenPillars(hits[1].At + 8.2));
    }

    [Theory]
    [InlineData(1, 0, 5)]
    [InlineData(20, 0, 9)]
    [InlineData(1, 20, 5)]
    [InlineData(20, 20, 9)]
    public void A_warcry_near_the_pillars_shatters_them_and_the_quality_counts_them(int level, int quality, int limit)
    {
        if (!Ready) return;
        var s = Fight(Earthshatter, level, quality, [Still(225, 200)], others: (Cry, 1));      // a warcry reaches 36 cells
        s.BonusPlayerStats["attack_speed_+%"] = 400;
        s.ClipMoves = false;   // he would step towards the place with each slam, and out of the pillars' reach
        s.Tick(0.2);
        var uses = new List<double>();
        double t = 1;
        for (int k = 0; k < limit + 1; k++, t += 0.6) uses.Add(Hits(s, t, t + 0.6, 1, aim: (25, 0)).Sum(h => h.Life));
        Assert.Equal(limit, s.EarthenPillars(t));
        Near(uses[0] * (1 + 0.003 * quality * 2), uses[2]);
        double shatter = Hits(s, t, t + 2, 1, slot: 1, aim: (1, 0)).Sum(h => h.Life);
        Assert.Equal(0, s.EarthenPillars(t + 2));
        Near(uses[0] * Share(Earthshatter, level, 1) / Share(Earthshatter, level, 0) * limit * (1 + 0.003 * quality * limit), shatter, 0.05);
    }

    // The cry triggers at its contact, the pillar bursts 50 ms later (0x141e7fad7). It triggers no neighbour: the client asks that only of a skill
    // with the behaviour variation 0 (0x141e7faeb), and Earthshatter's is 1.
    [Fact]
    public void A_triggered_pillar_bursts_after_fifty_milliseconds_and_leaves_its_neighbors()
    {
        if (!Ready) return;
        var s = Fight(Earthshatter, 20, 0, [Still(230, 200)], others: (Cry, 1));
        s.ClipMoves = false;
        s.Tick(0.2);
        double t = 1;
        foreach (int x in new[] { 25, 58, -58 }) { Hits(s, t, t + 1.5, 1, aim: (x, 0)); t += 1.5; }      // only the first within the cry's 36 cells
        Assert.Equal(3, s.EarthenPillars(t));
        s.Handle(PresetWorldPoe2.UseAt(Slot(1), 1, 0), t);
        double? gone = null, burst = null;
        var log = new List<string>();
        s.MonsterTrace = log.Add;
        for (double at = t + 0.005; at < t + 1.5 && burst is null; at += 0.005)
        {
            int before = s.MonsterLife(0);
            s.Tick(at);
            if (s.EarthenPillars(at) < 3) gone ??= at;
            if (s.MonsterLife(0) < before) burst = at;
        }
        Assert.Equal(2, s.EarthenPillars(t + 1.5));     // one of them 33 cells from the one that burst
        Assert.InRange(burst!.Value - gone!.Value, 0.044, 0.061);
        // The lab's log names the one the cry reached, with the moment it bursts.
        var told = log.Where(l => l.StartsWith("lab-pillar ", StringComparison.Ordinal)).Select(l => l.Split(' ')).ToList();
        Assert.Equal(["cry"], told.Select(l => l[7]));
        Assert.All(told, l => Assert.InRange(double.Parse(l[5], System.Globalization.CultureInfo.InvariantCulture) - burst.Value, -0.02, 0.001));
    }

    // Leech asks for a hit of an attack, whatever strikes for it: the fissure, and the pillars a warcry shatters.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_fissure_and_the_shattered_pillar_leech_mana(int level)
    {
        if (!Ready) return;
        // With the combat rules, for without them it is no leech but mana at once; the pool stays open, for a full one ends the leech.
        var s = Fight(Earthshatter, level, 0, [Still(225, 200)], rules: true, made: new Dictionary<string, int> { ["base_maximum_mana"] = 100_000 }, others: (Cry, 1));
        s.BonusPlayerStats["base_mana_leech_from_physical_attack_damage_permyriad"] = 1000;
        s.SetPools(mana: 1000);
        s.Tick(0.2);
        foreach (var (slot, aim, at) in new[] { (0, (25, 0), 1.0), (1, (1, 0), 4.0) })
        {
            double lost = Hits(s, at, at + 0.1, 1, aim: aim, slot: slot).Sum(h => h.Life), mana = s.LeechLeft.Mana;
            for (double t = at + 0.1; t < at + 2; t += 0.1)      // what is leeched comes within a second
            {
                lost += Hits(s, t, t + 0.1, 1).Sum(h => h.Life);
                mana = Math.Max(mana, s.LeechLeft.Mana);
            }
            Assert.True(lost > 0 && mana > 0, $"slot {slot}: {lost} lost, {mana} leeched");
        }
    }

    // The client asks for them where the pillar stands, with the further set (0x141e7f090): the explosion's damage and radius, not the fissure's.
    [Theory]
    [InlineData(1, 100)]
    [InlineData(20, 100)]
    [InlineData(20, 200)]
    public void Earthshatters_aftershocks_are_the_pillars_explosion_and_leave_it_standing(int level, int chance)
    {
        if (!Ready) return;
        // On the fissure alone (33 cells from the pillar), and beside the pillar alone.
        var raised = new List<string>();
        List<(double At, int Monster, double Life)> Struck(int percent)
        {
            var s = Fight(Earthshatter, level, 0, [Still(212, 200), Still(245, 218)]);
            s.BonusPlayerStats["your_slam_aftershock_chance_%"] = percent;
            s.MonsterTrace = l => { if (l.StartsWith("lab-pillar ", StringComparison.Ordinal)) raised.Add(l); };
            s.Tick(0.2);
            var hits = Hits(s, 1, 5, 2, aim: (45, 0));
            Assert.Equal(1, s.EarthenPillars(5));
            return hits;
        }
        var plain = Assert.Single(Struck(0));
        Assert.Equal(0, plain.Monster);
        var with = Struck(chance);
        Assert.Equal(plain.Life, Assert.Single(with, h => h.Monster == 0).Life);
        var bursts = with.Where(h => h.Monster == 1).ToList();
        Assert.Equal(chance / 100, bursts.Count);
        Assert.All(bursts, b => Near(plain.Life * Share(Earthshatter, level, 1) / Share(Earthshatter, level, 0), b.Life));
        // 850 ms after the pillar, which stands once the head has run its 33 cells and more.
        Assert.InRange(bursts[0].At - plain.At, 0.85 + 33 / 150.0 - 0.05, 0.85 + 45 / 150.0 + 0.05);
        // The lab's log says when each will be.
        var told = raised[1].Split(' ');
        double Told(int k) => double.Parse(told[k], System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(("raised", "slam", "use", "aftershocks", "every"), (told[2], told[4], told[6], told[8], told[10]));
        Assert.Equal((chance / 100, 0.85), (int.Parse(told[9]), Told(11)));
        // From the impact, up to 20 cells before him, to the aim 45 cells away.
        Assert.True(Told(3) - Told(5) is >= 25 / 150.0 and <= 45 / 150.0 + 0.02, raised[1]);
        for (int n = 0; n < bursts.Count; n++) Assert.True(bursts[n].At - Told(3) - (n + 1) * Told(11) is >= -0.001 and <= 0.035, $"{bursts[n].At} {raised[1]}");
    }

    [Fact]
    public void The_branches_leave_at_a_third_and_two_thirds_to_alternating_sides_as_the_client_rolls_them()
    {
        var turned = new HashSet<bool>();
        for (uint sequence = 0; sequence < 200; sequence++)
        {
            var b = InstanceSessionPoe2.FissureBranches(2, sequence, 0x1000);
            Assert.Equal(2, b.Count);
            Assert.InRange(b[0].Share, 0.28, 0.38);
            Assert.InRange(b[1].Share, 0.61, 0.71);
            Assert.All(b, x => Assert.InRange(Math.Abs(x.Angle) * 180 / Math.PI, 39.999, 80.001));
            Assert.True(b[0].Angle * b[1].Angle < 0);
            turned.Add(b[0].Angle > 0);
            Assert.Equal(b, InstanceSessionPoe2.FissureBranches(2, sequence, 0x1000));
        }
        Assert.Equal(2, turned.Count);
        Assert.Equal(20, InstanceSessionPoe2.FissureBranches(30, 1, 1).Count);
    }

    [Theory]
    [InlineData(2, 0)]
    [InlineData(0, 12)]
    [InlineData(0, 30)]
    [InlineData(2, 100)]
    [InlineData(0, 130)]
    public void A_surpassing_chance_adds_branches(int own, int chance)
    {
        double sum = 0;
        for (uint sequence = 0; sequence < 4000; sequence++)
        {
            int count = InstanceSessionPoe2.BranchCount(own, chance, sequence, 0x1000);
            Assert.InRange(count, own + chance / 100, own + (chance + 99) / 100);
            sum += count;
        }
        Assert.InRange(sum / 4000, own + chance / 100.0 - 0.03, own + chance / 100.0 + 0.03);
    }

    // Enemies 25 cells from the middle of the line, 40 to 80 degrees off it, to both sides.
    static Poe2Monster[] Fan(double middle) => [.. new[] { 1, -1 }.SelectMany(side => new[] { 40, 50, 60, 70, 80 }.Select(a =>
        Still((int)Math.Round(middle + 25 * Math.Cos(a * Math.PI / 180)), 200 + side * (int)Math.Round(25 * Math.Sin(a * Math.PI / 180)))))];

    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    public void Earthshatters_fissure_branches_to_one_side_by_the_chance(int chance)
    {
        if (!Ready) return;
        var s = Fight(Earthshatter, 20, 0, Fan(230));
        s.BonusPlayerStats["surpassing_chance_%_for_fissures_to_branch"] = chance;
        s.Tick(0.2);
        var sides = Hits(s, 1, 5, 10, aim: (50, 0)).Select(h => h.Monster / 5).Distinct().ToList();
        Assert.Equal(chance / 100, sides.Count);
        Assert.Equal(1 + chance / 100, s.EarthenPillars(5));       // a branch ends in a pillar too: the client asks nowhere there whether it is one
    }

    // One monster on the fissure, one 30 degrees to its side, one there on the other; and the pillars at the ends.
    [Theory]
    [InlineData(1, 0, 1)]
    [InlineData(20, 100, 2)]
    [InlineData(20, 200, 3)]
    public void An_additional_fissure_runs_thirty_degrees_to_the_side_and_ends_in_a_pillar_of_its_own(int level, int chance, int fissures)
    {
        if (!Ready) return;
        // The first 100 are the skill's chance, the rest the surpassing one's (the client caps the first).
        var s = Fight(Earthshatter, level, 0, [Still(248, 200), Still(243, 225), Still(243, 175)]).FromAStand();
        s.BonusPlayerStats["skill_additional_fissure_chance_%"] = Math.Min(100, chance);
        s.BonusPlayerStats["surpassing_chance_%_to_create_an_additional_fissure"] = Math.Max(0, chance - 100);
        s.Tick(0.2);
        var hits = Hits(s, 1, 5, 3, aim: (50, 0));
        Assert.Equal(Enumerable.Range(0, fissures), hits.Select(h => h.Monster).Order());
        Assert.All(hits, h => Near(hits[0].Life, h.Life));
        Assert.Equal(fissures, s.EarthenPillars(5));
    }

    // While his clip carries him too each of them ends in its pillar, and the first strikes what stands on its way.
    [Theory]
    [InlineData(0, 1)]
    [InlineData(100, 2)]
    [InlineData(200, 3)]
    public void The_further_fissures_open_also_where_the_clip_has_carried_him(int chance, int fissures)
    {
        if (!Ready) return;
        var s = Fight(Earthshatter, 20, 0, [Still(248, 200)]);
        s.BonusPlayerStats["skill_additional_fissure_chance_%"] = Math.Min(100, chance);
        s.BonusPlayerStats["surpassing_chance_%_to_create_an_additional_fissure"] = Math.Max(0, chance - 100);
        s.Tick(0.2);
        Assert.NotEmpty(Hits(s, 1, 5, 1, aim: (72, 0)));     // nearer than some 62 cells he makes no step
        Assert.True(!PresetWorldPoe2.Clips.HasGlides || s.PlayerCellAt(5).X > 205);
        Assert.Equal(fissures, s.EarthenPillars(5));
    }

    // Beside the end of the further fissure and out of reach of the first one's pillar: only the further pillar's burst comes there.
    [Theory]
    [InlineData(0, 100, 0)]
    [InlineData(100, 0, 0)]
    [InlineData(100, 100, 1)]
    public void The_pillar_of_an_additional_fissure_has_the_aftershock(int chance, int aftershock, int bursts)
    {
        if (!Ready) return;
        var s = Fight(Earthshatter, 20, 0, [Still(240, 235), Still(240, 165)]).FromAStand();
        s.BonusPlayerStats["skill_additional_fissure_chance_%"] = chance;
        s.BonusPlayerStats["your_slam_aftershock_chance_%"] = aftershock;
        s.Tick(0.2);
        Assert.Equal(bursts, Hits(s, 1, 5, 2, aim: (50, 0)).Count);
    }

    [Fact]
    public void A_branchs_pillar_has_the_aftershock()
    {
        if (!Ready) return;
        int Struck(int branch, int aftershock)
        {
            var s = Fight(Earthshatter, 20, 0, Fan(230));
            s.BonusPlayerStats["surpassing_chance_%_for_fissures_to_branch"] = branch;
            s.BonusPlayerStats["your_slam_aftershock_chance_%"] = aftershock;
            s.Tick(0.2);
            return Hits(s, 1, 5, 10, aim: (50, 0)).Count;
        }
        int ofTheFirst = Struck(0, 100) - Struck(0, 0);
        Assert.True(Struck(100, 100) - Struck(100, 0) > ofTheFirst);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(100, 2)]
    public void Volcanic_fissures_additional_fissure_stands_too(int chance, int fissures)
    {
        if (!Ready) return;
        var s = Fight(Volcanic, 20, 0, [Still(240, 200), Still(235, 220)]).FromAStand();
        s.BonusPlayerStats["skill_additional_fissure_chance_%"] = chance;
        s.Tick(0.2);
        Assert.Equal(fissures, Hits(s, 1, 4, 2, aim: (20, 0)).Select(h => h.Monster).Distinct().Count());
        Assert.Equal(fissures, s.MoltenFissures(4));
    }

    [Fact]
    public void A_limit_of_fissures_adds_to_the_fissures_that_stand()
    {
        if (!Ready) return;
        var s = Fight(Volcanic, 20, 0, [Still(215, 200)]);
        s.BonusPlayerStats["attack_speed_+%"] = 400;
        s.BonusPlayerStats["fissure_skills_limit_+"] = 1;
        s.Tick(0.2);
        double t = 1;
        for (int k = 0; k < 11; k++, t += 0.6) Hits(s, t, t + 0.6, 1, aim: (20, 0));
        Assert.Equal(9, s.MoltenFissures(t));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_molten_fissure_hits_each_enemy_once_and_again_when_another_slam_strikes_it(int level)
    {
        if (!Ready) return;
        var s = Fight(Volcanic, level, 0, [Still(215, 200), Still(245, 200)], others: (Earthquake, 1));
        var hits = Hits(s, 1, 4, 2, aim: (20, 0));
        Assert.Equal([0, 1], hits.Select(h => h.Monster));      // 40 cells on from the aim
        Assert.Equal(1, s.MoltenFissures(4));
        // Its own slam does nothing to it: only a further fissure's hits.
        double quake = Hits(Fight(Earthquake, 1, 0, [Still(215, 200), Still(245, 200)]), 1, 3, 2, aim: (12, 0)).Sum(h => h.Life);
        double both = Hits(s, 4, 6, 2, slot: 1, aim: (12, 0)).Sum(h => h.Life);
        Near(quake + hits.Sum(h => h.Life) * ClientNumbers.By(0.3, 0.6), both, 0.03);
        Assert.Equal(0, s.MoltenFissures(hits[0].At + 12.2));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_ninth_molten_fissure_replaces_the_first(int level)
    {
        if (!Ready) return;
        var s = Fight(Volcanic, level, 0, [Still(215, 200)]);
        s.BonusPlayerStats["attack_speed_+%"] = 400;
        s.Tick(0.2);
        double t = 1;
        for (int k = 0; k < 10; k++, t += 0.6) Assert.Single(Hits(s, t, t + 0.6, 1, aim: (20, 0)));
        Assert.Equal(8, s.MoltenFissures(t));
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(1)]
    [InlineData(20)]
    public void Volcanic_fissures_quality_is_a_chance_for_an_aftershock(int level)
    {
        if (!Ready) return;
        int Aftershocks(int quality, double plain)
        {
            var s = Fight(Volcanic, level, quality, [Still(215, 200)]);
            int found = 0;
            for (int k = 0; k < 60; k++)
            {
                var hits = Hits(s, 1 + 3 * k, 4 + 3 * k, 1, aim: (20, 0), step: 1 / 30.0);
                if (hits.Count > 1) { found++; Near(hits[0].Life * ClientNumbers.By(0.3, 0.6), hits[1].Life, 0.03); }
            }
            return found;
        }
        Assert.Equal(0, Aftershocks(0, 0));
        Assert.InRange(Aftershocks(20, 0), 3, 24);      // 20 % of 60
    }
}
