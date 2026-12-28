using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

// Atziri's Allure, Kalisa's Crescendo, Hayoxi's Fulmination and Doedre's Undoing (InstanceSessionPoe2.LineageCurses.cs).
public class SupportLineageCursesPoe2Tests(Xunit.Abstractions.ITestOutputHelper output) : SkillSurveyKitPoe2
{
    // Uses the curse of the slot on a place; the time at which its curse is on the monster or its ground lies.
    static double Curses(InstanceSessionPoe2 s, double at, int i = 0, byte slot = 0, int x = 205)
    {
        int had = s.MonsterDebuffs(i, at).Count, zones = s.CurseZones;
        s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(slot), x - 200, 0), at);
        s.Handle(Release, at + 0.02);
        for (double t = at + 0.03; t < at + 6; t += 0.01) { s.Tick(t); if (s.CurseZones > zones || s.MonsterDebuffs(i, t).Count != had) return t; }
        return double.NaN;
    }

    [Theory]
    [InlineData("Despair", InstanceSessionPoe2.DespairCurse, "base_skill_buff_chaos_damage_resistance_%_to_apply", 1)]
    [InlineData("Despair", InstanceSessionPoe2.DespairCurse, "base_skill_buff_chaos_damage_resistance_%_to_apply", 20)]
    [InlineData("Enfeeble", InstanceSessionPoe2.EnfeebleCurse, "base_skill_buff_damage_+%_final_to_apply", 20)]
    [InlineData("Vulnerability", InstanceSessionPoe2.VulnerabilityCurse, "base_skill_buff_total_armour_-_to_grant", 20)]
    public void Atziris_Allure_curses_the_player_too(string curse, string buff, string stat, int level)
    {
        if (!HitSupports) return;
        var combat = GemNamed(curse).At(level)!.Combat!;
        foreach (string? with in new[] { null, "Atziri's Allure" })
        {
            var s = Equipped($"{curse}:{level}", with, [], Still(205, 200, Many) with { Level = 10 });
            double landed = Curses(s, 0.5), lasts = combat.Stat("base_skill_effect_duration", 0) / 1000.0;
            Assert.Single(s.MonsterDebuffs(0, landed));
            if (with is null) { Assert.Empty(s.PlayerCurses(landed + 0.1)); continue; }
            Assert.Equal([buff], s.PlayerCurses(landed + 0.1));
            var held = (Dictionary<string, (bool Curse, IReadOnlyList<(string Stat, int Value)> Stats)>)Hidden(s, "_playerDebuffs")!;
            Assert.Equal(combat.Stat(stat), held[buff].Stats[0].Value);
            To(s, landed + 0.1, landed + lasts - 0.1);
            Assert.NotEmpty(s.PlayerCurses(landed + lasts - 0.1));
            To(s, landed + lasts - 0.1, landed + lasts + 0.1);
            Assert.Empty(s.PlayerCurses(landed + lasts + 0.1));
        }
        SupportProof.Of("Atziri's Allure", "curses_reflected_to_self");
    }

    [Theory]
    [InlineData(null, 1, 0)]
    [InlineData("Atziri's Allure", 2, 1)]
    public void Atziris_Allure_ignores_the_curse_limit(string? with, int curses, int onPlayer)
    {
        if (!HitSupports) return;
        // The supported curse after another, and another after it.
        foreach (byte first in new byte[] { 0, 1 })
        {
            var s = Equipped("Despair", with, ["Enfeeble"], Still(205, 200, Many));
            double landed = double.NaN;
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(first), 5, 0), 0.5);
            s.Handle(Release, 0.52);
            To(s, 0.53, 3.5);
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId((byte)(1 - first)), 5, 0), 3.5);
            s.Handle(Release, 3.52);
            To(s, 3.53, landed = 6.5);
            Assert.Equal(curses, s.MonsterDebuffs(0, landed).Count);
            Assert.Equal(onPlayer, s.PlayerCurses(landed).Count);
        }
        SupportProof.Of("Atziri's Allure", "curse_ignores_curse_limit");
    }

    [Theory]
    [InlineData(null, 1)]
    [InlineData("Kalisa's Crescendo", 1)]
    [InlineData("Kalisa's Crescendo", 20)]
    public void Kalisas_Crescendo_pacifies_at_the_end_of_the_curse(string? with, int level)
    {
        if (!HitSupports || Attacker.Value is not { Attack: { } attack } z) return;
        var s = Equipped($"Despair:{level}", with, [], z with { Level = 10, Object = z.Object with { GridX = 205, GridY = 200, Life = Many } });
        double lasts = GemNamed("Despair").At(level)!.Combat!.Stat("base_skill_effect_duration", 0) / 1000.0;
        // Whether a hit of the monster's, which nothing avoids, takes life.
        bool Hurts(double t)
        {
            s.Arrange("heal", t);
            int before = s.PlayerLife + s.PlayerEnergyShield;
            _ = ((IEnumerable<byte[]>)WornStats.Call(s, "DamagePlayer", attack, t, 0, false)!).Count();
            return s.PlayerLife + s.PlayerEnergyShield < before;
        }
        double landed = Curses(s, 0.5), begins = landed + lasts * 0.7;
        To(s, landed, begins - 0.1);
        Assert.Equal((false, true), (s.MonsterPacified(0), Hurts(begins - 0.1)));
        To(s, begins - 0.1, begins + 0.1);
        Assert.Equal((with is not null, with is null), (s.MonsterPacified(0), Hurts(begins + 0.1)));
        To(s, begins + 0.1, landed + lasts - 0.1);
        Assert.Equal(with is not null, s.MonsterPacified(0));
        To(s, landed + lasts - 0.1, landed + lasts + 0.1);
        Assert.Equal((false, true), (s.MonsterPacified(0), Hurts(landed + lasts + 0.1)));
        // Eight seconds free of it: the last part of the next curse does nothing until they are over.
        double free = landed + lasts + 8, again = Curses(s, landed + lasts + 0.2), final = again + lasts * 0.7;
        output.WriteLine($"{with} {level}: ends {landed + lasts:0.00}, free until {free:0.00}, next final part from {final:0.00}");
        To(s, again, Math.Max(free, final) - 0.1);
        Assert.False(s.MonsterPacified(0));
        To(s, Math.Max(free, final) - 0.1, Math.Max(free, final) + 0.1);
        Assert.Equal(with is not null, s.MonsterPacified(0));
        SupportProof.Of("Kalisa's Crescendo", "curse_pacify_for_final_%_of_duration", "apply_unaffected_by_pacifying_curses_for_x_ms_on_curse_expiry");
    }

    [Theory]
    [InlineData("Despair", 1)]
    [InlineData("Despair", 20)]
    [InlineData("Flammability", 20)]
    [InlineData("Elemental Weakness", 20)]
    [InlineData("Enfeeble", 20)]
    public void Hayoxis_Fulmination_erupts_after_seven_seconds(string curse, int level)
    {
        if (!HitSupports) return;
        var annihilation = PresetWorldPoe2.Gems.Triggered("SupportTriggeredAnnihilationPlayer")!;
        var (least, most) = annihilation.At(level)!.Combat!.Sets![0].Damage["physical"];
        double lasts = GemNamed(curse).At(level)!.Combat!.Stat("base_skill_effect_duration", 0) / 1000.0;
        List<(double At, int Lost)> Hits(string with)
        {
            // One in the middle, one outside the column's radius but on the ground when it is wide.
            var s = Equipped($"{curse}:{level}", with, [], Still(205, 200, Many) with { Level = 10 }, Still(205 + (int)InstanceSessionPoe2.AreaCells(17) + 8, 200, Many) with { Level = 10 });
            Tell(s, ("skill_effect_duration_+%", 100));
            var hits = new List<(double, int)>();
            double landed = Curses(s, 0.5);
            Assert.Equal(1, s.CurseZones);
            for (double t = landed; t < landed + 11; t += Frame)
            {
                int life = s.MonsterLife(0);
                s.Tick(t);
                if (s.MonsterLife(0) < life) hits.Add((t - landed, life - s.MonsterLife(0)));
            }
            Assert.Equal(Many, s.MonsterLife(1));
            return hits;
        }
        Assert.Empty(Hits("Cursed Ground"));
        var hits = Hits("Hayoxi's Fulmination");
        output.WriteLine($"{curse} {level}: {least}-{most}, lasts {lasts}: {string.Join(" ", hits.Select(h => $"{h.At:0.00}:{h.Lost}"))}");
        Assert.Equal(6, hits.Count);
        Assert.InRange(hits[0].At, 6.98, 7.05);
        // Each is seen at the first tick after it.
        for (int k = 1; k < 6; k++) Assert.InRange(hits[k].At - hits[0].At, k * 2 / 6.0 - Frame - 1e-6, k * 2 / 6.0 + Frame + 1e-6);
        // The types: what the curse takes off their resistance is on top.
        double more = curse switch
        {
            "Despair" => 1 - GemNamed(curse).At(level)!.Combat!.Stat("base_skill_buff_chaos_damage_resistance_%_to_apply") / 100.0,
            "Flammability" => 1 - GemNamed(curse).At(level)!.Combat!.Stat("base_skill_buff_fire_damage_resistance_%_to_apply") / 100.0,
            "Elemental Weakness" => 1 - GemNamed(curse).At(level)!.Combat!.Stat("base_skill_buff_all_elements_resistance_%_to_apply") / 100.0,
            _ => 1,
        };
        Assert.All(hits, h => Assert.InRange(h.Lost, (least + most) / 2.0 * more * 0.97 - 2, (least + most) / 2.0 * more * 1.03 + 2));
        SupportProof.Of("Hayoxi's Fulmination", "trigger_from_hayhoxis_binding_after_x_ms", "curse_apply_as_curse_zone", "maximum_curse_zones_allowed");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Doedres_Undoing_sends_toads_from_its_ground(int level)
    {
        if (!HitSupports) return;
        var frog = PresetWorldPoe2.Gems.Triggered("ChaosFrogExplosionPlayer")!;
        var (least, most) = frog.At(level)!.Combat!.Sets![0].Damage["chaos"];
        InstanceSessionPoe2 World(string with, int x) => Equipped($"Enfeeble:{level}", with, [], Still(x, 200, Many) with { Level = 10 });
        double lasts = GemNamed("Enfeeble").At(level)!.Combat!.Stat("base_skill_effect_duration", 0) / 1000.0;
        // Nobody near: one every quarter of a second, four in all, and they go with the ground.
        var alone = World("Doedre's Undoing", 900);
        double lies = Curses(alone, 0.5);
        foreach (var (after, toads) in new[] { (0.2, 0), (0.3, 1), (0.55, 2), (0.8, 3), (1.05, 4), (3.0, 4) })
        {
            for (double t = lies + (after < 0.3 ? 0.01 : after - 0.25); t < lies + after; t += 0.01) alone.Tick(t);
            Assert.Equal(toads, alone.Witchtoads());
        }
        To(alone, lies + 3, lies + lasts + 0.3);
        Assert.Equal((0, 0), (alone.CurseZones, alone.Witchtoads()));
        // An enemy on the ground: each toad that leaps at it deals the explosion once and is gone, and others come.
        List<int> Lost(string with)
        {
            var s = World(with, 205);
            var lost = new List<int>();
            double from = Curses(s, 0.5);
            for (double t = from; t < from + 5; t += Frame)
            {
                int life = s.MonsterLife(0);
                s.Tick(t);
                Assert.True(s.Witchtoads() <= 4);
                if (s.MonsterLife(0) < life) lost.Add(life - s.MonsterLife(0));
            }
            return lost;
        }
        Assert.Empty(Lost("Cursed Ground"));
        var hits = Lost("Doedre's Undoing");
        output.WriteLine($"{level}: {least}-{most}: {string.Join(" ", hits)}");
        double mean = (least + most) / 2.0;
        Assert.True(hits.Count > 4);
        Assert.All(hits, h => Assert.InRange(h / mean, Math.Round(h / mean) * 0.97 - 1 / mean, Math.Round(h / mean) * 1.03 + 1 / mean));    // one or several at a time
        SupportProof.Of("Doedre's Undoing", "spawn_doedre_toads_on_cursed_ground", "max_toads_per_doedre_cursed_ground", "doedre_cursed_ground_toad_spawn_interval_ms",
            "curse_apply_as_curse_zone", "maximum_curse_zones_allowed");
    }
}
