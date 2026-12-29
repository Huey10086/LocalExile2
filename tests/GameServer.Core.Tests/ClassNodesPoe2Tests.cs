using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Nodes of the main tree that are another one for a class (the client's ClassPassiveSkillOverrides): the tree, the wire and
/// the save keep the node's own id, its stats are the class's own.</summary>
[Collection(SharedState.Name)]
public class ClassNodesPoe2Tests : SharedState
{
    // Raw Power is the Witch's Raw Destruction, Rapid Recharge her Living Death, a small Spell Damage her Spell and Minion Damage.
    const ushort RawPower = 51184, RapidRecharge = 17973, SpellDamage = 4739, HulkingForm = 30115;
    const int Sorceress = 7, Witch = 1;
    const string Spell = "spell_damage_+%", Minion = "minion_damage_+%";

    static bool Ready => PresetWorldPoe2.Ready && PresetWorldPoe2.PassiveTree.ClassOverrides.Count > 0;

    static InstanceSessionPoe2 World(CharacterClass who, params int[] nodes) => PresetWorldPoe2.WithTree(who, nodes);

    static int Stat(InstanceSessionPoe2 s, string stat) => s.PassiveStatBag().GetValueOrDefault(stat);

    [Fact]
    public void The_witch_gets_her_own_stats_and_any_other_class_the_nodes()
    {
        if (!Ready) return;
        var (witch, sorceress) = (World(CharacterClass.Witch, RawPower), World(CharacterClass.Sorceress, RawPower));
        Assert.Equal((16, 16), (Stat(witch, Spell), Stat(witch, Minion)));
        Assert.Equal((20, 0), (Stat(sorceress, Spell), Stat(sorceress, Minion)));
        var recharge = World(CharacterClass.Witch, RapidRecharge);
        Assert.Equal((15, 0), (Stat(recharge, "minion_maximum_life_+%"), Stat(recharge, "energy_shield_recharge_rate_+%")));
        Assert.Contains(witch.Passives, p => (ushort)p == RawPower);
        // The sheet the character enters with.
        Assert.Contains((Minion, 16), PresetWorldPoe2.PassiveNodes.ModifiersOf([RawPower], 0, PresetWorldPoe2.PassiveTree, Witch).Select(s => (s.Id, s.Value)));
    }

    // The client raises a node by its own id, not by the id of what it grants: the class's own stays a small passive.
    [Fact]
    public void A_classes_small_passive_still_counts_as_small()
    {
        if (!Ready) return;
        var (nodes, tree) = (PresetWorldPoe2.PassiveNodes, PresetWorldPoe2.PassiveTree);
        int Of(params ushort[] own) => nodes.Modifiers(own.Select(n => tree.Counting(n, 0, Witch, 0)), tree).Where(s => s.Id == Minion).Sum(s => s.Value);
        int plain = Of(SpellDamage);
        Assert.True(plain > 0);
        Assert.Equal(plain * 150 / 100, Of(SpellDamage, HulkingForm));
        Assert.Equal(16, Of(RawPower, HulkingForm));
    }

    // "{0}% increased Effect of Small Passive Skills in Radius" reaches the Witch's node too.
    [Fact]
    public void A_radius_jewel_reaches_a_classes_own_node()
    {
        if (!Ready || PresetWorldPoe2.PassiveTree.Jewels.Slots.Count == 0) return;
        // The Warrior's own 8 % melee damage, 1374 from a socket of the main tree: 1000 + 700, times 0.84, reaches it.
        const uint TimeLostRuby = 1337855355;
        const ushort Socket = 15484, Melee = 64284, LargeRadius = 47562, SmallEffect = 46190;
        var slots = PresetWorldPoe2.PassiveTree.Jewels.Slots;
        var cell = (byte)Enumerable.Range(0, slots.Count).First(i => slots[i].Node == Socket);
        int With(params SavedMod[] mods) => Stat(PresetWorldPoe2.WithTree(CharacterClass.Warrior, [Socket, Melee], items: mods.Length == 0 ? [] :
            [new SavedItem(24, cell, 0, TimeLostRuby, 1, 80, (byte)ItemRarity.Magic, 1, [.. mods])]), "melee_damage_+%");
        SavedMod large = new(LargeRadius, [700, 2, 0]);
        Assert.Equal((8, 8), (With(), With(large)));
        Assert.Equal(12, With(large, new SavedMod(SmallEffect, [50])));
    }

    [Fact]
    public void Every_node_of_a_class_has_the_stats_it_stands_for()
    {
        if (!Ready) return;
        var (nodes, tree) = (PresetWorldPoe2.PassiveNodes, PresetWorldPoe2.PassiveTree);
        Assert.Equal([0, 1, 3, 4, 6, 8, 9, 10, 11], tree.ClassOverrides.Keys.Order());
        Assert.DoesNotContain(Sorceress, tree.ClassOverrides.Keys);
        foreach (var (row, own) in tree.ClassOverrides)
            foreach (var (node, other) in own)
            {
                Assert.Equal(other, tree.EffectOf(node, row, 0));
                Assert.Equal(nodes.Find(other)!.Stats, nodes.ModifiersOf([node], 0, tree, row));
            }
    }
}
