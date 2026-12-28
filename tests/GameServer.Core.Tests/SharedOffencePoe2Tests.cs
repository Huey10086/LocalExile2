using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Hits with the same base stats share one table of the offence stats, others do not.</summary>
[Collection(SharedState.Name)]
public class SharedOffencePoe2Tests : SharedState
{
    static Dictionary<string, int> Stats(int added, int critical = 500) => new(StringComparer.Ordinal)
    {
        ["main_hand_weapon_minimum_physical_damage"] = 100, ["main_hand_weapon_maximum_physical_damage"] = 200, ["has_main_hand_weapon"] = 1,
        ["main_hand_weapon_critical_strike_chance"] = critical, ["skill_is_attack"] = 1, ["physical_damage_+%"] = added,
        ["active_skill_attack_damage_+permyriad_final_from_gem"] = 10000,
    };

    static string All(Poe2OffenceStats s) => string.Join(";", Poe2OffenceCalc.Types.Select(t => s.Damage("main_hand", t))) + s["main_hand_critical_strike_chance"] + "/" + s["main_hand_critical_hit_damage_bonus"];

    /// <summary>The gem table stays for as long as the server runs: each name of a stat, flag or type is in it once, however many levels have it.</summary>
    [Fact]
    public void The_gem_table_holds_each_name_once()
    {
        if (!PresetWorldPoe2.Ready) return;
        List<string> names =
        [
            .. PresetWorldPoe2.Gems.Gems.SelectMany(g => (g.Effect.Types ?? []).Concat((g.Effect.Sets ?? []).SelectMany(s => s.Flags.Concat(s.Stats.Keys)))),
            .. PresetWorldPoe2.Gems.Gems.SelectMany(g => g.Levels).SelectMany(l => l.Combat?.Sets ?? []).SelectMany(s => s.Stats.Keys.Concat(s.Damage.Keys).Concat(s.Dot.Keys)),
        ];
        Assert.True(names.Count > 40_000, $"{names.Count} names");
        Assert.Equal(names.Distinct(StringComparer.Ordinal).Count(), names.Distinct<string>(ReferenceEqualityComparer.Instance).Count());
        // And each level's values once for each content: most of forty levels have the same few, or none.
        var maps = PresetWorldPoe2.Gems.Gems.SelectMany(g => g.Levels).SelectMany(l => l.Combat?.Sets ?? []).SelectMany(s => new[] { s.Stats, s.Dot }).ToList();
        Assert.Equal(maps.Select(m => string.Join(";", m)).Distinct().Count(), maps.Distinct<object>(ReferenceEqualityComparer.Instance).Count());
    }

    [Fact]
    public void The_same_base_stats_have_the_same_table_and_any_other_value_another()
    {
        var shared = new SharedOffencePoe2();
        var first = shared.Of(Stats(50));
        string told = All(first);
        Assert.Equal(All(new Poe2OffenceStats(Stats(50).GetValueOrDefault)), told);
        Assert.Same(first, shared.Of(Stats(50)));
        Assert.Equal((1, 1), (shared.Made, shared.Served));
        var other = shared.Of(Stats(51));
        Assert.NotSame(first, other);
        Assert.Equal(All(new Poe2OffenceStats(Stats(51).GetValueOrDefault)), All(other));
        var more = Stats(50);
        more["cold_damage_+%"] = 0;     // one stat more, though it is nothing: not looked into
        Assert.NotSame(first, shared.Of(more));
        Assert.Same(first, shared.Of(Stats(50)));       // still there behind the others
        for (int i = 0; i < 20; i++) shared.Of(Stats(100 + i));
        var again = shared.Of(Stats(50));
        Assert.NotSame(first, again);       // only the last few stay
        Assert.Equal(told, All(again));
    }

    [Fact]
    public void The_thorns_of_all_types_come_from_two_tables_and_are_the_same()
    {
        var bag = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["thorns_minimum_base_physical_damage"] = 24, ["thorns_maximum_base_physical_damage"] = 50, ["maximum_life"] = 2345,
            ["thorns_minimum_base_cold_damage"] = 7, ["thorns_maximum_base_cold_damage"] = 13,
            ["thorns_minimum_fire_damage_per_100_life"] = 2, ["thorns_maximum_fire_damage_per_100_life"] = 3,
            ["damage_+%"] = 20, ["physical_damage_+%"] = 50, ["thorns_damage_+%"] = 30, ["non_skill_base_physical_damage_%_to_gain_as_lightning"] = 50,
        };
        var shared = new SharedOffencePoe2();
        for (int round = 0; round < 2; round++)
            foreach (string type in Poe2OffenceCalc.Types) Assert.Equal(Poe2HitStats.Thorns(bag, type), Poe2HitStats.Thorns(bag, type, shared));
        Assert.Equal(2, shared.Made);
        Assert.True(Poe2HitStats.Thorns(bag, "fire", shared).Minimum > 0 && Poe2HitStats.Thorns(bag, "lightning", shared).Minimum > 0);
    }

    [Fact]
    public void The_criticals_against_a_target_are_those_of_a_table_of_its_own()
    {
        var table = new SharedOffencePoe2().Of(Stats(50));
        Assert.Same(table, table.WithCriticals(0, 0, 0));
        foreach (var (chance, bonus, excess) in new[] { (30, 0, 0), (0, 25, 0), (30, 25, 700) })
        {
            var plain = Stats(50);
            plain["critical_strike_chance_+%"] = chance;
            plain["base_critical_strike_multiplier_+"] = bonus;
            plain["attack_additional_critical_strike_chance_permyriad"] = excess;
            var with = table.WithCriticals(chance, bonus, excess);
            Assert.Equal(All(new Poe2OffenceStats(plain.GetValueOrDefault)), All(with));
            Assert.Same(with, table.WithCriticals(chance, bonus, excess));
        }
    }
}
