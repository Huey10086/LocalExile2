using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The supports of minions and totems, of a skill's cost, cooldown and walk, with the real gem data
/// (InstanceSessionPoe2.MinionSupports.cs, SupportsPoe2.cs): each against the same skill without it.</summary>
public class MinionCostSupportsPoe2Tests
{
    const double Frame = 1 / 30.0;
    static bool Ready => PresetWorldPoe2.Ready;
    static Poe2Gems.Gem Gem(string name) => PresetWorldPoe2.Gems.Gems.First(g => g.Name == name);
    static uint Id(int slot = 0) => InstanceGemsPoe2.GemSkillId((byte)slot);

    static Poe2Monster Still(int x, int y, uint life = 10_000_000) => new("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 60,
        new MonsterObjectPoe2(x, y, life, MonsterObjectPoe2.BaseComponents)) { LevelStats = new(60, 1000, 0, 0, 0, 0, 0) };

    // The skills in the first slots, the first with the supports; one monster far enough that nothing meets it by itself.
    internal static InstanceSessionPoe2 World(string[] skills, string[] supports, int level = 20, int monsterAt = 400, CharacterClass @class = CharacterClass.Witch)
    {
        List<SavedGem> gems = [.. skills.Select((n, slot) => new SavedGem(Gem(n).Hash, level, slot)), .. supports.Select((n, k) => new SavedGem(Gem(n).Hash, 1, 0, k))];
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, @class, gems, [Still(monsterAt, 200)]);
        s.CombatRules = true;
        s.Tick(0.1);
        return s;
    }

    internal static InstanceSessionPoe2 World(string skill, string? support, int level = 20) => World([skill], support is null ? [] : [support], level);

    internal static double Run(InstanceSessionPoe2 s, double from, double until)
    {
        double t = from;
        for (; t < until; t += Frame) s.Tick(t);
        return t;
    }

    static T Field<T>(InstanceSessionPoe2 s, string name) =>
        (T)typeof(InstanceSessionPoe2).GetField(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(s)!;

    static object Minion(InstanceSessionPoe2 s, uint id) => WornStats.Call(s, "FindMinion", id)!;

    internal static uint MinionOf(InstanceSessionPoe2 s, int slot = 0) => s.MinionsOf(Id(slot))[0];

    // What a minion's hit of 1000 takes from the monster now.
    static int Deals(InstanceSessionPoe2 s, uint minion, double now)
    {
        int before = s.MonsterLife(0);
        WornStats.Call(s, "MinionDamagesMonster", Minion(s, minion), 0, 1000, now);
        return before - s.MonsterLife(0);
    }

    // What a monster's hit of `damage`, all of one type, takes from the minion.
    internal static int Takes(InstanceSessionPoe2 s, uint minion, Poe2DamageType type, int damage, double now)
    {
        var hit = new Poe2HitTypes.Hit(null, new Dictionary<Poe2DamageType, int> { [type] = 100 }, new Dictionary<string, int>());
        s.HitTypes = new([], new Dictionary<string, Poe2HitTypes.VarietyHits> { ["Metadata/Monsters/Zombies/CourtGuardZombieUnarmed"] = new(hit, hit) });
        object states = Field<object>(s, "_monsterStates");
        object state = ((System.Collections.IList)states)[0]!;
        // Beside the minion, whatever the distance: the swing began where the minion is.
        var cell = ((int, int))typeof(InstanceSessionPoe2).GetMethod("MinionCell", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!.Invoke(null, [Minion(s, minion), now])!;
        state.GetType().GetField("SwingFrom")!.SetValue(state, cell);
        int before = s.MinionLife(minion)!.Value;
        WornStats.Call(s, "MonsterHitMinion", 0, new Poe2Monsters.Attack(damage, damage, 1000, 10, 0, 0), minion, now);
        return before - (s.MinionLife(minion) ?? 0);
    }

    [Theory]
    [InlineData("Meat Shield I", 0.65, 0.65)]
    [InlineData("Meat Shield II", 0.60, 0.60)]
    [InlineData("Feeding Frenzy I", 1.30, 1.20)]
    [InlineData("Feeding Frenzy II", 1.35, 1.30)]
    public void A_minions_damage_dealt_and_taken_change_by_the_supports_amount(string support, double dealt, double taken)
    {
        if (!Ready) return;
        var (plain, s) = (World("Skeletal Warrior", null), World("Skeletal Warrior", support));
        Run(plain, 0.1, 1); Run(s, 0.1, 1);
        int without = Deals(plain, MinionOf(plain), 1);
        Assert.Equal(without * dealt, Deals(s, MinionOf(s), 1), 1.0);
        // Chaos: a warrior has no resistance to it, but armour against a physical hit.
        Assert.Equal(100, Takes(plain, MinionOf(plain), Poe2DamageType.Chaos, 100, 1));
        Assert.Equal(100 * taken, Takes(s, MinionOf(s), Poe2DamageType.Chaos, 100, 1), 1.0);
        SupportProof.Of(support, [.. Gem(support).SupportData!.At(1)!.Stats.Keys]);
    }

    [Fact]
    public void Hulking_minions_have_a_fifth_more_life_and_damage()
    {
        if (!Ready) return;
        var (plain, s) = (World("Skeletal Warrior", null), World("Skeletal Warrior", "Hulking Minions"));
        Run(plain, 0.1, 1); Run(s, 0.1, 1);
        Assert.Equal(Deals(plain, MinionOf(plain), 1) * 1.2, Deals(s, MinionOf(s), 1), 1.0);
        Assert.Equal(plain.MinionLife(MinionOf(plain))!.Value * 1.2, s.MinionLife(MinionOf(s))!.Value, 1.0);
        SupportProof.Of("Hulking Minions", "minions_are_gigantic");
    }

    [Theory]
    [InlineData("Elemental Army", Poe2DamageType.Fire, 70)]
    [InlineData("Elemental Army", Poe2DamageType.Cold, 70)]
    [InlineData("Elemental Army", Poe2DamageType.Lightning, 70)]
    [InlineData("Elemental Army", Poe2DamageType.Chaos, 100)]
    [InlineData("Elemental Army", Poe2DamageType.Physical, null)]     // as without it: its armour's share
    [InlineData("Infernal Legion II", Poe2DamageType.Fire, 80)]
    [InlineData("Infernal Legion II", Poe2DamageType.Cold, 100)]
    public void A_minions_resistances_take_their_part_of_a_hit_of_their_type(string support, Poe2DamageType type, int? taken)
    {
        if (!Ready) return;
        var s = World("Skeletal Warrior", support);
        Run(s, 0.1, 1);
        if (taken is null)
        {
            var plain = World("Skeletal Warrior", null);
            Run(plain, 0.1, 1);
            taken = Takes(plain, MinionOf(plain), type, 100, 1);
        }
        Assert.Equal(taken, Takes(s, MinionOf(s), type, 100, 1));
        if (type == Poe2DamageType.Fire) SupportProof.Of(support, support == "Elemental Army" ? "minion_elemental_resistance_%" : "minion_fire_damage_resistance_%");
    }

    // The player's own "Minions have ..." and a sceptre's "Allies in your Presence have ...": one sum per type, 75 at most, and the
    // sceptre's only inside the presence (4 metres; 0 here with the area taken away).
    [Theory]
    [InlineData("minion_elemental_resistance_%", 10, "Fire Cold Lightning")]
    [InlineData("minion_chaos_resistance_%", 13, "Chaos")]
    [InlineData("minion_additional_physical_damage_reduction_%", 9, "Physical")]
    [InlineData("allies_in_presence_resist_all_elements_%", 18, "Fire Cold Lightning")]
    [InlineData("allies_in_presence_resist_all_elements_%", 90, "Fire Cold Lightning")]
    public void A_worn_items_resistances_for_minions_take_their_part(string stat, int value, string types)
    {
        if (!Ready) return;
        foreach (var type in new[] { Poe2DamageType.Physical, Poe2DamageType.Fire, Poe2DamageType.Cold, Poe2DamageType.Lightning, Poe2DamageType.Chaos })
        {
            var s = World("Skeletal Warrior", null);
            s.BonusPlayerStats[stat] = value;
            Run(s, 0.1, 1);
            var plain = World("Skeletal Warrior", null);
            // A warrior has armour: its share and the reduction add up.
            int without = type == Poe2DamageType.Physical ? Takes(plain, MinionOf(plain), type, 100, 1) : 100;
            Assert.Equal(types.Contains(type.ToString()) ? without - Math.Min(75, value) : without, Takes(s, MinionOf(s), type, 100, 1));
        }
        if (!stat.StartsWith("allies", StringComparison.Ordinal)) return;
        var away = World("Skeletal Warrior", null);
        (away.BonusPlayerStats[stat], away.BonusPlayerStats["presence_area_+%"]) = (value, -100);
        Run(away, 0.1, 1);
        Assert.Equal(100, Takes(away, MinionOf(away), Poe2DamageType.Fire, 100, 1));
    }

    // The variety's 5 % for an attack and the spell's own 11 % (frost bolt); 100 % more damage. Below the chance the hit is critical, above not.
    [Theory]
    [InlineData("Skeletal Warrior", null, 0, 5, 100)]
    [InlineData("Skeletal Frost Mage", null, 0, 11, 100)]
    [InlineData("Skeletal Warrior", "minion_critical_strike_chance_+%", 40, 7, 100)]
    [InlineData("Skeletal Frost Mage", "minion_critical_strike_chance_+%", 10, 12.1, 100)]
    [InlineData("Skeletal Warrior", "minion_critical_strike_multiplier_+", 20, 5, 120)]
    [InlineData("Skeletal Warrior", "allies_in_presence_critical_strike_chance_+%", 40, 7, 100)]
    [InlineData("Skeletal Warrior", "allies_in_presence_critical_strike_multiplier_+", 40, 5, 140)]
    public void A_minions_critical_hits(string gem, string? stat, int value, double chance, int bonus)
    {
        if (!Ready) return;
        int Hit(double roll, bool with, bool away = false)
        {
            var s = World(gem, null);
            s.HitTypes = Poe2HitTypes.Load(PresetWorldPoe2.Table("monster-hit-types.json"));
            if (with && stat is not null) s.BonusPlayerStats[stat] = value;
            if (away) s.BonusPlayerStats["presence_area_+%"] = -100;
            Run(s, 0.1, 1);
            s.CombatRandom = new ItemWorldPoe2.Always(roll);
            return Deals(s, MinionOf(s), 1);
        }
        int plain = Hit(0.9999, true);
        Assert.Equal(1000, plain);
        Assert.Equal(1000 + bonus * 10, Hit((chance - 0.02) / 100, true));
        Assert.Equal(1000, Hit((chance + 0.02) / 100, true));
        if (stat?.StartsWith("allies", StringComparison.Ordinal) != true) return;
        Assert.Equal(2000, Hit(0.0498, true, away: true));
        Assert.Equal(1000, Hit(0.0502, true, away: true));
    }

    [Fact]
    public void Muster_counts_each_kind_of_reviving_undead_minion_once()
    {
        if (!Ready) return;
        var plain = World(["Skeletal Warrior", "Skeletal Sniper", "Skeletal Reaver"], []);
        var s = World(["Skeletal Warrior", "Skeletal Sniper", "Skeletal Reaver"], ["Muster"]);
        Run(plain, 0.1, 3); Run(s, 0.1, 3);
        Assert.Equal((2, 1, 1), (s.MinionsOf(Id()).Count, s.MinionsOf(Id(1)).Count, s.MinionsOf(Id(2)).Count));
        Assert.Equal(Deals(plain, MinionOf(plain), 3) * 1.21, Deals(s, MinionOf(s), 3), 1.0);
        Assert.Equal(Deals(plain, MinionOf(plain, 1), 3), Deals(s, MinionOf(s, 1), 3));   // not supported
        SupportProof.Of("Muster", "support_undead_minion_damage_+%_final_per_different_persistent_undead_minion");
    }

    [Fact]
    public void Crazed_minions_deal_more_for_four_seconds_after_they_come_back()
    {
        if (!Ready) return;
        var (plain, s) = (World("Skeletal Sniper", null), World("Skeletal Sniper", "Crazed Minions"));
        int without = 0;
        foreach (var w in new[] { plain, s })
        {
            Run(w, 0.1, 1);
            if (w == plain) without = Deals(w, MinionOf(w), 1);
            else Assert.Equal(without, Deals(w, MinionOf(w), 1));    // first summoned, not revived
            Takes(w, MinionOf(w), Poe2DamageType.Physical, 1_000_000, 1);
            Assert.Empty(w.MinionsOf(Id()));
            double t = 1;
            while (w.MinionsOf(Id()).Count == 0 && t < 12) { w.Tick(t); t += Frame; }
            Assert.InRange(t, 8.9, 9.2);
            Assert.Equal(without * (w == s ? 1.4 : 1), Deals(w, MinionOf(w), t + 3.8), 1.0);
            Assert.Equal(without, Deals(w, MinionOf(w), t + 4.2));
        }
        SupportProof.Of("Crazed Minions", "support_crazed_minions_minion_damage_+%_final_if_revived_recently");
    }

    [Fact]
    public void Deathmarch_heals_the_minions_near_the_dead_one_by_a_quarter_of_its_life()
    {
        if (!Ready) return;
        foreach (string? support in new[] { null, "Deathmarch" })
        {
            var s = World("Skeletal Warrior", support);
            Run(s, 0.1, 3);
            var ids = s.MinionsOf(Id());
            int full = s.MinionLife(ids[1])!.Value;
            Takes(s, ids[1], Poe2DamageType.Physical, full / 2, 3);
            int hurt = s.MinionLife(ids[1])!.Value;
            Takes(s, ids[0], Poe2DamageType.Physical, 1_000_000, 3);
            Assert.Equal(hurt + (support is null ? 0 : full / 4), s.MinionLife(ids[1])!.Value, 1.0);
        }
        // Not shown: "as well as removing all Ailments" (scripts/re/poe2/support_open.json).
        SupportProof.Of("Deathmarch", "minion_on_death_heal_nearby_minions_for_%_of_life_and_remove_ailments");
    }

    [Theory]
    [InlineData(-1, true)]
    [InlineData(1, false)]
    public void Deathmarch_reaches_three_metres(int past, bool heals)
    {
        if (!Ready) return;
        var s = World("Skeletal Warrior", "Deathmarch");
        Run(s, 0.1, 3);
        var ids = s.MinionsOf(Id());
        Takes(s, ids[1], Poe2DamageType.Physical, s.MinionLife(ids[1])!.Value / 2, 3);
        int hurt = s.MinionLife(ids[1])!.Value;
        void Put(uint id, int x) => ((MonsterWalk)Minion(s, id).GetType().GetField("Walk")!.GetValue(Minion(s, id))!).Place((x, 200), 3);
        Put(ids[0], 200);
        Put(ids[1], 200 + (int)Math.Floor(InstanceSessionPoe2.AreaCells(30)) + (past > 0 ? 1 : 0));
        Takes(s, ids[0], Poe2DamageType.Physical, 1_000_000, 3);
        Assert.Equal(heals, s.MinionLife(ids[1])!.Value > hurt);
        SupportProof.Of("Deathmarch", "minion_on_death_heal_radius");
    }

    [Fact]
    public void Essence_harvest_recoups_mana_over_eight_seconds_when_a_minion_dies()
    {
        if (!Ready) return;
        int Gained(string? support, double seconds)
        {
            var s = World("Skeletal Warrior", support);
            Run(s, 0.1, 3);
            WornStats.Set(s, "_playerMana", 1);
            Takes(s, s.MinionsOf(Id())[0], Poe2DamageType.Physical, 1_000_000, 3);
            Run(s, 3, 3 + seconds);
            return s.PlayerMana;
        }
        int maximum = Field<int>(World("Skeletal Warrior", null), "_maximumMana");
        Assert.Equal(maximum * 0.04, Gained("Essence Harvest", 4) - Gained(null, 4), 2.0);
        Assert.Equal(maximum * 0.08, Gained("Essence Harvest", 8.1) - Gained(null, 8.1), 2.0);
        Assert.Equal(maximum * 0.08, Gained("Essence Harvest", 10) - Gained(null, 10), 2.0);
        SupportProof.Of("Essence Harvest", "recoup_mana_%_on_minion_death");
    }

    [Fact]
    public void Minion_mastery_summons_the_next_gem_levels_minion()
    {
        if (!Ready) return;
        var (level10, level11, s) = (World("Skeletal Warrior", null, 10), World("Skeletal Warrior", null, 11), World("Skeletal Warrior", "Minion Mastery", 10));
        foreach (var w in new[] { level10, level11, s }) Run(w, 0.1, 1);
        Assert.NotEqual(level10.MinionLevel(MinionOf(level10)), s.MinionLevel(MinionOf(s)));
        Assert.Equal(level11.MinionLevel(MinionOf(level11)), s.MinionLevel(MinionOf(s)));
        Assert.Equal(level11.MinionLife(MinionOf(level11)), s.MinionLife(MinionOf(s)));
        SupportProof.Of("Minion Mastery", "supported_minion_skill_gem_level_+");
    }

    // ---- Totems ------------------------------------------------------------------------------------------------------

    internal static InstanceSessionPoe2 TotemWorld(string? support, int monsterAt = 400)
    {
        var s = World(["Shockwave Totem"], support is null ? [] : [support], monsterAt: monsterAt, @class: CharacterClass.Warrior);
        var mace = PresetWorldPoe2.Items.Values.Where(t => t.Wieldable == 5 && Poe2Items.IsGearBase(t)).OrderByDescending(t => t.DropLevel).ThenBy(t => t.Row).First().Id;
        s.Arrange("wear", 0.1, mace);
        s.Arrange("mana", 0.1, "on");
        return s;
    }

    // Places a totem from t on; when it stands.
    internal static double Place(InstanceSessionPoe2 s, double t)
    {
        int before = s.MinionIds.Count;
        var had = s.MinionIds.ToHashSet();
        s.Handle(PresetWorldPoe2.UseAt(Id(), 5, 0), t);
        s.Handle(Convert.FromHexString("01AC00"), t + 0.01);
        double at = t + 0.02;
        for (; at < t + 5 && s.MinionIds.All(had.Contains); at += 0.001) s.Tick(at);
        Assert.False(s.MinionIds.All(had.Contains), $"no totem, {before} before");
        return at;
    }

    // Among monsters on all sides the totem slams once and is two, and those are four, which stay: each time with less damage and area.
    [Theory]
    [InlineData("Splinter Totem I", 0.2)]
    [InlineData("Splinter Totem II", 0.15)]
    public void A_totem_splinters_after_its_action(string support, double less)
    {
        if (!Ready) return;
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Warrior, [new(Gem("Shockwave Totem").Hash, 20, 0), new(Gem(support).Hash, 1, 0, 0)],
            [.. from x in Enumerable.Range(-4, 9) from y in Enumerable.Range(-4, 9) select Still(200 + 12 * x, 206 + 12 * y)]);
        s.CombatRules = true;
        s.Arrange("wear", 0.1, PresetWorldPoe2.Items.Values.Where(t => t.Wieldable == 5 && Poe2Items.IsGearBase(t)).OrderByDescending(t => t.DropLevel).ThenBy(t => t.Row).First().Id);
        s.Arrange("mana", 0.1, "on");
        double Of(uint id, string field) => Convert.ToDouble(Minion(s, id).GetType().GetField(field)!.GetValue(Minion(s, id)));
        int Damage(uint id) => ((Poe2Monster)Minion(s, id).GetType().GetField("Monster")!.GetValue(Minion(s, id))!).Attack!.MaximumDamage;
        double t = Place(s, 0.2);
        uint first = MinionOf(s);
        var (radius, damage) = (Of(first, "TotemRadius") - InstanceSessionPoe2.AreaSlack, Damage(first));
        var counts = new List<int> { 1 };
        for (double until = t + 9; t < until; t += Frame)
        {
            s.Tick(t);
            var ids = s.MinionsOf(Id());
            if (ids.Count == counts[^1]) continue;
            counts.Add(ids.Count);
            foreach (uint id in ids)
            {
                double times = Of(id, "Splintered");
                Assert.Equal(damage * (1 - less * times), Damage(id) * Of(id, "PlacedDeals"), 1.0);
                Assert.Equal(radius * Math.Sqrt(1 - less * times), Of(id, "TotemRadius") - InstanceSessionPoe2.AreaSlack, 0.01);
            }
        }
        Assert.Equal(4, counts[^1]);
        Assert.Equal([1, 2], counts[..2]);
        Assert.All(s.MinionsOf(Id()), id => Assert.Equal(2, Of(id, "Splintered")));
        SupportProof.Of(support, "number_of_totems_allowed_is_1", "support_splinter_totem_X_times", "support_splinter_totem_splinter_after_X_actions",
            "support_splinter_totem_damage_+%_final_each_splinter", "support_splinter_totem_area_of_effect_+%_final_each_splinter");
    }

    // A level 1 totem deals so few points that a share of whole ones shows: what each splinter hits for, over the first one's hit.
    [Theory]
    [InlineData("Splinter Totem I", 0.2)]
    [InlineData("Splinter Totem II", 0.15)]
    public void A_splinter_deals_its_share_of_a_small_hit_too(string support, double less)
    {
        if (!Ready) return;
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Warrior, [new(Gem("Shockwave Totem").Hash, 1, 0), new(Gem(support).Hash, 1, 0, 0)],
            [Still(205, 200)], new Middle());
        s.CombatRules = true;
        s.BonusPlayerStats["totem_damage_+%"] = 100_000;
        s.Arrange("wear", 0.1, PresetWorldPoe2.Items.Values.Where(t => t.Wieldable == 5 && Poe2Items.IsGearBase(t)).OrderBy(t => t.DropLevel).ThenBy(t => t.Row).First().Id);
        s.Arrange("mana", 0.1, "on");
        var hits = new Dictionary<uint, int>();
        s.MonsterTrace = line =>
        {
            var m = System.Text.RegularExpressions.Regex.Match(line, @"^lab-hit \d+ by minion:\S+ actor (\d+) .* life (\d+)->(\d+)");
            if (m.Success) hits.TryAdd(uint.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value) - int.Parse(m.Groups[3].Value));
        };
        double t = Place(s, 0.2);
        uint first = MinionOf(s);
        for (double until = t + 9; t < until; t += Frame) s.Tick(t);
        double Of(uint id) => Convert.ToDouble(Minion(s, id).GetType().GetField("Splintered")!.GetValue(Minion(s, id)));
        var last = s.MinionsOf(Id()).Where(hits.ContainsKey).ToList();
        Assert.NotEmpty(last);
        Assert.All(last, id => Assert.Equal(1 - less * Of(id), hits[id] / (double)hits[first], 0.01));
    }

    sealed class Middle() : SteadyRandom(0)
    {
        public override int Next(int maxValue) => maxValue / 2;
        public override int Next(int minValue, int maxValue) => minValue + (maxValue - minValue) / 2;
        public override double NextDouble() => 0.5;
    }

    [Theory]
    [InlineData("Hardy Totems I", 1.4)]
    [InlineData("Hardy Totems II", 1.5)]
    public void A_totems_life_is_more(string support, double more)
    {
        if (!Ready) return;
        var (plain, s) = (TotemWorld(null), TotemWorld(support));
        Place(plain, 0.2); Place(s, 0.2);
        Assert.Equal(plain.MinionLife(MinionOf(plain))!.Value * more, s.MinionLife(MinionOf(s))!.Value, 1.0);
        SupportProof.Of(support, "support_totem_life_+%_final");
    }

    [Theory]
    [InlineData("Urgent Totems I", 1.8)]
    [InlineData("Urgent Totems II", 2.0)]
    public void A_totem_is_placed_faster(string support, double faster)
    {
        if (!Ready) return;
        double plain = Place(TotemWorld(null), 0.2) - 0.2, with = Place(TotemWorld(support), 0.2) - 0.2;
        Assert.InRange(plain / with, faster - 0.03, faster + 0.03);
        SupportProof.Of(support, "summon_totem_cast_speed_+%");
    }

    [Fact]
    public void Overabundance_lets_one_more_totem_stand()
    {
        if (!Ready) return;
        int Standing(string? support)
        {
            var s = TotemWorld(support);
            double t = 0.2;
            for (int k = 0; k < 3; k++) t = Place(s, t) + 0.5;
            return s.MinionIds.Count;
        }
        Assert.Equal((1, 2, 2), (Standing(null), Standing("Overabundance I"), Standing("Overabundance II")));
        SupportProof.Of("Overabundance I", "base_limit_+");
        SupportProof.Of("Overabundance II", "base_limit_+");
    }

    [Fact]
    public void Escalating_totems_act_faster_each_second_up_to_a_fifth_and_stand_longer()
    {
        if (!Ready) return;
        (double Stands, List<double> Slams) Life(string? support)
        {
            var s = TotemWorld(support, monsterAt: 208);
            double up = Place(s, 0.2), t = up;
            var slams = new List<double>();
            double lastFree = 0;
            uint totem = s.MinionIds[0];
            object minion = Minion(s, totem);
            var free = minion.GetType().GetField("FreeAt")!;
            for (; s.MinionIds.Count > 0 && t < up + 40; t += 0.002)
            {
                s.Tick(t);
                double now = (double)free.GetValue(minion)!;
                if (now > lastFree + 1e-6 && now > t) { if (slams.Count > 0 || lastFree > 0) slams.Add(now - t); lastFree = now; }
            }
            return (t - up, slams);
        }
        var (plain, with) = (Life(null), Life("Escalating Totems"));
        Assert.Equal(1.3, with.Stands / plain.Stands, 0.01);
        double each = plain.Slams[^1];
        // After four seconds the whole 20 %, and not more.
        Assert.Equal(each / 1.2, with.Slams[^1], 0.01);
        Assert.Contains(with.Slams, d => Math.Abs(d - each / 1.05) < 0.006 || Math.Abs(d - each / 1.10) < 0.006 || Math.Abs(d - each / 1.15) < 0.006);
        SupportProof.Of("Escalating Totems", [.. Gem("Escalating Totems").SupportData!.At(1)!.Stats.Keys]);
    }

    // ---- Cooldowns ---------------------------------------------------------------------------------------------------

    static double UseOnce(InstanceSessionPoe2 s, double t)
    {
        s.Arrange("mana", t, "on");
        s.Handle(PresetWorldPoe2.UseAt(Id(), 12, 0), t);
        s.Handle(Convert.FromHexString("01AC00"), t + 0.01);
        return Run(s, t + 0.02, t + 2);
    }

    [Theory]
    [InlineData("Hourglass", 10)]
    [InlineData("Expanse", 8)]
    public void A_support_gives_its_skill_a_cooldown(string support, double seconds)
    {
        if (!Ready) return;
        var (plain, s) = (World("Ice Nova", null), World("Ice Nova", support));
        UseOnce(plain, 0.2); UseOnce(s, 0.2);
        Assert.Null(plain.CooldownEnds(Id()));
        Assert.Equal(0.2 + seconds, s.CooldownEnds(Id())!.Value, 0.01);
        int left = Field<int>(s, "_playerMana");
        Assert.Equal(0, s.SkillUsesLeft(Id(), 0.2 + seconds - 0.2));
        Assert.Equal(1, s.SkillUsesLeft(Id(), 0.2 + seconds + 0.01));
        Assert.Equal(left, Field<int>(s, "_playerMana"));
        SupportProof.Of(support, "support_hourglass_display_cooldown_time_ms");
    }

    [Theory]
    [InlineData("Cooldown Recovery I", 1.3, 1)]
    [InlineData("Cooldown Recovery II", 1.4, 1)]
    [InlineData("Second Wind I", 0.5, 2)]
    [InlineData("Second Wind II", 0.6, 2)]
    [InlineData("Second Wind III", 0.6, 2)]
    public void A_cooldown_recovers_at_the_supports_rate_and_has_its_uses(string support, double rate, int uses)
    {
        if (!Ready) return;
        double Seconds(InstanceSessionPoe2 s)
        {
            UseOnce(s, 0.2);
            double spent = 0.2;
            for (; s.SkillUsesLeft(Id(), 0) is null && spent < 1; spent += 0.01) { }
            return s.CooldownEnds(Id())!.Value;
        }
        var (plain, s) = (World("Frost Bomb", null), World("Frost Bomb", support));
        Assert.Equal((1, uses), (plain.SkillUsesLeft(Id(), 0.15), s.SkillUsesLeft(Id(), 0.15)));
        double without = Seconds(plain), with = Seconds(s);
        Assert.Equal((0, uses - 1), (plain.SkillUsesLeft(Id(), 2.2), s.SkillUsesLeft(Id(), 2.2)));
        // Both casts spend their use at the same moment.
        double contact = without - 6;
        Assert.InRange(contact, 0.2, 1.2);
        Assert.Equal(6 / rate, with - contact, 0.05);
        SupportProof.Of(support, [.. Gem(support).SupportData!.At(1)!.Stats.Keys.Where(k => !k.StartsWith("restore_"))]);
    }

    // ---- Costs -------------------------------------------------------------------------------------------------------

    static (int Mana, int Life, int Shield, bool Used) Paid(string skill, string? support, int life = 1000, int shield = 1000, int mana = 1000)
    {
        var s = World(skill, support);
        WornStats.Set(s, "_playerLife", life);
        WornStats.Set(s, "_playerEnergyShield", shield);
        WornStats.Set(s, "_playerMana", mana);
        s.Handle(PresetWorldPoe2.UseAt(Id(), 12, 0), 0.1);
        return (mana - s.PlayerMana, life - Field<int>(s, "_playerLife"), shield - s.PlayerEnergyShield, Field<double>(s, "_attackFreeAt") > 0.1);
    }

    [Fact]
    public void Lifetap_takes_the_cost_from_life()
    {
        if (!Ready) return;
        Assert.Equal((74, 0, 0, true), Paid("Ice Nova", null));
        Assert.Equal((0, 74, 0, true), Paid("Ice Nova", "Lifetap", mana: 0));
        Assert.Equal((0, 0, 0, false), Paid("Ice Nova", "Lifetap", life: 74));
        // The record tells the client: the cost getter reads life_cost and mana_cost.
        var record = InstanceGemsPoe2.Skill(Gem("Ice Nova"), 20, 0, supports: [(Gem("Lifetap"), 1)])!.Stats!;
        Assert.Contains((InstanceGemsPoe2.LifeCostStat, 74), record);
        Assert.DoesNotContain(record, x => x.Key == InstanceGemsPoe2.ManaCostStat && x.Value != 0);
        SupportProof.Of("Lifetap", "base_skill_cost_life_instead_of_mana_%");
    }

    [Fact]
    public void Derange_takes_as_much_energy_shield_as_mana()
    {
        if (!Ready) return;
        Assert.Equal((74, 0, 74, true), Paid("Ice Nova", "Derange"));
        Assert.Equal((0, 0, 0, false), Paid("Ice Nova", "Derange", shield: 73));
        Assert.Contains((InstanceGemsPoe2.EnergyShieldCostStat, 74), InstanceGemsPoe2.Skill(Gem("Ice Nova"), 20, 0, supports: [(Gem("Derange"), 1)])!.Stats!);
        SupportProof.Of("Derange", "base_skill_gain_es_cost_%_of_mana_cost");
    }

    [Fact]
    public void Zenith_II_divides_the_mana_cost_by_its_efficiency()
    {
        if (!Ready) return;
        Assert.Equal((59, 0, 0, true), Paid("Ice Nova", "Zenith II"));      // 74 / 1.25 = 59.2
        SupportProof.Of("Zenith II", "base_mana_cost_efficiency_+%");
    }

    [Fact]
    public void Extraction_sacrifices_a_tenth_of_life_but_never_the_last_point()
    {
        if (!Ready) return;
        Assert.Equal((74, 100, 0, true), Paid("Ice Nova", "Extraction"));
        Assert.Equal((74, 0, 0, true), Paid("Ice Nova", "Extraction", life: 1));
        SupportProof.Of("Extraction", "sacrifice_%_life_on_skill_use");
    }

    // The 1.0 client's own calculators under the emulator (scripts/re/poe2/calc_emu.py): total_base_mana_cost 0x1427cf400,
    // intermediate_mana_cost 0x1427d1690, intermediate_life_cost 0x1427d2200.
    [Theory]
    [InlineData(37, 120, 0, 0, 44, 44)]
    [InlineData(25, 150, 0, 0, 37, 37)]
    [InlineData(33, 150, 0, 0, 49, 49)]
    [InlineData(37, 100, 0, 25, 30, 37)]
    [InlineData(33, 100, -15, 0, 29, 29)]
    [InlineData(37, 100, -15, 25, 26, 32)]
    [InlineData(38, 100, 20, 30, 35, 45)]
    [InlineData(41, 100, -40, 33, 19, 25)]
    [InlineData(1, 100, 0, 200, 0, 1)]
    public void A_cost_is_cut_and_rounded_where_the_client_does(int cost, int multiplier, int final, int efficiency, int mana, int life)
    {
        var m = new SkillModifiers { SupportCostMultiplier = multiplier / 100.0, SupportCostFinal = 1 + final / 100.0, ManaCostEfficiency = efficiency };
        // All of it paid as life: the mana cost's own efficiency is not in it.
        Assert.Equal((mana, life), (m.Cost(cost), Poe2PassiveStats.Costs(null, InstanceGemsPoe2.Supported(new(0, 0, [], cost), m)! with { LifeInsteadOfMana = 100 }).Life));
    }

    // The cost increases come before the cost final, each cut. By hand: 47 + 15.51 = 62, + 12.4 = 74; 11 + 1.65 = 12, + 2.4 = 14;
    // 19 + 1.9 = 20, - 2 = 18, where the final first gave 19 - 1.9 = 18, + 1.8 = 19.
    [Theory]
    [InlineData(47, 33, 20, 74)]
    [InlineData(11, 15, 20, 14)]
    [InlineData(19, 10, -10, 18)]
    public void A_life_cost_has_its_increases_before_the_supports_final(int cost, int increase, int final, int life) =>
        Assert.Equal(life, Poe2PassiveStats.Costs(null, new(0, 0, [], cost) { LifeInsteadOfMana = 100, CostIncrease = increase, CostFinal = final }).Life);

    // mana_cost_+ goes into total_base_mana_cost (0x1427cf400) before the multiplier: (33 + 20) x 1.5 = 79.5, cut.
    [Fact]
    public void An_added_cost_is_multiplied_with_the_base()
    {
        var m = new SkillModifiers { SupportCostMultiplier = 1.5, CostAdded = 20 };
        Assert.Equal((79, 0), (m.Cost(33), m.Cost(0)));
    }

    // ---- The walk while acting -----------------------------------------------------------------------------------------

    [Theory]
    [InlineData("Mobility", -25)]
    [InlineData("Deliberation", 30)]
    public void The_records_walk_penalty_changes_by_the_support(string support, int change)
    {
        if (!Ready) return;
        uint key = Poe2SkillStatKeys.ByName[Poe2SkillRecordStats.PacePenalty];
        int Of(string? with) => InstanceGemsPoe2.Skill(Gem("Lightning Arrow"), 20, 0, supports: with is null ? null : [(Gem(with), 1)])!
            .SkillStats?.FirstOrDefault(s => s.Key == key).Value ?? 0;
        Assert.Equal((0, change), (Of(null), Of(support)));
    }

    [Theory]
    [InlineData("Mobility", -25)]
    [InlineData("Deliberation", 30)]
    public void The_player_walks_by_the_supports_penalty_while_it_shoots(string support, int change)
    {
        if (!Ready) return;
        // Lightning Arrow's own penalty is 70 %. It grows by 160 % a second and half the action long, so only a slow shot (here 60 %
        // slower) comes to the whole of it, and to Deliberation's 91 %.
        (double Slowest, double Walked) Shoots(string? with)
        {
            var s = World(["Lightning Arrow"], with is null ? [] : [with], @class: CharacterClass.Ranger);
            s.BonusPlayerStats["attack_speed_+%"] = -60;
            s.Arrange("wear", 0.01, PresetWorldPoe2.Items.Values.Where(i => i.Id.Contains("/Bows/") && Poe2Items.IsGearBase(i))
                .OrderByDescending(i => i.DropLevel).ThenBy(i => i.Row).First().Id);
            s.Arrange("mana", 0.01, "on");
            s.Handle(Convert.FromHexString("00630080B400000000"), 0.2);
            s.Tick(0.2);
            s.Handle(PresetWorldPoe2.UseAt(Id(), 100, 0), 0.3);
            var pace = s.Walk.Pace!;
            return (Enumerable.Range(0, 3000).Min(n => pace.At(0.3 + n / 1000.0)), pace.Seconds(0.3, 2.3));
        }
        var (plain, other) = (Shoots(null), Shoots(support));
        Assert.Equal(0.3, plain.Slowest, 6);
        Assert.Equal(1 - 0.7 * (1 + change / 100.0), other.Slowest, 6);
        Assert.Equal(change > 0, other.Walked < plain.Walked);
        SupportProof.Of(support, $"support_{support.ToLowerInvariant()}_movement_speed_penalty_+%_final_while_performing_action");
    }

    // Mace Strike with the support beside a Skeletal Warrior: what its first hit deals, and what the use takes from the minion.
    static (int Dealt, int Drained) PactHit(string? support, double share)
    {
        List<SavedGem> gems = [new(Gem("Ice Nova").Hash, 20, 0), new(Gem("Skeletal Warrior").Hash, 20, 1)];
        if (support is not null) gems.Add(new(Gem(support).Hash, 1, 0, 0));
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Witch, gems, [Still(206, 200)], new Half());
        s.CombatRules = true;
        s.CombatRandom = new Half();
        s.Arrange("mana", 0.01, "on");
        Run(s, 0.02, 1);
        int maximum = Field<int>(s, "_maximumLife");
        foreach (uint id in s.MinionsOf(Id(1))) Set(s, id, (int)(maximum * share));
        int had = s.MinionsOf(Id(1)).Sum(id => s.MinionLife(id) ?? 0), before = s.MonsterLife(0);
        s.Handle(PresetWorldPoe2.UseAt(Id(), 6, 0), 1);
        int drained = had - s.MinionsOf(Id(1)).Sum(id => s.MinionLife(id) ?? 0);
        // The minions' own hits do not count: they are held.
        for (double t = 1.03; t < 3 && s.MonsterLife(0) == before; t += Frame) s.Tick(t);
        return (before - s.MonsterLife(0), drained * 100 / maximum);
    }

    sealed class Half() : SteadyRandom
    {
        protected override double Sample() => 0.999;
        public override double NextDouble() => 0.999;
        public override int Next(int max) => max / 2;
        public override int Next(int min, int max) => min + (max - min) / 2;
    }

    static void Set(InstanceSessionPoe2 s, uint id, int life)
    {
        object m = Minion(s, id);
        m.GetType().GetField("Life")!.SetValue(m, life);
        m.GetType().GetField("Hit")!.SetValue(m, null);
        m.GetType().GetField("FreeAt")!.SetValue(m, 100.0);
        m.GetType().GetField("NextDecision")!.SetValue(m, 100.0);
    }

    [Theory]
    [InlineData("Minion Pact I", 100, 1.30)]
    [InlineData("Minion Pact II", 150, 1.35)]
    public void Minion_pact_drains_a_minion_that_can_pay_for_more_damage(string support, int percent, double more)
    {
        if (!Ready) return;
        var (plain, none) = PactHit(null, percent / 100.0 + 0.1);
        Assert.True(plain > 100, $"{plain}");
        Assert.Equal(0, none);
        var paid = PactHit(support, percent / 100.0 + 0.1);
        Assert.InRange(paid.Drained, percent - 1, percent);
        Assert.Equal(more, paid.Dealt / (double)plain, 2);
        var poor = PactHit(support, percent / 100.0 - 0.1);
        Assert.Equal((plain, 0), poor);
        SupportProof.Of(support, "support_minion_pact_user_life_%_removed_from_nearby_minion", "support_minion_pact_damage_+%_final");
    }

    [Theory]
    [InlineData("Infernal Legion I", 15, 0.10)]
    [InlineData("Infernal Legion II", 20, 0.08)]     // with a fifth of fire resistance
    public void Infernal_legion_burns_the_minions_and_ignites_what_is_near_them(string support, int radius, double taken)
    {
        if (!Ready) return;
        var s = World("Skeletal Warrior", support);
        Run(s, 0.1, 1);
        int maximum = (int)Minion(s, MinionOf(s)).GetType().GetProperty("MaximumLife")!.GetValue(Minion(s, MinionOf(s)))!;
        foreach (uint id in s.MinionsOf(Id()).Skip(1).ToList()) Set(s, id, 1_000_000);
        Set(s, MinionOf(s), maximum);
        double at = Run(s, 1, 4);
        Assert.Equal(taken * 3, (maximum - s.MinionLife(MinionOf(s))!.Value) / (double)maximum, 0.02);
        // An enemy inside the radius of it burns for a fifth a second of a tenth of the minion's life; one past it does not.
        double cells = InstanceSessionPoe2.AreaCells(radius);
        Assert.Equal(0, 10_000_000 - s.MonsterLife(0));
        int Burns(double away)
        {
            var w = World("Skeletal Warrior", support);
            foreach (uint id in w.MinionsOf(Id()).Skip(1).ToList()) WornStats.Call(w, "Unsummon", 1, 0.1);
            var held = Minion(w, MinionOf(w));
            Set(w, MinionOf(w), maximum);
            ((MonsterWalk)held.GetType().GetField("Walk")!.GetValue(held)!).Place((400 - (int)away, 200), 0.1);
            Run(w, 0.1, 1);
            int life = w.MonsterLife(0);
            Run(w, 1, 3);
            return life - w.MonsterLife(0);
        }
        Assert.Equal(maximum * 0.1 * InstanceSessionPoe2.IgnitePerSecond * 2, Burns(cells - 2), maximum * 0.1 * 0.2 * 0.3);
        Assert.Equal(0, Burns(cells + 12));
        SupportProof.Of(support, "infernal_legion_minion_burning_effect_radius", "minion_fire_damage_%_of_maximum_life_taken_per_minute", "support_minions_ignite_for_%_max_life");
    }

    [Fact]
    public void Last_gasp_lets_a_minion_fight_on_for_four_seconds()
    {
        if (!Ready) return;
        (bool Struck, double Died) Falls(string? support)
        {
            var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Witch, [new(Gem("Skeletal Warrior").Hash, 20, 0), .. support is null ? Array.Empty<SavedGem>() : [new(Gem(support).Hash, 1, 0, 0)]], [Still(205, 200)]);
            s.CombatRules = true;
            Run(s, 0.02, 2);
            uint minion = MinionOf(s);
            Takes(s, minion, Poe2DamageType.Physical, 1_000_000, 2);
            foreach (uint other in s.MinionsOf(Id()).Where(o => o != minion).ToList()) Set(s, other, 1_000_000);
            int life = s.MonsterLife(0);
            double t = 2;
            for (; t < 8 && s.MinionsOf(Id()).Contains(minion); t += Frame)
            {
                if (s.MinionLife(minion) is int still) { Assert.Equal(1, still); Takes(s, minion, Poe2DamageType.Physical, 1000, t); }
                s.Tick(t);
            }
            return (s.MonsterLife(0) < life, t - 2);
        }
        var plain = Falls(null);
        Assert.Equal((false, 0), (plain.Struck, plain.Died));
        var gasps = Falls("Last Gasp");
        Assert.True(gasps.Struck);
        Assert.InRange(gasps.Died, 3.95, 4.1);
        SupportProof.Of("Last Gasp", "support_last_gasp_duration_ms");
    }

    // Two kinds of skeletons: the nearer is the other skill's; an offering takes the supported one while it is within 60 cells.
    [Theory]
    [InlineData(null, 40, false)]
    [InlineData("Sacrificial Lamb I", 40, true)]
    [InlineData("Sacrificial Lamb I", 70, false)]
    [InlineData("Sacrificial Lamb II", 40, true)]
    public void Sacrificial_lamb_puts_its_minions_first(string? support, int away, bool lamb)
    {
        if (!Ready) return;
        List<SavedGem> gems = [new(Gem("Skeletal Warrior").Hash, 20, 0), new(Gem("Skeletal Sniper").Hash, 20, 1), new(Gem("Soul Offering").Hash, 20, 2)];
        if (support is not null) gems.Add(new(Gem(support).Hash, 1, 0, 0));
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Witch, gems, [Still(400, 200)]);
        Run(s, 0.02, 1);
        void Put(uint id, int x) => ((MonsterWalk)Minion(s, id).GetType().GetField("Walk")!.GetValue(Minion(s, id))!).Place((x, 200), 1);
        foreach (uint id in s.MinionsOf(Id(0))) Put(id, 200 + away);
        foreach (uint id in s.MinionsOf(Id(1))) Put(id, 202);
        int lambs = s.MinionsOf(Id(0)).Count, others = s.MinionsOf(Id(1)).Count;
        Assert.True(lambs > 0 && others > 0);
        s.Handle(PresetWorldPoe2.UseAt(Id(2), 0, 0), 1.01);
        s.Tick(2.2);                                                      // the cast's contact
        Assert.Equal((lambs - (lamb ? 1 : 0), others - (lamb ? 0 : 1)), (s.MinionsOf(Id(0)).Count, s.MinionsOf(Id(1)).Count));
        if (support is not null) SupportProof.Of(support, "support_sacrificial_lamb", "support_sacrificial_lamb_base_radius");
    }
}
