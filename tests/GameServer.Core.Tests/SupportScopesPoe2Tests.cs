using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>What a support's "more" counts for: spell, projectile and area damage reach a skill's damage over time only where its stat set
/// says so; Zenith asks for the mana then too; Pinpoint Critical and Overextend change the critical damage bonus.</summary>
public class SupportScopesPoe2Tests
{
    static InstanceSessionPoe2 World(string effect, string? support, int level) => World([effect], support, level);
    static InstanceSessionPoe2 World(string[] effects, string? support, int level)
    {
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Witch,
            [.. effects.Select((e, slot) => new SavedGem(Gem(e).Hash, level, slot)), .. support is null ? Array.Empty<SavedGem>() : [new SavedGem(Gem(support).Hash, 1, 0, 0)]],
            [Still(225, 200, 100_000_000, level: 1)], random: new Random(1));
        s.PlayerClips = PresetWorldPoe2.Clips;
        s.GroundEffectsEnabled = s.CombatRules = true;
        s.BonusPlayerStats["base_maximum_mana"] = 5000;
        WornStats.Call(s, "ForgetCombatStats");
        s.CombatRandom = new ItemWorldPoe2.Always(0.9999);
        return s;
    }

    // The most damage over time on the monster in the first seconds after the cast, with this share of the mana.
    static double Rate(string effect, string? support, int level, double mana = 1)
    {
        var s = World(effect, support, level);
        s.Tick(0.9);
        s.SetPools(mana: (int)(s.Sheet.MaximumMana * mana));
        Use(s, 1, 1.05, 25, target: effect == "ContagionPlayer" ? 0 : null);
        double most = 0;
        for (double t = 1.05; t < 3; t += 1 / 30.0) { s.SetPools(mana: (int)(s.Sheet.MaximumMana * mana)); s.Tick(t); most = Math.Max(most, s.MonsterSpellDot(0)); }
        Assert.True(most > 0);
        return most;
    }

    // "Supported Spells deal 30% more Damage while you are above 90% of your Maximum Mana": their damage over time as well.
    [Theory]
    [InlineData("ContagionPlayer", 1)]
    [InlineData("ContagionPlayer", 20)]
    [InlineData("SoulExtractionPlayer", 20)]
    public void Zenith_raises_damage_over_time_at_high_mana(string effect, int level)
    {
        if (!Ready) return;
        Assert.Equal(1.3, Rate(effect, "SupportZenithPlayer", level) / Rate(effect, null, level), 0.01);
        Assert.Equal(1, Rate(effect, "SupportZenithPlayer", level, 0.6) / Rate(effect, null, level, 0.6), 0.01);
    }

    // "Supported Skills deal 30% more Area Damage": Soul Extraction's damage over time is area damage, Contagion's is none.
    [Theory]
    [InlineData("ContagionPlayer", 1)]
    [InlineData("SoulExtractionPlayer", 1.3)]
    public void Concentrated_area_raises_only_area_damage_over_time(string effect, double factor)
    {
        if (!Ready) return;
        foreach (int level in new[] { 1, 20 })
            Assert.Equal(factor, Rate(effect, "SupportConcentratedAreaPlayer", level) / Rate(effect, null, level), 0.01);
    }

    [Theory]
    [InlineData("support_slow_cast_spell_damage_+%_final", "Spell", "spell_damage_modifiers_apply_to_skill_dot")]
    [InlineData("support_area_concentrate_area_damage_+%_final", "Area", "is_area_damage")]
    public void A_scoped_more_asks_the_sets_flag(string stat, string type, string flag)
    {
        var m = new SkillModifiers();
        m.SkillTypes.Add(type);
        SupportsPoe2.ApplyStat(m, stat, 30);
        Assert.Equal(1.3, m.OverTimeFactor(DamageType.Chaos, flags: [flag]), 6);
        Assert.Equal(1, m.OverTimeFactor(DamageType.Chaos, flags: []), 6);
    }

    // "30% less Critical Damage Bonus", "30% more Critical Damage Bonus": the whole bonus, 100 % without anything else.
    [Theory]
    [InlineData(10)]
    [InlineData(20)]
    public void Pinpoint_critical_lowers_a_spells_critical_damage(int level)
    {
        if (!Ready) return;
        double Hit(string? support, double roll)
        {
            var s = World("ArcPlayer", support, level);
            s.CombatRandom = new ItemWorldPoe2.Always(roll);
            Use(s, 1, 2.5, 25, target: 0);
            Assert.Equal(roll == 0, s.LastSpellCritical);
            return 100_000_000 - s.MonsterLife(0);
        }
        Assert.Equal(2.0, Hit(null, 0) / Hit(null, 0.9999), 0.15);
        Assert.Equal(1.7 / 2.0, Hit("SupportPinpointCriticalPlayer", 0) / Hit(null, 0), 0.02);
    }

    [Theory]
    [InlineData("SupportPinpointCriticalPlayer", 0.7)]
    [InlineData("SupportOverextendPlayer", 1.3)]
    public void An_attacks_critical_damage_follows_its_support(string support, double factor)
    {
        if (!Ready) return;
        foreach (int level in new[] { 1, 20 })
        {
            int Bonus(string? with) => SkillsEastWorldPoe2.Supported(["ArmourPiercingBoltsAmmoPlayer"], with, level, 1, Still(230, 200)).PlayerAttackCriticalBonus(1, InstanceGemsPoe2.GemSkillId(0));
            Assert.Equal(factor, Bonus(support) / (double)Bonus(null), 0.01);
        }
    }

    // Despair lowers the resistance of its monster while the explosion of that curse strikes it, and is gone after it.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Hexblast_strikes_through_the_curse_it_removes(int level)
    {
        if (!Ready) return;
        (double Lost, int Left) Blast(string curse)
        {
            var s = World(["HexblastPlayer", curse], null, level);
            Use(s, 1, 4, 25, slot: 1);
            Assert.Single(s.MonsterDebuffs(0, 4));
            Use(s, 4, 6, 25, target: 0);
            return (100_000_000 - s.MonsterLife(0), s.MonsterDebuffs(0, 6).Count);
        }
        int lowered = -Gem("DespairPlayer").At(level)!.Combat!.Stat("base_skill_buff_chaos_damage_resistance_%_to_apply");
        Assert.True(lowered > 0);
        var (plain, despair) = (Blast("EnfeeblePlayer"), Blast("DespairPlayer"));
        Assert.Equal((0, 0), (plain.Left, despair.Left));
        Assert.Equal(1 + lowered / 100.0, despair.Lost / plain.Lost, Math.Max(0.03, (1 + lowered / 100.0) / plain.Lost));     // both rounded down: 4 x 1.35 = 5.4 is 5 at level 1
    }
}
