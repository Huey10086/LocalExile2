using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;
using Hits = GameServer.Core.Tests.ItemStatWeaponOnHitPoe2Tests;

namespace GameServer.Core.Tests;

/// <summary>What items give to Ambushing hits (InstanceSessionPoe2.AmbushHits.cs), each from Stealth and out of it, and the item stats of
/// Darkness and of plants that overgrow.</summary>
public class ItemStatAmbushPoe2Tests
{
    static bool Off => !PresetWorldPoe2.Ready || !ItemWorldPoe2.Ready;
    static readonly (string, int) NoCrit = ("critical_strike_chance_+%", -1000);
    static readonly (string, int)[] Heavy = [("attack_minimum_added_physical_damage", 5000), ("attack_maximum_added_physical_damage", 5000)];
    // A hit that leaves every bar of the level 60 monster (8386, monster-hit-types.json) partly full: a full one empties at once.
    const int Light = 160;     // 500 by the attack's share: more of it would freeze or pin at once
    static readonly (string, int)[] LightHit = [("attack_minimum_added_physical_damage", Light), ("attack_maximum_added_physical_damage", Light)];
    static Dictionary<string, int> Stats(params (string Stat, int Value)[] stats) => stats.ToDictionary(s => s.Stat, s => s.Value);

    // The dagger's own attack on a monster of 100,000 life, from Stealth or not.
    static (InstanceSessionPoe2 S, double At, int Damage) Stab(Accounts.SavedItem dagger, bool hidden, int armour = 0, double chance = 0)
    {
        var s = Hits.World([dagger], armour == 0 ? null : Hits.Level with { Armour = armour }, chance: chance);
        s.BonusPlayerStats["critical_strike_chance_+%"] = -1000;
        if (hidden) s.EnterStealth(0.9, 60).Count();
        var (damage, seconds) = ItemWorldPoe2.Attack(s, 1);
        Assert.True(damage > 0);
        return (s, 1 + seconds, damage);
    }

    [Fact]
    public void A_dagger_breaks_armour_when_it_ambushes()
    {
        if (Off) return;
        var all = Hits.Carriers("local_break_X_armour_with_ambushing_skills").ToList();
        Assert.Equal(4, all.Count);     // two bases, each at its lowest and its highest
        foreach (var (_, value, with, without) in all)
        {
            int Left(Accounts.SavedItem dagger, bool hidden) { var r = Stab(dagger, hidden, 20_000); return r.S.MonsterArmour(0, r.At); }
            // A normal monster's armour breaks by three times the amount (ArmourBreakPoe2Tests).
            Assert.Equal((20_000 - 3 * value, 20_000, 20_000), (Left(with, true), Left(with, false), Left(without, true)));
        }
    }

    [Fact]
    public void A_dagger_makes_enemies_bleed_when_it_ambushes()
    {
        if (Off) return;
        var all = Hits.Carriers("local_chance_to_inflict_bleeding_%_with_ambushing_skills").ToList();
        Assert.Equal(2, all.Count);
        foreach (var (_, value, with, without) in all)
        {
            Assert.Equal(100, value);
            // A chance of 100 is met by a roll of 0.99.
            bool Bleeds(Accounts.SavedItem dagger, bool hidden) => Stab(dagger, hidden, chance: 0.99).S.MonsterSpellDot(0) > 0;
            Assert.Equal((true, false, false), (Bleeds(with, true), Bleeds(with, false), Bleeds(without, true)));
        }
    }

    [Fact]
    public void A_dagger_corrupts_blood_when_it_ambushes()
    {
        if (Off) return;
        var all = Hits.Carriers("local_ambushing_strikes_inflict_corrupted_blood_%_damage_dealt").ToList();
        Assert.Equal(6, all.Count);     // 1.0.1 has a runeforged one too
        foreach (var (_, value, with, without) in all)
        {
            var hit = Stab(with, true);
            Assert.Equal(hit.Damage * value / 100.0, hit.S.MonsterCorruptedBlood(0), 0.01);
            Assert.Equal((0, 0), (Stab(with, false).S.MonsterCorruptedBlood(0), Stab(without, true).S.MonsterCorruptedBlood(0)));
        }
    }

    // The lowest and then the highest roll of every damage.
    sealed class LowThenHigh() : SteadyRandom(0)
    {
        int _n;
        public override int Next(int a, int b) => _n++ % 2 == 0 ? a : b - 1;
        public override int Next(int b) => Next(0, b);
        public override double NextDouble() => 0.5;
    }

    [Fact]
    public void A_daggers_damage_is_lucky_when_it_ambushes()
    {
        if (Off) return;
        var all = Hits.Carriers("local_damage_lucky_with_ambushing_skills").ToList();
        Assert.Equal(2, all.Count);
        foreach (var (_, _, with, without) in all)
        {
            int Damage(Accounts.SavedItem dagger, bool hidden, Random rolls)
            {
                var s = Hits.World([dagger]);
                s.BonusPlayerStats["critical_strike_chance_+%"] = -1000;
                if (hidden) s.EnterStealth(0.9, 60).Count();
                WornStats.Set(s, "_random", rolls);
                return ItemWorldPoe2.Attack(s, 1).Damage;
            }
            int low = Damage(without, true, new LowThenHigh()), high = Damage(without, true, new ItemWorldPoe2.Always(0.9999));
            Assert.True(low > 0 && high > low);
            Assert.Equal(low, Damage(with, false, new LowThenHigh()));
            Assert.Equal(high, Damage(with, true, new LowThenHigh()));
        }
    }

    // One attack with the bench's mace, from Stealth or not.
    static (InstanceSessionPoe2 S, double At, double Damage) Swing(bool hidden, Bench.Target target, params (string, int)[] stats)
    {
        var (s, t) = Bench.Enter(new Bench.Scene("made", Stats([NoCrit, .. stats]), Weapon: Bench.BaseOf(5), Targets: [target]), null, null);
        s.StunBar = true;
        t = Bench.Play(s, t, t + 0.1);
        if (hidden) s.EnterStealth(t, 60).Count();
        int life = s.MonsterLife(0);
        s.Handle(PresetWorldPoe2.UseOn(Poe2StartingSkills.WeaponAttackId, s.MonsterId(0), target.X, target.Y), t);
        for (double end = t + 4; t < end && s.MonsterLife(0) == life;) t = Bench.Play(s, t, t + 1 / 30.0);
        s.Handle(Convert.FromHexString("01AC00"), t);
        Assert.True(s.MonsterLife(0) < life);
        return (s, t, life - s.MonsterLife(0));
    }

    [Fact]
    public void Ambushing_hits_poison_and_corrupt()
    {
        if (Off) return;
        const string Poison = "poison_on_ambushing_hit", Blood = "ambushing_strikes_inflict_corrupted_blood_%_damage_dealt";
        bool Poisons(bool hidden, int value) { var (s, t, _) = Swing(hidden, new(), [.. LightHit, (Poison, value)]); return s.HasBuff(s.MonsterId(0), "poison", t); }
        Assert.Equal((true, false, false), (Poisons(true, 1), Poisons(false, 1), Poisons(true, 0)));
        foreach (int percent in new[] { 20, 45 })
        {
            var (s, _, damage) = Swing(true, new(), [.. LightHit, (Blood, percent)]);
            Assert.Equal(damage * percent / 100, s.MonsterCorruptedBlood(0), 0.01);
        }
        Assert.Equal((0, 0), (Swing(false, new(), [.. LightHit, (Blood, 20)]).S.MonsterCorruptedBlood(0), Swing(true, new(), LightHit).S.MonsterCorruptedBlood(0)));
    }

    static double Bar(InstanceSessionPoe2 s, string bars) =>
        ((Dictionary<int, InstanceSessionPoe2.Bar>)WornStats.Get(s, bars)!).TryGetValue(0, out var bar) ? bar.Value : 0;

    // Electrocution too: inferred, for the client's text of Immobilised names it (Poe2HitStats.AilmentIncrease).
    [Theory]
    [InlineData("stun", 30)]
    [InlineData("pin", 30)]
    [InlineData("freeze", 30)]
    [InlineData("electrocute", 30)]
    public void Ambushing_skills_build_up_immobilisation_faster(string kind, int percent)
    {
        if (Off) return;
        (string, int)[] own = kind switch
        {
            "pin" => [.. LightHit, ("base_physical_damage_can_pin", 1)],
            "freeze" => [("attack_minimum_added_cold_damage", Light), ("attack_maximum_added_cold_damage", Light)],
            "electrocute" => [("attack_minimum_added_lightning_damage", Light), ("attack_maximum_added_lightning_damage", Light), ("base_lightning_damage_can_electrocute", 1)],
            _ => LightHit,
        };
        double Built(bool hidden, int value)
        {
            var s = Swing(hidden, new(), [.. own, ("ambushing_skill_immobilisation_buildup_+%", value)]).S;
            return kind switch { "pin" => s.MonsterPinShare(0), "freeze" => Bar(s, "_freezeBars"), "electrocute" => Bar(s, "_electrocuteBars"), _ => s.MonsterStunShare(0) };
        }
        double plain = Built(true, 0);
        Assert.True(plain > 0);
        Assert.Equal(1 + percent / 100.0, Built(true, percent) / plain, 0.002);
        Assert.Equal(1, Built(false, percent) / Built(false, 0), 0.0001);
    }

    [Theory]
    [InlineData(50)]
    [InlineData(100)]
    public void Ambushing_skills_have_more_critical_chance(int percent)
    {
        if (Off) return;
        // The highest roll that is still a critical hit.
        double Chance(bool hidden, int value)
        {
            bool Critical(double roll)
            {
                var (s, t) = Bench.Enter(new Bench.Scene("made", Stats(("ambushing_skill_critical_strike_chance_+%", value)), Weapon: Bench.BaseOf(5), Targets: [new()]), null, null);
                t = Bench.Play(s, t, t + 0.1);
                s.CombatRandom = new ItemWorldPoe2.Always(roll);
                if (hidden) s.EnterStealth(t, 60).Count();
                Assert.True(ItemWorldPoe2.Attack(s, t).Damage > 0);
                return s.LastAttackCritical;
            }
            double low = 0, high = 0.5;
            Assert.True(Critical(low) && !Critical(high));
            for (int k = 0; k < 13; k++) { double mid = (low + high) / 2; if (Critical(mid)) low = mid; else high = mid; }
            return low;
        }
        double plain = Chance(true, 0);
        Assert.Equal(1 + percent / 100.0, Chance(true, percent) / plain, 0.02);
        Assert.Equal(plain, Chance(false, percent), 0.0005);
    }

    [Theory]
    [InlineData(20)]
    [InlineData(35)]
    public void Shades_live_longer_and_have_more_life(int percent)
    {
        if (Off) return;
        (int Life, double Seconds) Shade(string? stat)
        {
            var s = SkillsWestWorldPoe2.Fight("ShadowAssaultPlayer", 20, [SkillsWestWorldPoe2.Still(400, 400)]);
            SkillsWestWorldPoe2.Run(s, 0.1, 0.2);
            if (stat is not null) s.BonusPlayerStats[stat] = percent;
            s.CreateShade(InstanceGemsPoe2.GemSkillId(0), (210, 200), 1).Count();
            int life = Assert.Single(s.Shades(1)).Life;
            double t = 1;
            while (s.Shades(t).Count > 0 && t < 20) s.Tick(t += 0.01);
            return (life, t - 1);
        }
        var plain = Shade(null);
        Assert.True(plain.Life > 0);
        Assert.Equal(plain.Life * (1 + percent / 100.0), Shade("shade_maximum_life_+%").Life, 0.51);
        Assert.Equal(plain.Seconds * (1 + percent / 100.0), Shade("shade_duration_+%").Seconds, 0.03);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4000)]
    public void Blinding_an_enemy_haunts_it(int ms)
    {
        if (Off) return;
        var (s, t) = Bench.Enter(new Bench.Scene("made", Stats(("apply_haunted_for_x_ms_on_blind", ms))), null, null);
        s.BlindMonster(0, t).Count();
        Assert.Equal((ms > 0, false), (s.MonsterHaunted(0, t + Math.Max(0, ms / 1000.0 - 0.05)), s.MonsterHaunted(0, t + ms / 1000.0 + 0.05)));
    }

    [Theory]
    [InlineData(10)]
    [InlineData(20)]
    public void All_damage_is_gained_as_a_random_element(int percent)
    {
        if (Off) return;
        const string Stat = "non_skill_base_all_damage_%_to_gain_as_random_element";
        double Took(int resist, int value) => Swing(false, new(Resist: resist), [.. Heavy, (Stat, value)]).Damage;
        Assert.Equal(1 + percent / 100.0, Took(0, percent) / Took(0, 0), 0.002);
        Assert.Equal(1 + percent / 200.0, Took(50, percent) / Took(50, 0), 0.002);     // an element, which it resists by half
    }

    const string Lunaris = "ambushing_strikes_are_lunaris_boosted";

    [Fact]
    public void Ambushing_strikes_boosted_by_Lunaris_deal_cold_damage_and_freeze_twice_as_fast()
    {
        if (Off) return;
        // A monster that resists half of the cold takes half of it, and all of the physical damage.
        double Took(bool hidden, int boosted) => Swing(hidden, new(Resist: 50), [.. Heavy, (Lunaris, boosted)]).Damage;
        double physical = Took(true, 0);
        Assert.Equal(0.5, Took(true, 1) / physical, 0.002);
        Assert.Equal(1, Took(false, 1) / Took(false, 0), 0.0001);

        double Freezes(params (string, int)[] by) => Bar(Swing(true, new(), [.. LightHit, .. by]).S, "_freezeBars");
        double converted = Freezes(("non_skill_base_physical_damage_%_to_convert_to_cold", 100));
        Assert.True(converted > 0);
        Assert.Equal(0, Freezes());
        Assert.Equal(1 + InstanceSessionPoe2.LunarisFreezeIncrease / 100.0, Freezes((Lunaris, 1)) / converted, 0.002);
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 2)]
    public void A_freeze_of_Lunaris_is_consumed_once_more(bool boosted, int times)
    {
        if (Off) return;
        var (s, t, _) = Swing(true, new(), [.. Heavy, ("hit_damage_freeze_multiplier_+%", 100_000_000), boosted ? (Lunaris, 1) : ("non_skill_base_physical_damage_%_to_convert_to_cold", 100)]);
        for (int k = 0; k < times; k++)
        {
            Assert.True(s.IsMonsterFrozen(0, t), $"after {k}");
            WornStats.Call(s, "ConsumeFreeze", 0, t);
        }
        Assert.False(s.IsMonsterFrozen(0, t));
    }

    [Theory]
    [InlineData("EssenceDrainPlayer", 1, 1)]
    [InlineData("EssenceDrainPlayer", 0, 0)]
    [InlineData("FireballPlayer", 1, 0)]
    public void Hits_of_chaos_skills_give_Darkness(string gem, int value, int gained)
    {
        if (Off) return;
        var scene = new Bench.Scene("made", Stats(NoCrit, ("base_darkness_regeneration_per_minute", 1)));
        var use = Bench.Strike(scene, Stats(("gain_X_darkness_on_hit_with_chaos_skills", value)), gem);
        Assert.True(use.Hit > 0);
        Assert.Equal(gained, use.Session.CurrentDarkness);
    }

    [Theory]
    [InlineData(100, true, true)]
    [InlineData(0, true, false)]
    [InlineData(100, false, false)]
    public void An_overgrowing_plant_gives_Natures_Archon(int chance, bool bloom, bool given)
    {
        if (Off) return;
        var s = SkillsEastWorldPoe2.InFight(["ToxicGrowthPlayer", "ToxicDomainPlayer"], 20, 1, SkillsEastWorldPoe2.Still(320, 200));
        s.CombatRules = true;
        s.BonusPlayerStats["chance_%_to_gain_archon_of_nature_on_overgrowing_plant"] = chance;
        if (bloom) SkillsEastWorldPoe2.Use(s, 1, 2.2, skill: InstanceGemsPoe2.GemSkillId(1));
        Assert.Equal(bloom, s.InToxicBloom);
        Assert.Null(s.Archon(2.2));      // the domain itself is no plant that overgrows
        SkillsEastWorldPoe2.Use(s, 2.3, 2.31, x: 30, skill: InstanceGemsPoe2.GemSkillId(0));
        double at = Enumerable.Range(0, 400).Select(k => 2.33 + k * 0.01).First(t => { s.Tick(t); return s.Pustules.Count > 0; });
        s.Tick(at + 0.02);
        Assert.Equal(given ? InstanceSessionPoe2.NatureArchon : null, s.Archon(at + 0.02));
        if (!given) return;
        // The Archon's own effect: the next plant overgrows outside the domain's bloom too.
        double later = at;
        while (s.InToxicBloom && later < 40) s.Tick(later += 0.05);
        Assert.False(s.InToxicBloom);
        s.GainArchon(InstanceSessionPoe2.NatureArchon, later).Count();
        SkillsEastWorldPoe2.Use(s, later + 0.1, later + 0.11, x: 30, skill: InstanceGemsPoe2.GemSkillId(0));
        double next = Enumerable.Range(1, 400).Select(k => later + 0.12 + k * 0.01).First(t => { s.Tick(t); return s.Pustules.Count > 0; });
        for (double t = next; t < next + 1; t += 0.05) s.Tick(t);
        Assert.True(s.Pustules[^1].Stored > 0);
    }
}
