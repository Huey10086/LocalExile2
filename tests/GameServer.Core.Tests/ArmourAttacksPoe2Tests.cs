using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using East = GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>The attacks that unique armour grants (InstanceSessionPoe2.ArmourAttacks.cs), used by hand from the item, at the first level an
/// item gives and at level 20 (item level 90).</summary>
[Collection(SharedState.Name)]
public class ArmourAttacksPoe2Tests : SharedState
{
    static bool Off => !PresetWorldPoe2.Ready || !ItemWorldPoe2.Ready || !Protocol.Poe2Build.Is100;
    const int Full = 100_000_000;
    static readonly uint Guillotine = InstanceSessionPoe2.ModSkillId(Poe2Equipment.BodyArmourRow);

    static readonly Poe2Items.ItemType Staff = ItemWorldPoe2.Ready ? ItemWorldPoe2.Types[East.Best(16)] : null!;

    // A quarterstaff and the Apron of Emiran, of its lines only the skill; nothing is critical.
    static InstanceSessionPoe2 Fight(int itemLevel, bool worn, params (int, int)[] cells) => Fight(itemLevel, worn, true, cells);

    static InstanceSessionPoe2 Fight(int itemLevel, bool worn, bool opened, params (int, int)[] cells)
    {
        (Poe2Uniques.Current, Poe2ModSkills.Current) = (ItemWorldPoe2.Uniques, ItemWorldPoe2.ModSkills);
        InstanceSessionPoe2.UntriedDefault = InstanceSessionPoe2.UntriedFrom(opened ? "GuillotineDropPlayer" : "-all");
        var own = ItemWorldPoe2.Uniques.ByName("Apron of Emiran")!;
        var type = ItemWorldPoe2.Types[own.Base];
        var grant = own.Mods.First(m => ItemWorldPoe2.ModSkills.Of(m.Hash) is not null);
        var apron = ItemWorldPoe2.Item(type, [new SavedMod(grant.Hash, [.. grant.Stats.Select(x => x.Max)])], unique: true, word: own.Word)
            with { ItemLevel = (byte)itemLevel, InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.BodyArmourRow) };
        var staff = ItemWorldPoe2.Item(Staff) with { InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.Weapon1Row) };
        var s = ItemWorldPoe2.World(worn ? [staff, apron] : [staff], CharacterClass.Monk, ItemWorldPoe2.Dummies(null, cells), roll: 0.5);
        s.CombatRandom = new ItemWorldPoe2.Always(0.5);
        s.ChargeRandom = new ItemWorldPoe2.Always(0.9999);
        s.Arrange("mana", 0.01, "on");
        s.Tick(0.1);
        return s;
    }

    static bool Has(InstanceSessionPoe2 s, uint id, string buff, double t) => (bool)WornStats.Call(s, "HasBuff", id, buff, t)!;

    [Theory]
    [InlineData(1, 1, 1.8)]
    [InlineData(90, 20, 6.52)]
    public void The_guillotine_falls_after_its_delay_bleeds_and_culls(int itemLevel, int level, double share)
    {
        if (Off) return;
        Assert.Equal(share, 1 + PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == "GuillotineDropPlayer").At(level)!.Combat!.Sets![0].Multiplier / 10000.0, 6);
        Assert.Equal(0, ItemWorldPoe2.Attack(Fight(itemLevel, false, (225, 200)), 1, skill: Guillotine, x: 225).Damage);

        Assert.DoesNotContain(Fight(itemLevel, true, false, (225, 200)).PlayerSkills, k => k.Id == Guillotine);      // not opened

        // 22 units are 20.2 cells: the second is within them of the first, the third is not. It falls where the first stands, 25 cells away.
        var s = Fight(itemLevel, true, (225, 200), (243, 200), (255, 200));
        var (damage, seconds) = ItemWorldPoe2.Attack(s, 1, skill: Guillotine, x: 225);
        var weapon = Staff.Weapon!;
        Assert.InRange(damage, weapon.MinimumDamage * share - 1, weapon.MaximumDamage * share + 1);
        Assert.InRange(damage, (weapon.MinimumDamage + weapon.MaximumDamage) / 2.0 * share * 0.95, (weapon.MinimumDamage + weapon.MaximumDamage) / 2.0 * share * 1.05);
        Assert.InRange(seconds, 2.5, 2.5 + 2 * weapon.AttackMs / 1000.0);          // half the attack speed
        double t = 1 + seconds;
        Assert.Equal((200, 200), s.PlayerCellAt(t));                                  // nothing walked
        Assert.True(s.MonsterLife(1) < Full);
        Assert.Equal(Full, s.MonsterLife(2));
        Assert.True(Has(s, s.MonsterId(0), "bleeding", t + 0.01));

        // The cooldown of 10 seconds.
        int left = s.MonsterLife(2);
        Assert.Equal(0, ItemWorldPoe2.Attack(s, 5.5, 2, Guillotine, 255).Damage);
        Assert.Equal(left, s.MonsterLife(2));

        // It culls at 35 % of a normal enemy's life, not above.
        int Left(double life)
        {
            var c = Fight(itemLevel, true, (225, 200));
            WornStats.SetMonsterLife(c, 0, (int)(Full * life));
            ItemWorldPoe2.Attack(c, 1, skill: Guillotine, x: 225);
            return c.MonsterLife(0);
        }
        Assert.Equal(0, Left(0.34));
        Assert.True(Left(0.36) > 0);
    }

    [Fact]
    public void Its_killing_blow_gives_Executioner_by_the_enemys_power()
    {
        if (Off) return;
        // A normal enemy has a power of 1: 5 %.
        InstanceSessionPoe2 Kill(double roll, out double at)
        {
            var s = Fight(1, true, (225, 200), (225, 260));
            s.ChargeRandom = new ItemWorldPoe2.Always(roll);
            WornStats.SetMonsterLife(s, 0, Full / 10);
            at = 1 + ItemWorldPoe2.Attack(s, 1, skill: Guillotine, x: 225).Seconds;
            Assert.Equal(0, s.MonsterLife(0));
            return s;
        }
        var none = Kill(0.055, out double t);
        Assert.False(Has(none, none.PlayerId, "executioner", t + 0.01));
        Assert.Equal(1.0, (double)WornStats.Call(none, "CullThreshold", 1, t + 0.01)!, 6);

        var s = Kill(0.045, out t);
        Assert.True(Has(s, s.PlayerId, "executioner", t + 0.01));
        Assert.Equal(2.0, (double)WornStats.Call(s, "CullThreshold", 1, t + 0.01)!, 6);
        for (double x = t; x < t + 19.9; x += 0.05) s.Tick(x);
        Assert.True(Has(s, s.PlayerId, "executioner", t + 19.9));
        for (double x = t + 19.9; x < t + 20.2; x += 0.05) s.Tick(x);
        Assert.False(Has(s, s.PlayerId, "executioner", t + 20.2));
        Assert.Equal(1.0, (double)WornStats.Call(s, "CullThreshold", 1, t + 20.2)!, 6);

        // A bleeding's kill is no killing blow.
        var bled = Fight(1, true, (225, 200));
        bled.ChargeRandom = new ItemWorldPoe2.Always(0);
        t = 1 + ItemWorldPoe2.Attack(bled, 1, skill: Guillotine, x: 225).Seconds;
        WornStats.SetMonsterLife(bled, 0, 1);
        for (double x = t; x < t + 2; x += 0.05) bled.Tick(x);
        Assert.Equal(0, bled.MonsterLife(0));
        Assert.False(Has(bled, bled.PlayerId, "executioner", t + 2));
    }

    // Crushing Fear of Horror's Flight: a strike for 110 to 343 % of the weapon's damage that culls; its kill sends a shockwave of 400 to
    // 1449 % round the enemy, "10% more Damage per Power of killed target", "5% more Area of Effect per Power of killed target".
    [Theory]
    [InlineData(1, 1, 1.1, 4)]
    [InlineData(90, 20, 3.43, 14.49)]
    public void Crushing_Fears_kill_sends_a_shockwave_by_the_enemys_power(int itemLevel, int level, double strike, double nova)
    {
        if (Off) return;
        var sets = PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == "CrushingFearPlayer").At(level)!.Combat!.Sets!;
        Assert.Equal((strike, nova), (1 + sets[0].Multiplier / 10000.0, 1 + sets[1].Multiplier / 10000.0));
        uint skill = InstanceSessionPoe2.ModSkillId(Poe2Equipment.GlovesRow);
        // The struck enemy 25 cells away, others behind it a cell apart, 20 to 45 cells from it.
        InstanceSessionPoe2 World(bool worn, bool opened, double life, MonsterRarity rarity)
        {
            (Poe2Uniques.Current, Poe2ModSkills.Current) = (ItemWorldPoe2.Uniques, ItemWorldPoe2.ModSkills);
            InstanceSessionPoe2.UntriedDefault = InstanceSessionPoe2.UntriedFrom(opened ? "CrushingFearPlayer" : "-all");
            var own = ItemWorldPoe2.Uniques.ByName("Horror's Flight")!;
            var grant = own.Mods.Single(m => ItemWorldPoe2.ModSkills.Of(m.Hash) is not null);
            var gloves = ItemWorldPoe2.Item(ItemWorldPoe2.Types[own.Base], [new SavedMod(grant.Hash, [.. grant.Stats.Select(x => x.Max)])], unique: true, word: own.Word)
                with { ItemLevel = (byte)itemLevel, InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.GlovesRow) };
            var staff = ItemWorldPoe2.Item(Staff) with { InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.Weapon1Row) };
            var all = ItemWorldPoe2.Dummies(null, [(225, 200), .. Enumerable.Range(20, 26).Select(d => (225 + d, 200))]).ToList();
            all[0] = all[0] with { Object = new MonsterObjectPoe2(225, 200, Full, MonsterObjectPoe2.BaseComponents) { Rarity = rarity } };
            var s = ItemWorldPoe2.World(worn ? [staff, gloves] : [staff], CharacterClass.Monk, all, roll: 0.5);
            s.CombatRandom = new ItemWorldPoe2.Always(0.5);
            s.Arrange("mana", 0.01, "on");
            s.Tick(0.1);
            WornStats.SetMonsterLife(s, 0, (int)(Full * life));
            return s;
        }
        var weapon = Staff.Weapon!;
        double mean = (weapon.MinimumDamage + weapon.MaximumDamage) / 2.0;
        Assert.Equal(0, ItemWorldPoe2.Attack(World(false, true, 1, MonsterRarity.Normal), 1, skill: skill, x: 225).Damage);
        Assert.DoesNotContain(World(true, false, 1, MonsterRarity.Normal).PlayerSkills, k => k.Id == skill);

        var alive = World(true, true, 1, MonsterRarity.Normal);
        Assert.InRange(ItemWorldPoe2.Attack(alive, 1, skill: skill, x: 225).Damage, mean * strike * 0.95, mean * strike * 1.05);
        Assert.All(Enumerable.Range(1, 26), i => Assert.Equal(Full, alive.MonsterLife(i)));          // no kill, no shockwave

        (int Reach, int Damage) Wave(double life, MonsterRarity rarity)
        {
            var s = World(true, true, life, rarity);
            ItemWorldPoe2.Attack(s, 1, skill: skill, x: 225);
            Assert.Equal(0, s.MonsterLife(0));
            var hurt = Enumerable.Range(1, 26).Where(i => s.MonsterLife(i) < Full).ToList();
            Assert.Equal(Enumerable.Range(1, hurt.Count), hurt);
            return (19 + hurt.Count, Full - s.MonsterLife(1));
        }
        var normal = Wave(0.3, MonsterRarity.Normal);
        var rare = Wave(0.09, MonsterRarity.Rare);
        Assert.InRange(normal.Damage, mean * nova * 1.1 * 0.95, mean * nova * 1.1 * 1.05);
        Assert.InRange(rare.Damage, mean * nova * 1.5 * 0.95, mean * nova * 1.5 * 1.05);             // a rare one has a power of 5
        // 30 units are 27.6 cells: 28.3 with 5 % more area, 30.9 with 25 %, and as much slack to both.
        Assert.InRange(normal.Reach, 28, 35);
        Assert.InRange(rare.Reach - normal.Reach, 2, 3);
    }
}
