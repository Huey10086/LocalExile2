using GameServer.Core.World;
using Xunit;

namespace GameServer.Core.Tests;

/// <summary>What the timeless jewels make of a passive (<see cref="Poe2TimelessJewels"/>).</summary>
public class TimelessJewelsPoe2Tests
{
    private static readonly Poe2TimelessJewels Table = Load();

    private static Poe2TimelessJewels Load()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, Poe2TimelessJewels.DefaultPath))) return Poe2TimelessJewels.Load(Path.Combine(d.FullName, Poe2TimelessJewels.DefaultPath));
        return Poe2TimelessJewels.Empty;
    }

    private static bool Off => Table.Skills.Count == 0;   // no game data here

    private static Dictionary<string, int> Jewel(int version, int conqueror, int breaker = 0, params (string, int)[] more)
    {
        var stats = new Dictionary<string, int>
        {
            ["local_unique_jewel_alternate_tree_version"] = version, ["local_unique_jewel_alternate_tree_keystone"] = conqueror,
            ["local_unique_jewel_alternate_tree_seed"] = 5000, ["local_unique_jewel_alternate_tree_internal_revision"] = 1,
            ["local_unique_jewel_break_timeless_jewel_calculators"] = breaker,
        };
        foreach (var (id, value) in more) stats[id] = value;
        return stats;
    }

    // The numbers come from the client's own machine code (scripts/re/poe2/timeless_jewels.py --vectors).
    [Theory]
    [InlineData(3251, 0, new[] { 88, 4, 6, -19, 243133, 295685591, 1 })]
    [InlineData(9217, 0, new[] { 18, 5, 6, -12, 411005, 915476968, 1 })]
    [InlineData(65535, 8000, new[] { 52, 89, 8, -14, 752867, 1124340425, 0 })]
    [InlineData(1, 30977, new[] { 92, 40, 5, -18, 850831, 224532151, 0 })]
    public void The_random_numbers_are_the_clients(uint node, uint seed, int[] drawn)
    {
        var random = new Poe2TinyMt(node, seed, 12345);
        Assert.Equal(drawn, new[] { random.Range(0, 100), random.Range(0, 100), random.Range(5, 9), random.Range(-20, -10),
            random.Range(0, 999999), random.Range(1, 1500000000), random.Range(0, 1) });
    }

    [Theory]
    [InlineData(6, 1, "Black Scythe Training", "keystone_alternate_strength_bonus")]
    [InlineData(6, 2, "Circular Teachings", "keystone_alternate_dexterity_bonus")]
    [InlineData(6, 3, "Knightly Tenets", "keystone_alternate_intelligence_bonus")]
    [InlineData(7, 1, "Sacrifice of Flesh", "keystone_amanamus_defiance")]
    [InlineData(7, 5, "Sacrifice of Sight", "keystone_ulamans_vision")]
    public void A_keystone_becomes_the_conquerors(int version, int conqueror, string name, string stat)
    {
        if (Off) return;
        var made = Table.Conquer(12345, Poe2TimelessJewels.Keystone, Jewel(version, conqueror))!;
        Assert.Equal(name, made.Instead?.Name);
        Assert.Equal([(stat, 1)], made.Stats);
    }

    [Fact]
    public void Small_passives_stay_with_the_Kalguur_and_give_tribute_to_the_Abyssals()
    {
        if (Off) return;
        foreach (int type in new[] { Poe2TimelessJewels.Attribute, Poe2TimelessJewels.Small })
        {
            var kept = Table.Conquer(9217, type, Jewel(6, 1))!;
            Assert.Null(kept.Instead);
            Assert.Empty(kept.Stats);
        }
        var small = Table.Conquer(9217, Poe2TimelessJewels.Small, Jewel(7, 1))!;
        Assert.Equal("Tribute", small.Instead?.Name);
        Assert.Equal([("base_tribute", 5)], small.Stats);
        // An attribute passive keeps its attribute and gets the tribute besides.
        var attribute = Table.Conquer(3251, Poe2TimelessJewels.Attribute, Jewel(7, 1))!;
        Assert.Null(attribute.Instead);
        Assert.Equal([("base_tribute", 3)], attribute.Stats);
    }

    // Worked out apart from the server's code, from the same tables.
    [Theory]
    [InlineData(32151, 6, 0, "Mercenary's Lot")]
    [InlineData(32151, 6, 1, "Born of Middengard")]
    [InlineData(32976, 6, 0, "War Tactics")]
    [InlineData(5332, 6, 0, "Steel and Sorcery")]
    [InlineData(25482, 6, 0, "Wrest Control")]
    [InlineData(32151, 7, 0, "Boneshedder")]
    [InlineData(5332, 7, 0, "Fast Rot")]
    [InlineData(25482, 7, 1, "Ambivalent Command")]
    public void A_notable_becomes_one_of_the_conquerors_notables(int node, int version, int breaker, string name)
    {
        if (Off) return;
        var made = Table.Conquer((ushort)node, Poe2TimelessJewels.Notable, Jewel(version, 1, breaker))!;
        Assert.Equal(name, made.Instead?.Name);
        Assert.Equal(made.Instead!.Stats.Select(s => (s.Id, s.Min)), made.Stats);
    }

    [Fact]
    public void Every_notable_with_a_weight_comes_up_and_none_without()
    {
        if (Off) return;
        foreach (int version in new[] { 6, 7 })
        {
            var seen = Enumerable.Range(1, 20000).Select(n => Table.Conquer((ushort)n, Poe2TimelessJewels.Notable, Jewel(version, 1))!.Instead!.Id).ToHashSet();
            Assert.Equal(Table.Skills.Where(s => s.Version == version && s.Types.Contains(Poe2TimelessJewels.Notable) && s.Weight > 0).Select(s => s.Id).Order(), seen.Order());
        }
    }

    [Fact]
    public void A_desecrated_modifier_adds_its_stat_to_every_passive_of_its_type()
    {
        if (Off) return;
        var jewel = Jewel(7, 1, 0, ("local_historic_abyss_jewel_conquered_small_passives_grant_spell_damage_+%", 4), ("local_historic_abyss_jewel_conquered_attribute_passives_grant_strength", 6));
        Assert.Equal([("base_tribute", 5), ("spell_damage_+%", 4)], Table.Conquer(9217, Poe2TimelessJewels.Small, jewel)!.Stats);
        Assert.Equal([("base_tribute", 3), ("base_strength", 6)], Table.Conquer(3251, Poe2TimelessJewels.Attribute, jewel)!.Stats);
        // The Kalguur's jewel does not know these lines.
        jewel["local_unique_jewel_alternate_tree_version"] = 6;
        Assert.Empty(Table.Conquer(9217, Poe2TimelessJewels.Small, jewel)!.Stats);
    }

    [Fact]
    public void Another_jewel_conquers_nothing() => Assert.Null(Table.Conquer(9217, Poe2TimelessJewels.Small, new Dictionary<string, int>()));
}
