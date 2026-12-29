using System.Buffers.Binary;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>A projectile's hit and what it brings are played while the client moves that projectile (HitPlacesPoe2).</summary>
[Collection(SharedState.Name)]
public sealed class HitPlacesPoe2Tests : IDisposable
{
    readonly bool _on = HitPlacesPoe2.Enabled, _bySide = InstanceSessionPoe2.DeathsBySide;
    public void Dispose() => (HitPlacesPoe2.Enabled, InstanceSessionPoe2.DeathsBySide) = (_on, _bySide);

    static uint Place(byte[] m) => BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(6));
    static ushort Step(byte[] m) => BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(11));
    static ushort Id(byte[] m) => BinaryPrimitives.ReadUInt16BigEndian(m);

    // Recorded on the official server, 28 Dec, 1.0.1: the numbers its hits named, of arrows that were in the client's memory.
    [Theory]
    [InlineData(32912, 91, 2, 0, 0xb3360320)]
    [InlineData(32916, 91, 2, 0, 0x9728ef9b)]
    [InlineData(32918, 91, 2, 0, 0xb5fc9e96)]
    [InlineData(33014, 91, 2, 0, 0xbcf847c3)]
    public void The_client_s_number_of_its_own_projectile_is_foretold(int sequence, uint caster, byte clone, uint before, uint number) =>
        Assert.Equal(number, HitPlacesPoe2.ProjectileId((ushort)sequence, caster, clone, before));

    [Fact]
    public void What_a_placed_hit_brings_goes_with_it_and_the_rest_comes_first()
    {
        HitPlacesPoe2.Enabled = true;
        byte[] hit = HitPlacesPoe2.Placed(InstanceSkillsPoe2.ProjectileHit(1, 77, 0x20, 7, sequence: 9), 9, 1, 2), life = InstanceCombatPoe2.LifeUpdate(77, 0),
            other = InstanceCombatPoe2.LifeUpdate(78, 5), before = InstanceCombatPoe2.LifeUpdate(77, 40);
        var sent = HitPlacesPoe2.WithTheirHits(InstanceSessionPoe2.BlowsAfterDeaths([before, hit, life, other]));
        Assert.Equal([0x1cf, 0x1cf, 0x1cd, 0x1cf], sent.Select(m => (int)Id(m)));
        uint number = HitPlacesPoe2.ProjectileId(9, 1, 2, 0);
        Assert.Equal([0u, 0u, number, number], sent.Select(Place));
        Assert.Equal((before, other, hit), (sent[0], sent[1], sent[2]));
        Assert.True(Step(sent[2]) < Step(sent[3]) && InstanceCombatPoe2.IsDeath(sent[3], out uint dead) && dead == 77);

        byte[][] plain = [InstanceSkillsPoe2.ActionHit(1, 77, 0x20, 7), life];
        Assert.Same(plain, HitPlacesPoe2.WithTheirHits(plain));
        HitPlacesPoe2.Enabled = false;
        Assert.Equal(0u, Place(HitPlacesPoe2.Placed(InstanceSkillsPoe2.ProjectileHit(1, 77, 0x20, 7), 9, 1, 2)));
    }

    // The client counts a step at each of its sync points and plays what waits for that step at once, also inside a hit that has not written its angle yet.
    [Fact]
    public void A_monster_s_death_waits_until_the_hit_is_played_whole()
    {
        (HitPlacesPoe2.Enabled, InstanceSessionPoe2.DeathsBySide) = (true, true);
        byte[] hit = HitPlacesPoe2.Placed(InstanceSkillsPoe2.ProjectileHit(1, 77, 0x20, 7, sequence: 9), 9, 1, 2), dies = InstanceCombatPoe2.LifeUpdate(77, 0);
        Assert.Equal([3, 0xffff], HitPlacesPoe2.WithTheirHits([hit, dies]).Select(m => (int)Step(m)));
        Assert.Equal(7, Step(HitPlacesPoe2.WithTheirHits([hit, InstanceCombatPoe2.LifeUpdate(77, 5)])[1]));      // it lives: as recorded
        Assert.Equal(7, Step(HitPlacesPoe2.WithTheirHits([hit, dies], player: 77)[1]));       // the player's own death was not watched
        InstanceSessionPoe2.DeathsBySide = false;
        Assert.Equal(7, Step(HitPlacesPoe2.WithTheirHits([hit, dies])[1]));
    }

    [Theory]
    [InlineData("LightningArrowPlayer")]
    [InlineData("MeleeBowPlayer")]
    [InlineData("FireballPlayer")]
    public void A_projectile_s_killing_hit_comes_before_the_death_and_with_its_projectile(string skill)
    {
        if (!PresetWorldPoe2.Ready || PresetWorldPoe2.Gems.Gems.FirstOrDefault(g => g.Kind == Poe2Gems.SkillKind && g.Effect.Id == skill) is not { } gem) return;
        HitPlacesPoe2.Enabled = true;
        Poe2Monster[] monsters = [new("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 1,
            new MonsterObjectPoe2(230, 200, 1, MonsterObjectPoe2.BaseComponents) { Rarity = MonsterRarity.Normal })];
        var s = PresetWorldPoe2.WithTree(CharacterClass.Ranger, [], 90, [new SavedGem(gem.Hash, 1, 0)], monsters);
        s.PlayerClips = PresetWorldPoe2.Clips;
        s.CombatRandom = new Random(1);
        s.Arrange("wear", 0.01, "Metadata/Items/Weapons/TwoHandWeapons/Bows/FourBow1");
        s.Arrange("mana", 0.01, "on");
        s.Tick(0.999);
        List<IReadOnlyList<byte[]>> batches = [s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 230, 200), 1), s.Handle(Convert.FromHexString("01AC00"), 1.0001)];
        for (double t = 1.005; t < 4; t += 0.005) batches.Add(s.Tick(t));
        var start = batches.SelectMany(b => b).First(m => Id(m) == InstanceSkillsPoe2.ActionStartedId && BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) == s.PlayerId);
        ushort sequence = BinaryPrimitives.ReadUInt16BigEndian(start.AsSpan(start.Length - 3));
        var killing = Assert.Single(batches, b => b.Any(m => InstanceCombatPoe2.IsDeath(m, out uint dead) && dead == s.MonsterId(0))).ToList();
        int hit = killing.FindIndex(m => InstanceSkillsPoe2.PlayedNowOn(m) == s.MonsterId(0)), death = killing.FindIndex(m => InstanceCombatPoe2.IsDeath(m, out _));
        Assert.InRange(hit, 0, death - 1);
        uint number = HitPlacesPoe2.ProjectileId(sequence, s.PlayerId, 2, 0);
        Assert.Equal((number, number), (Place(killing[hit]), Place(killing[death])));
        Assert.Equal(0xffff, Step(killing[death]));
        Assert.DoesNotContain(killing.Skip(hit), m => Id(m) is 0x1c8 or 0x1cd or 0x1cf or 0x1d3 or 0x1eb && Place(m) == 0);
    }
}
