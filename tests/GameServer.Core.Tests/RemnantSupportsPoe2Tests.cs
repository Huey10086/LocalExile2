using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit;

namespace GameServer.Core.Tests;

// The supports of remnants, of offerings, and Second Wind III (InstanceSessionPoe2.Infusions.cs, .MinionSkills.cs, .Cooldowns.cs).
public class RemnantSupportsPoe2Tests : SkillSurveyKitPoe2
{
    [Theory]
    [InlineData("Remnant Potency", 1.25)]
    [InlineData("Remnant Resonance", 1.4)]
    public void Remnants_give_more_with_increased_effect(string support, double more)
    {
        if (!HitSupports) return;
        double life = GemNamed("Life Remnants").At(20)!.Combat!.Sets![0].Stats["life_remnants_gain_per_globe"],
            mana = GemNamed("Mana Remnants").At(20)!.Combat!.Sets![0].Stats["mana_remnants_mana_gain_per_globe"];
        double Of(string? with, string left) => Gained(Remnant(with, 1, left), 8, left == "LeaveManaRemnant");
        Assert.InRange(Of(null, "LeaveLifeRemnant"), life, life + 20);
        Assert.InRange(Of(null, "LeaveManaRemnant"), mana, mana + 20);
        Assert.InRange(Of(support, "LeaveLifeRemnant") - Of(null, "LeaveLifeRemnant"), life * (more - 1) - 1.5, life * (more - 1) + 1.5);
        Assert.InRange(Of(support, "LeaveManaRemnant") - Of(null, "LeaveManaRemnant"), mana * (more - 1) - 1.5, mana * (more - 1) + 1.5);
        SupportProof.Of(support, "remnant_effect_+%");
    }

    [Fact]
    public void Remnant_Resonance_gives_five_seconds_after_the_remnant_is_collected()
    {
        if (!HitSupports) return;
        var s = Remnant("Remnant Resonance", 1);
        Assert.Single(s.Remnants);
        double early = Gained(s, 1.2, false);
        Assert.Empty(s.Remnants);           // collected at once
        Assert.True(early < 50, $"{early}");
        double given = double.NaN;
        for (double t = 1.2; t < 8 && double.IsNaN(given); t += Frame) { int was = s.PlayerLife; s.Tick(t); if (s.PlayerLife - was > 300) given = t; }
        Assert.InRange(given, 5.95, 6.15);
        SupportProof.Of("Remnant Resonance", "remnant_delay_X_ms");
    }

    // The player and a minion in the Presence, both hurt, and an infusion of Frost Bomb: who has what after each remnant.
    [Fact]
    public void Selfless_Remnants_give_to_the_minions_in_the_Presence_and_not_to_the_player()
    {
        if (!HitSupports) return;
        const int Hurt = 100;
        double gain = GemNamed("Life Remnants").At(20)!.Combat!.Sets![0].Stats["life_remnants_gain_per_globe"];
        (int Player, int Minion, int Infusions) Of(string? with, int presence = 0)
        {
            var s = Equipped("Life Remnants", with, ["Skeletal Warrior"], Still(201, 200, Many));
            foreach (string stat in new[] { "life_regeneration_rate_+%", "minion_life_regeneration_rate_per_minute_%" }) s.BonusPlayerStats[stat] = -1000;
            if (presence != 0) s.BonusPlayerStats["presence_area_+%"] = presence;
            s.Tick(0.6);
            uint id = s.MinionIds[0];
            object minion = WornStats.Call(s, "FindMinion", id)!;
            var life = minion.GetType().GetField("Life")!;
            int most = (int)life.GetValue(minion)! - Hurt;
            life.SetValue(minion, Hurt);
            s.SetPools(life: Hurt);
            s.ChargeRandom = new Fixed(99);
            WornStats.Call(s, "LeaveLifeRemnant", 0, 1.0);
            s.LeaveInfusion(InfusionPoe2.Cold, (201, 200), InstanceGemsPoe2.GemSkillId(0), 1);
            s.Tick(1.03);
            Assert.Empty(s.Remnants);
            int gained = s.MinionLife(id)!.Value - Hurt;
            Assert.True(most > gain, $"a minion of {most}");      // it has room for the whole gain
            return (s.PlayerLife - Hurt, gained, s.Infusions(InfusionPoe2.Cold));
        }
        var (plain, with) = (Of(null), Of("Selfless Remnants"));
        Assert.True(plain.Player >= 50, $"{plain}");
        Assert.Equal((0, 1), (plain.Minion, plain.Infusions));
        Assert.Equal((0, 0), (with.Player, with.Infusions));
        Assert.Equal(gain, with.Minion);
        Assert.Equal((0, 0, 0), Of("Selfless Remnants", -100));     // no minion in the Presence: nobody has it
        SupportProof.Of("Selfless Remnants", "remnants_affect_allies_in_presence_instead");
    }

    // The whole way from the key: Frost Bomb bursts about four seconds after its cast; what it leaves is collected from any distance
    // (infusions_have_infinite_pickup_range), so the player has it at once.
    [Theory]
    [InlineData(null, 0, 0, 1)]
    [InlineData("Abundant Remnants I", 24, 0, 2)]
    [InlineData("Abundant Remnants I", 25, 0, 1)]
    [InlineData("Abundant Remnants II", 34, 0, 2)]
    [InlineData("Abundant Remnants II", 35, 0, 1)]
    [InlineData("Remnant Resonance", 0, 5, 1)]
    [InlineData("Selfless Remnants", 0, 0, 0)]
    public void Frost_Bombs_remnants_are_supported(string? support, int roll, double delay, int infusions)
    {
        if (!HitSupports) return;
        double First(string? with, out int most)
        {
            var s = Armed("Frost Bomb", with);
            s.ChargeRandom = new Fixed(roll);
            most = 0;
            double first = double.NaN;
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 30, 0), 0.5);
            s.Handle(Release, 0.52);
            for (double t = 0.53; t < 12; t += Frame)
            {
                s.Tick(t);
                most = Math.Max(most, s.Infusions(InfusionPoe2.Cold));
                if (most > 0 && double.IsNaN(first)) first = t;
            }
            return first;
        }
        double plain = First(null, out int one), at = First(support, out int count);
        Assert.Equal((1, infusions), (one, count));
        if (infusions == 0) Assert.True(double.IsNaN(at));
        else Assert.InRange(at - plain, delay - 0.05, delay + 0.05);
    }

    // A critical hit on a shocked enemy leaves the Mana Remnant, and the player is put beside it with little mana left: what comes at once, and when.
    [Theory]
    [InlineData(null, 1, 0)]
    [InlineData("Remnant Potency", 1.25, 0)]
    [InlineData("Remnant Resonance", 1.4, 5)]
    public void A_mana_remnant_of_a_critical_hit_gives_its_mana(string? support, double more, double delay)
    {
        if (!HitSupports) return;
        var s = Equipped("Mana Remnants:4", support, ["Lightning Arrow:1"], Still(218, 200, Many));
        s.Arrange("wear", 0.02, BestFor(GemNamed("Lightning Arrow"))!);
        s.Arrange("mana", 0.02, "off");
        s.BonusPlayerStats["mana_regeneration_rate_+%"] = -1000;
        s.CombatRandom = new Middle(0);       // every hit is a critical one
        Run(s, 0.03, 0.5);
        if (!((System.Collections.IEnumerable)s.Arrange("active", 0.5).Result.Data!).Cast<object>().Any(n => $"{n}".Contains("Mana Remnants")))
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 0, 0), 0.5);
        Run(s, 0.51, 1);
        Assert.True(s.Arrange("afflict", 1, "shocked", "1").Result.Ok);
        s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(1), s.MonsterId(0), 218, 200), 1.1);
        s.Handle(Release, 1.12);
        for (double t = 1.13; t < 3 && s.Remnants.Count == 0; t += Frame) s.Tick(t);
        Assert.Equal((218, 200), Assert.Single(s.Remnants));
        Run(s, 3, 3.2);
        Assert.True(s.Arrange("spend", 3.2, "to", "20%").Result.Ok);
        Assert.True(s.Arrange("tp", 3.2, "216", "202").Result.Ok);
        int before = s.PlayerMana;
        double given = double.NaN;
        for (double t = 3.21; t < 10; t += Frame) { s.Tick(t); if (double.IsNaN(given) && s.PlayerMana != before) given = t; }
        double mana = GemNamed("Mana Remnants").At(4)!.Combat!.Sets![0].Stats["mana_remnants_mana_gain_per_globe"];
        Assert.Equal((int)(mana * more + 0.5), s.PlayerMana - before);
        Assert.InRange(given, 3.2 + delay, 3.3 + delay);
    }

    static void Run(InstanceSessionPoe2 s, double from, double to) { for (double t = from; t < to; t += Frame) s.Tick(t); }

    // Snap's remnant lies where the frozen enemy was (dead of it: a living body on the remnant is reached from further off).
    [Theory]
    [InlineData("Harmonic Remnants I", 5, 6)]
    [InlineData("Harmonic Remnants II", 6, 7)]
    public void Snaps_remnant_is_collected_from_further_away(string support, int reached, int past)
    {
        if (!HitSupports) return;
        int Collected(string? with, int cells)
        {
            var s = Armed("Snap", with, life: 1);
            InfusionsPoe2Tests.Afflict(s, 0, "FrozenUntil", 9);
            PutPlayer(s, 180, 200, 0.45);
            Strike(s, 0.5, 2.5);
            Assert.True(s.MonsterLife(0) <= 0);
            var at = Assert.Single(s.Remnants);
            PutPlayer(s, at.X - cells, at.Y, 2.55);
            s.Tick(2.6);
            Assert.Equal(1, s.Remnants.Count + s.Infusions(InfusionPoe2.Cold));
            return s.Infusions(InfusionPoe2.Cold);
        }
        Assert.Equal((1, 0, 1, 0), (Collected(null, 4), Collected(null, reached), Collected(support, reached), Collected(support, past)));
    }

    [Theory]
    [InlineData("Harmonic Remnants I", 5, 6)]     // 4 cells × 1.4 = 5.6
    [InlineData("Harmonic Remnants II", 6, 7)]    // 6.4
    public void Harmonic_Remnants_are_collected_from_further_away(string support, int reached, int past)
    {
        if (!HitSupports) return;
        int Left(string? with, int cells) { var s = Remnant(with, cells); s.Tick(1.05); return s.Remnants.Count; }
        Assert.Equal((1, 0, 1), (Left(null, reached), Left(support, reached), Left(support, past)));
        SupportProof.Of(support, "remnant_pickup_range_+%");
    }

    [Theory]
    [InlineData("Abundant Remnants I", 25)]
    [InlineData("Abundant Remnants II", 35)]
    public void Abundant_Remnants_leave_another_one_by_their_chance(string support, int chance)
    {
        if (!HitSupports) return;
        Assert.Equal((1, 2, 1), (Remnant(null, 30, roll: 0).Remnants.Count, Remnant(support, 30, roll: (chance - 0.5) / 100).Remnants.Count,
            Remnant(support, 30, roll: (chance + 0.5) / 100).Remnants.Count));
        SupportProof.Of(support, "chance_%_to_create_additional_remnant");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Rip_leaves_a_blood_remnant_at_the_killing_blow_on_a_bleeding_enemy(bool bleeding)
    {
        if (!HitSupports) return;
        var s = Armed("Mace Strike", "Rip", life: 50);
        s.BonusPlayerStats["life_regeneration_rate_per_minute_%"] = 60;
        for (double t = 0.45; t < 0.5; t += Frame) s.Tick(t);
        if (bleeding) WornStats.Call(s, "SpellAddDot", 0, "bleeding", 0.01, 60.0, 0.49, "bleeding");
        double hit = Strike(s, 0.5, 3, _ => s.MonsterLife(0) <= 0);
        Assert.True(s.MonsterLife(0) <= 0);
        Assert.Equal(bleeding ? 1 : 0, s.Remnants.Count);
        if (!bleeding) return;
        var at = s.Remnants[0];
        Assert.True(Math.Sqrt(Math.Pow(at.X - 205, 2) + Math.Pow(at.Y - 200, 2)) <= InstanceSessionPoe2.AreaCells(15) + 1);
        int Rate() => ((Dictionary<string, int>)WornStats.Call(s, "PlayerStatBag")!).GetValueOrDefault("life_regeneration_rate_+%");
        int plain = Rate();
        s.SetPools(life: Maximum(s, "_maximumLife") / 4);
        double Regenerates(double from) { int was = s.PlayerLife; for (double t = from; t < from + 2; t += Frame) s.Tick(t); return s.PlayerLife - was; }
        double before = Regenerates(hit + 0.1);
        PutPlayer(s, at.X, at.Y, hit + 2.2);
        s.Tick(hit + 2.25);
        Assert.Empty(s.Remnants);
        Assert.Equal(plain + 10, Rate());
        Assert.Equal(1.1, Regenerates(hit + 2.3) / before, 1);
        for (double t = hit + 4.3; t < hit + 10.2; t += Frame) s.Tick(t);
        Assert.Equal(plain + 10, Rate());
        s.Tick(hit + 10.35);
        Assert.Equal(plain, Rate());
        SupportProof.Of("Rip", "create_life_remnant_on_melee_kill_bleeding_enemy_%", "rip_support_life_remnant_creation_radius", "rip_support_buff_base_duration", "rip_support_life_regeneration_rate_+%");
    }

    [Fact]
    public void Rips_remnant_lies_eight_seconds()
    {
        if (!HitSupports) return;
        var s = Armed("Mace Strike", "Rip", life: 50);
        WornStats.Call(s, "SpellAddDot", 0, "bleeding", 0.01, 60.0, 0.49, "bleeding");
        double hit = Strike(s, 0.5, 3, _ => s.MonsterLife(0) <= 0);
        PutPlayer(s, 240, 240, hit + 0.05);
        for (double t = hit + 0.1; t < hit + 7.9; t += Frame) s.Tick(t);
        Assert.Single(s.Remnants);
        s.Tick(hit + 8.1);
        Assert.Empty(s.Remnants);
        SupportProof.Of("Rip", "base_remnant_duration_ms");
    }

    [Theory]
    [InlineData(null, 1, 77, 0)]
    [InlineData("Sacrificial Offering", 1, 100, 0)]
    [InlineData("Danse Macabre", 1, 77, 0)]                  // no second skeleton: nothing of the support
    [InlineData("Danse Macabre", 2, 100, 0)]
    public void Offerings_grant_a_stronger_buff(string? support, int skeletons, int more, int left)
    {
        if (!HitSupports) return;
        Assert.Equal(77, GemNamed("Soul Offering").At(20)!.Combat!.Stat("power_offering_buff_spell_damage_+%"));
        var s = Equipped("Soul Offering", support, ["Ice Nova"], Still(205, 200, Many));
        for (int k = 0; k < skeletons; k++)
            foreach (var _ in (IEnumerable<byte[]>)WornStats.Call(s, "SpawnMinion", PresetWorldPoe2.Minion("Metadata/Monsters/Skeletons/PlayerSummoned/SkeletonWarriorPlayerSummoned", 20),
                (195, 195 + 2 * k), double.PositiveInfinity, InstanceGemsPoe2.GemSkillId(5), 10, 0.45, null, false)!) { }
        s.SetPools(life: 1000);
        s.Arrange("mana", 0.46, "off");
        int plain = s.OfferedSpellDamage(0.5);
        s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 0, 0), 0.5);
        s.Handle(Release, 0.52);
        Assert.Equal(0, plain);
        Assert.Equal(0, s.OfferedSpellDamage(0.6));
        s.Tick(2);                                                        // the cast's contact
        Assert.Equal(more, s.OfferedSpellDamage(2));
        Assert.Equal(left + (support == "Danse Macabre" ? 0 : skeletons - 1), s.MinionsOf(InstanceGemsPoe2.GemSkillId(5)).Count);
        Assert.Equal(support == "Sacrificial Offering" ? 850 : 1000, s.PlayerLife);
        if (support == "Sacrificial Offering") SupportProof.Of(support, "offering_spells_effect_+%", "sacrifice_%_life_on_skill_use");
        if (skeletons == 2) SupportProof.Of("Danse Macabre", "offering_spells_effect_+%_if_consumed_additional_skeleton", "skill_offering_targets_an_additional_skeleton");
    }

    // Frost Bomb's cooldown, 1 % of maximum life a second of it.
    [Fact]
    public void Second_Wind_III_recovers_life_by_the_cooldown()
    {
        if (!HitSupports) return;
        double seconds = GemNamed("Frost Bomb").At(20)!.Combat!.CooldownMs / 1000.0;
        Assert.True(seconds > 1);
        double Most(string? with)
        {
            var s = Armed("Frost Bomb", with);
            s.SetPools(life: Maximum(s, "_maximumLife") / 2);
            int most = 0, was = s.PlayerLife;
            Strike(s, 0.5, 2.5, _ => { most = Math.Max(most, s.PlayerLife - was); was = s.PlayerLife; return false; });
            return most / (double)Maximum(s, "_maximumLife") * 100;
        }
        Assert.InRange(Most("Second Wind III") - Most(null), seconds - 0.2, seconds + 0.2);
        SupportProof.Of("Second Wind III", "restore_%_life_on_skill_use_per_1000_ms_cooldown");
    }
}
