using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

// What supports change of a spell beside its hit: how long what it leaves lies, its damage over time, and what an Empowered spell has.
public class SpellSupportRulesPoe2Tests : SkillSurveyKitPoe2
{
    private const string Longer = "Prolonged Duration II", Lasting = "Persistent Ground I";

    private static object Field(object of, string name) =>
        of.GetType().GetField(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(of)!;

    private static void Fire(InstanceSessionPoe2 s, double at, double until, bool hold = false)
    {
        s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 212, 200), at);
        if (!hold) s.Handle(Release, at + 0.02);
        To(s, at + 0.03, until);
    }

    // How long the first ground of a spell lies.
    private static double GroundSeconds(string skill, string? support, InfusionPoe2? infusion)
    {
        var s = Equipped(skill, support, [], Still(212, 200, Many));
        s.GroundEffectsEnabled = true;
        if (infusion is { } type) _ = s.GainInfusion(type, 2, 0.4).Count();
        if (skill == "Lightning Warp") s.LeaveMonsterLife(0, 100);
        if (skill == "Incinerate") WornStats.Call(s, "GainFuel", 1_000);
        s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 212, 200), 0.5);
        if (skill != "Incinerate") s.Handle(Release, 0.52);     // that is held
        for (double t = 0.53; t < 5; t += Frame)
        {
            s.Tick(t);
            if (s.GroundEffectsNow is [var g, ..]) return g.Ends - t;
        }
        throw new Xunit.Sdk.XunitException("no ground");
    }

    [Theory]
    [InlineData("Ice Nova", InfusionPoe2.Cold)]
    [InlineData("Incinerate", InfusionPoe2.Fire)]
    [InlineData("Lightning Warp", null)]
    public void The_ground_of_a_spell_lasts_longer_once(string skill, InfusionPoe2? infusion)
    {
        if (!HitSupports) return;
        Assert.Equal(8, GroundSeconds(skill, null, infusion), 0.05);
        Assert.Equal(8 * 1.35, GroundSeconds(skill, Longer, infusion), 0.05);
        Assert.Equal(8 * 1.5, GroundSeconds(skill, Lasting, infusion), 0.05);
    }

    [Theory]
    [InlineData("Fungal Terrain")]
    [InlineData("Chayula's Grasp")]
    public void The_hazards_of_a_spell_last_longer_once(string skill)
    {
        if (!HitSupports) return;
        double Lasts(string? support)
        {
            var s = Equipped(skill, support, [], Still(330, 330, Many));
            s.Handle(PresetWorldPoe2.UseAt(First, 13, 0), 0.5);
            s.Handle(Release, 0.52);
            To(s, 0.53, 4);
            var lying = ((System.Collections.IEnumerable)Field(s, "_hazards")).Cast<object>().First();
            return (double)lying.GetType().GetProperty("Lasts")!.GetValue(lying)!;
        }
        Assert.Equal(8, Lasts(null), 6);
        Assert.Equal(8 * 1.35, Lasts(Longer), 6);
    }

    // The spores of a mushroom lie 4 s.
    [Fact]
    public void The_spore_cloud_of_a_mushroom_lasts_longer_once()
    {
        if (!HitSupports) return;
        double Spores(string? support)
        {
            var s = Equipped("Fungal Terrain", support, [], [.. Enumerable.Range(0, 48).Select(k => Still(206 + k % 8 * 6, 185 + k / 8 * 6, Many))]);
            s.Handle(PresetWorldPoe2.UseAt(First, 13, 0), 0.5);
            s.Handle(Release, 0.52);
            for (double t = 0.53; t < 5; t += Frame)
            {
                s.Tick(t);
                if (((System.Collections.IEnumerable)Field(s, "_spellGrounds")).Cast<object>().FirstOrDefault() is { } g)
                    return (double)g.GetType().GetProperty("Until")!.GetValue(g)! - t;
            }
            throw new Xunit.Sdk.XunitException("no spores");
        }
        Assert.Equal(4, Spores(null), 0.05);
        Assert.Equal(4 * 1.35, Spores(Longer), 0.05);
    }

    // combined_spell_all_damage_+%_final has the stat (0x1426d6197) and a damage over time takes that by spell_damage_modifiers_apply_to_skill_dot
    // (0x1426dd22d): Contagion and Essence Drain have the flag, Flame Wall has not.
    [Theory]
    [InlineData("Contagion", 1.3)]
    [InlineData("Essence Drain", 1.3)]
    [InlineData("Flame Wall", 1)]
    public void Zenith_counts_for_the_damage_over_time_of_a_spell(string skill, double times)
    {
        if (!HitSupports) return;
        double Rate(string? support, double mana)
        {
            var s = Equipped(skill, support, [], Still(212, 200, Many));
            s.Arrange("mana", 0.02, "off");
            WornStats.Set(s, "_playerMana", (int)((int)Field(s, "_maximumMana") * mana));
            s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 212, 200), 0.5);
            s.Handle(Release, 0.52);
            double most = 0;
            for (double t = 0.53; t < 3; t += Frame)
            {
                WornStats.Set(s, "_playerMana", (int)((int)Field(s, "_maximumMana") * mana));
                s.Tick(t);
                most = Math.Max(most, s.MonsterSpellDot(0));
            }
            Assert.True(most > 0);
            return most;
        }
        Assert.Equal(times, Rate("Zenith I", 1) / Rate(null, 1), 2);
        Assert.Equal(1, Rate("Zenith I", 0.5) / Rate(null, 0.5), 2);
    }

    // combined_all_area_damage_+%_final and combined_all_projectile_damage_+%_final ask the stat set that deals the damage (is_area_damage,
    // projectile_damage_modifiers_apply_to_skill_dot), not the skill's types.
    [Fact]
    public void More_area_damage_is_for_the_burst_of_Fireball_and_not_for_its_bolt()
    {
        if (!HitSupports) return;
        int[] Hits(string? support, int increased = 0)
        {
            var s = Equipped("Fireball", support, [], Still(212, 200, Many));
            if (increased > 0) s.BonusPlayerStats["area_damage_+%"] = increased;
            WornStats.Call(s, "ForgetCombatStats");
            s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 212, 200), 0.5);
            s.Handle(Release, 0.52);
            var lost = new List<int>();
            var trace = new List<string>();
            s.MonsterTrace = trace.Add;
            To(s, 0.53, 1.5);
            foreach (string line in trace.Where(l => l.StartsWith("lab-hit ", StringComparison.Ordinal)))
            {
                string[] life = line.Split(' ')[^1].Split("->");
                lost.Add(int.Parse(life[0]) - int.Parse(life[1]));
            }
            return [.. lost];
        }
        var (plain, with) = (Hits(null), Hits("Concentrated Area"));
        Assert.Equal(2, plain.Length);
        Assert.Equal(2, with.Length);
        Assert.Equal(1, with[0] / (double)plain[0], 2);
        Assert.Equal(1.3, with[1] / (double)plain[1], 2);
        // The burst has no damage of its own and deals the bolt's, with the player's area damage.
        var increased = Hits(null, 100);
        Assert.Equal(plain[0], increased[0]);
        Assert.InRange(increased[1] / (double)plain[1], 1.5, 2);
    }

    [Theory]
    [InlineData("Essence Drain", "Heavy Projectiles I", 1.1)]
    [InlineData("Essence Drain", "Heavy Projectiles II", 1.15)]
    [InlineData("Contagion", "Concentrated Area", 0)]
    public void A_projectile_or_area_more_is_not_for_a_damage_over_time_without_its_flag(string skill, string support, double hit)
    {
        if (!HitSupports) return;
        (double Rate, double Hit) Dealt(string? with)
        {
            var s = Equipped(skill, with, [], Still(212, 200, Many));
            s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 212, 200), 0.5);
            s.Handle(Release, 0.52);
            double rate = 0;
            int most = 0;
            for (double t = 0.53; t < 3; t += Frame)
            {
                int before = s.MonsterLife(0);
                s.Tick(t);
                most = Math.Max(most, before - s.MonsterLife(0));
                rate = Math.Max(rate, s.MonsterSpellDot(0));
            }
            Assert.True(rate > 0);
            return (rate, most);
        }
        var (plain, supported) = (Dealt(null), Dealt(support));
        Assert.Equal(1, supported.Rate / plain.Rate, 2);
        if (hit > 0) Assert.Equal(hit, supported.Hit / plain.Hit, 0.02);
    }

    // Rakiata's Flow asks is_empowered_skill (0x142742480), whatever the skill is; Unleash empowers "the next Repeatable Spell you cast".
    [Fact]
    public void Rakiatas_Flow_turns_the_resistance_for_a_spell_that_Unleash_empowers()
    {
        if (!HitSupports || !PresetWorldPoe2.Clips.HasRepeatZones) return;
        double[] Hits(string? support, bool readied)
        {
            var staff = UnleashPoe2Tests.World("IceNovaPlayer").SavedItems.Single(i => i.TypeHash == PresetWorldPoe2.Items[UnleashPoe2Tests.Roaring].Hash);
            List<SavedGem> gems = [new(GemNamed("Ice Nova").Hash, 20, 0)];
            if (support is not null) gems.Add(new(GemNamed(support).Hash, 1, 0, 0));
            var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Sorceress, gems, [Still(204, 200, Many)], random: new ItemWorldPoe2.Always(0.9999), items: [staff]);
            s.PlayerClips = PresetWorldPoe2.Clips;
            s.Arrange("wear", 0.005, UnleashPoe2Tests.Chiming);     // put on anew: the staff's skill comes with that
            s.Arrange("wear", 0.006, "restore");
            (s.CombatRules, s.CombatRandom) = (true, new ItemWorldPoe2.Always(0.9999));
            s.Arrange("mana", 0.01, "on");
            _ = ((IEnumerable<byte[]>)WornStats.Call(s, "ExposeMonster", 0, 60.0, 0.45, 30, "exposure_elemental", 0u, 0)!).Count();   // -30 %
            if (readied) Assert.True(UnleashPoe2Tests.Unleash(s, 1, 2));
            return [.. UnleashPoe2Tests.Hits(s, 2, 5)];
        }
        double plain = Assert.Single(Hits(null, false));
        Assert.Equal(plain, Assert.Single(Hits("Rakiata's Flow", false)), 1.01);
        Assert.All(Hits(null, true), h => Assert.Equal(1, h / plain, 0.05));
        var turned = Hits("Rakiata's Flow", true);
        Assert.Equal(3, turned.Length);
        Assert.All(turned, h => Assert.Equal(0.7 / 1.3, h / plain, 0.05));
    }
}
