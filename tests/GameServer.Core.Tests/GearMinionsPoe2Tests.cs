using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>"Minions have {0}% increased maximum Life", "deal {0}% increased Damage" and "have {0}% increased Attack and Cast Speed"
/// on a worn ring, against the same character and ring without them.</summary>
public class GearMinionsPoe2Tests
{
    const string Life = "minion_maximum_life_+%", Damage = "minion_damage_+%", Speed = "minion_attack_and_cast_speed_+%";
    static readonly Poe2ModTable Mods = WornStats.Mods(Life, Damage, Speed);

    static Poe2Monster Monster(string id, ushort row, int x, uint life, int damage) => new(id, row, 2,
        new MonsterObjectPoe2(x, 200, life, MonsterObjectPoe2.BaseComponents, Skills: [new(ActorSkillsPoe2.FirstSkillId, 21391, 26777)]),
        new Poe2Monsters.Variety(id, row, [.. MonsterObjectPoe2.BaseComponents], AttackSpeed: 1000, MaximumAttackDistance: 6, MovementSpeed: 30, MaxAgroRange: 40),
        null, new Poe2Monsters.Attack(damage, damage, 1000, 6, 21391, 26777));

    // The raised minion's life and the damage a monster beside it takes in five seconds.
    static (int Life, int Damage) Raised(string stat, int value)
    {
        var gem = new Poe2Gems.Gem("Metadata/Items/Gem/SkillGemUnearth", 3951, "Unearth", 2721096530, 389, 390, 3, Poe2Gems.SkillKind, 1, 0, 0, 100,
            new Poe2Gems.Effect(332, "UnearthPlayer", 928848927, "unearth", "Unearth", Minion: true),
            [new Poe2Gems.Level(1, 10993, [13759], new Poe2Gems.Combat(0, 0, [], MinionLevel: 2, MinionLimit: 2, DurationMs: 9000))]);
        var table = new Poe2Gems([gem], []);
        int[] gems = [Poe2Gems.Encode(3951, 1, 0)];
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 200, Mana: 100, Skills: [.. InstanceGemsPoe2.Skills(table, gems)]),
            monsters: [Monster("Metadata/Monsters/Zombies/Corpse", 1736, 210, 0, 1), Monster("Metadata/Monsters/Zombies/Live", 1735, 214, 5000, 1)],
            gems: gems, gemTable: table, minionAt: _ => Monster(Poe2Monsters.UnearthMinion, 1706, 0, 1000, damage: 10), random: new Random(1),
            itemTypes: WornStats.Types, mods: Mods, items: [WornStats.RingWith(Mods, (stat, value))], startingFlasks: false);
        session.Handle(WornStats.AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        session.Handle(Convert.FromHexString("01A500" + InstanceGemsPoe2.FirstGemSkillId.ToString("X8") + "0400FF00" + "0000000A" + "00000000"), 0);
        session.Tick(0.6);
        int life = session.MinionLife(session.MinionIds.Single())!.Value;
        for (int i = 13; i < 120; i++) session.Tick(i * 0.05);
        return (life, 5000 - session.MonsterLife(1));
    }

    [Fact]
    public void A_worn_rings_minion_stats_reach_the_minion()
    {
        var plain = Raised(WornStats.Other, 50);
        Assert.Equal(1000, plain.Life);
        Assert.True(plain.Damage >= 20, $"{plain.Damage}");
        Assert.Equal((1500, plain.Damage), Raised(Life, 50));
        Assert.Equal((1000, plain.Damage * 3 / 2), Raised(Damage, 50));
        var fast = Raised(Speed, 100);
        Assert.Equal(1000, fast.Life);
        Assert.True(fast.Damage > plain.Damage, $"{fast.Damage} against {plain.Damage}");
    }
}
