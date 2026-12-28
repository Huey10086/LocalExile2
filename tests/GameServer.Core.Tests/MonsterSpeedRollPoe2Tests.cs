using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The client's per-object monster walk speed roll (Poe2MonsterSpeedRoll; PORTING-POE2.md, "The monster speed
/// roll"). The vectors are the client's own code run under unicorn (scripts/re/poe2/speed_roll_vectors.py: the type hash
/// 0x142637730, the seeding 0x1418994c0 and the draw 0x1404ff0d0).</summary>
public class MonsterSpeedRollPoe2Tests
{
    [Theory]
    [InlineData("Metadata/Characters/Int/Int", 0x9c41993eu)]
    [InlineData("Metadata/Characters/Str/Str", 0xd7aa9065u)]
    [InlineData("Metadata/Monsters/Zombies/Farmer/FarmerZombieMedium@1", 0xd8b84426u)]
    [InlineData("Metadata/Monsters/Urchins/MeleeUrchin1@3", 0x339aa185u)]
    public void The_type_word_is_the_create_messages_type_hash(string path, uint client)
    {
        // The type data's +8 (0x1426377a0) is 0x142637730 over the type's path, which is ObjectTypeHash.
        Assert.Equal(client, InstanceEntities.ObjectTypeHash(path));
    }

    [Theory]
    [InlineData(0x1000u, 0xd8b84426u, -5, 5, 0)]
    [InlineData(0x1000u, 0xd8b84426u, -10, 10, 5)]
    [InlineData(0x1000u, 0xd8b84426u, -5, 10, 9)]
    [InlineData(0x1000u, 0xd8b84426u, -30, 15, 10)]
    [InlineData(0x1001u, 0xd8b84426u, -5, 5, -4)]
    [InlineData(0x1001u, 0xd8b84426u, -30, 15, 13)]
    [InlineData(0x1234u, 0xd8b84426u, -10, 10, -7)]
    [InlineData(0x20005u, 0xd8b84426u, -5, 10, -5)]
    [InlineData(0x1000u, 0x339aa185u, -5, 5, 3)]
    [InlineData(0x1000u, 0x339aa185u, -30, 15, -26)]
    [InlineData(0x1001u, 0x339aa185u, -5, 10, 5)]
    [InlineData(0x1234u, 0x339aa185u, -10, 10, -8)]
    [InlineData(0x1234u, 0x339aa185u, -30, 15, -16)]
    [InlineData(0x20005u, 0x339aa185u, -30, 15, -11)]
    public void The_roll_is_the_clients(uint objectId, uint type, int min, int max, int client)
    {
        Assert.Equal(client, Poe2MonsterSpeedRoll.Percent(objectId, type, min, max));
    }

    [Fact]
    public void An_empty_range_draws_nothing_and_the_factor_is_percent_over_100_plus_1()
    {
        Assert.Equal(0, Poe2MonsterSpeedRoll.Percent(0x1000, 0xd8b84426, 0, 0));
        Assert.Equal(0.95f, Poe2MonsterSpeedRoll.Factor(-5));
        Assert.Equal(1f, Poe2MonsterSpeedRoll.Factor(0));
        var none = new Poe2Monsters.Variety("x", 1, []);
        Assert.Equal(1.0, Poe2MonsterSpeedRoll.WalkFactor(0x1000, 0xd8b84426, none));
        var flagless = none with { SpeedRollMin = -5, SpeedRollMax = 5, SpeedRollWalk = false };
        Assert.Equal(1.0, Poe2MonsterSpeedRoll.WalkFactor(0x1000, 0xd8b84426, flagless));
    }

    [Fact]
    public void A_monster_walks_at_its_rolled_speed()
    {
        // Two monsters of one variety with a -30..15 range: each walks its estimate at MovementSpeed × its own roll,
        // keyed by its object id and the "Id@level" type its 0x2f7 names.
        const string id = "Metadata/Monsters/Zombies/CourtGuardZombieUnarmed";
        var variety = new Poe2Monsters.Variety(id, 1736, [], MovementSpeed: 20, ObjectSize: 3, SpeedRollMin: -30, SpeedRollMax: 15);
        var monsters = new[] { (210, 200), (220, 200) }.Select(m => new Poe2Monster(id, 1736, 2,
            new MonsterObjectPoe2(m.Item1, m.Item2, 100, MonsterObjectPoe2.BaseComponents), variety)).ToList();
        var player = new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58, Mana: 48,
            Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Witch)));
        var session = new InstanceSessionPoe2(player, monsters: monsters, random: new Random(1));
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        uint type = InstanceEntities.ObjectTypeHash(monsters[0].TypePath);
        for (int i = 0; i < 2; i++)
        {
            float factor = Poe2MonsterSpeedRoll.Factor(Poe2MonsterSpeedRoll.Percent(session.MonsterId(i), type, -30, 15));
            Assert.Equal(20 * (double)factor, session.MonsterWalkOf(i).Speed, 6);
        }
    }
}
