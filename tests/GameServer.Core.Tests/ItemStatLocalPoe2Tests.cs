using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit.Abstractions;

namespace GameServer.Core.Tests;

/// <summary>What an item's own (local) stats do, one mod at a time at its lowest and highest roll, against the same item
/// without it: the defences on the sheet, a weapon's hits, speed, critical hits and leech in a fight, block, Spirit. The
/// expected amount is worked out here from the base's own values and the mod's text.</summary>
public class ItemStatLocalPoe2Tests(ITestOutputHelper output)
{
    static readonly string[] Armour = ["local_physical_damage_reduction_rating_+%", "local_armour_and_evasion_+%", "local_armour_and_energy_shield_+%", "local_armour_and_evasion_and_energy_shield_+%"],
        Evasion = ["local_evasion_rating_+%", "local_armour_and_evasion_+%", "local_evasion_and_energy_shield_+%", "local_armour_and_evasion_and_energy_shield_+%"],
        Shield = ["local_energy_shield_+%", "local_armour_and_energy_shield_+%", "local_evasion_and_energy_shield_+%", "local_armour_and_evasion_and_energy_shield_+%"];

    static int Nearest(double v) => (int)Math.Floor(v + 0.5);
    static uint Row(Poe2Items.ItemType type) => ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(type));

    static int Sheet(InstanceSessionPoe2 s, uint key) => s.Sheet.Stats.Where(x => x.Key == key).Sum(x => x.Value);

    // Every mod of the table that has one of the stats, once per set of ranges, with its lowest and its highest values.
    internal static IEnumerable<(Poe2ModTable.Mod Mod, SavedMod Rolled, Func<string, int> Of)> Rolls(Func<string, bool> stat) =>
        from mod in ItemWorldPoe2.Mods.Mods
        where mod.Domain != Poe2ModTable.JewelDomain && mod.Stats.Any(s => stat(s.Id))
        group mod by string.Join(";", mod.Stats) into same
        let m = same.First()
        from high in new[] { false, true }
        let values = m.Stats.Select(s => high ? s.Max : s.Min).ToList()
        select (m, new SavedMod(m.Hash, values), (Func<string, int>)(id => m.Stats.Select((s, i) => s.Id == id ? values[i] : 0).Sum()));

    void Report(List<string> faults, int n, int least)
    {
        output.WriteLine($"{n} measured");
        Assert.True(faults.Count == 0, $"{faults.Count} of {n}: {string.Join("\n", faults.Take(30))}");
        Assert.True(n >= least, $"only {n} measured");
    }

    [Theory]
    [InParts(3)]
    [Trait("Speed", "Slow")]
    public void Flat_and_increased_defences_raise_the_items_own_and_nothing_else(int part, int parts)
    {
        if (!ItemWorldPoe2.Ready) return;
        var bases = new[] { "Body Armour", "Helmet", "Gloves", "Boots", "Buckler", "Focus" }.SelectMany(c => ItemWorldPoe2.Types.Values.Where(t => t.ClassName == c
            && Poe2Items.IsGeneralGearBase(t) && t.Armour is not null && t.Implicits is not { Length: > 0 } && Item.CanSerialize(t.Components))
            .GroupBy(t => (t.Armour!.Armour > 0, t.Armour.Evasion > 0, t.Armour.EnergyShield > 0)).Select(g => g.MaxBy(t => t.DropLevel)!)).ToList();
        // A second piece without mods: a local increase must leave it alone.
        var belt = ItemWorldPoe2.Plain("Body Armour");
        var faults = new List<string>();
        int n = 0;
        var cases = new List<(Poe2Items.ItemType Type, Poe2ModTable.Mod Mod, SavedMod Rolled, Func<string, int> Of)>();
        foreach (var type in bases)
            foreach (var (mod, rolled, of) in Rolls(id => Armour.Concat(Evasion).Concat(Shield).Contains(id) || id is "local_base_physical_damage_reduction_rating" or "local_base_evasion_rating" or "local_energy_shield"))
            {
                // A hybrid mod's life or Spirit is not looked at here.
                if (n++ % 3 != 0 && type.ClassName != "Body Armour") continue;
                cases.Add((type, mod, rolled, of));
            }
        Parallel.ForEach(InPartsAttribute.Of(cases, part, parts), new ParallelOptions { MaxDegreeOfParallelism = 8 }, c =>
            {
                var (type, mod, rolled, of) = c;
                var other = type.ClassName == "Body Armour" ? ItemWorldPoe2.Plain("Helmet") : belt;
                var s = ItemWorldPoe2.World([ItemWorldPoe2.Item(type, [rolled]) with { InventoryId = Row(type) }, ItemWorldPoe2.Item(other) with { InventoryId = Row(other) }]);
                int Of(int own, int others, string flat, string[] increases) => WholeItemsPoe2.Client(own + of(flat), 0, increases.Sum(of)) + others;
                var expected = (Of(type.Armour!.Armour, other.Armour!.Armour, "local_base_physical_damage_reduction_rating", Armour),
                    Of(type.Armour.Evasion, other.Armour.Evasion, "local_base_evasion_rating", Evasion),
                    Nearest(Of(type.Armour.EnergyShield, other.Armour.EnergyShield, "local_energy_shield", Shield)));
                var actual = (Sheet(s, Poe2CharacterStats.Armour), Sheet(s, Poe2CharacterStats.EvasionRating), s.Sheet.MaximumEnergyShield);
                if (actual != expected) lock (faults) faults.Add($"{mod.Id} {string.Join(",", rolled.Values)} on {type.Name}: {actual} instead of {expected}");
            });
        Report(faults, n, 1000);                         // of the whole list
    }

    [Fact]
    public void Quality_multiplies_the_items_defences_and_weapon_damage()
    {
        if (!ItemWorldPoe2.Ready) return;
        var vest = ItemWorldPoe2.Plain("Body Armour");
        var increased = ItemWorldPoe2.With(("local_physical_damage_reduction_rating_+%", 50));
        if (vest.Armour!.Armour == 0) vest = ItemWorldPoe2.Types.Values.Where(t => t.ClassName == "Body Armour" && Poe2Items.IsGeneralGearBase(t) && t.Armour is { Armour: > 0, Evasion: 0, EnergyShield: 0 }).MaxBy(t => t.DropLevel)!;
        var s = ItemWorldPoe2.World([ItemWorldPoe2.Item(vest, [increased], quality: 20) with { InventoryId = Row(vest) }]);
        Assert.Equal(Nearest(vest.Armour!.Armour * 1.2 * 1.5), Sheet(s, Poe2CharacterStats.Armour));

        var mace = ItemWorldPoe2.Plain("One Hand Mace");
        foreach (double roll in new[] { 0, 0.999999 })
            Assert.Equal(PlainAttackPoe2.Of(Nearest((roll == 0 ? mace.Weapon!.MinimumDamage : mace.Weapon!.MaximumDamage) * 1.2)), Hit(mace, [], roll, quality: 20).Damage);
    }

    static (int Damage, double Seconds, InstanceSessionPoe2 Session) Hit(Poe2Items.ItemType weapon, SavedMod[] mods, double roll, int quality = 0, SavedItem[]? more = null, Poe2Monsters.LevelStats? stats = null)
    {
        var s = ItemWorldPoe2.World([ItemWorldPoe2.Item(weapon, mods, quality: quality) with { InventoryId = Row(weapon) }, .. more ?? []],
            monsters: ItemWorldPoe2.Dummies(stats, (205, 200)), roll: roll);
        if (roll == 0) s.BonusPlayerStats["critical_strike_chance_+%"] = -100;   // the lowest roll would also be a critical hit
        int before = s.MonsterLife(0);
        s.Handle(PresetWorldPoe2.UseOn(Poe2StartingSkills.WeaponAttackId, s.MonsterId(0), 205, 200), 1);
        double seconds = s.LastPlayerAction?.Seconds ?? double.NaN;
        s.Handle(Convert.FromHexString("01AC00"), 1.02);
        for (double t = 1.02; t < 5 && s.MonsterLife(0) == before; t += 1 / 60.0) s.Tick(t);
        return (before - s.MonsterLife(0), seconds, s);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Added_and_increased_weapon_damage_is_dealt_by_the_weapons_own_attack()
    {
        if (!ItemWorldPoe2.Ready) return;
        string[] types = ["physical", "fire", "cold", "lightning", "chaos"];
        var faults = new List<string>();
        int n = 0;
        foreach (string className in new[] { "One Hand Mace", "Bow", "Spear", "Warstaff", "Crossbow" })
        {
            var weapon = ItemWorldPoe2.Types.Values.Where(t => t.ClassName == className && Poe2Items.IsGeneralGearBase(t) && t.Weapon is not null && Item.CanSerialize(t.Components)
                && (t.Implicits ?? []).All(i => i.Stats.Length == 0)).MaxBy(t => t.DropLevel);
            if (weapon is null) continue;
            var (plainLow, plainHigh) = (Hit(weapon, [], 0).Damage, Hit(weapon, [], 0.999999).Damage);
            double share = PlainAttackPoe2.Share(weapon, 100);     // what the attack deals of each type
            if ((plainLow, plainHigh) != (Nearest(weapon.Weapon!.MinimumDamage * share), Nearest(weapon.Weapon.MaximumDamage * share)))
                faults.Add($"{weapon.Name} plain: {plainLow}-{plainHigh} instead of {weapon.Weapon.MinimumDamage}-{weapon.Weapon.MaximumDamage}");
            Parallel.ForEach(Rolls(id => id == "local_physical_damage_+%" || id.StartsWith("local_minimum_added_", StringComparison.Ordinal)).ToList(), new ParallelOptions { MaxDegreeOfParallelism = 8 }, c =>
            {
                var (mod, rolled, of) = c;
                if (mod.Stats.Any(st => st.Id.StartsWith("local_") && !st.Id.Contains("added") && st.Id is not "local_physical_damage_+%" and not "local_accuracy_rating")) return;
                Interlocked.Increment(ref n);
                int Expected(int own, string end) => Nearest(WholeItemsPoe2.Client(own + of($"local_{end}_added_physical_damage"), 0, of("local_physical_damage_+%")) * (float)share)
                    + types.Skip(1).Sum(t => Nearest(of($"local_{end}_added_{t}_damage") * (float)share));     // the client's single precision: 275 x 3.62 is 995
                var expected = (Expected(weapon.Weapon.MinimumDamage, "minimum"), Expected(weapon.Weapon.MaximumDamage, "maximum"));
                var actual = (Hit(weapon, [rolled], 0).Damage, Hit(weapon, [rolled], 0.999999).Damage);
                if (actual != expected) lock (faults) faults.Add($"{mod.Id} {string.Join(",", rolled.Values)} on {weapon.Name}: {actual} instead of {expected}");
            });
        }
        Report(faults, n, 300);
    }

    // The muzzle is some cells ahead of the player: a monster nearer than it is found by the client's check between the two
    // (check_for_targets_between_initiator_and_projectile_source), which needs the shot's Projectiles row.
    [Fact]
    public void A_bows_and_a_crossbows_own_shot_strikes_a_monster_at_every_distance()
    {
        if (!ItemWorldPoe2.Ready) return;
        var missed = new List<string>();
        foreach (string className in new[] { "Bow", "Crossbow" })
        {
            var weapon = ItemWorldPoe2.Plain(className);
            for (int x = 2; x <= 30; x++)
            {
                var s = ItemWorldPoe2.World([ItemWorldPoe2.Item(weapon) with { InventoryId = Row(weapon) }], monsters: ItemWorldPoe2.Dummies(null, (200 + x, 200)), roll: 0.5);
                int before = s.MonsterLife(0);
                s.Handle(PresetWorldPoe2.UseOn(Poe2StartingSkills.WeaponAttackId, s.MonsterId(0), (short)(200 + x), 200), 1);
                for (double t = 1.02; t < 4 && s.MonsterLife(0) == before; t += 1 / 60.0) s.Tick(t);
                if (s.MonsterLife(0) == before) missed.Add($"{weapon.Name} at {x} cells");
            }
        }
        Assert.Empty(missed);
    }

    [Fact]
    public void Attack_speed_shortens_the_attack()
    {
        if (!ItemWorldPoe2.Ready) return;
        var faults = new List<string>();
        int n = 0;
        foreach (string className in new[] { "One Hand Mace", "Bow", "Spear" })
        {
            var weapon = ItemWorldPoe2.Types.Values.Where(t => t.ClassName == className && Poe2Items.IsGeneralGearBase(t) && t.Weapon is not null && (t.Implicits ?? []).All(i => i.Stats.Length == 0)).MaxBy(t => t.DropLevel)!;
            double plain = Hit(weapon, [], 0).Seconds;
            foreach (var (mod, rolled, of) in Rolls(id => id == "local_attack_speed_+%"))
            {
                n++;
                double seconds = Hit(weapon, [rolled], 0).Seconds, expected = plain * 100 / (100 + of("local_attack_speed_+%"));
                if (Math.Abs(seconds - expected) > 0.0025) faults.Add($"{mod.Id} {string.Join(",", rolled.Values)} on {weapon.Name}: {seconds} s instead of {expected}, plain {plain}");
            }
        }
        Report(faults, n, 40);
    }

    [Fact]
    public void Critical_chance_and_bonus_and_accuracy_of_the_weapon()
    {
        if (!ItemWorldPoe2.Ready) return;
        var mace = ItemWorldPoe2.Plain("One Hand Mace");
        var plain = Hit(mace, [], 0.5).Session;
        double accuracy = plain.PlayerAccuracy(6), bonus = plain.PlayerAttackCriticalBonus(6);
        Assert.Equal(mace.Weapon!.Critical / 100.0, plain.PlayerAttackCriticalChance(Poe2StartingSkills.WeaponAttackId, 6), 2);
        var faults = new List<string>();
        int n = 0;
        foreach (var (mod, rolled, of) in Rolls(id => id is "local_critical_strike_chance" or "local_critical_strike_chance_+%" or "local_critical_strike_multiplier_+" or "local_accuracy_rating"))
        {
            n++;
            var s = Hit(mace, [rolled], 0.5).Session;
            var expected = (Math.Round((mace.Weapon.Critical + of("local_critical_strike_chance")) * (100 + of("local_critical_strike_chance_+%")) / 100.0) / 100, bonus + of("local_critical_strike_multiplier_+"), accuracy + of("local_accuracy_rating") + of("accuracy_rating"));
            var actual = (s.PlayerAttackCriticalChance(Poe2StartingSkills.WeaponAttackId, 6), (double)s.PlayerAttackCriticalBonus(6), s.PlayerAccuracy(6));
            if (Math.Abs(actual.Item1 - expected.Item1) > 0.011 || actual.Item2 != expected.Item2 || actual.Item3 != expected.Item3)
                faults.Add($"{mod.Id} {string.Join(",", rolled.Values)}: {actual} instead of {expected}");
        }
        Report(faults, n, 40);
    }

    [Fact]
    public void Block_chance_of_a_shield()
    {
        if (!ItemWorldPoe2.Ready) return;
        var shield = ItemWorldPoe2.Types.Values.Where(t => t.Block is > 0 && Poe2Items.IsGeneralGearBase(t) && Item.CanSerialize(t.Components)).MaxBy(t => t.DropLevel)!;
        int Chance(params SavedMod[] mods) => ItemWorldPoe2.World([ItemWorldPoe2.Item(shield, mods) with { InventoryId = Row(shield) }]).PlayerBlockChance(1);
        Assert.Equal(shield.Block, Chance());
        var faults = new List<string>();
        int n = 0;
        foreach (var (mod, rolled, of) in Rolls(id => id == "local_block_chance_+%"))
        {
            n++;
            int expected = shield.Block!.Value * (100 + of("local_block_chance_+%")) / 100, actual = Chance(rolled);
            if (actual != expected) faults.Add($"{mod.Id} {string.Join(",", rolled.Values)}: {actual} instead of {expected}");
        }
        Report(faults, n, 6);
    }

    // "{0}% reduced Attribute Requirements" of the item itself: what it asks for.
    [Fact]
    public void Reduced_attribute_requirements_let_a_weaker_character_use_the_item()
    {
        if (!ItemWorldPoe2.Ready) return;
        var body = ItemWorldPoe2.Types.Values.Where(t => t.ClassName == "Body Armour" && Poe2Items.IsGeneralGearBase(t) && Item.CanSerialize(t.Components)
            && (t.Implicits ?? []).Length == 0 && t.Requirements is { Strength: > 0, Dexterity: 0, Intelligence: 0 }).MaxBy(t => t.Requirements!.Strength)!;
        var amulet = ItemWorldPoe2.Plain("Amulet");
        int asks = body.Requirements!.Strength, own = Poe2Classes.Of(CharacterClass.Warrior).Strength, n = 0;
        foreach (var (mod, rolled, of) in Rolls(id => id == "local_attribute_requirements_+%"))
        {
            if (mod.Stats.Count != 1) continue;
            n++;
            int less = asks * (100 + of("local_attribute_requirements_+%")) / 100;
            bool Counts(SavedMod[] mods, int strength)
            {
                var s = ItemWorldPoe2.World([ItemWorldPoe2.Item(body, mods) with { InventoryId = Row(body) },
                    ItemWorldPoe2.Item(amulet, [ItemWorldPoe2.With(("additional_strength", strength - own))]) with { InventoryId = Row(amulet) }], requirements: true);
                Assert.Equal(strength, s.Sheet.Strength);
                return s.Sheet.Stats.Where(x => x.Key == Poe2CharacterStats.Armour).Sum(x => x.Value) == body.Armour!.Armour;
            }
            Assert.True(Counts([rolled], less), $"{mod.Id} at {less}");
            Assert.False(Counts([rolled], less - 1), $"{mod.Id} at {less - 1}");
            Assert.False(Counts([], less), $"{mod.Id}: without it at {less}");
        }
        Assert.True(n >= 4, $"only {n} measured");
    }

    // "{0}% increased effect of Socketed Augment Items" on the item the runes are in, and only there; an attribute rune in a wand too
    // (its row for wands holds bonded stats alone).
    [Theory]
    [InlineData("Boots", 0, 9)]
    [InlineData("Boots", 60, 14)]      // 9 + 5.4, the part of a point lost
    [InlineData("Wand", 0, 9)]
    public void Increased_effect_of_socketed_items_raises_a_rune(string className, int effect, int strength)
    {
        if (!ItemWorldPoe2.Ready) return;
        var (host, rune) = (ItemWorldPoe2.Plain(className), ItemWorldPoe2.Types.Values.First(t => t.Name == "Robust Rune"));
        SavedMod[] mods = effect == 0 ? [] : [ItemWorldPoe2.Mod("EssenceLocalRuneAndSoulCoreEffect1", effect)];
        var without = ItemWorldPoe2.World([ItemWorldPoe2.Item(host, mods) with { InventoryId = Row(host) }]);
        var with = ItemWorldPoe2.World([ItemWorldPoe2.Item(host, mods, sockets: [rune.Hash]) with { InventoryId = Row(host) }]);
        Assert.Equal(strength, with.Sheet.Strength - without.Sheet.Strength);
    }

    // The time a crossbow skill loads: the weapon's own (Tense Crossbow 850 ms), its local speeds, the player's, a support's.
    [Theory]
    [InlineData(null, 0, null, 0, null, 850)]
    [InlineData("local_reload_speed_+%", 25, null, 0, null, 680)]
    [InlineData("local_attack_speed_+%", 25, null, 0, null, 680)]
    [InlineData(null, 0, "reload_speed_+%", 25, null, 680)]
    [InlineData(null, 0, "attack_speed_+%", 25, null, 680)]
    [InlineData("local_reload_speed_+%", 25, "reload_speed_+%", 25, null, 544)]
    [InlineData(null, 0, null, 0, "Nimble Reload", 531)]      // 60 % increased: 531.25
    public void Reload_speed_shortens_the_loading(string? local, int own, string? stat, int value, string? support, int milliseconds)
    {
        if (!ItemWorldPoe2.Ready) return;
        var crossbow = ItemWorldPoe2.Types.Values.First(t => t.Name == "Tense Crossbow");
        var gem = PresetWorldPoe2.Gems.Gems.First(g => g.Name == "Fragmentation Rounds");
        List<SavedGem> gems = [new(gem.Hash, 1, 0)];
        if (support is not null) gems.Add(new(PresetWorldPoe2.Gems.Gems.First(g => g.Name == support).Hash, 1, 0, 0));
        // Whether the shot is loaded this long after the use that loads it.
        bool Fires(double after)
        {
            var s = ItemWorldPoe2.World([ItemWorldPoe2.Item(crossbow, local is null ? [] : [ItemWorldPoe2.With((local, own))]) with { InventoryId = Row(crossbow) }],
                monsters: ItemWorldPoe2.Dummies(null, (215, 200)), gems: gems);
            if (stat is not null) s.BonusPlayerStats[stat] = value;
            uint skill = InstanceGemsPoe2.GemSkillId(0);
            // The first use only switches to the ammunition; the shot empties the clip and the next use reloads it.
            void Use(uint id, double at)
            {
                s.Handle(PresetWorldPoe2.UseAt(id, 15, 0), at);
                s.Handle(Convert.FromHexString("01AC00"), at + 0.0005);
            }
            Use(skill, 1);
            s.Tick(2);
            Assert.Equal(1, s.LoadedBolts(skill));
            Use(s.NextAmmoUse(skill), 3);
            s.Tick(10.9);
            Assert.Equal(0, s.LoadedBolts(skill));
            Use(skill, 11);
            s.Tick(11 + after);
            Use(skill | 1u << 12, 11 + after);
            return s.LastPlayerAction is { Start: var start } && start > 11.001;
        }
        Assert.False(Fires((milliseconds - 2) / 1000.0));
        Assert.True(Fires((milliseconds + 2) / 1000.0));
    }

    // A crossbow without a reload time in the data loads in a fixed time that no speed changes; the first weapon of a class had none.
    [Fact]
    public void Every_crossbow_that_loads_has_its_reload_time()
    {
        if (!ItemWorldPoe2.Ready) return;
        var crossbows = ItemWorldPoe2.Types.Values.Where(t => t.ClassName == "Crossbow" && t.Weapon is not null).ToList();
        Assert.True(crossbows.Count > 30);
        Assert.Equal(["Trarthan Cannon"], crossbows.Where(t => t.Weapon!.ReloadMs <= 0).Select(t => t.Name));     // "Cannot load or fire Ammunition"
        Assert.Equal(800, crossbows.Single(t => t.Name == "Makeshift Crossbow").Weapon!.ReloadMs);
    }

    // "+8 to Weapon Range" and the corruption's percentage: the weapon's reach, and how far off the player stops to strike.
    [Fact]
    public void Weapon_range_is_reach()
    {
        if (!ItemWorldPoe2.Ready) return;
        var mace = ItemWorldPoe2.Plain("One Hand Mace");
        int n = 0;
        foreach (var (mod, rolled, of) in Rolls(id => id is "local_weapon_range_+" or "local_+%_weapon_range"))
        {
            n++;
            Assert.Equal((mace.Weapon!.Range + of("local_weapon_range_+")) * (100 + of("local_+%_weapon_range")) / 100,
                Poe2ItemProperties.Weapon(Poe2Items.Create(mace) with { Mods = [new(ModSection.Explicit, rolled.Hash, rolled.Values)] }, mace, ItemWorldPoe2.Mods)!.Range);
        }
        Assert.True(n >= 6, $"only {n} measured");
        double Stops(params (string, int)[] stats)
        {
            var s = ItemWorldPoe2.World([ItemWorldPoe2.Item(mace, stats.Length == 0 ? [] : [ItemWorldPoe2.With(stats)]) with { InventoryId = Row(mace) }],
                monsters: ItemWorldPoe2.Dummies(null, (240, 200)));
            s.Handle(PresetWorldPoe2.UseOn(Poe2StartingSkills.WeaponAttackId, s.MonsterId(0), 240, 200), 1);
            s.Handle(Convert.FromHexString("01AC00"), 1.02);
            for (double t = 1.02; t < 8; t += 1 / 60.0) s.Tick(t);
            return 240 - s.Walk.Cell(8).X;
        }
        // The client's reach (Poe2ClientReach) counts the range in cells.
        double plain = Stops(), flat = Stops(("local_weapon_range_+", 8)), percent = Stops(("local_+%_weapon_range", 100));
        Assert.InRange(flat - plain, 7, 9);
        Assert.InRange(percent - plain, mace.Weapon!.Range - 1, mace.Weapon.Range + 1);
    }

    // Every mod with a flat "to Attacks" on a ring: the mace's own attack deals that much more, of each type.
    [Fact]
    public void Added_attack_damage_of_a_ring_is_dealt_with_the_weapons_own_attack()
    {
        if (!ItemWorldPoe2.Ready) return;
        string[] types = ["physical", "fire", "cold", "lightning", "chaos"];
        var (mace, ring) = (ItemWorldPoe2.Plain("One Hand Mace"), ItemWorldPoe2.Plain("Ring"));
        int Strike(SavedMod[] mods, double roll) => Hit(mace, [], roll, more: [ItemWorldPoe2.Item(ring, mods) with { InventoryId = Row(ring) }]).Damage;
        // The attack deals its share of each type, the mace's physical damage together with the ring's.
        Assert.Equal((PlainAttackPoe2.Of(mace.Weapon!.MinimumDamage), PlainAttackPoe2.Of(mace.Weapon.MaximumDamage)), (Strike([], 0), Strike([], 0.999999)));
        var faults = new List<string>();
        int n = 0;
        foreach (var (mod, rolled, of) in Rolls(id => id.StartsWith("attack_minimum_added_", StringComparison.Ordinal)))
        {
            if (mod.Stats.Any(s => !s.Id.StartsWith("attack_", StringComparison.Ordinal) || !s.Id.Contains("_added_"))) continue;
            n++;
            int Expected(int own, string end) => types.Sum(t => PlainAttackPoe2.Of((t == "physical" ? own : 0) + of($"attack_{end}_added_{t}_damage")));
            var expected = (Expected(mace.Weapon.MinimumDamage, "minimum"), Expected(mace.Weapon.MaximumDamage, "maximum"));
            var actual = (Strike([rolled], 0), Strike([rolled], 0.999999));
            if (actual != expected) faults.Add($"{mod.Id} {string.Join(",", rolled.Values)}: {actual} instead of {expected}");
        }
        Report(faults, n, 40);
    }

    // What a hit leaves to leech: the share of the physical damage, from the weapon's own mod and from a ring's, never of its fire.
    [Fact]
    public void Leech_takes_its_share_of_the_physical_damage()
    {
        if (!ItemWorldPoe2.Ready) return;
        var (mace, ring) = (ItemWorldPoe2.Plain("One Hand Mace"), ItemWorldPoe2.Plain("Ring"));
        var faults = new List<string>();
        int n = 0;
        foreach (string pool in new[] { "life", "mana" })
            foreach (string stat in new[] { $"local_{pool}_leech_from_physical_damage_permyriad", $"base_{pool}_leech_from_physical_attack_damage_permyriad" })
                foreach (var (mod, rolled, of) in Rolls(id => id == stat))
                {
                    if (mod.Stats.Count != 1) continue;
                    n++;
                    bool local = stat.StartsWith("local_", StringComparison.Ordinal);
                    // Fire on the weapon too: none of it is leeched.
                    SavedMod[] weapon = [ItemWorldPoe2.With(("local_minimum_added_fire_damage", 50), ("local_maximum_added_fire_damage", 50)), .. local ? new[] { rolled } : []];
                    var (damage, _, s) = Hit(mace, weapon, 0.999999, more: local ? [] : [ItemWorldPoe2.Item(ring, [rolled]) with { InventoryId = Row(ring) }]);
                    var left = s.LeechLeft;
                    double expected = (damage - PlainAttackPoe2.Of(50)) * of(stat) / 10_000.0, actual = pool == "life" ? left.Life : left.Mana;
                    if (damage != PlainAttackPoe2.Of(mace.Weapon!.MaximumDamage) + PlainAttackPoe2.Of(50) || Math.Abs(actual - expected) > 1e-6 || (pool == "life" ? left.Mana : left.Life) != 0)
                        faults.Add($"{mod.Id} {string.Join(",", rolled.Values)}: {left} of {damage} instead of {expected}");
                }
        Report(faults, n, 16);
    }
}
