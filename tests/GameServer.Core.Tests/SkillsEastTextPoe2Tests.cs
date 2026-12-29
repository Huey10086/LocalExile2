using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>What the audit of the marks found unproven of the Ranger's and Huntress' first skills: each part of the text for itself, by its amount
/// and not only by how it grows, at the first and last level.</summary>
public class SkillsEastTextPoe2Tests(SkillsEastTextPoe2Tests.PlainBlows plainBlows) : IClassFixture<SkillsEastTextPoe2Tests.PlainBlows>
{
    /// <summary>The damage of the plain blows struck so far, by skill, set, level and seed: of this class alone, given to each of its tests.</summary>
    public sealed class PlainBlows { internal System.Collections.Concurrent.ConcurrentDictionary<(string, int, int, int), double> Struck { get; } = new(); }

    const string Electro = "ElectrocutingArrowPlayer", Escape = "EscapeShotPlayer", Fragment = "EscapeShotIceFragmentPlayer", Spear = "LightningSpearPlayer",
        Fangs = "FangsOfFrostPlayer", Disengage = "DisengagePlayer", Poison = "PoisonBurstArrowPlayer";

    // The fight in which this stat set strikes the monster `Struck`.
    sealed record Scene((int X, int Y)[] At, int Struck, bool Parried = false, bool Last = false);
    static Scene Of(string id, int set) => (id, set) switch
    {
        (Electro or Poison or Escape, 0) => new([(208, 200)], 0),
        (Spear, 0) => new([(225, 200)], 0),
        (Spear, 1) => new([(225, 200), (225, 215)], 1),
        (Fangs, 0) => new([(205, 200)], 0),
        (Fangs, 1) => new([(205, 200), (205, 218)], 1, true),
        (Disengage, 0) => new([(205, 200)], 0),
        (Disengage, 1) => new([(205, 200), (205, 216)], 1, true),      // beside the cone of its blow
        _ => throw new ArgumentOutOfRangeException(nameof(id)),
    };

    static (InstanceSessionPoe2 S, double Damage) Strike(string id, int set, int level, int seed, Action<InstanceSessionPoe2>? before = null, bool blowOnly = false)
    {
        var scene = Of(id, set);
        var s = Weighed(InFight(id, level, seed, [.. scene.At.Select(c => Still(c.X, c.Y))]));
        if (scene.Parried) Parry(s, 0, 1, 5);
        before?.Invoke(s);
        double struck = 0;
        // No longer than to the blow: the next would change what it left on the monster.
        Use(s, 1, 3, target: 0, each: _ => { if (struck == 0) struck = Many - s.MonsterLife(scene.Struck); }, enough: () => blowOnly && struck != 0);
        Assert.True(struck > 0, $"{id} set {set} struck nothing");
        return (s, struck);
    }

    // The damage of the blow alone. What comes after it is not asked, so it is not played; and the plain fight of a seed, which several tests ask for, is played once.
    double Blow(string id, int set, int level, int seed, Action<InstanceSessionPoe2>? before = null)
    {
        if (before is not null) return Strike(id, set, level, seed, before, blowOnly: true).Damage;
        if (seed <= 0) return Strike(id, set, level, seed, blowOnly: true).Damage;          // Mean looks whether the middle dice are asked
        return plainBlows.Struck.GetOrAdd((id, set, level, seed), _ => Strike(id, set, level, seed, blowOnly: true).Damage);
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(Electro, 0)]
    [InlineData(Escape, 0)]
    [InlineData(Spear, 0)]
    [InlineData(Spear, 1)]
    [InlineData(Fangs, 0)]
    [InlineData(Fangs, 1)]
    [InlineData(Disengage, 0)]
    [InlineData(Disengage, 1)]
    [InlineData(Poison, 0)]
    public void It_deals_its_share_of_the_weapons_damage(string id, int set)
    {
        if (!Ready) return;
        foreach (int level in new[] { 1, 20 })
        {
            double expected = WeaponDamage(id) * Share(id, level, set);
            Assert.InRange(Mean(k => Blow(id, set, level, k), 120) / expected, 0.93, 1.07);
        }
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(Electro, 0, Poe2DamageType.Lightning)]
    [InlineData(Escape, 0, Poe2DamageType.Cold)]
    [InlineData(Spear, 0, Poe2DamageType.Lightning)]
    [InlineData(Spear, 1, Poe2DamageType.Lightning)]
    [InlineData(Fangs, 0, Poe2DamageType.Cold)]
    [InlineData(Fangs, 1, Poe2DamageType.Cold)]
    public void Its_physical_damage_is_converted(string id, int set, Poe2DamageType type)
    {
        if (!Ready) return;
        foreach (int level in new[] { 1, 20 })
        {
            double part = Data(id, level, set, $"active_skill_base_physical_damage_%_to_convert_to_{type.ToString().ToLowerInvariant()}") / 100.0;
            // The same rolls against a lower resistance.
            double plain = Mean(k => Blow(id, set, level, k), 40), lowered = Mean(k => Blow(id, set, level, k, s => Lower(s, Of(id, set).Struck, type)), 40);   // many: the points are whole
            Assert.InRange(lowered / plain, 1 + part * 0.5 - 0.01, 1 + part * 0.5 + 0.01);
        }
    }

    [Theory]
    [InlineData(Escape, 0)]
    [InlineData(Fangs, 0)]
    [InlineData(Fangs, 1)]
    public void Its_cold_builds_up_more_freeze_and_chills_more(string id, int set)
    {
        if (!Ready) return;
        foreach (int level in new[] { 1, 20 })
        {
            double cold = Data(id, level, set, "active_skill_base_physical_damage_%_to_convert_to_cold") / 100.0;
            double freeze = 1 + Data(id, level, set, "active_skill_hit_damage_freeze_multiplier_+%_final") / 100.0, chill = 1 + Data(id, level, set, "active_skill_chill_effect_+%_final") / 100.0;
            int struck = Of(id, set).Struck;
            // A chill of about 40 %: under 30 it would not be applied, over 50 it would be cut.
            double hit = Mean(k => Blow(id, set, level, k)) * cold, threshold = Math.Round(hit * chill * Poe2CombatRules.ChillEffectMultiplier / 40);
            var (s, dealt) = Strike(id, set, level, 1, w => { AilmentThreshold(w, threshold); w.StunBar = false; });
            // The cold is a whole number: a point of a small hit is a few thousandths of the chill.
            double slow = Math.Clamp(dealt * cold * chill * Poe2CombatRules.ChillEffectMultiplier / threshold, 30, 50) / 100;
            Assert.InRange(s.MonsterChillSlow(struck, 1.7), slow - 0.01, slow + 0.01);

            (s, dealt) = Strike(id, set, level, 1, w => { AilmentThreshold(w, int.MaxValue); w.StunBar = false; });
            object a = Call(s, "SpellAilmentOf", struck)!;
            Assert.InRange((double)a.GetType().GetField("Buildup")!.GetValue(a)!, (dealt * cold - 1) * freeze, (dealt * cold + 1) * freeze);
        }
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(0, 1)]
    [InlineData(0, 20)]
    [InlineData(1, 1)]
    [InlineData(1, 20)]
    public void Lightning_Spear_and_its_bolts_shock_as_much_more_often_as_they_say(int set, int level)
    {
        if (!Ready) return;
        double hit = Mean(k => Blow(Spear, set, level, k)) * Data(Spear, level, set, "active_skill_base_physical_damage_%_to_convert_to_lightning") / 100;
        // Half of all with it, a quarter or less without. The bolts have the spear's 100 % and their own.
        int more = Data(Spear, level, set, "active_skill_shock_chance_+%_final");
        Assert.Equal(set == 0 ? 100 : 200, more);
        double threshold = hit * Poe2AilmentConstants.ShockChanceMultiplier / 100 * (1 + more / 100.0) / 0.5;
        int struck = Of(Spear, set).Struck;
        int shocked = Enumerable.Range(1, 300).Count(k => ShockUntil(Strike(Spear, set, level, k, s => AilmentThreshold(s, threshold)).S, struck) > 0);
        Assert.InRange(shocked / 300.0, 0.42, 0.58);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Lightning_Spear_fires_five_bolts_as_far_as_its_area(int level)
    {
        if (!Ready) return;
        double reach = InstanceSessionPoe2.AreaCells(Data(Spear, level, 0, "active_skill_base_area_of_effect_radius"));
        int bolts = Data(Spear, level, 1, "base_number_of_projectiles");
        Assert.Equal(5, bolts);
        int Struck(double far) => Use(InFight(Spear, level, 1, [Still(225, 200), .. Enumerable.Range(0, 9).Select(k =>
            Still((int)Math.Round(225 + far * Math.Cos(k * Math.Tau / 9)), (int)Math.Round(200 + far * Math.Sin(k * Math.Tau / 9))))]), 1, 4, target: 0, monsters: 10)
            .Where(l => l.Monster > 0).Select(l => l.Monster).Distinct().Count();
        Assert.Equal(bolts, Struck(reach - 3));
        Assert.Equal(0, Struck(reach + 6));
    }

    [Theory]
    [InlineData(Electro, 0)]
    [InlineData(Escape, 0)]
    [InlineData(Fangs, 1)]
    [InlineData(Disengage, 1)]
    public void Its_area_reaches_as_far_as_its_radius(string id, int set)
    {
        if (!Ready) return;
        foreach (int level in new[] { 1, 20 })
        {
            int radius = (int)InstanceSessionPoe2.AreaCells(Data(id, level, set, "active_skill_base_area_of_effect_radius"));
            var (x, y) = Of(id, set).At[0];
            // Escape Shot's arrow strikes where the player stood.
            if (id == Escape) x = 200;
            var s = InFight(id, level, 1, Still(Of(id, set).At[0].X, y), Still(x, y + radius - 1), Still(x, y + radius + 5));
            if (Of(id, set).Parried) Parry(s, 0, 1, 5);
            var struck = Use(s, 1, 2, target: 0, monsters: 3).Select(l => l.Monster).Distinct().Order();
            Assert.Equal([0, 1], struck);
        }
    }

    [Fact]
    public void Fangs_of_Frosts_chilled_ground_has_the_explosions_radius()
    {
        if (!Ready) return;
        foreach (int level in new[] { 1, 20 })
        {
            var ground = Assert.Single(Strike(Fangs, 1, level, 1).S.GroundEffectsNow, g => g.Type == "ChilledGround");
            Assert.Equal(InstanceSessionPoe2.AreaCells(Data(Fangs, level, 1, "active_skill_base_area_of_effect_radius")), ground.RadiusCells, 3);
        }
    }

    // A chain reaches 60 cells: the second monster is beyond every burst of the first and within that.
    [Theory]
    [InlineData("SupportChainPlayer")]
    [InlineData("SupportPiercePlayer")]
    [InlineData("SupportForkPlayer")]
    public void Electrocuting_Arrow_and_Lightning_Spear_never_go_on_past_what_they_strike(string support)
    {
        if (!Ready) return;
        bool Second(string id, int level) => Use(Supported([id], support, level, 1, Still(208, 200), Still(262, 200)), 1, 4, target: 0, monsters: 2).Any(l => l.Monster == 1);
        foreach (int level in new[] { 1, 20 })
        {
            Assert.False(Second(Electro, level));
            Assert.False(Second(Spear, level));
        }
        // An arrow without the flags does.
        if (support == "SupportChainPlayer") Assert.True(Second(Poison, 1));
    }

    // What a projectile has left as it leaves the weapon of a player whose attacks chain once more and always pierce once more:
    // a gem that "cannot Chain" or "cannot Pierce" has none of it, another has both.
    [Theory]
    [InlineData(Spear, 17, 0, 0)]
    [InlineData("LightningArrowPlayer", 6, 0, 1)]
    [InlineData("IceShotPlayer", 6, 1, 1)]
    public void A_gem_that_cannot_chain_or_pierce_takes_neither_from_the_player(string id, int wieldable, int chains, int pierces)
    {
        if (!Ready) return;
        (int Chains, int Pierces) Left(string stat, int value)
        {
            var (s, t) = PlayerStatBenchPoe2.Enter(PlayerStatBenchPoe2.Plain with { Weapon = PlayerStatBenchPoe2.BaseOf(wieldable), Targets = [new(230)] },
                new Dictionary<string, int> { [stat] = value }, id);
            s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 230, 200), t + 0.1);
            return (s.ArrowChains.First(), s.ArrowPierces.First());
        }
        Assert.Equal((0, 0), Left("attacks_num_of_additional_chains", 0));
        Assert.Equal(chains, Left("attacks_num_of_additional_chains", 1).Chains);
        Assert.Equal(pierces, Left("base_chance_to_pierce_%", 100).Pierces);
    }

    // Electrocuting Arrow comes down where it is aimed and meets nothing on its way (its types GroundTargetedProjectile and
    // ProjectileNoCollision): no arrow is in flight that could go on, so its flags cannot_pierce and base_projectiles_cannot_chain say
    // nothing more. A monster in its way and one behind stay whole, also with a chain and a pierce of the player's.
    [Theory]
    [InlineData("attacks_num_of_additional_chains", 1)]
    [InlineData("base_chance_to_pierce_%", 100)]
    public void Electrocuting_Arrow_strikes_only_where_it_comes_down(string stat, int value)
    {
        if (!Ready) return;
        var (s, t) = PlayerStatBenchPoe2.Enter(PlayerStatBenchPoe2.Plain with { Weapon = PlayerStatBenchPoe2.BaseOf(6), Targets = [new(215), new(245), new(275)] },
            new Dictionary<string, int> { [stat] = value }, Electro);
        var before = Enumerable.Range(0, 3).Select(i => (int)s.MonsterLife(i)).ToArray();
        s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(1), 245, 200), t + 0.1);
        for (double at = t + 0.11; at < t + 3; at += 0.01)
        {
            s.Tick(at);
            Assert.Empty(s.ArrowChains);
        }
        Assert.Equal([1], Enumerable.Range(0, 3).Where(i => s.MonsterLife(i) < before[i]));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_electrocuting_rod_stays_twenty_five_seconds(int level)
    {
        if (!Ready) return;
        double seconds = Data(Electro, level, 0, "base_skill_effect_duration") / 1000.0, struck = 0, gone = 0;
        Assert.Equal(25, seconds);
        var s = InFight(Electro, level, 1, Still(208, 200));
        Use(s, 1, 30, target: 0, each: t =>
        {
            bool on = s.BuffsOn(s.MonsterId(0)).Contains("electrocuting_arrow_debuff");
            if (on && struck == 0) struck = t;
            if (!on && struck > 0 && gone == 0) gone = t;
        });
        Assert.InRange(gone - struck, seconds - 0.05, seconds + 0.05);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Poisonburst_Arrow_poisons_for_a_fifth_of_its_hit_a_second()
    {
        if (!Ready) return;
        foreach (int level in new[] { 1, 20 })
        {
            double hit = Mean(k => Blow(Poison, 0, level, k), 120), poison = Mean(k => Strike(Poison, 0, level, k).S.MonsterSpellDot(0), 120);
            Assert.InRange(poison / hit, Poe2AilmentConstants.PoisonPercentPerMinute / 6000.0 * 0.95, Poe2AilmentConstants.PoisonPercentPerMinute / 6000.0 * 1.05);
        }
    }

    /// <summary>Every bow and spear attack takes the weapon's time at the gem's speed, with the time the gem adds.</summary>
    [Fact]
    public void A_use_takes_its_weapons_time_at_the_gems_speed()
    {
        if (!Ready) return;
        var wrong = new List<string>();
        int seen = 0;
        foreach (var gem in PresetWorldPoe2.Gems.Gems.Where(g => g.Kind == Poe2Gems.SkillKind && g.Effect.Is("Attack") && !g.Effect.Is("Channel") && g.Weapons is { Count: > 0 } w && w[0] is 6 or 17))
            foreach (int level in new[] { 1, 20 })
            {
                if (gem.At(level)?.Combat is not { } combat) continue;
                var s = InFight(gem.Effect.Id, level, 1, Still(206, 200));
                s.FillGlory(0.9);
                s.GainCharges(ChargeTypePoe2.Frenzy, 3, 0.9);
                s.Handle(PresetWorldPoe2.UseOn(Skill, s.MonsterId(0), 206, 200), 1);
                double took = (double)Field(s, "_attackFreeAt")! - 1, expected = Math.Max(gem.Effect.Stat(combat, 0, "skill_minimum_use_time_ms") / 1000.0,
                    (WeaponMs(gem.Effect.Id) + combat.AddedAttackMs) / 1000.0 / (1 + combat.AttackSpeed / 100.0));
                seen++;
                if (Math.Abs(took - expected) > 0.002) wrong.Add($"{gem.Effect.Id} {level}: {took:0.000} of {expected:0.000}");
            }
        Assert.True(seen > 40);
        Assert.Empty(wrong);
    }

    /// <summary>Every Ranger and Huntress attack that is used at once takes the mana of its level.</summary>
    [Fact]
    public void A_use_takes_its_levels_mana()
    {
        if (!Ready) return;
        var wrong = new List<string>();
        int seen = 0;
        foreach (var gem in PresetWorldPoe2.Gems.Gems.Where(g => g.Kind == Poe2Gems.SkillKind && g.Effect.Is("Attack") && g.Weapons is { Count: > 0 } w && w[0] is 6 or 17))
            foreach (int level in new[] { 1, 20 })
            {
                if (gem.At(level)?.Combat is not { Mana: > 0 } combat) continue;
                var s = InFight(gem.Effect.Id, level, 1, Still(208, 200));
                s.Arrange("mana", 0.01, "off");
                s.FillGlory(0.9);
                s.GainCharges(ChargeTypePoe2.Frenzy, 3, 0.9);
                int before = s.PlayerMana;
                s.Handle(PresetWorldPoe2.UseOn(Skill, s.MonsterId(0), 208, 200), 1);
                seen++;
                if (before - s.PlayerMana != combat.Mana) wrong.Add($"{gem.Effect.Id} {level}: {before - s.PlayerMana} of {combat.Mana}");
            }
        Assert.True(seen > 40);
        Assert.Empty(wrong);
    }

    const string Cull = "CullTheWeakPlayer";

    [Fact]
    [Trait("Speed", "Slow")]
    public void Cull_the_Weak_deals_its_share_of_the_weapons_damage()
    {
        if (!Ready) return;
        foreach (int level in new[] { 1, 20 })
            Assert.InRange(Mean(k => Use(Weighed(InFight(Cull, level, k, Still(206, 200))), 1, 1.9, target: 0, monsters: 1)[0].Life, 120) / (WeaponDamage(Cull) * Share(Cull, level, 0)), 0.93, 1.07);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Cull_the_Weak_dashes_on_as_far_as_its_range(int level)
    {
        if (!Ready) return;
        int range = Data(Cull, level, 0, "base_melee_dash_range");
        // Both can be culled; the second is so far from where the first dies.
        bool Second(int far)
        {
            var s = InFight(Cull, level, 1, Still(204, 200), Still(204 + far, 200));
            for (int i = 0; i < 2; i++) SetLife(s, i, Many / 100 * 4);
            Use(s, 1, 6, target: 0);
            Assert.True(s.MonsterLife(0) <= 0);
            return s.MonsterLife(1) <= 0;
        }
        Assert.True(Second(range - 6));
        Assert.False(Second(range + 8));
    }
}
