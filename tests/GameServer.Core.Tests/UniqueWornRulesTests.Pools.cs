using GameServer.Core.Accounts;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

[Collection(nameof(Poe2Uniques))]
public sealed class UniqueWornRulesTestsPools
{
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

    private const string Zombie = "Metadata/Monsters/Test/Zombie";

    private static Poe2Monster Attacker()
    {
        var variety = new Poe2Monsters.Variety(Zombie, 1736, [.. MonsterObjectPoe2.BaseComponents], AttackSpeed: 2000,
            MaximumAttackDistance: 7, MovementSpeed: 7, MaxAgroRange: 40);
        return new(Zombie, 1736, 2, new MonsterObjectPoe2(205, 200, 20, MonsterObjectPoe2.BaseComponents), variety,
            new Poe2Monsters.LevelStats(2, 20, 10, 10, 0, 0, 0), new(100, 100, 2000, 7, 21391, 26777));
    }

    private static Poe2HitTypes.Hit Hit(Poe2DamageType type, int percent = 100) =>
        new("Test", new Dictionary<Poe2DamageType, int> { [type] = percent }, new Dictionary<string, int>());

    private static void FirstHit(InstanceSessionPoe2 s, int lifeLost, int shieldLost = 0)
    {
        int life = s.PlayerLife, shield = s.PlayerEnergyShield;
        s.Tick(0);
        s.Tick(1);
        Assert.Equal(InstanceSessionPoe2.DefenceOutcome.Hit, s.LastDefence);
        Assert.Equal(lifeLost, life - s.PlayerLife);
        Assert.Equal(shieldLost, shield - s.PlayerEnergyShield);
    }
    [Fact]
    public void Flat_life_converts_once_and_extra_energy_does_not_cost_life()
    {
        var row = new Poe2Classes.Row(1, CharacterClass.Witch, "test", 20, 30, 40);
        // 100 flat life, 35 converted, 15 gained. Each pool gets its own increase.
        var sheet = Poe2CharacterStats.For(row, 1, [
            ("base_maximum_life", 0, 32), ("maximum_life_+%", 0, 20),
            ("base_maximum_energy_shield", 0, 100), ("maximum_energy_shield_+%", 0, 50),
            ("maximum_life_%_to_convert_to_maximum_energy_shield", 0, 35),
            ("maximum_life_%_to_gain_as_maximum_energy_shield", 0, 15)]);
        Assert.Equal(78, sheet.MaximumLife);
        Assert.Equal(225, sheet.MaximumEnergyShield);
    }

    [Theory]
    [InlineData(90, 75)]
    [InlineData(25, 25)]
    [InlineData(-25, 0)]
    public void Life_to_armour_uses_only_positive_capped_chaos_resistance(int resist, int converted)
    {
        if (!Poe2Build.Is100) return;
        var row = new Poe2Classes.Row(1, CharacterClass.Witch, "test", 20, 30, 40);
        var sheet = Poe2CharacterStats.For(row, 1, [
            ("base_maximum_life", 0, 32), ("base_chaos_damage_resistance_%", 0, resist),
            ("maximum_life_%_to_convert_to_twice_as_much_armour_per_1%_chaos_resistance", 0, 1)]);
        Assert.Equal(100 - converted, sheet.MaximumLife);
        Assert.Equal(2 * converted, sheet.Stats.Where(e => e.Key == Poe2CharacterStats.Armour).Sum(e => e.Value));
    }

    [Fact]
    public void Level_penalty_strength_override_and_light_radius_clear_when_unequipped()
    {
        WithRing(s =>
        {
            var equipped = s.Sheet;
            Assert.Equal(equipped.Strength * 2, equipped.MaximumEnergyShield);
            if (Poe2Build.Is101) Assert.Contains((0x4b0u, 20), equipped.Stats);
            Remove(s);
            Assert.DoesNotContain(s.Sheet.Stats, e => e.Key == 0x4b0);
            Assert.Equal(s.Sheet.Strength + 29, equipped.Strength);
            Assert.Equal(s.Sheet.Dexterity - 1, equipped.Dexterity);
            Assert.Equal(s.Sheet.Intelligence - 1, equipped.Intelligence);
            Assert.Equal(0, s.Sheet.MaximumEnergyShield);
        }, ("additional_strength", 30), ("local_all_attributes_-_per_level", 1),
            ("unique_body_armour_maximum_energy_shield_override_is_%_of_strength", 200),
            ("base_maximum_energy_shield", 100), ("maximum_energy_shield_+%", 50), ("light_radius_+%", 20));
    }

    [Theory]
    [InlineData(0, 50)]
    [InlineData(20, 40)]
    [InlineData(100, 0)]
    public void Shield_then_mana_then_life_conserves_the_hit(int shield, int mana)
    {
        WithRing(s =>
        {
            int before = s.PlayerMana;
            FirstHit(s, 100 - shield - mana, shield);
            Assert.Equal(mana, before - s.PlayerMana);
        }, Hit(Poe2DamageType.Physical), (uint)shield, ("base_maximum_energy_shield", shield),
            ("base_maximum_mana", 100), ("base_damage_removed_from_mana_before_life_%", 50));
    }

    [Fact]
    public void A_landed_hit_grants_rage_even_when_fully_absorbed_by_shield()
    {
        WithRing(s =>
        {
            Assert.Equal(0, s.RageAt(0));
            FirstHit(s, 0, 100);
            Assert.Equal(5, s.RageAt(1));
            Assert.Equal(0, s.RageAt(6));
        }, Hit(Poe2DamageType.Physical), 100, ("base_maximum_energy_shield", 100),
            ("gain_x_rage_when_hit", 5));
    }

    [Fact]
    public void Mana_cannot_absorb_more_than_available()
    {
        WithRing(s =>
        {
            int before = s.PlayerMana;
            Assert.InRange(before, 1, 99);
            FirstHit(s, 100 - before);
            Assert.Equal(0, s.PlayerMana);
        }, Hit(Poe2DamageType.Physical), 0, ("base_damage_removed_from_mana_before_life_%", 100));
    }

    [Theory]
    [InlineData(0, 10)]
    [InlineData(100, 20)]
    public void Recoup_uses_the_whole_hit_and_speed_without_changing_the_total(int speed, int restored)
    {
        WithRing(s =>
        {
            FirstHit(s, 60, 40);
            int life = s.PlayerLife;
            s.Tick(2);
            Assert.Equal(restored, s.PlayerLife - life);
            Assert.Equal(restored, s.PlayerEnergyShield);
        }, Hit(Poe2DamageType.Physical), 40, ("base_maximum_energy_shield", 40),
            ("damage_taken_goes_to_life_over_4_seconds_%", 80), ("recoup_speed_+%", speed),
            ("life_recoup_also_applies_to_energy_shield", 1));
    }

    [Fact]
    public void A_recent_hit_removes_the_evasion_multiplier_for_four_seconds()
    {
        WithRing(s =>
        {
            Assert.Equal(214, s.PlayerEvasion(0));
            FirstHit(s, 100);
            Assert.Equal(107, s.PlayerEvasion(4.99));
            Assert.Equal(214, s.PlayerEvasion(5));
        }, Hit(Poe2DamageType.Physical), 0, ("base_evasion_rating", 100),
            ("double_evasion_rating_if_you_havent_been_hit_recently", 1), ("base_cannot_evade", 1));
    }
}
