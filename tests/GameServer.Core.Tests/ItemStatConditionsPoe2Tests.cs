using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;
using Unique = GameServer.Core.Tests.ItemStatUniqueHitsPoe2Tests;

namespace GameServer.Core.Tests;

/// <summary>Ordinary mods that count for some targets, hits or moments only, and that a row of item-stat-cases.tsv cannot say.</summary>
[Collection(SharedState.Name)]
public class ItemStatConditionsPoe2Tests : SharedState
{
    static bool Off => !PresetWorldPoe2.Ready || !ItemWorldPoe2.Ready || !Protocol.Poe2Build.Is100;
    static Dictionary<string, int> Stats(params (string, int)[] stats) => stats.ToDictionary(s => s.Item1, s => s.Item2);
    static readonly (string, int)[] Large = [("attack_minimum_added_physical_damage", 1000), ("attack_maximum_added_physical_damage", 1000)];

    // The critical hit chance an attack rolls against the first monster, marked or not.
    static double Chance(int x, bool marked, params (string, int)[] stats)
    {
        var (s, t) = Bench.Enter(Bench.Plain with { Targets = [new(X: x)], Weapon = Bench.BaseOf(6) }, Stats(stats), "SnipersMarkPlayer");
        if (marked)
        {
            var kind = ((Poe2Gems.Gem Gem, int Level, Poe2Gems.Combat Combat, Poe2SkillKinds.Info Info))WornStats.Call(s, "SkillKind", InstanceGemsPoe2.GemSkillId(0))!;
            WornStats.Call(s, "Curse", InstanceGemsPoe2.GemSkillId(0), kind.Gem.Effect.Id, kind.Info, kind.Combat, (0, 0), (uint?)s.MonsterId(0), t);
            Assert.NotEmpty(s.MonsterDebuffs(0, t + 1));
        }
        object roll = WornStats.Call(s, "PlayerAttackRoll", 0, 0u, s.PlayerCellAt(t + 1), t + 1, 100)!;
        return (double)roll.GetType().GetProperty("CriticalChance")!.GetValue(roll)!;
    }

    [Fact]
    public void Marked_monsters_are_hit_critically_more_often()
    {
        if (Off) return;
        (string, int) stat = ("critical_strike_chance_+%_vs_marked_enemies", 100);
        double plain = Chance(215, marked: true);
        Assert.True(plain > 0);
        Assert.Equal(plain * 2, Chance(215, marked: true, stat), 6);
        Assert.Equal(Chance(215, marked: false), Chance(215, marked: false, stat), 6);
    }

    // Ten units are a metre (KeywordPopups), a cell is 250/23 units.
    [Fact]
    public void Monsters_farther_than_six_metres_are_hit_critically_more_often()
    {
        if (Off) return;
        (string, int) stat = ("critical_strike_chance_+%_vs_enemies_further_than_6m_distance", 100);
        double plain = Chance(280, marked: false);
        Assert.Equal(plain * 2, Chance(280, marked: false, stat), 6);
        Assert.Equal(Chance(215, marked: false), Chance(215, marked: false, stat), 6);
    }

    [Fact]
    public void Critical_hits_cull()
    {
        if (Off) return;
        // A normal monster is in culling range from 35 % of its life.
        bool Dies(double share, bool critical, bool culls)
        {
            int full = 0;
            (string, int)[] player = [("critical_strike_chance_+%", critical ? 1_000_000 : -100), .. culls ? new[] { ("crits_have_culling_strike", 1) } : []];
            var (s, _, _) = Unique.Swing([], player, before: s => { full = s.MonsterLife(0); s.SetMonsterLife(0, (int)(full * share)); });
            Assert.Equal(critical, s.LastAttackCritical);
            return s.MonsterLife(0) == 0;
        }
        Assert.True(Dies(0.34, critical: true, culls: true));
        Assert.False(Dies(0.37, critical: true, culls: true));
        Assert.False(Dies(0.34, critical: false, culls: true));
        Assert.False(Dies(0.34, critical: true, culls: false));
    }

    [Fact]
    public void Physical_spells_bleed_and_others_do_not()
    {
        if (Off) return;
        bool Bleeds(string gem, int value)
        {
            var use = Bench.Strike(Bench.Plain with { Targets = [new(217)] }, Stats(("physical_spells_inflict_bleed", value)), gem, after: 0.05);
            Assert.True(use.Hit > 0);
            return (bool)WornStats.Call(use.Session, "HasBuff", use.Session.MonsterId(0), "bleeding", use.At)!;
        }
        Assert.Equal((true, false), (Bleeds("BoneCagePlayer", 1), Bleeds("BoneCagePlayer", 0)));
        Assert.False(Bleeds("IceNovaPlayer", 1));
    }

    [Fact]
    public void Lightning_damage_makes_flammable()
    {
        if (Off) return;
        double Flammable(int value)
        {
            var use = Bench.Strike(Bench.Plain, Stats(("lightning_damage_can_ignite", value)), "SparkPlayer", after: 0.05);
            Assert.True(use.Hit > 0);
            return use.Session.MonsterFlammability(0, use.At);
        }
        Assert.Equal(0, Flammable(0));
        Assert.True(Flammable(1) > 0);
    }

    // "Adds {0} to {1} Fire Thorns damage per 100 maximum Life": as much as so much base fire damage for the whole hundreds.
    [Fact]
    public void Fire_thorns_grow_with_the_life()
    {
        if (Off) return;
        int life = 0;
        double Dealt(params (string, int)[] stats)
        {
            var (s, t) = Bench.Enter(Bench.Plain with { Foe = new Bench.Foe(10) }, Stats([("base_maximum_life", 5000), .. stats]));
            life = s.Sheet.MaximumLife;
            int before = s.MonsterLife(1);
            for (double end = t + 40; t < end && s.MonsterLife(1) == before;) t = Bench.Play(s, t, t + 1 / 30.0);
            return before - s.MonsterLife(1);
        }
        double each = Dealt(("thorns_minimum_fire_damage_per_100_life", 20), ("thorns_maximum_fire_damage_per_100_life", 20));
        int flat = life / 100 * 20;
        Assert.True(each > 0);
        Assert.Equal(Dealt(("thorns_minimum_base_fire_damage", flat), ("thorns_maximum_base_fire_damage", flat)), each);
    }

    [Fact]
    public void Life_regenerates_faster_while_a_life_flask_works()
    {
        if (Off) return;
        const string Stat = "life_regeneration_rate_+%_while_using_life_flask";
        double Gained(bool flask, params (string, int)[] stats)
        {
            var (s, t) = Bench.Enter(Bench.Plain, Stats([("base_maximum_life", 50_000), ("base_life_regeneration_rate_per_minute", 6000), .. stats]));
            Bench.Play(s, t, t);
            s.SetPools(life: 1000);
            if (flask) s.Handle(Convert.FromHexString("008C0000000000"), t);
            t = Bench.Play(s, t, t + 0.2);
            int before = s.PlayerLife;
            Bench.Play(s, t, t + 1);
            return s.PlayerLife - before;
        }
        double plain = Gained(false);
        Assert.InRange(plain, 99, 101);
        Assert.InRange(Gained(true, (Stat, 50)) - Gained(true), 49, 51);
        Assert.Equal(plain, Gained(false, (Stat, 50)));
    }

    [Theory]
    [InlineData("chaos", "EssenceDrainPlayer")]
    [InlineData("elemental", "FireballPlayer")]
    [InlineData("physical", "BoneCagePlayer")]
    public void Hindered_monsters_take_more_damage_of_the_type(string type, string gem)
    {
        if (Off) return;
        string stat = $"hinder_enemy_{type}_damage_taken_+%";
        double Hit(bool hinders, int value) => Bench.Strike(Bench.Plain with
        {
            Targets = [new(217)],
            Before = (s, t) => { if (hinders) foreach (var _ in s.HinderMonster(0, 0u, t)) { } return t; },
        }, Stats((stat, value)), gem).Hit;
        double plain = Hit(true, 0);
        Assert.True(plain > 0);
        Assert.InRange(Hit(true, 50), plain * 1.5 - 1.01, plain * 1.5 + 1.01);
        Assert.Equal(plain, Hit(false, 50));
        // A weapon's hit too, of the type's own damage.
        string added = type == "elemental" ? "fire" : type;
        int Swings(int value) => Unique.Swing([], [($"attack_minimum_added_{added}_damage", 2000), ($"attack_maximum_added_{added}_damage", 2000), (stat, value)],
            before: s => s.HinderMonster(0, 0u, 1.0).ToList()).Damage;
        Assert.InRange(Swings(50) / (double)Swings(0), 1.45, 1.501)   /* a one hand mace's own damage is the rest */;
    }

    [Fact]
    public void Fire_spells_have_more_critical_hit_chance()
    {
        if (Off) return;
        // The whole percents below the chance, by the roll that is just under each.
        int Chance(string gem, int permyriad) => Enumerable.Range(0, 60).Count(k => Bench.Strike(Bench.Plain with { Before = (s, t) => { s.CombatRandom = new ItemWorldPoe2.Always((k + 0.5) / 100); return t; } },
            Stats(("fire_spell_additional_critical_strike_chance_permyriad", permyriad)), gem).Session.LastSpellCritical);
        int plain = Chance("FireballPlayer", 0);
        Assert.InRange(plain, 1, 30);
        Assert.Equal(plain + 20, Chance("FireballPlayer", 2000));
        Assert.Equal(Chance("IceNovaPlayer", 0), Chance("IceNovaPlayer", 2000));
    }

    [Fact]
    public void Hits_daze_by_the_chance()
    {
        if (Off) return;
        bool Dazes(int chance, double roll)
        {
            var (s, t, _) = Unique.Swing([], [("base_chance_to_daze_%", chance)], before: s => s.DebuffRandom = new ItemWorldPoe2.Always(roll));
            return s.MonsterDazed(0, t);
        }
        Assert.Equal((false, true, false), (Dazes(0, 0), Dazes(25, 0.245), Dazes(25, 0.255)));
    }

    // "{0}% reduced Attribute Requirements": the least reduction that brings the base's strength down to the character's, and one less.
    [Fact]
    public void Attribute_requirements_are_reduced()
    {
        if (Off) return;
        var (s, _) = Bench.Enter(Bench.Plain, null);
        int strength = s.Sheet.Strength;
        var found = PresetWorldPoe2.Items.Values.Where(t => t.ClassName == "One Hand Mace").Select(t => (Type: t, Item: Poe2Items.Create(t)))
            .Select(x => (x.Type, x.Item, Need: Poe2ItemProperties.Requirements(x.Item, x.Type, ItemWorldPoe2.Mods, ItemWorldPoe2.Uniques)))
            .First(x => x.Need.Strength > strength * 3 / 2 && x.Need.Dexterity == 0 && x.Need.Intelligence == 0);
        WornStats.Set(s, "_level", 100);   // the level is not what is missing
        bool Fits(int less) => (bool)WornStats.Call(s, "MeetsRequirements", found.Item, found.Type, Stats(("global_item_attribute_requirements_+%", -less)), (byte)Poe2Equipment.Weapon1Row)!;
        int least = Enumerable.Range(0, 101).First(p => Math.Round(found.Need.Strength * (100 - p) / 100.0, MidpointRounding.AwayFromZero) <= strength);
        Assert.InRange(least, 1, 100);
        Assert.True(Fits(least));
        Assert.False(Fits(least - 1));
        Assert.False(Fits(0));
    }
}
