using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;
using Low = GameServer.Core.Tests.ItemStatUniqueHitsPoe2Tests;

namespace GameServer.Core.Tests;

/// <summary>Stats of unique weapons and off-hand items that the calculators and the item's own values already read: each measured
/// against a plain stat of the same amount, and where it must do nothing.</summary>
[Collection(SharedState.Name)]
public class UniqueWeaponMeasuredPoe2Tests : SharedState
{
    static bool Off => !PresetWorldPoe2.Ready || !ItemWorldPoe2.Ready;
    static readonly (string, int) NoCritical = ("critical_strike_chance_+%", -100);

    static string WeaponOf(int wieldable) => PresetWorldPoe2.Items.Values.Where(t => t.Wieldable == wieldable && Poe2Items.IsGearBase(t)).OrderBy(t => t.DropLevel).ThenBy(t => t.Row).First().Id;

    static (double Hit, InstanceSessionPoe2 Session) Hit(string? gem, params (string, int)[] stats)
    {
        var use = Bench.Strike(Bench.Scenes["plain"] with { Roll = 0.4, Weapon = gem is null ? WeaponOf(5) : null }, ((string, int)[])[NoCritical, .. stats] is var all ? all.ToDictionary(s => s.Item1, s => s.Item2) : null, gem);
        return (use.Hit, use.Session);
    }

    [Theory]
    [InlineData("non_skill_base_all_damage_%_to_gain_as_physical_with_attacks", "non_skill_base_all_damage_%_to_gain_as_physical")]
    [InlineData("non_skill_base_physical_damage_%_to_gain_as_chaos_with_attacks", "non_skill_base_physical_damage_%_to_gain_as_chaos")]
    public void Attacks_gain_damage_and_spells_do_not(string stat, string plain)
    {
        if (Off) return;
        (string, int)[] big = [("attack_minimum_added_physical_damage", 1000), ("attack_maximum_added_physical_damage", 1000)];
        double none = Hit(null, big).Hit;
        Assert.Equal(none * 1.5, Hit(null, [.. big, (stat, 50)]).Hit, 2.01);     // two types, each in whole points before and after the roll
        Assert.Equal(Hit(null, [.. big, (plain, 50)]).Hit, Hit(null, [.. big, (stat, 50)]).Hit);
        Assert.Equal(Hit("FireballPlayer").Hit, Hit("FireballPlayer", (stat, 50)).Hit);
    }

    [Fact]
    public void Spell_damage_rises_with_intelligence_and_with_unreserved_spirit()
    {
        if (Off) return;
        var (_, s) = Hit("FireballPlayer", ("additional_intelligence", 200), ("base_spirit", 100));
        int tens = s.Sheet.Intelligence / 10, spirit = (s.Sheet.Spirit + s.BonusSpirit - s.SpiritReserved) / 10;
        Assert.True(tens >= 20 && spirit >= 10);
        double Of(string stat, int value) => Hit("FireballPlayer", ("additional_intelligence", 200), ("base_spirit", 100), (stat, value)).Hit;
        Assert.Equal(Of("spell_damage_+%", 2 * tens), Of("spell_damage_+%_per_10_int", 2));
        Assert.Equal(Of("spell_damage_+%", 10 * spirit), Of("spell_damage_+%_per_10_unreserved_spirit", 10));
        Assert.True(Of("spell_damage_+%_per_10_int", 2) > Of("spell_damage_+%_per_10_int", 0));
    }

    [Fact]
    public void Minion_attack_speed_applies_to_the_player()
    {
        if (Off) return;
        double Of(params (string, int)[] stats) => Bench.Strike(Bench.Scenes["plain"] with { Weapon = WeaponOf(5) }, stats.ToDictionary(s => s.Item1, s => s.Item2), null).Seconds;
        const string Stat = "additive_modifiers_to_minion_attack_speed_also_affect_you";
        double plain = Of();
        Assert.Equal(plain, Of(("minion_attack_speed_+%", 50)), 0.0001);
        Assert.Equal(Of(("attack_speed_+%", 50)), Of(("minion_attack_speed_+%", 50), (Stat, 1)), 0.0001);
        Assert.Equal(plain / 1.5, Of(("minion_attack_speed_+%", 50), (Stat, 1)), 0.002);
    }

    [Theory]
    [InlineData("fire", Poe2DamageType.Fire)]
    [InlineData("lightning", Poe2DamageType.Lightning)]
    public void Damage_is_taken_as_cold(string type, Poe2DamageType dealt)
    {
        if (Off) return;
        double Of(params (string, int)[] stats)
        {
            var (s, t) = Bench.Enter(Bench.Scenes["plain"] with { Foe = new(1000, dealt) }, stats.Append(("base_maximum_life", 100_000)).ToDictionary(x => x.Item1, x => x.Item2));
            int before = s.PlayerLife;
            for (double end = t + 60; t < end && s.PlayerLife >= before;) t = Bench.Play(s, t, t + 1 / 30.0);
            return before - s.PlayerLife;
        }
        string stat = $"{type}_hit_and_dot_damage_%_taken_as_cold", cold = "base_cold_damage_resistance_%";
        double plain = Of((cold, 75));
        Assert.True(plain > 100);
        // A fifth meets 75 % more resistance.
        double none = Of();
        Assert.Equal(none, plain);
        Assert.InRange(Of((cold, 75), (stat, 20)), none * 0.8, none * 0.9);
    }

    [Fact]
    public void The_weapons_critical_chance_is_a_hundred()
    {
        if (Off) return;
        int Of(params (string, int)[] local) => Low.Swing(local, []).Damage;
        double plain = Of();
        Assert.True(Of(("local_weapon_base_crit_chance_permyriad_override", 10_000)) > plain * 1.5);
    }

    [Fact]
    public void Attribute_requirements_change()
    {
        if (Off) return;
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        int seen = 0;
        foreach (var u in ItemWorldPoe2.Uniques.All)
            foreach (var m in u.Mods)
                foreach (string attribute in new[] { "strength", "dexterity", "intelligence" })
                {
                    if (m.Stats.FirstOrDefault(x => x.Id == $"local_{attribute}_requirement_+") is not { } stat || u.Word is null) continue;
                    var type = ItemWorldPoe2.Types.Values.First(t => t.Id == u.Base);
                    int Of(int value)
                    {
                        var saved = ItemWorldPoe2.Item(type, [new SavedMod(m.Hash, [.. m.Stats.Select(x => x.Id == stat.Id ? value : 0)])], unique: true, word: u.Word);
                        byte row = ItemWorldPoe2.RowOf(type);
                        var s = ItemWorldPoe2.World([saved with { InventoryId = ItemWorldPoe2.Inventory(row) }]);
                        var r = Poe2ItemProperties.Requirements(s.Worn[row].Single().Item, type, ItemWorldPoe2.Mods, ItemWorldPoe2.Uniques);
                        return attribute == "strength" ? r.Strength : attribute == "dexterity" ? r.Dexterity : r.Intelligence;
                    }
                    Assert.Equal(Math.Max(0, Of(0) + stat.Max), Of(stat.Max));
                    seen++;
                }
        Assert.True(seen >= 6, $"{seen}");
    }

    static Dictionary<string, int> Bag(params (string, int)[] stats) => stats.ToDictionary(s => s.Item1, s => s.Item2);

    [Fact]
    public void Lightning_damage_is_converted_to_chaos()
    {
        if (Off) return;
        const string Stat = "non_skill_base_lightning_damage_%_to_convert_to_chaos";
        (string, int) lightning = ("lightning_damage_+%", 100), chaos = ("chaos_damage_+%", 100);
        double none = Hit("SparkPlayer").Hit;
        void Same(double expected, params (string, int)[] stats) => Assert.Equal(expected, Hit("SparkPlayer", stats).Hit, 1.01);
        Same(none * 2, lightning);
        Same(none, chaos);
        Same(none, (Stat, 100), lightning);
        Same(none * 2, (Stat, 100), chaos);
    }

    [Theory]
    [InlineData("chaos_damage_can_shock")]
    [InlineData("chaos_damage_can_freeze")]
    public void Chaos_damage_shocks_and_freezes(string stat)
    {
        if (Off) return;
        // A Spark whose whole damage is chaos.
        (string, int)[] all = [("non_skill_base_lightning_damage_%_to_convert_to_chaos", 100), ("shock_chance_+%", 10_000), ("hit_damage_freeze_multiplier_+%", 100_000), ("spell_damage_+%", 100_000)];
        bool Done(params (string, int)[] more)
        {
            var (_, s) = Hit("SparkPlayer", [.. all, .. more]);
            return stat.EndsWith("shock") ? SkillsEastWorldPoe2.ShockUntil(s, 0) > 0 : s.IsMonsterFrozen(0, 0.2) || s.IsMonsterFrozen(0, 1);
        }
        Assert.False(Done());
        Assert.True(Done((stat, 1)));
    }

    [Theory]
    [InlineData("chance_to_poison_on_hit_with_attacks_%", "poison", false)]
    [InlineData("base_chance_to_inflict_bleeding_%", "bleed", true)]
    public void A_chance_to_poison_and_to_bleed(string stat, string kind, bool spells)
    {
        if (Off) return;
        int Dots(string? gem, int value) => Hit(gem, (stat, value), ("non_skill_base_all_damage_%_to_gain_as_physical", 100)).Session.MonsterDots(0).Count(d => d.Key.Contains(kind, StringComparison.OrdinalIgnoreCase));
        // The bench's ailment rolls come from a seed, so the least chance that does it is some number: the same as the plain chance to poison needs.
        int Least(string of)
        {
            int none = 0, does = 100;
            while (does - none > 1) if (Hit(null, (of, (none + does) / 2), ("non_skill_base_all_damage_%_to_gain_as_physical", 100)).Session.MonsterDots(0)
                .Any(d => d.Key.Contains(of == stat ? kind : "poison", StringComparison.OrdinalIgnoreCase))) does = (none + does) / 2; else none = (none + does) / 2;
            return does;
        }
        Assert.Equal((0, 1), (Dots(null, 0), Dots(null, 100)));
        Assert.Equal(Least("base_chance_to_poison_on_hit_%"), Least(stat));
        Assert.InRange(Least(stat), 2, 99);
        Assert.Equal((0, spells ? 1 : 0), (Dots("FireballPlayer", 0), Dots("FireballPlayer", 100)));
    }

    [Fact]
    public void The_weapon_always_poisons()
    {
        if (Off) return;
        int Poisons(params (string, int)[] local) => Low.Swing(local, []).S.MonsterDots(0).Count(d => d.Key.Contains("poison", StringComparison.OrdinalIgnoreCase));
        Assert.Equal((0, 1), (Poisons(), Poisons(("local_poison_on_hit_%", 100))));
    }

    [Fact]
    public void Mana_flasks_recover_more()
    {
        if (Off) return;
        double Of(int more) => Bench.Probes["mana from a flask"](Bench.Scenes["plain"], new Dictionary<string, int> { ["the_eternal_spark_flask_mana_to_recover_+%_final"] = more });
        double flask = Of(100) - Of(0);
        Assert.Equal(PresetWorldPoe2.Items.Values.First(t => t.Name == "Lesser Mana Flask").Flask!.ManaPerUse, flask, 2.0);
        Assert.Equal(2 * flask, Of(200) - Of(0), 2.0);
    }

    [Fact]
    public void One_more_poison_affects_a_target()
    {
        if (Off) return;
        int Active(int more)
        {
            var (s, t, _) = Low.Swing([], [("base_chance_to_poison_on_hit_%", 100), ("number_of_additional_poison_stacks", more), ("base_poison_duration_+%", 1000)]);
            t = ItemWorldPoe2.Attacks(s, t + 0.2, 3);
            int before = s.MonsterLife(0);
            Bench.Play(s, t, t + 1);
            return before - s.MonsterLife(0);
        }
        int one = Active(0), two = Active(1);
        Assert.True(one > 0);
        Assert.Equal(one * 2.0, two, one * 0.05 + 2);
    }

    [Fact]
    public void An_ignite_does_nothing_and_a_poison_is_likelier()
    {
        if (Off) return;
        int Lost(string stat, int value)
        {
            var (s, t) = Bench.Enter(Bench.Scenes["plain"], Bag(("base_maximum_life", 10_000), (stat, value)));
            _ = ((IEnumerable<byte[]>)WornStats.Call(s, "AddPlayerDot", "ignite", 500.0, 4.0, false, "ignited", t)!).ToList();
            int before = s.PlayerLife;
            Bench.Play(s, t, t + 2);
            return before - s.PlayerLife;
        }
        Assert.InRange(Lost("unaffected_by_ignite", 0), 900, 1000);
        Assert.Equal(0, Lost("unaffected_by_ignite", 1));
        bool Poisoned(int value)
        {
            var (s, t) = Bench.Enter(Bench.Scenes["plain"] with { Foe = new(1000, Poe2DamageType.Chaos) }, Bag(("base_maximum_life", 100_000), ("chance_to_be_poisoned_%", value)));
            s.AilmentRandom = new ItemWorldPoe2.Always(0.4);
            for (double end = t + 10; t < end; ) { t = Bench.Play(s, t, t + 1 / 30.0); if (s.PlayerDots(t).ContainsKey("poison")) return true; }
            return false;
        }
        Assert.Equal((false, false, true, true), (Poisoned(0), Poisoned(39), Poisoned(41), Poisoned(100)));
    }

    [Fact]
    public void Crossbow_bolts_are_faster_and_pierce()
    {
        if (Off) return;
        SkillModifiers Of(string gem, params (string, int)[] stats) =>
            Bench.Enter(Bench.Scenes["plain"], Bag(stats), gem).Session.GemModifiers(InstanceGemsPoe2.GemSkillId(0));
        const string Speed = "projectile_speed_+%_with_crossbow_skills", Pierce = "crossbow_bolt_additional_number_of_targets_to_pierce";
        string crossbow = PresetWorldPoe2.Gems.Gems.First(g => g.Is("CrossbowSkill") && g.Is("Projectile") && g.Kind == Poe2Gems.SkillKind).Effect.Id;
        (double, int) Read(string gem, params (string, int)[] stats) => Of(gem, stats) is var m ? (InstanceSessionPoe2.SpeedFactor(m), m.PierceCount) : default;
        Assert.Equal((1.0, 0), Read(crossbow));
        Assert.Equal((1.3, 1), Read(crossbow, (Speed, 30), (Pierce, 1)));
        Assert.Equal((1.0, 0), Read("LightningArrowPlayer", (Speed, 30), (Pierce, 1)));
    }

    [Fact]
    public void Life_spent_on_skills_gives_damage()
    {
        if (Off) return;
        const string Physical = "spells_gain_%_physical_damage_if_they_cost_life", Chaos = "non_skill_all_damage_%_to_gain_as_chaos_per_3_life_cost", OfLife = "base_skill_cost_life_instead_of_mana_%";
        var (none, s) = Hit("FireballPlayer", (OfLife, 100), ("base_maximum_life", 10_000));
        double Of(params (string, int)[] stats) => Hit("FireballPlayer", [("base_maximum_life", 10_000), .. stats]).Hit;
        Assert.Equal(none, Of((Physical, 100)));
        Assert.Equal(none * 2, Of((OfLife, 100), (Physical, 100)), 1.01);
        int cost = s.PlayerSkills.Single(k => k.Id == InstanceGemsPoe2.GemSkillId(0)).Stats!.FirstOrDefault(x => x.Key == InstanceGemsPoe2.ManaCostStat).Value;
        Assert.Equal(none, Of((Chaos, 10)));
        double with = Of((OfLife, 100), (Chaos, 10));
        // 10 % for every whole 3 life of the cost: what the skill costs in mana without the conversion.
        int mana = Hit("FireballPlayer").Session.PlayerSkills.Single(k => k.Id == InstanceGemsPoe2.GemSkillId(0)).Stats!.Single(x => x.Key == InstanceGemsPoe2.ManaCostStat).Value;
        Assert.Equal(none * (1 + mana / 3 * 0.1), with, none * 0.01 + 1);
        Assert.True(cost <= mana);
    }

    [Fact]
    public void Empowered_attacks_are_sometimes_not_counted()
    {
        if (Off) return;
        double Kept(int value)
        {
            var (s, t) = Bench.Enter(Bench.Scenes["plain"], Bag(("chance_for_exerted_attacks_to_not_reduce_count_%", value)), "InfernalCryPlayer");
            void Set(string field, object v) => typeof(InstanceSessionPoe2).GetField(field, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(s, v);
            Set("_empoweredBy", InstanceGemsPoe2.GemSkillId(0));
            Set("_empowered", 4000);
            for (int n = 0; n < 4000; n++) { Set("_noteDone", false); WornStats.Call(s, "NoteSkillUse", Poe2StartingSkills.PunchId, t); }
            return s.EmpoweredAttacks / 40.0;
        }
        Assert.Equal(0, Kept(0));
        Assert.InRange(Kept(20), 17, 23);
    }
}
