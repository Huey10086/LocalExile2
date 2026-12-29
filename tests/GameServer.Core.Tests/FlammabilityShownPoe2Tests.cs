using System.Buffers.Binary;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>What the client is told of Flammability and of a heavy stun just begun, and that a monster's spell cannot be evaded.</summary>
[Collection(SharedState.Name)]
public sealed class FlammabilityShownPoe2Tests
{
    static InstanceSessionPoe2 World()
    {
        var s = PresetWorldPoe2.WithTree(CharacterClass.Ranger, [], 90, [], [new("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 60,
            new MonsterObjectPoe2(230, 200, 1_000_000, MonsterObjectPoe2.BaseComponents) { Rarity = MonsterRarity.Normal })]);
        s.Buffs = PresetWorldPoe2.BuffRows;
        s.Tick(0.5);
        return s;
    }

    static List<byte[]> Of(IEnumerable<byte[]> sent, int row) => [.. sent.Where(m => m[0] == 0x01 && m[1] == 0xeb && BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(15)) == row)];

    // Recorded on the official server, 28 Dec, 1.0.1: "...0b6b 00000000 0000 0000 0004 0004 00000000 0000": no source, the stacks alone, the row's own u16; no stacks at 1.
    [Fact]
    public void The_icon_counts_the_chance_to_ignite_in_whole_percent()
    {
        if (!PresetWorldPoe2.Ready) return;
        var s = World();
        int row = s.Buffs.Find("flammability_ignite_chance_buildup")!.Row;
        var on = new TimedModifiersPoe2();
        List<byte[]> Hit(double percent, double now)
        {
            on.Add(percent, 8, now);
            return Of((IEnumerable<byte[]>)WornStats.Call(s, "ShowFlammability", s.MonsterId(0), on, now, true)!, row);
        }
        static string Tail(byte[] m) => Convert.ToHexString(m, 17, m.Length - 17);
        var first = Assert.Single(Hit(0.4, 1));
        Assert.Equal("00000000" + "0000" + "0000" + "0000" + "0000" + "00000000", Tail(first));
        var second = Assert.Single(Hit(3.7, 2));
        Assert.Equal("00000000" + "0000" + "0000" + "0004" + "0004" + "0000" + "00000000", Tail(second));
        Assert.Equal(first[13..15], second[13..15]);           // the same instance
        Assert.Empty(Hit(0.2, 3));                             // 4.3: still 4
        var sent = new List<(double At, byte[] M)>();
        for (double t = 3.05; t < 12; t += 0.05) sent.AddRange(s.Tick(t).Select(m => (t, m)));
        // 3.9 after the first has ended, 0.2 after the second, none after the third.
        Assert.Equal([3, 0], Of(sent.Select(x => x.M), row).Select(m => BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(25)) == 4 ? m[28] : 0));
        Assert.DoesNotContain("flammability_ignite_chance_buildup", s.BuffsOn(s.MonsterId(0)));
        var end = Assert.Single(sent, x => x.M[0] == 0x01 && x.M[1] == 0xec && x.M.AsSpan(13, 2).SequenceEqual(first.AsSpan(13, 2)));
        Assert.InRange(end.At, 11, 11.1);
    }

    [Fact]
    public void A_heavy_stun_leaves_its_short_mark_without_a_source()
    {
        if (!PresetWorldPoe2.Ready) return;
        var s = World();
        int row = s.Buffs.Find("was_just_heavy_stunned")!.Row;
        var poise = (StunPoe2.Poise)WornStats.Call(s, "PoiseOf", 0)!;
        (poise.StunnedUntil, poise.Heavy) = (3, true);
        Assert.Empty(Of(((IEnumerable<byte[]>)WornStats.Call(s, "HoldStunned", 0, StunPoe2.Outcome.Heavy, 1.0)!).ToList(), row));
        Assert.Empty(Of(s.Tick(2.9), row));
        var mark = Assert.Single(Of(s.Tick(3.02), row));
        Assert.Equal("00000000" + "0000" + "0000" + "0002" + "3E4CCCCD" + "00000000", Convert.ToHexString(mark, 17, mark.Length - 17));
    }

    // Recorded there: shocked, ignited, poison, frozen and chilled name their caster and no skill, with flags 0x0002 when only the time is told.
    [Fact]
    public void An_ailment_names_who_inflicted_it_and_no_skill()
    {
        if (!PresetWorldPoe2.Ready) return;
        var s = World();
        int row = s.Buffs.Find("shocked")!.Row;
        static (uint Source, ushort Skill, ushort Flags) Head(byte[] m) => (BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(17)), BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(21)), BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(25)));
        var onMonster = Head(Assert.Single(Of(s.ApplyBuff(s.MonsterId(0), "shocked", 8, 1, skillId: 0x80400000), row)));
        Assert.Equal((s.PlayerId, (ushort)0), (onMonster.Source, onMonster.Skill));
        Assert.Equal(0, onMonster.Flags & 1);                 // no skill
        WornStats.Set(s, "_ailmentFrom", (uint?)s.MonsterId(0));
        Assert.Equal(s.MonsterId(0), Head(Assert.Single(Of(s.ApplyBuff(s.PlayerId, "shocked", 8, 1), row))).Source);
        WornStats.Set(s, "_ailmentFrom", null!);
        // Shown anew later (its magnitude has fallen): still the monster's.
        Assert.Equal(s.MonsterId(0), Head(Assert.Single(Of(s.ApplyBuff(s.PlayerId, "shocked", 7, 2), row))).Source);
    }

    // Character.ot gives the player can_evade_spells. A projectile she evades is not told (recorded there: they flew through her without a message).
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_monsters_projectile_is_evaded_without_a_message(bool attack)
    {
        if (!PresetWorldPoe2.Ready) return;
        var s = World();
        const string Id = "Metadata/Monsters/Zombies/CourtGuardZombieUnarmed";
        s.CombatRules = true;
        s.HitTypes = new([.. Enumerable.Range(1, 100).Select(_ => (40, 20))], new Dictionary<string, Poe2HitTypes.VarietyHits>
            { [Id] = new(null, new("Test", new Dictionary<Poe2DamageType, int> { [Poe2DamageType.Fire] = 100 }, new Dictionary<string, int>()) { Attack = attack }) });
        var shot = new Poe2Monsters.Attack(1, 1, 1000, 7, 0, 0, Projectile: new("Metadata/Projectiles/DefaultArrow", 1, 1));
        Assert.False((bool)WornStats.Call(s, "SpellOfMonster", 0, shot)!);

        byte[] projectile = InstanceSkillsPoe2.ActionHit(s.MonsterId(0), s.PlayerId, 0, 0, 7, InstanceSkillsPoe2.FirstDetachedClone);
        byte[] swing = InstanceSkillsPoe2.ActionHit(s.MonsterId(0), s.PlayerId, 0, 0, 7);
        int Told(byte[] hit, InstanceSessionPoe2.DefenceOutcome outcome)
        {
            IEnumerable<byte[]> Damage() { WornStats.Set(s, "<LastDefence>k__BackingField", outcome); yield break; }
            return ((List<byte[]>)WornStats.Call(s, "HitOnPlayer", hit, Damage())!).Count(m => !m.AsSpan().SequenceEqual(InstanceTasksPoe2.AddRequirementIcon(s.MonsterId(0))));    // its fight's task, once
        }
        Assert.Equal(0, Told(projectile, InstanceSessionPoe2.DefenceOutcome.Evaded));
        Assert.Equal(1, Told(projectile, InstanceSessionPoe2.DefenceOutcome.Blocked));
        Assert.Equal(1, Told(swing, InstanceSessionPoe2.DefenceOutcome.Evaded));
    }
}
