using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

[Collection(nameof(Poe2Uniques))]
public sealed partial class UniqueWornRulesTests
{
    [Fact]
    public void Percentage_attributes_stack_additively_after_flats_and_feed_requirements_and_resources()
    {
        var cls = new Poe2Classes.Row(1, CharacterClass.Witch, "test", 20, 30, 40);
        var sheet = Poe2CharacterStats.For(cls, 1, [
            ("strength_+%", 0, 20), ("strength_+%", 0, 5),
            ("additional_all_attributes", 0, 10), ("additional_strength", 0, 10),
            ("dexterity_+%", 0, -10), ("intelligence_+%", 0, 10)
        ]);
        Assert.Equal((50, 36, 55), sheet.ForGems);
        Assert.Equal(128, sheet.MaximumLife);
        Assert.Equal(144, sheet.MaximumMana);
        Assert.Contains((Poe2CharacterStats.StrengthForRequirements, 50), sheet.Stats);
    }

    private static readonly Poe2Items.ItemType Ring = new("Metadata/Items/Rings/FourRingBase", 2697, "Ring",
        4268193763, 1, 1, 1, 1, ["Base", "LocalStats", "Mods", "Sockets"], ClassName: "Ring");

    private static void WithRing(Action<InstanceSessionPoe2> check, params (string Stat, int Roll)[] stats)
        => WithRing(check, null, 0, stats);

    private static void WithRing(Action<InstanceSessionPoe2> check, Poe2HitTypes.Hit? hit, uint shield,
        params (string Stat, int Roll)[] stats)
    {
        var prior = Poe2Uniques.Current;
        try
        {
            if (hit is not null) stats = [.. stats, ("base_maximum_life", 200)];
            var mods = stats.Select((s,i) => new Poe2Uniques.UniqueMod($"test{i}", (ushort)(1200+i),
                [new(s.Stat, s.Roll, s.Roll)])).ToArray();
            Poe2Uniques.Current = new([new("test", 19, Ring.Id, 120, "Ring", 1, null, "other", null, false, mods)]);
            var worn = new SavedItem(InstanceInventoriesPoe2.InventoryId(Poe2Equipment.Ring1Row), 0, 0, Ring.Hash, 1,
                Rarity: (byte)ItemRarity.Unique, Name: [19], Mods: [.. mods.Select(m => new SavedMod(m.Hash, [m.Stats[0].Min]))]);
            var s = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, 200, EnergyShield: shield),
                itemTypes: new Dictionary<string, Poe2Items.ItemType> { [Ring.Id] = Ring }, items: [worn],
                monsters: hit is null ? [] : [Attacker()]) { CombatRules = true };
            if (hit is not null)
                s.HitTypes = new([], new Dictionary<string, Poe2HitTypes.VarietyHits> { [Zombie] = new(hit, null) });
            s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), hit is null ? 0 : -InstanceSessionPoe2.ArrivalSeconds);
            check(s);
        }
        finally { Poe2Uniques.Current = prior; }
    }

    private static void Remove(InstanceSessionPoe2 s)
    {
        const byte row = Poe2Equipment.Ring1Row;
        s.Handle(Convert.FromHexString($"002A00{InstanceInventoriesPoe2.InventoryId(row):X8}{s.Worn[row].Single().Id:X8}000000"), 1.01);
        Assert.Empty(s.Worn[row]);
    }

    [Fact]
    public void Removing_a_percentage_item_updates_the_actual_sheet()
    {
        WithRing(s =>
        {
            var boosted = s.Sheet;
            Remove(s);
            var bare = s.Sheet;
            Assert.Equal((bare.Intelligence + 13) * 115 / 100, boosted.Intelligence);
            Assert.Equal(bare.MaximumMana + 2 * (boosted.Intelligence - bare.Intelligence), boosted.MaximumMana);
        }, ("additional_intelligence", 13), ("intelligence_+%", 15));
    }

    [Theory]
    [InlineData(12, 0, 12)]
    [InlineData(20, 25, 25)]
    [InlineData(0, 100, 0)]
    [InlineData(35, 100, 50)]
    public void Flat_block_works_without_a_shield_and_clears_on_removal(int flat, int increased, int expected)
    {
        WithRing(s =>
        {
            Assert.Equal(expected, s.PlayerBlockChance(1));
            Remove(s);
            Assert.Equal(0, s.PlayerBlockChance(1.02));
        }, ("additional_block_%", flat), ("block_chance_+%", increased));
    }

    [Fact]
    public void Paired_attribute_bonuses_feed_both_requirements_before_percentage_changes()
    {
        WithRing(s =>
        {
            var worn = s.Sheet;
            Remove(s);
            var bare = s.Sheet;
            Assert.Equal((bare.Strength + 30) * 120 / 100, worn.Strength);
            Assert.Equal(bare.Dexterity + 15, worn.Dexterity);
            Assert.Equal(bare.Intelligence + 25, worn.Intelligence);
        }, ("additional_strength_and_dexterity", 10), ("additional_strength_and_intelligence", 20),
           ("additional_dexterity_and_intelligence", 5), ("strength_+%", 20));
    }

    [Fact]
    public void Paired_resistances_stack_once_on_each_element_in_combat_and_on_sheet()
    {
        WithRing(s =>
        {
            Assert.Equal(23, s.PlayerResistance(Poe2DamageType.Fire, 1));
            Assert.Equal(20, s.PlayerResistance(Poe2DamageType.Cold, 1));
            Assert.Equal(8, s.PlayerResistance(Poe2DamageType.Lightning, 1));
            Assert.Equal(5, s.PlayerResistance(Poe2DamageType.Chaos, 1));
            if (GameServer.Core.Protocol.Poe2Build.Is100)
                Assert.Equal(new[] { 5, 5, 8, 8, 20, 20, 23, 23 }, s.Sheet.Resistances!.Select(r => r.Value).Order().ToArray());
            Remove(s);
            Assert.Empty(s.Sheet.Resistances ?? []);
        }, ("fire_and_cold_damage_resistance_%", 15), ("fire_and_lightning_damage_resistance_%", 8),
           ("cold_and_chaos_damage_resistance_%", 5));
    }

    [Theory]
    [InlineData(0, 0, 16)]
    [InlineData(1, 0, 1)]
    [InlineData(0, 1, 1)]
    public void Shared_regeneration_increases_both_pools_unless_life_regeneration_is_disabled(int noLife, int noRecovery, int expectedLife)
    {
        WithRing(s =>
        {
            const System.Reflection.BindingFlags fields = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            s.Tick(0);
            typeof(InstanceSessionPoe2).GetField("_playerLife", fields)!.SetValue(s, 1);
            typeof(InstanceSessionPoe2).GetField("_playerMana", fields)!.SetValue(s, 0);
            int maximum = (int)typeof(InstanceSessionPoe2).GetField("_maximumMana", fields)!.GetValue(s)!;
            s.Tick(1);
            Assert.Equal(expectedLife, s.PlayerLife);
            Assert.Equal((int)(maximum * InstanceSessionPoe2.ManaRegenPerSecond * 1.5), s.PlayerMana);
        }, ("base_life_regeneration_rate_per_minute", 600), ("life_and_mana_regeneration_rate_+%", 50),
           ("no_life_regeneration", noLife), ("life_recovery_from_regeneration_is_not_applied", noRecovery));
    }

    [Fact]
    public void No_elemental_resistances_ignores_bonuses_and_penalties_but_preserves_chaos()
    {
        WithRing(s =>
        {
            Assert.Equal(0, s.PlayerResistance(Poe2DamageType.Fire, 1));
            Assert.Equal(0, s.PlayerResistance(Poe2DamageType.Cold, 1));
            Assert.Equal(17, s.PlayerResistance(Poe2DamageType.Chaos, 1));
            Assert.DoesNotContain(s.Sheet.Resistances ?? [], r => r.Value is 38 or -20);
            Remove(s);
            Assert.Equal(0, s.PlayerResistance(Poe2DamageType.Chaos, 1.02));
        }, ("base_fire_damage_resistance_%",38), ("base_cold_damage_resistance_%",-20),
           ("base_chaos_damage_resistance_%",17), ("your_elemental_resistances_do_not_exist",1));
    }
}
