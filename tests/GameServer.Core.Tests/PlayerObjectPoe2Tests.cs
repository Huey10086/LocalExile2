using System.Buffers.Binary;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.Tests;

/// <summary>The PoE2 player component blob (PORTING-POE2.md, wave 10).</summary>
public class PlayerObjectPoe2Tests
{
    [Fact]
    public void An_empty_character_blob_has_the_length_for_its_build()
    {
        // 0.5.5 has 242 bytes plus 4 for weapon-set lists. 1.0 adds 14 in Life and 9 in Player.
        byte[] blob = new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100).Blob();

        Assert.Equal(PlayerObjectPoe2.BlobLength, blob.Length);
        Assert.Equal(Poe2Build.Is100 ? 269 : 246, blob.Length);
    }

    [Fact]
    public void Blob_puts_position_life_energy_shield_and_mana_where_the_client_reads_them()
    {
        byte[] blob = new PlayerObjectPoe2(GridX: 200, GridY: -3, Life: 100, EnergyShield: 50, Mana: 30).Blob();

        Assert.Equal(200, BinaryPrimitives.ReadInt32LittleEndian(blob.AsSpan(2)));
        Assert.Equal(-3, BinaryPrimitives.ReadInt32LittleEndian(blob.AsSpan(6)));
        // Build 26744644's Life reader (0x141d99920): life (18 bytes), mana (14), energy shield (18), rage, ward, divinity.
        Assert.Equal(100u, BinaryPrimitives.ReadUInt32LittleEndian(blob.AsSpan(38)));
        Assert.Equal(30u, BinaryPrimitives.ReadUInt32LittleEndian(blob.AsSpan(56)));
        Assert.Equal(50u, BinaryPrimitives.ReadUInt32LittleEndian(blob.AsSpan(70)));
        Assert.Equal(PlayerObjectPoe2.BlobLength, blob.Length);
    }

    [Fact]
    public void Everything_else_is_zero()
    {
        byte[] blob = new PlayerObjectPoe2(GridX: 0, GridY: 0, Life: 1).Blob();

        Assert.Equal(0x02, blob[0]);                    // in the wake zone, or not drawn nor updated outside towns
        blob[0] = 0;
        // The Stats tail's two empty weapon-set stat lists: count 2, (0x40, 0), (0x41, 0).
        Assert.Equal(new byte[] { 2, 0x40, 0, 0x41, 0 }, blob[25..30]);
        blob[25] = blob[26] = blob[28] = 0;
        Assert.Equal(1, blob[38]);
        blob[38] = 0;
        Assert.Equal(1, blob[PlayerObjectPoe2.PlayerOffset + 4]);
        blob[PlayerObjectPoe2.PlayerOffset + 4] = 0;   // the Witch's row, 1
        // The Actor's flags, before the empty skill list, 14 zeros and the task count: her aim stays off the walk.
        var skills = new BlobWriter();
        ActorSkillsPoe2.WriteList(skills, []);
        int flags = blob.Length - (skills.ToArray().Length + 14 + 1) - 1;
        Assert.Equal(InstanceGemsPoe2.ActorKeepsAim, blob[flags]);
        blob[flags] = 0;
        Assert.All(blob, b => Assert.Equal(0, b));
    }

    [Fact]
    public void The_player_component_starts_with_the_name_the_class_row_and_the_experience()
    {
        byte[] blob = new PlayerObjectPoe2(GridX: 0, GridY: 0, Life: 1, Name: "Ilse", ClassRow: 9, Experience: 525).Blob();

        int at = Poe2Build.Is100 ? 178 : 164;
        Assert.Equal(at, PlayerObjectPoe2.PlayerOffset);
        Assert.Equal(4u, BinaryPrimitives.ReadUInt32LittleEndian(blob.AsSpan(at)));
        Assert.Equal("Ilse", System.Text.Encoding.Unicode.GetString(blob, at + 4, 8));
        Assert.Equal(9, blob[at + 12]);
        Assert.Equal(525u, BinaryPrimitives.ReadUInt32LittleEndian(blob.AsSpan(at + 13)));
        Assert.Equal(PlayerObjectPoe2.BlobLength + 8, blob.Length);
    }

    [Fact]
    public void The_stats_follow_positioned_as_compact_pairs()
    {
        var stats = new List<(uint Key, int Value)> { (Poe2CharacterStats.MaximumLife, 42), (Poe2CharacterStats.Strength, 7) };
        // maximum_life and strength both changed stat keys in 1.0.
        byte[] expected = Convert.FromHexString(Poe2Build.Is100 ? "0280F02A823207" : "0280EF2A823307");

        byte[] blob = new PlayerObjectPoe2(GridX: 0, GridY: 0, Life: 42, Stats: stats).Blob();

        // Object flags, base data count and Positioned's 17 bytes come first; the empty list was the one count byte. The
        // two weapon-set lists in the Stats tail (0x40, 0x41) carry the same list, so it is there three times.
        Assert.Equal(expected, blob[19..(19 + expected.Length)]);
        int tail = 19 + expected.Length + 5;   // active set, four u8, then the list count
        Assert.Equal(2, blob[tail]);
        Assert.Equal([0x40, .. expected, 0x41, .. expected], blob[(tail + 1)..(tail + 3 + 2 * expected.Length)]);
        Assert.Equal(PlayerObjectPoe2.BlobLength + 3 * (expected.Length - 1), blob.Length);
        Assert.Equal(42u, BinaryPrimitives.ReadUInt32LittleEndian(blob.AsSpan(38 + 3 * (expected.Length - 1))));
    }

    [Fact]
    public void The_player_component_follows_animated()
    {
        // Positioned 17, Stats 17, Buffs 2, Life (one additional short pool in 1.0), Animated 1.
        Assert.Equal(2 + 17 + 17 + 2 + (Poe2Build.Is100 ? 139 : 125) + 1, PlayerObjectPoe2.PlayerOffset);
    }

    [Fact]
    public void The_names_length_moves_what_follows_it_and_changes_nothing_of_it()
    {
        byte[] Of(string name, byte row, uint experience) => new PlayerObjectPoe2(GridX: 0, GridY: 0, Life: 1, Name: name, ClassRow: row, Experience: experience).Blob();
        int at = PlayerObjectPoe2.PlayerOffset;
        foreach (var (name, row, experience) in new[] { ("Abc", (byte)2, 7u), (new string('W', 23), (byte)9, 4_250_334_444u) })
        {
            var blob = Of(name, row, experience);
            Assert.Equal((uint)name.Length, BinaryPrimitives.ReadUInt32LittleEndian(blob.AsSpan(at)));
            Assert.Equal(name, System.Text.Encoding.Unicode.GetString(blob, at + 4, 2 * name.Length));
            int after = at + 4 + 2 * name.Length;
            Assert.Equal((row, experience), (blob[after], BinaryPrimitives.ReadUInt32LittleEndian(blob.AsSpan(after + 1))));
            Assert.Equal(PlayerObjectPoe2.BlobLength + 2 * name.Length, blob.Length);
            Assert.Equal(Of("", row, experience)[(at + 4)..], blob[after..]);            // class, experience and every component after
            Assert.Equal(Of("", row, experience)[..at], blob[..at]);
        }
    }

    // A compact number as the client reads it: one byte below 0x80, two below 0x4000.
    static uint Compact(byte[] b, ref int at)
    {
        uint first = b[at++];
        if (first < 0x80) return first;
        Assert.True(first < 0xc0);
        return (first & 0x3f) << 8 | b[at++];
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(127, 1)]
    [InlineData(128, 2)]
    [InlineData(129, 2)]
    public void The_stat_pairs_are_whole_on_both_sides_of_a_longer_count(int count, int width)
    {
        var stats = Enumerable.Range(0, count).Select(i => (Key: (uint)(300 + 7 * i), Value: 1 + i % 60)).ToList();
        byte[] blob = new PlayerObjectPoe2(GridX: 0, GridY: 0, Life: 42, Stats: stats).Blob();
        int at = 19;
        void ReadList()
        {
            int from = at;
            Assert.Equal((uint)count, Compact(blob, ref at));
            Assert.Equal(width, at - from);
            foreach (var (key, value) in stats) Assert.Equal((key, (uint)value), (Compact(blob, ref at), Compact(blob, ref at)));
        }
        ReadList();
        Assert.Equal([0, 0, 0, 0, 0, 2, 0x40], blob[at..(at + 7)]);                   // the active set, four bytes, the two weapon sets' lists
        at += 7;
        ReadList();
        Assert.Equal(0x41, blob[at++]);
        ReadList();
        Assert.Equal(42u, BinaryPrimitives.ReadUInt32LittleEndian(blob.AsSpan(at + 8)));     // Life, 8 bytes on, as in the empty blob (30 and 38)
    }
}
