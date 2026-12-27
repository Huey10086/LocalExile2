using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit;

namespace GameServer.Core.Tests;

public class MinionEquipmentStatsTests
{
    const string Warrior = "Metadata/Monsters/Skeletons/PlayerSummoned/SkeletonWarriorPlayerSummoned";
    const string Life = "minion_maximum_life_+%", Revive = "minion_resummon_speed_+%", Damage = "minion_damage_+%";

    static Poe2Monster Actor(string id, ushort row, int x, uint life, int damage)
    {
        var variety = new Poe2Monsters.Variety(id, row, [.. MonsterObjectPoe2.BaseComponents], AttackSpeed: 1000,
            MaximumAttackDistance: 6, MovementSpeed: 30, MaxAgroRange: 40);
        return new(id, row, 2, new MonsterObjectPoe2(x, 200, life, MonsterObjectPoe2.BaseComponents,
            Skills: [new(ActorSkillsPoe2.FirstSkillId, 21391, 26777)]), variety, null, new Poe2Monsters.Attack(damage, damage, 1000, 6, 21391, 26777));
    }

    static readonly Poe2Monster Shared = Actor(Warrior, 1653, 0, 100, 20);

    static InstanceSessionPoe2 Session(string stat, int value, int enemyDamage = 0, int passive = 0)
    {
        var wand = new Poe2Items.ItemType("Metadata/Items/Weapons/OneHandWeapons/Wands/FourWand1", 2154, "Wand",
            0x11223344, 1, 3, 1, 100, ["Base", "Mods", "Wieldable", "Weapon", "Quality", "Sockets"], ItemClass: 8,
            Stance: 2, Wieldable: 2, ClassName: "Wand");
        var mod = new Poe2ModTable.Mod(stat, 1, stat, Poe2ModTable.Prefix, 1, 0, [stat], [new(stat, value, value)], [("default", 1)]);
        var item = new SavedItem(InstanceInventoriesPoe2.InventoryId(Poe2Equipment.Weapon1Row), 0, 0, wand.Hash, 1,
            Rarity: 1, Mods: [new SavedMod(1, [value])]);
        var nodes = new Poe2Passives(new Dictionary<ushort, Poe2Passives.Node> { [42] = new(42, "minions", "Minions", [(stat, 555, passive), ("base_maximum_life", 556, 100_000)]) });
        const int row = 4370;
        const string skill = "SummonSkeletalWarriorsPlayer";
        var c = new Poe2Gems.Combat(0, 0, [], MinionLevel: 2)
        {
            Stats = new Dictionary<string, int> { ["minion_base_resummon_time_ms"] = 3000, ["skill_desired_initial_amount"] = 2 }
        };
        var gem = new Poe2Gems.Gem("Metadata/Items/Gem/Warrior", row, skill, row, row, row, 3, Poe2Gems.SkillKind, 1, 0, 0, 100,
            new Poe2Gems.Effect(row, skill, row, skill, skill, Minion: true), [new Poe2Gems.Level(1, 1, [1], c)]);
        var table = new Poe2Gems([gem], []);
        int[] gems = [Poe2Gems.Encode(row, 1, 0)];
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, Life: 100_000, Mana: 200,
            Skills: [.. InstanceGemsPoe2.Skills(table, gems)]), gemTable: table, gems: gems, random: new Random(1),
            monsters: enemyDamage == 0 ? [] : [Actor("Metadata/Monsters/Live", 1735, 203, 5000, enemyDamage)],
            itemTypes: new Dictionary<string, Poe2Items.ItemType> { [wand.Id] = wand }, items: [item], mods: new Poe2ModTable([mod]),
            passiveNodes: nodes, passives: [42]) { MinionOf = (id, level) => id == Warrior ? Shared : null };
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        return session;
    }

    [Theory]
    [InlineData(30, 20, 150)]
    [InlineData(-50, 0, 50)]
    [InlineData(-50, -50, 1)]
    public void Life_is_additive_and_applies_once_to_each_copy(int gear, int passive, int expected)
    {
        var s = Session(Life, gear, passive: passive);
        s.Tick(.1);
        s.Tick(.7);
        Assert.Equal(2, s.MinionIds.Count);
        Assert.All(s.MinionIds, id => Assert.Equal(expected, s.MinionLife(id)));
        Assert.Equal(100u, Shared.Object.Life);
    }

    [Fact]
    public void Swapping_gear_updates_the_same_living_minion_without_healing_it()
    {
        var s = Session(Life, 50, enemyDamage: 30);
        s.Tick(.1);
        var id = Assert.Single(s.MinionIds);
        Assert.Equal(150, s.MinionLife(id));
        double now = .1;
        while (s.MinionLife(id) == 150 && now < 8) s.Tick(now += .05);
        Assert.Equal(120, s.MinionLife(id));
        s.Handle(Convert.FromHexString("00FE0001"), now += .01);
        var messages = s.Tick(now += .01);
        Assert.Equal(80, s.MinionLife(id));
        Assert.Contains(messages, m => m.SequenceEqual(InstanceCombatPoe2.StatsUpdate(id, [(Poe2CharacterStats.MaximumLife, 100)])));
        s.Handle(Convert.FromHexString("00FE0000"), now += .01);
        s.Tick(now + .01);
        Assert.Equal(120, s.MinionLife(id));
    }

    [Theory]
    [InlineData(50, 2)]
    [InlineData(-50, 6)]
    [InlineData(0, 3)]
    public void Revive_speed_scales_death_delay_but_not_initial_rise(int speed, double delay)
    {
        var s = Session(Revive, speed, enemyDamage: 500);
        s.Tick(.1);
        s.Tick(.7);
        Assert.Equal(2, s.MinionIds.Count);
        var originals = s.MinionIds.ToArray();
        double now = .7;
        while (s.MinionIds.Count == 2 && now < 8) s.Tick(now += .05);
        Assert.True(now < 8);
        s.Tick(now + delay - .01);
        Assert.Empty(s.MinionIds.Except(originals));
        s.Tick(now + delay + .01);
        Assert.NotEmpty(s.MinionIds.Except(originals));
    }

    [Fact]
    public void Global_damage_applies_once_to_normal_minion_hits()
    {
        var s = Session(Damage, 25, enemyDamage: 1);
        for (int i = 1; i < 180 && s.MonsterLife(0) == 5000; i++) s.Tick(i * .05);
        Assert.Equal(4975, s.MonsterLife(0));
    }
}
