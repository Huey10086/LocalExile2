using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

[Collection(nameof(Poe2Uniques))]
public sealed class UniqueCatalogTests
{
    private static readonly Poe2Items.ItemType Ring = new("Metadata/Items/Rings/FourRingBase", 2697, "Ring",
        4268193763, 1, 1, 1, 1, ["Base", "LocalStats", "Mods", "Sockets"], ClassName: "Ring");
    private static readonly Poe2Items.ItemType Relic = new("Metadata/Items/Relics/SanctumRelic4x1", 1, "Incense Relic",
        1004, 4, 1, 1, 1, ["Base", "LocalStats", "Mods"], ClassName: "Relic");
    private static readonly Dictionary<string, Poe2Items.ItemType> Types = new() { [Ring.Id] = Ring, [Relic.Id] = Relic };
    private static readonly Poe2Uniques.Unique Restricted = new("test reward", 10, Ring.Id, 120, "Ring", 1,
        null, "other", null, false, [], Source: new(Poe2UniqueSourceKind.Monster, "Boss"));

    // Grid pick-up targets the whole item. On a socketed Resolve ring 0x39
    // is routed to the jewel socket, even if that socket is empty.
    private static byte[] TakeOff(byte row, InstanceSessionPoe2 session) => Convert.FromHexString(
        $"002A00{InstanceInventoriesPoe2.InventoryId(row):X8}{session.Worn[row].Single().Id:X8}000000");

    [Theory]
    [InlineData(4144159853u, "fire", "cold_and_lightning", 18803)]
    [InlineData(1139555517u, "lightning", "fire_and_cold", 34393)]
    [InlineData(1622751406u, "cold", "fire_and_lightning", 15866)]
    public void Resolve_counts_equipped_items_once_per_element_and_stops_on_removal(uint word, string element, string pair, int mod)
    {
        var before = Poe2Uniques.Current;
        try
        {
            var ring = Restricted with { Word = word, ManualOnly = true, Mods = [
                new("resolve", (ushort)mod, [new($"{pair}_resist_+_per_equipped_item_with_a_{element}_resistance_mod", 5, 10)])
            ] };
            var other = Restricted with { Mods = [
                new("single", 161, [new($"base_{element}_damage_resistance_%", 3, 3)]),
                new("all", 162, [new("base_resist_all_elements_%", 2, 2)])
            ] };
            Poe2Uniques.Current = new([ring, other]);
            var session = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, 200), itemTypes: Types, items: [
                new(InstanceInventoriesPoe2.InventoryId(Poe2Equipment.Ring1Row), 0, 0, Ring.Hash, 1,
                    Rarity: (byte)ItemRarity.Unique, Name: [word], Mods: [new((ushort)mod, [8])]),
                new(InstanceInventoriesPoe2.InventoryId(Poe2Equipment.Ring2Row), 0, 0, Ring.Hash, 1,
                    Rarity: (byte)ItemRarity.Unique, Name: [10], Mods: [new(161, [3]), new(162, [2])])
            ]);
            session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
            Poe2DamageType[] elements = [Poe2DamageType.Fire, Poe2DamageType.Cold, Poe2DamageType.Lightning];
            var worn = elements.Select(e => session.PlayerResistance(e, 1)).ToArray();
            Assert.NotEmpty(session.Handle(TakeOff(Poe2Equipment.Ring1Row, session), 1.01));
            Assert.Empty(session.Worn[Poe2Equipment.Ring1Row]);
            Assert.Single(session.Worn[Poe2Equipment.Ring2Row]);
            for (int i = 0; i < elements.Length; ++i)
            {
                int removed = session.PlayerResistance(elements[i], 1.02);
                Assert.Equal(elements[i].ToString().ToLowerInvariant() == element ? 0 : 8, worn[i] - removed);
            }
        }
        finally { Poe2Uniques.Current = before; }
    }

    [Fact]
    public void Temporalis_rolls_in_hundredths_and_unequipping_invalidates_the_actual_cast_cooldown()
    {
        var before = Poe2Uniques.Current;
        try
        {
            var robe = new Poe2Items.ItemType("Metadata/Items/Armours/BodyArmours/FourBodyInt5", 2330, "Silk Robe",
                3512470103, 2, 3, 1, 1, ["Base", "LocalStats", "Mods", "Armour", "Sockets"], ClassName: "Body Armour");
            var types = new Dictionary<string, Poe2Items.ItemType> { [robe.Id] = robe };
            var reward = Restricted with { Name = "Temporalis", Word = 3373720792, Base = robe.Id, ManualOnly = true,
                Mods = [new("UniqueFlatCooldownRecovery1", 60215, [new("unique_cooldown_modifier_ms", -2000, -1000)])] };
            var book = Poe2Uniques.Current = new([reward]);
            var rng = new Random(27);
            for (int i = 0; i < 20; ++i)
            {
                int roll = Assert.Single(Assert.Single(book.Create(reward, types, rng)!.Mods).Values);
                Assert.InRange(roll, -2000, -1000);
                Assert.Equal(0, roll % 10);
            }
            var session = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, 200), itemTypes: types, items: [
                new(InstanceInventoriesPoe2.InventoryId(Poe2Equipment.BodyArmourRow), 0, 0, robe.Hash, 1,
                    Rarity: (byte)ItemRarity.Unique, Name: [3373720792], Mods: [new(60215, [-1800])])
            ]);
            session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
            var cast = new SkillCastPoe2(257, "test", new GrantedSkillPoe2(257, 7, 9), null, 1, null,
                new Poe2Gems.Combat(0, 0, [], 5, CooldownMs: 3000), [], null, 0, null, null, default, default, 0, 0, 0);
            Assert.Equal(1200, session.CooldownOf(cast).BaseMs);
            Assert.NotEmpty(session.Handle(TakeOff(Poe2Equipment.BodyArmourRow, session), 1));
            Assert.Empty(session.Worn[Poe2Equipment.BodyArmourRow]);
            Assert.Equal(3000, session.CooldownOf(cast).BaseMs);
        }
        finally { Poe2Uniques.Current = before; }
    }

    [Fact]
    public void Random_trial_jewel_chooses_distinct_families_and_restores_saved_values_without_rerolling()
    {
        var trial = Restricted with { ManualOnly = true, Mods = [
            new("radius", 25584, [new("local_jewel_effect_base_radius", 1150, 1150)], Implicit: true)
        ], RandomPair = [
            new("freeze", 22746, [new("base_self_freeze_duration_-%", 4, 6)], Family: 30),
            new("shock", 22719, [new("base_self_shock_duration_-%", 4, 6)], Family: 30),
            new("mana", 20019, [new("base_maximum_mana", 8, 8)], Family: 1)
        ] };
        var book = new Poe2Uniques([trial]);
        var random = new Random(42);
        for (int n = 0; n < 30; ++n)
        {
            var item = book.Create(trial, Types, random)!;
            Assert.Equal(3, item.Mods.Count);
            Assert.Single(item.Mods, m => m.Hash == 20019);
            Assert.Single(item.Mods, m => m.Hash is 22746 or 22719);
            var restored = book.Restore(Poe2Items.Create(Ring), 10, item.Mods, identified: true)!;
            Assert.Equal(item.Mods.ToArray(), restored.Mods.ToArray());
        }
        Assert.Null(book.Create(trial with { RandomPair = [.. trial.RandomPair!.Take(2)] }, Types, random));
    }

    [Fact]
    public void Special_rewards_do_not_leak_into_global_or_chance_rolls_even_on_a_matching_kill()
    {
        var manual = Restricted with { ManualOnly = true };
        var relic = Restricted with { Base = Relic.Id, Name = "test relic", Word = 11, Source = null };
        var book = new Poe2Uniques([manual, relic]);
        Assert.Empty(book.DropPool(Types).Drops);
        Assert.Null(book.ChanceUnique(Ring, Types, new Random(1)));
        Assert.Null(book.ChanceUnique(Relic, Types, new Random(1)));
        Assert.NotNull(book.Create(manual, Types, new Random(1)));
        Assert.NotNull(book.Create(relic, Types, new Random(1)));
        var sourced = new Poe2Uniques([Restricted]);
        Assert.Single(sourced.DropPool(Types).Drops);
        Assert.Null(sourced.ChanceUnique(Ring, Types, new Random(1)));
    }

    [Fact]
    public void Resolve_variants_keep_the_specific_jewel_slot_after_loading()
    {
        foreach (var (word, colour) in new (uint, string)[] { (4144159853, "Str"), (1139555517, "Int"), (1622751406, "Dex") })
        {
            var variant = Restricted with { Word = word, ManualOnly = true };
            var book = new Poe2Uniques([variant]);
            var made = book.Create(variant, Types, new Random(1))!;
            var restored = book.Restore(Poe2Items.Create(Ring), word, [], identified: true)!;
            foreach (var ring in new[] { made, restored })
            {
                Assert.Single(ring.Sockets);
                Assert.Equal("Metadata/Items/Jewels/Jewel" + colour, Poe2Uniques.RequiredJewel(ring));
                Assert.NotEmpty(ring.Payload());
            }
        }
    }

    [Fact]
    public void A_saved_word_that_no_longer_matches_the_base_stays_in_overflow()
    {
        var before = Poe2Uniques.Current;
        try
        {
            Poe2Uniques.Current = new([Restricted]);
            var original = new SavedItem(InstanceInventoriesPoe2.InventoryId(0), 0, 0, Relic.Hash, 1,
                Rarity: (byte)ItemRarity.Unique, Name: [10]);
            var session = new InstanceSessionPoe2(new PlayerObjectPoe2(10, 10, 200), itemTypes: Types, items: [original]);
            Assert.Empty(session.MainInventory);
            Assert.Equal(original, Assert.Single(session.SavedItems));
        }
        finally { Poe2Uniques.Current = before; }
    }

    [Fact]
    public void Flat_spirit_works_on_non_sceptres_and_a_no_physical_weapon_still_has_elemental_damage()
    {
        var weapon = Ring with { Weapon = new(10, 20, 1000, 11, 500) };
        var entry = Restricted with { Mods = [
            new("no physical", 201, [new("local_weapon_no_physical_damage", 1, 1)]),
            new("spirit", 202, [new("base_spirit_from_equipment", 35, 35)]),
            new("cold", 203, [new("local_minimum_added_cold_damage", 4, 4), new("local_maximum_added_cold_damage", 6, 6)])
        ] };
        var book = new Poe2Uniques([entry]);
        var item = book.Create(entry, Types, new Random(1))!;
        Assert.Equal(35, Poe2ItemProperties.Spirit(item, Ring, uniques: book));
        var damage = Poe2ItemProperties.Weapon(item, weapon, uniques: book)!;
        Assert.Equal((0, 0, 4, 6), (damage.PhysicalMinimum, damage.PhysicalMaximum, damage.ColdMinimum, damage.ColdMaximum));
    }

    [Fact]
    public void Equipment_thorns_add_once_to_regular_flat_thorns_and_the_stun_threshold_is_respected()
    {
        var before = Poe2Uniques.Current;
        try
        {
            var node = new Poe2Passives(new Dictionary<ushort, Poe2Passives.Node>
            {
                [99] = new(99, "thorns", "Thorns", [("thorns_minimum_physical_damage", 0, 3), ("thorns_maximum_physical_damage", 0, 3)])
            });
            var target = new Poe2Monster("Guard", 1, 10, new MonsterObjectPoe2(201, 200, 300, MonsterObjectPoe2.BaseComponents));
            var original = new SavedItem(InstanceInventoriesPoe2.InventoryId(Poe2Equipment.Ring1Row), 0, 0, Ring.Hash, 1,
                Rarity: (byte)ItemRarity.Unique, Name: [10], Mods: [new(111, [7, 7]), new(112, [5000])]);
            Poe2Uniques.Current = new([Restricted with { Mods = [
                new("thorns", 111, [new("thorns_minimum_base_physical_damage", 7, 7), new("thorns_maximum_base_physical_damage", 7, 7)]),
                new("threshold", 112, [new("stun_threshold_+", 5000, 5000)])
            ] }]);
            InstanceSessionPoe2 Fight(bool ring)
            {
                var session = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, 200), itemTypes: Types, items: ring ? [original] : [],
                    monsters: [target], passiveNodes: node, passives: [Poe2Passives.Encode(99, 0)]) { StunMessages = true };
                session.Handle(Convert.FromHexString("009A000000000000000000"), 0);
                _ = session.BossHitPlayer(0, _ => true, (100, 100), 1).ToList();
                return session;
            }
            var plain = Fight(false);
            Assert.Equal(297, plain.MonsterLife(0));
            Assert.True(plain.PlayerStunned(1));
            var equipped = Fight(true);
            Assert.Equal(290, equipped.MonsterLife(0));
            Assert.False(equipped.PlayerStunned(1));
        }
        finally { Poe2Uniques.Current = before; }
    }

    [Fact]
    public void A_repeated_catalogue_line_does_not_crash_restore_or_duplicate_a_saved_modifier()
    {
        var line = new Poe2Uniques.UniqueMod("test mod", 12, [new("base_maximum_life", 10, 20)]);
        var book = new Poe2Uniques([Restricted with { Mods = [line, line] }]);
        var item = book.Restore(Poe2Items.Create(Ring), 10, [new(ModSection.Explicit, 12, [18])], identified: true)!;
        Assert.Equal(18, Assert.Single(item.Mods).Values.Single());
        Assert.Equal((uint)10, Assert.Single(item.NameWords));
    }
}
