using System.Reflection;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>"Gain {0} Life per enemy killed" and its mana twin on worn gear, against the same character and ring without the stat
/// (Poe2PassiveStats.OnKill, the client's 0x142781be0 and 0x142781df0).</summary>
public class GearOnKillPoe2Tests
{
    const int Level = 10;
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static readonly byte[] PunchZombie = Convert.FromHexString("01A500000001020400FF08000010010000" + "00D2" + "000000C8");

    static readonly Poe2Items.ItemType Ring = new("Metadata/Items/Rings/FourRing1", 0x201, "Iron Ring", 0x201, 1, 1, 1, 100,
        ["Base", "LocalStats", "Mods"], ItemClass: 6, ClassName: "Ring", Tags: ["ring", "default"]);

    const string None = "light_radius_+%";   // a mod that a kill has nothing to do with

    static readonly (ushort Hash, string Stat)[] Stats =
    [
        (901, "base_life_gained_on_enemy_death"), (902, "base_mana_gained_on_enemy_death"), (903, "life_gained_on_enemy_death_per_level"),
        (904, "mana_gained_on_enemy_death_per_level"), (905, "life_gained_on_enemy_death_per_frenzy_charge"), (906, "maximum_mana_%_gained_on_kill"), (907, None),
    ];
    static readonly Poe2ModTable Mods = new([.. Stats.Select(s => new Poe2ModTable.Mod(s.Stat, s.Hash, s.Stat, Poe2ModTable.Prefix, 1, 0, [s.Stat],
        [new Poe2ModTable.ModStat(s.Stat, 1, 50)], [("default", 1)]))]);

    // What a kill gives a character with 1 life and 1 mana left.
    static (int Life, int Mana) Gained(string stat, int value, int frenzy)
    {
        var variety = new Poe2Monsters.Variety("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, [.. MonsterObjectPoe2.BaseComponents]);
        var zombie = new Poe2Monster(variety.Id, 1736, 2, new MonsterObjectPoe2(210, 200, 1, MonsterObjectPoe2.BaseComponents), variety);
        SavedItem[] worn = [new(Poe2Equipment.Ring1Row + 1u, 0, 0, Ring.Hash, 1, Rarity: (byte)ItemRarity.Rare, RequiredLevel: 1,
            Mods: [new SavedMod(Stats.Single(s => s.Stat == stat).Hash, [value])])];
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 200, Mana: 100,
                Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            monsters: [zombie], random: new Random(1), itemTypes: new Dictionary<string, Poe2Items.ItemType> { [Ring.Id] = Ring }, mods: Mods, items: worn, startingFlasks: false);
        session.Handle(AreaGenerated, 0);
        if (frenzy > 0) session.GainCharges(ChargeTypePoe2.Frenzy, frenzy, 0);
        foreach (var (field, set) in new[] { ("_playerLife", 1), ("_playerMana", 1), ("_level", Level) }) Set(session, field, set);
        session.Handle(PunchZombie, 0);
        session.Handle(InstanceCombatPoe2Tests.Release, 0);
        session.Tick(1).ToList();
        Assert.False(session.MonsterAlive(0));
        return (session.PlayerLife, session.PlayerMana);
    }

    [Theory]
    [InlineData("base_life_gained_on_enemy_death", 12, 0, 12, 0)]
    [InlineData("base_mana_gained_on_enemy_death", 7, 0, 0, 7)]
    [InlineData("life_gained_on_enemy_death_per_level", 2, 0, 2 * Level, 0)]
    [InlineData("mana_gained_on_enemy_death_per_level", 1, 0, 0, Level)]
    [InlineData("life_gained_on_enemy_death_per_frenzy_charge", 5, 2, 10, 0)]
    [InlineData("maximum_mana_%_gained_on_kill", 10, 0, 0, -1)]   // a share of the maximum
    public void A_kill_gives_the_worn_rings_life_and_mana(string stat, int value, int frenzy, int life, int mana)
    {
        var without = Gained(None, value, frenzy);
        var with = Gained(stat, value, frenzy);
        Assert.Equal(life, with.Life - without.Life);
        if (mana >= 0) Assert.Equal(mana, with.Mana - without.Mana);
        else Assert.True(with.Mana > without.Mana);
    }

    static void Set(InstanceSessionPoe2 session, string field, object value) =>
        typeof(InstanceSessionPoe2).GetField(field, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(session, value);

    static SavedItem LifeRing => new(Poe2Equipment.Ring1Row + 1u, 0, 0, Ring.Hash, 1, Rarity: (byte)ItemRarity.Rare, RequiredLevel: 1,
        Mods: [new SavedMod(901, [12])]);

    // Damage over time and ground effects are the player's own (DamageMonster without a hit).
    [Fact]
    public void A_kill_by_damage_over_time_counts()
    {
        var variety = new Poe2Monsters.Variety("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, [.. MonsterObjectPoe2.BaseComponents]);
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 200, Mana: 100),
            monsters: [new Poe2Monster(variety.Id, 1736, 2, new MonsterObjectPoe2(210, 200, 5, MonsterObjectPoe2.BaseComponents), variety)],
            random: new Random(1), itemTypes: new Dictionary<string, Poe2Items.ItemType> { [Ring.Id] = Ring }, mods: Mods, items: [LifeRing], startingFlasks: false);
        session.Handle(AreaGenerated, 0);
        Set(session, "_playerLife", 1);
        WornStats.Call(session, "DamageMonster", 0, 5, 0.0, 0, true, false);
        Assert.False(session.MonsterAlive(0));
        Assert.Equal(1 + 12, session.PlayerLife);
    }

    // "you or your Totems", "your Skills or Minions": a minion's kill is not the player's.
    [Fact]
    public void A_minions_kill_does_not_count()
    {
        static Poe2Monster Monster(string id, ushort row, int x, uint life, int damage) => new(id, row, 2,
            new MonsterObjectPoe2(x, 200, life, MonsterObjectPoe2.BaseComponents, Skills: [new(ActorSkillsPoe2.FirstSkillId, 21391, 26777)]),
            new Poe2Monsters.Variety(id, row, [.. MonsterObjectPoe2.BaseComponents], AttackSpeed: 1000, MaximumAttackDistance: 6, MovementSpeed: 30, MaxAgroRange: 40),
            null, new Poe2Monsters.Attack(damage, damage, 1000, 6, 21391, 26777));
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 200, Mana: 100, Skills: [new(0x0105, 1, 1, Minion: true)]),
            monsters: [Monster("Metadata/Monsters/Zombies/Corpse", 1736, 210, 0, 1), Monster("Metadata/Monsters/Zombies/Live", 1735, 220, 5, 1)],
            minion: Monster(Poe2Monsters.UnearthMinion, 1706, 0, 40, damage: 6), random: new Random(1), startingFlasks: false);
        session.BonusPlayerStats["base_life_gained_on_enemy_death"] = 12;
        session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        session.Handle(MinionsPoe2Tests.CastEast, 0);
        session.Tick(0.6);
        Set(session, "_playerLife", 100);
        for (int i = 13; i < 200 && session.MonsterAlive(1); i++) session.Tick(i * 0.05);
        Assert.False(session.MonsterAlive(1));
        Assert.True(session.PlayerLife <= 100, $"life {session.PlayerLife}");
    }
}
