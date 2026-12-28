using System.Buffers.Binary;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>What the first live runs of client 1.0.1 (built 2026-12-23) showed.</summary>
public class Client101Poe2Tests
{
    /// <summary>The roll plays on the spot without dodge_roll_travel_distance: 1.0.1 has it at 0x5700, and 0x5702 is
    /// another stat (live 2026-12-24).</summary>
    [Fact]
    public void The_rolls_record_has_its_travel_distance_under_the_clients_key()
    {
        Assert.Equal(Poe2Build.Is101 ? 0x5700u : Poe2Build.Is100 ? 0x56ffu : 0x57fau, InstanceSessionPoe2.DodgeRollTravelDistanceStat);
        Assert.Contains((InstanceSessionPoe2.DodgeRollTravelDistanceStat, 46), InstanceSessionPoe2.DodgeRollRecordStats);
    }

    /// <summary>The table lost its gems' tags when supports.json was there: every gem's hits counted as physical and none
    /// as an attack or a spell.</summary>
    [Fact]
    public void A_table_with_supports_keeps_its_gems_tags()
    {
        var effect = new Poe2Gems.Effect(1, "Test", 1, null, null);
        var gem = new Poe2Gems.Gem("Metadata/Items/Gems/Test", 7, "Test", 7, 1, 1, 1, Poe2Gems.SkillKind, 1, 0, 0, 0, effect, []);
        var table = new Poe2Gems([gem], []).WithTags(new Dictionary<int, IReadOnlyList<int>> { [7] = [0, Poe2SkillKinds.AttackTag] });
        var supports = new Poe2Supports([], [new(7, "Test", [], [], false)]);

        var tags = Poe2Gems.WithSupports(table, supports).Tags(gem);

        Assert.Equal([0, Poe2Build.Is100 ? 14 : 13], tags);     // 14 on all 304 attack gems of 1.0.0's and of 1.0.1's data
        Assert.Equal(Poe2SkillKinds.Element.Fire, Poe2SkillKinds.ElementsOfTags(tags));
    }

    [Fact]
    public void Usable_objects_allow_the_interaction_and_checkpoints_have_no_byte_for_it()
    {
        byte allowed = Poe2Build.Is101 ? (byte)1 : (byte)0;
        var npc = new ServerObjectPoe2("Metadata/NPC/Test", 1, 2, ["Positioned", "BaseEvents", "InteractionAction"]).Blob();
        Assert.Equal(allowed, npc[^2]);
        var checkpoint = new ServerObjectPoe2(ServerObjectPoe2.CheckpointPath, 1, 2, ["Positioned", "BaseEvents", "InteractionAction"]).Blob();
        Assert.Equal(0, checkpoint[^2]);
    }

    /// <summary>The 1.0 clients' Armour and Map read nothing (0.5.5's did). A byte too many in an item on the ground moves the object's
    /// last two: the interaction byte is taken for the task count, and the client stops with "Buffer Underflow".</summary>
    [Theory]
    [InlineData("Armour", 1)]
    [InlineData("Map", 3)]
    public void Armour_and_map_items_have_no_data_of_their_own_since_1_0(string component, int before)
    {
        const int header = 6;   // u32 type, u16 flags
        Assert.Equal(header + (Poe2Build.Is100 ? 0 : before), new Item(1, [component], 0).Payload().Length);
    }

    // Object flags and count 2, Positioned 17, Animated 1, WorldItem's own 9: the item begins at 29, with its u32 type and u16 flags.
    [Theory]
    [InlineData("Armour")]
    [InlineData("Map")]
    public void An_armour_or_a_map_on_the_ground_ends_where_the_client_ends_it(string component)
    {
        if (!Poe2Build.Is101) return;
        byte[] Ground(params string[] components) => new WorldItemObjectPoe2(3, 4, new Item(0x11223344, components, 0) { Quality = 17 }).Blob();
        var alone = Ground(component);
        Assert.Equal(29 + 6 + 2, alone.Length);
        Assert.Equal(0x11223344u, BinaryPrimitives.ReadUInt32LittleEndian(alone.AsSpan(29)));
        Assert.Equal([1, 0], alone[^2..]);                      // may be used; no tasks
        var followed = Ground(component, "Quality");
        Assert.Equal(Ground("Quality"), followed);              // the component before it wrote nothing
        Assert.Equal(17, followed[35]);
        Assert.Equal([1, 0], followed[^2..]);
    }

    [Fact]
    public void What_follows_the_interaction_keeps_its_place_in_a_checkpoint_and_in_an_npc()
    {
        if (!Poe2Build.Is101) return;
        byte[] Of(string type) => new ServerObjectPoe2(type, 1, 2, ["Positioned", "BaseEvents", "InteractionAction", "NPC"]).Blob();
        var (npc, checkpoint) = (Of("Metadata/NPC/Test"), Of(ServerObjectPoe2.CheckpointPath));
        const int at = 2 + 17;                                  // object flags, count, Positioned; BaseEvents has none
        Assert.Equal((1, 0), (npc[at], checkpoint[at]));
        Assert.Equal([1, 0xff, 0], npc[(at + 1)..]);            // NPC's two bytes, no tasks
        Assert.Equal(npc[(at + 1)..], checkpoint[(at + 1)..]);
        Assert.Equal(npc[..at], checkpoint[..at]);
        // Only a checkpoint is without it.
        foreach (string other in new[] { ServerObjectPoe2.HealingWellPath, ServerObjectPoe2.StashPath, "Metadata/MiscellaneousObjects/Waypoint" }) Assert.Equal(1, Of(other)[at]);
    }
}
