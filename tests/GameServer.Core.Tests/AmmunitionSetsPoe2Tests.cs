using System.Buffers.Binary;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Each weapon set with its own ammunition and clips, as the client's CrossbowManager keeps them by the skill id's low byte
/// (InstanceSessionPoe2.AmmunitionSets.cs).</summary>
[Collection(SharedState.Name)]
public class AmmunitionSetsPoe2Tests
{
    const uint Shot = 0x1000;
    static readonly uint A = InstanceGemsPoe2.GemSkillId(0), B = InstanceGemsPoe2.GemSkillId(1), Emergency = InstanceGemsPoe2.GemSkillId(2);

    static uint In(uint id, int set) => id | 0x40 | (uint)set;

    static InstanceSessionPoe2 World(int level, int crossbows = 2)
    {
        string type = PlayerStatBenchPoe2.BaseOf(18);
        byte[] rows = [Poe2Equipment.Weapon1Row, Poe2Equipment.Weapon2Row];
        string[] gems = ["ArmourPiercingBoltsAmmoPlayer", "FragmentationRoundsAmmoPlayer", "EmergencyReloadPlayer"];
        var s = PresetWorldPoe2.WithTree(CharacterClass.Mercenary, [], 90, [.. gems.Select((g, k) => new SavedGem(Gem(g).Hash, level, k))], [Still(260, 200)],
            [.. rows.Take(crossbows).Select(r => new SavedItem(r + 1u, 0, 0, PresetWorldPoe2.Items[type].Hash, 1))]);
        s.PlayerClips = PresetWorldPoe2.Clips;
        s.BonusPlayerStats["global_no_attribute_requirements"] = 1;
        s.Arrange("mana", 0.01, "on");
        s.Tick(0.1);
        return s;
    }

    // One press at the ground; the skill ids of the player's actions until the time.
    static List<uint> Press(InstanceSessionPoe2 s, uint id, double at, double until)
    {
        var ids = new List<uint>();
        void Note(IEnumerable<byte[]> sent)
        {
            foreach (var m in sent)
            {
                if (m.Length < 17 || BinaryPrimitives.ReadUInt16BigEndian(m) != InstanceSkillsPoe2.ActionStartedId || BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) != s.PlayerId) continue;
                int from = 15 + ((BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(13)) & 0x80) != 0 ? 4 : 0);
                for (int k = 0; k < 4; k++) Assert.True(InstanceMovementPoe2.TryReadCompactInt(m, ref from, out _));
                ids.Add(BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(from)));
            }
        }
        Note(s.Handle(PresetWorldPoe2.UseAt(id, 10, 0), at));
        Note(s.Handle(Release, at + 0.02));
        for (double t = at + 0.02; t < until; t += 0.02) Note(s.Tick(t));
        return ids;
    }

    static void With(bool on, Action test)
    {
        bool before = InstanceSessionPoe2.AmmoPerSet;
        InstanceSessionPoe2.AmmoPerSet = on;
        try { test(); }
        finally { InstanceSessionPoe2.AmmoPerSet = before; }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(1)]
    public void The_client_gets_a_record_for_each_set_with_a_crossbow_and_no_plain_one(int crossbows)
    {
        if (!Ready || !HasBolts) return;
        With(true, () =>
        {
            var s = World(20, crossbows);
            var shown = ((PlayerObjectPoe2)Call(s, "ShownPlayer")!).Skills!;
            var ammo = shown.Where(r => (r.Id & ~(Shot | 0xffu)) is var id && (id == A || id == B)).ToList();
            Assert.Equal(Enumerable.Range(0, crossbows).SelectMany(set => new[] { In(A, set), In(A | Shot, set), In(B, set), In(B | Shot, set) }).Order(), ammo.Select(r => r.Id).Order());
            Assert.All(ammo, r => Assert.Equal((byte)(r.Id & 0xff), r.Source));
        });
        With(false, () => Assert.DoesNotContain(((PlayerObjectPoe2)Call(World(20, crossbows), "ShownPlayer")!).Skills!, r => (r.Id & ~(Shot | 0xffu)) is var id && (id == A || id == B) && (r.Id & 0xff) != 0));
    }

    // The client's lookup takes a record without a set first: one of the gem that was in the slot before would keep the ammunition from its key.
    [Fact]
    public void Ammunition_in_the_slot_of_another_gem_takes_that_gems_record_away()
    {
        if (!Ready || !HasBolts) return;
        With(true, () =>
        {
            var s = World(20);
            Call(s, "ShownPlayer");
            string armourPiercing = Gem("ArmourPiercingBoltsAmmoPlayer").Effect.Id, fragmentation = Gem("FragmentationRoundsAmmoPlayer").Effect.Id;
            Assert.DoesNotContain(B, TakenAway(s, 1, "EmergencyReloadPlayer", "20", "+", armourPiercing, "20"));     // both slots had ammunition: no plain record there
            var gone = TakenAway(s, 2, fragmentation, "20", "+", armourPiercing, "20");
            Assert.Contains(A, gone);
            Assert.DoesNotContain(B, gone);
            Assert.DoesNotContain(A, TakenAway(s, 3, armourPiercing, "20"));      // once is enough
        });
    }

    // The ids that the updates of the player's skills take away without adding any, while these gems are set.
    static List<uint> TakenAway(InstanceSessionPoe2 s, double at, params string[] gems)
    {
        var (result, sent) = s.Arrange("gems", at, gems);
        Assert.True(result.Ok, result.Text);
        var all = sent.ToList();
        for (double t = at + 0.02; t < at + 0.5; t += 0.02) all.AddRange(s.Tick(t));
        // u16, the object's u32, u32 0, u8 0, u16 0, the length, the component, then flags, how many it adds and how many it takes away, their ids and three zeros.
        return [.. all.Where(m => m.Length > 21 && BinaryPrimitives.ReadUInt16BigEndian(m) == 0x2f9 && m[14] == InstanceGemsPoe2.ActorComponent && m[16] == 0 && m.Length == 21 + 4 * m[17])
            .SelectMany(m => Enumerable.Range(0, m[17]).Select(k => BinaryPrimitives.ReadUInt32LittleEndian(m.AsSpan(18 + 4 * k))))];
    }

    // "Each weapon set can hold its own ammunition": to fire in turn takes no loading.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Two_ammunitions_fire_in_turn_without_loading(int level)
    {
        if (!Ready || !HasBolts) return;
        With(true, () =>
        {
            var s = World(level);
            s.BonusPlayerStats["base_number_of_crossbow_bolts"] = 1;     // Fragmentation Rounds load a single one (its stat set), and each shoots twice
            Assert.Equal([In(A, 0)], Press(s, In(A, 0), 1, 3));
            Assert.Equal([In(B, 1)], Press(s, In(B, 1), 3, 5));
            Assert.Equal(1, s.WeaponSet);
            double t = 5;
            foreach (int set in new[] { 0, 1, 0, 1 })
            {
                uint shot = In((set == 0 ? A : B) | Shot, set);
                Assert.Equal([shot], Press(s, shot, t, t + 2));
                Assert.Equal((byte)set, s.WeaponSet);
                Assert.Equal(set == 0 ? A : B, s.ActiveAmmo);
                t += 2;
            }
            // Its two bolts are gone: the next use of the shot loads, in its own set.
            Assert.Equal([In(B, 1)], Press(s, In(B | Shot, 1), t, t + 2));
            Assert.Equal((1, 2), (s.WeaponSet, s.LoadedBolts(B)));
        });
    }

    // The same gem has a clip in each set, and one that is only put away stays as it is; left for another in its own set it fills.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_clips_of_the_sets_are_apart(int level)
    {
        if (!Ready || !HasBolts) return;
        With(true, () =>
        {
            var s = World(level);
            Press(s, In(A, 0), 1, 3);
            int full = s.LoadedBolts(A);
            Press(s, In(A | Shot, 0), 3, 4);
            Assert.Equal(full - 1, s.LoadedBolts(A));
            Press(s, In(A, 1), 4, 6);
            Assert.Equal((1, full), (s.WeaponSet, s.LoadedBolts(A)));
            for (double t = 6; t < 16; t += 0.05) s.Tick(t);
            s.Handle([0, 0xfe, 0, 0], 16);
            Assert.Equal(full - 1, s.LoadedBolts(A));
            // Fragmentation Rounds in the same set, and then away: the clip left behind loads while the crossbow is not held.
            Press(s, In(B, 0), 16, 17);
            s.Handle([0, 0xfe, 0, 1], 17);
            for (double t = 17; t < 24; t += 0.05) s.Tick(t);
            s.Handle([0, 0xfe, 0, 0], 24);
            Assert.Equal(full, s.LoadedBolts(A));
        });
    }

    // "Instantly Reload all your Crossbow Ammunition clips": the other crossbow's too.
    [Fact]
    public void Emergency_Reload_fills_the_clips_of_both_sets()
    {
        if (!Ready || !HasBolts) return;
        With(true, () =>
        {
            var s = World(20);
            Press(s, In(A, 0), 1, 3);
            int full = s.LoadedBolts(A);
            Press(s, In(A | Shot, 0), 3, 4);
            Press(s, In(B, 1), 4, 6);
            Press(s, Emergency, 6, 7);
            Assert.Equal(1, s.WeaponSet);
            s.Handle([0, 0xfe, 0, 0], 7);
            Assert.Equal(full, s.LoadedBolts(A));
            Assert.Equal(full, s.EmpoweredBolts(A, 7));
        });
    }

    // Without the switch the crossbow has one ammunition, whichever set is held.
    [Fact]
    public void Without_the_switch_the_ammunition_is_one()
    {
        if (!Ready || !HasBolts) return;
        With(false, () =>
        {
            var s = World(20);
            Press(s, A, 1, 3);
            s.Handle([0, 0xfe, 0, 1], 3);
            Assert.Equal(A, s.ActiveAmmo);
            Press(s, B, 3.1, 5);
            s.Handle([0, 0xfe, 0, 0], 5);
            Assert.Equal(B, s.ActiveAmmo);
        });
    }
}