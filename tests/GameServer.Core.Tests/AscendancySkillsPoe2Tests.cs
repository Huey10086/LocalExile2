using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The skills that passive nodes grant (InstanceSessionPoe2.GrantedSkills.cs), on the real tree.</summary>
[Collection(SharedState.Name)]
public class AscendancySkillsPoe2Tests : SharedState
{
    const ushort MirageDeadeye = 5817, DemonForm = 25239;

    static bool Ready => PresetWorldPoe2.Ready;

    static byte[] Refund(ushort node) => new LoginWriter().U16(InstancePassivesPoe2.RefundId).U8(0).U16(node).U8(0).ToArray();

    // The class and the class byte of the ascendancy that has the node, null for one no character can choose.
    static (CharacterClass Class, byte ClassNo)? OwnerOf(ushort node)
    {
        if (PresetWorldPoe2.PassiveTree.Find(node)?.Ascendancy is not { } row
            || PresetWorldPoe2.PassiveTree.Ascendancies.FirstOrDefault(a => a.Row == row) is not { Disabled: false } pick || pick.Name.StartsWith("[DNT", StringComparison.Ordinal)) return null;
        foreach (var c in Enum.GetValues<CharacterClass>())
            if (Poe2Classes.Of(c).Index == pick.Character) return (c, (byte)pick.ClassNo);
        return null;
    }

    static InstanceSessionPoe2 With(ushort node, int level = 90, IReadOnlyList<SavedGem>? gems = null, Action<IReadOnlyList<SavedGem>>? onGems = null)
    {
        var (c, no) = OwnerOf(node)!.Value;
        return PresetWorldPoe2.WithTree(c, [node, Poe2Passives.EncodeAscendancy(no)], level, gems, onGems: onGems);
    }

    static string[] Skills(InstanceSessionPoe2 s) =>
        [.. BuildPresetPoe2Tests.Sheet(s).GetProperty("skills").EnumerateArray().Select(k => k.GetProperty("name").GetString()!)];

    [Fact]
    public void Every_node_that_grants_a_skill_gives_it_and_takes_it_back()
    {
        if (!Ready) return;
        var wrong = new List<string>();
        int seen = 0;
        foreach (ushort node in Enumerable.Range(Poe2Passives.FirstGraphId, ushort.MaxValue - Poe2Passives.FirstGraphId).Select(n => (ushort)n))
        {
            if (PresetWorldPoe2.PassiveNodes.Find(node)?.GrantedGem is not { } id || OwnerOf(node) is null) continue;
            seen++;
            if (PresetWorldPoe2.Gems.Gems.FirstOrDefault(g => g.Id == id) is not { } gem) { wrong.Add($"{node}: no gem {id}"); continue; }
            var session = With(node);
            if (session.AscendancySkills.Count(e => e.Item.TypeHash == gem.Hash) != 1 || !Skills(session).Contains(gem.Name)) wrong.Add($"{node} {gem.Name}: not there");
            session.Handle(Refund(node), 1);
            if (session.Passives.Contains(node)) wrong.Add($"{node} {gem.Name}: not refunded");
            else if (session.AscendancySkills.Count != 0 || Skills(session).Contains(gem.Name)) wrong.Add($"{node} {gem.Name}: still there");
        }
        Assert.True(seen > 50, $"{seen} nodes");
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }

    [Theory]
    [InlineData(88, 19)]
    [InlineData(90, 20)]
    [InlineData(100, 20)]
    [InlineData(2, 1)]
    public void A_granted_gem_has_the_level_the_character_can_use(int character, int gem)
    {
        if (!Ready) return;
        var session = With(DemonForm, character);
        Assert.Equal(gem, Assert.Single(session.SavedGems).Level);
        Assert.Equal(gem, InstanceSessionPoe2.GrantedGemLevel(character));
    }

    [Theory]
    [InlineData(16433, 12795, 57253)]
    [InlineData(16433, 57253, 12795)]
    [InlineData(34566, 37, 1718)]
    [InlineData(34566, 1718, 49874)]
    [InlineData(34566, 49874, 37)]
    public void A_branch_choice_cannot_stack_a_sibling_or_keep_its_bonus_twice(ushort parent, ushort first, ushort other)
    {
        if (!Ready) return;
        var (character, number) = OwnerOf(parent)!.Value;
        int[] path = parent == 16433 ? [12183, parent] : [45394, Poe2Passives.Encode(30726, 19496), 27144, parent];
        var s = PresetWorldPoe2.WithTree(character, [.. path, Poe2Passives.EncodeAscendancy(number)], 90,
            questFlags: ["AscendancyPoints1", "AscendancyPoints2", "AscendancyPoints3", "AscendancyPoints4", "HaveAscendancy"]);
        int before = s.PassivePointsLeft, unspent = s.AscendancyPointsLeft;
        void Pick(ushort node, double at) => s.Handle(new LoginWriter().U16(InstancePassivesPoe2.AllocateId)
            .U8(0).U16(node).U8(0).U16(0).U8(0).ToArray(), at);
        Pick(first, 1);
        Assert.True(s.Allocations().ContainsKey(first));
        Pick(other, 2);
        Assert.False(s.Allocations().ContainsKey(other));
        Assert.Equal(before + (parent == 16433 ? 4 : 0), s.PassivePointsLeft);
        Assert.Equal(unspent, s.AscendancyPointsLeft);
        s.Handle(Refund(first), 3);
        Assert.Equal(before, s.PassivePointsLeft);
        Pick(other, 4);
        Assert.True(s.Allocations().ContainsKey(other));
        Assert.False(s.Allocations().ContainsKey(first));
    }

    [Fact]
    public void A_granted_skill_checks_its_open_supports_but_never_loses_one_below_its_required_level()
    {
        if (!Ready) return;
        var mirage = PresetWorldPoe2.Gems.Gems.First(g => g.Id == PresetWorldPoe2.PassiveNodes.Find(MirageDeadeye)!.GrantedGem);
        var support = PresetWorldPoe2.Gems.Gems.First(g => g.Kind == Poe2Gems.SupportKind && g.RequiredLevel(1) is > 2 and <= 90
            && SupportsPoe2.Compatible(mirage, [(g, 1)]).Any());
        const byte slot = InstanceGemsPoe2.FirstAscendancySlot;
        uint id = InstanceGemsPoe2.GemSkillId(slot);
        int needs = support.RequiredLevel(1)!.Value;
        var low = With(MirageDeadeye, needs - 1, [new(mirage.Hash, 1, slot), new(support.Hash, 1, slot, 0)]);
        Assert.True((bool)WornStats.Call(low, "GemUnusable", id, 1d)!);
        Assert.Equal(support.Hash, Assert.Single(low.SupportsOf(slot)).Gem.Hash);
        var high = With(MirageDeadeye, needs, low.SavedGems);
        Assert.False((bool)WornStats.Call(high, "GemUnusable", id, 1d)!);
        Assert.Equal(support.Hash, Assert.Single(high.SupportsOf(slot)).Gem.Hash);
    }

    [Theory]
    [InlineData(35, 10, 3)]
    [InlineData(63, 15, 4)]
    [InlineData(89, 20, 5)]
    public void A_level_up_adds_one_passive_and_refreshes_the_granted_skill_in_place(byte level, int gemLevel, int sockets)
    {
        if (!Ready) return;
        Poe2ModSkills.Current = ItemWorldPoe2.ModSkills;
        var (character, number) = OwnerOf(MirageDeadeye)!.Value;
        var mirage = PresetWorldPoe2.Gems.Gems.First(g => g.Id == PresetWorldPoe2.PassiveNodes.Find(MirageDeadeye)!.GrantedGem);
        var support = PresetWorldPoe2.Gems.Gems.First(g => g.Kind == Poe2Gems.SupportKind && (g.RequiredLevel(1) ?? 0) <= level
            && SupportsPoe2.Compatible(mirage, [(g, 1)]).Any());
        const byte slot = InstanceGemsPoe2.FirstAscendancySlot;
        var target = new Poe2Monster("Training", 1, level, new MonsterObjectPoe2(210, 200, 1, MonsterObjectPoe2.BaseComponents),
            LevelStats: new Poe2Monsters.LevelStats(level, 1, 0, 50000, 0, 0, 0));
        var s = PresetWorldPoe2.WithTree(character, [MirageDeadeye, Poe2Passives.EncodeAscendancy(number)], level,
            [new(mirage.Hash, gemLevel - 1, slot), new(support.Hash, 1, slot, 0)], monsters: [target], questFlags: ["AscendancyPoints1"]);
        // Cap this fixture just beyond the threshold even under the alternate experience curves.
        s._levelStarts = s._levelStarts.Take(level + 1).ToArray();
        int free = s.PassivePointsLeft, ascendancy = s.AscendancyPointsLeft;
        Assert.Equal(sockets - 1, Assert.Single(s.AscendancySkills).Item.Sockets.Count);
        foreach (var _ in s.DamageMonster(0, 20, 1, mitigated: true)) { }
        Assert.Equal(level + 1, s.Level);
        Assert.Equal(free + 1, s.PassivePointsLeft);
        Assert.Equal(ascendancy, s.AscendancyPointsLeft);
        Assert.Equal(gemLevel, Assert.Single(s.SavedGems, x => x.TypeHash == mirage.Hash).Level);
        Assert.Equal(sockets, Assert.Single(s.AscendancySkills).Item.Sockets.Count);
        Assert.Equal(support.Hash, Assert.Single(s.SupportsOf(slot)).Gem.Hash);
        var again = With(MirageDeadeye, s.Level, s.SavedGems);
        Assert.Equal(free + 1, again.PassivePointsLeft);
        Assert.Equal(sockets, Assert.Single(again.AscendancySkills).Item.Sockets.Count);
        Assert.Equal(support.Hash, Assert.Single(again.SupportsOf(slot)).Gem.Hash);
    }

    [Fact]
    public void Its_supports_stay_over_a_login_and_come_back_with_the_refund()
    {
        if (!Ready) return;
        var mirage = PresetWorldPoe2.Gems.Gems.First(g => g.Id == PresetWorldPoe2.PassiveNodes.Find(MirageDeadeye)!.GrantedGem);
        var support = PresetWorldPoe2.Gems.Gems.First(g => g.Kind == Poe2Gems.SupportKind && SupportsPoe2.Compatible(mirage, [(g, 1)]).Any());
        IReadOnlyList<SavedGem> saved = [];
        var first = With(MirageDeadeye, 90, onGems: g => saved = g);
        var gem = Assert.Single(saved);
        Assert.Equal(InstanceGemsPoe2.FirstAscendancySlot, gem.Slot);

        var again = With(MirageDeadeye, 90, [gem, new(support.Hash, 1, gem.Slot, 0)], g => saved = g);
        Assert.Equal(support.Hash, again.AscendancySkills[0].Item.Sockets[0].Gem!.TypeHash);
        again.Handle(Refund(MirageDeadeye), 1);
        Assert.Empty(again.AscendancySkills);
        Assert.Empty(saved);
        Assert.Contains(again.MainInventory, e => e.Item.TypeHash == support.Hash);
    }

    // GrantedSkillSocketNumbers by the gem's level, which is the character's: 10 at 36, 15 at 64, 20 at 90.
    [Theory]
    [InlineData(2, 2)]
    [InlineData(35, 2)]
    [InlineData(36, 3)]
    [InlineData(63, 3)]
    [InlineData(64, 4)]
    [InlineData(89, 4)]
    [InlineData(90, 5)]
    public void A_granted_gem_has_the_sockets_of_its_level(int character, int sockets)
    {
        if (!Ready) return;
        Poe2ModSkills.Current = ItemWorldPoe2.ModSkills;
        Assert.Equal(sockets, Assert.Single(With(MirageDeadeye, character).AscendancySkills).Item.Sockets.Count);
    }

    // A support in the fifth socket loads, acts, stays when the character has a level with fewer sockets, does not act then, and comes out.
    [Fact]
    public void A_support_whose_socket_is_gone_stays_and_comes_out()
    {
        if (!Ready) return;
        Poe2ModSkills.Current = ItemWorldPoe2.ModSkills;
        var mirage = PresetWorldPoe2.Gems.Gems.First(g => g.Id == PresetWorldPoe2.PassiveNodes.Find(MirageDeadeye)!.GrantedGem);
        var support = PresetWorldPoe2.Gems.Gems.First(g => g.Kind == Poe2Gems.SupportKind && SupportsPoe2.Compatible(mirage, [(g, 1)]).Any());
        SavedGem[] Saved(int level) => [new(mirage.Hash, level, InstanceGemsPoe2.FirstAscendancySlot), new(support.Hash, 1, InstanceGemsPoe2.FirstAscendancySlot, 4)];
        int Acting(InstanceSessionPoe2 s) => ((IReadOnlyList<(Poe2Gems.Gem, int)>)WornStats.Call(s, "SupportsOf", (byte)InstanceGemsPoe2.FirstAscendancySlot)!).Count;

        var full = With(MirageDeadeye, 90, Saved(20));
        Assert.Equal((support.Hash, 1), (full.AscendancySkills[0].Item.Sockets[4].Gem!.TypeHash, Acting(full)));

        IReadOnlyList<SavedGem> kept = [];
        var low = With(MirageDeadeye, 40, Saved(20), g => kept = g);
        var held = Assert.Single(low.AscendancySkills);
        Assert.Equal((5, support.Hash, 0), (held.Item.Sockets.Count, held.Item.Sockets[4].Gem!.TypeHash, Acting(low)));
        Assert.Contains(kept, g => g.TypeHash == support.Hash && g.Socket == 4);

        low.Handle(Convert.FromHexString($"003800{InstanceGemsPoe2.AscendancySkillsInventoryId:X8}{held.Id:X8}0000000400FF0000"), 1);
        held = Assert.Single(low.AscendancySkills);
        Assert.Equal(3, held.Item.Sockets.Count);
        Assert.All(held.Item.Sockets, x => Assert.Null(x.Gem));
        Assert.DoesNotContain(kept, g => g.TypeHash == support.Hash);
    }

    // Its level follows the character's, so a flux on it is refused for that and not for what the gem is.
    [Fact]
    public void A_thaumaturgic_flux_leaves_a_granted_gem()
    {
        if (!Ready) return;
        var flux = PresetWorldPoe2.Items[Poe2Crafting.KalguuranFlux + "20"];
        var log = new List<string>();
        var (c, no) = OwnerOf(DemonForm)!.Value;
        var s = PresetWorldPoe2.WithTree(c, [DemonForm, Poe2Passives.EncodeAscendancy(no)], 50, null, items: [new(1, 0, 0, flux.Hash, 2)]);
        s.CurrencyLog = log.Add;
        var gem = Assert.Single(s.AscendancySkills);
        uint orb = s.MainInventory.Single(e => e.Item.TypeHash == flux.Hash).Id;
        Assert.Empty(s.Handle(Convert.FromHexString($"008F00{1:X8}{orb:X8}{InstanceGemsPoe2.AscendancySkillsInventoryId:X8}{gem.Id:X8}"), 0));
        Assert.Contains("follows the character's", Assert.Single(log));
        Assert.Equal((gem.Item.GemExperience, 2), (s.AscendancySkills[0].Item.GemExperience, s.MainInventory.Single(e => e.Item.TypeHash == flux.Hash).Item.StackSize));
    }

    [Fact]
    public void The_skill_ids_are_those_of_the_clients_own_inventory()
    {
        for (int cell = 0; cell < InstanceGemsPoe2.AscendancySkillCount; cell++)
        {
            uint id = InstanceGemsPoe2.GemSkillId(InstanceGemsPoe2.FirstAscendancySlot + cell);
            Assert.Equal(0x80800000u | (uint)cell << 16, id);
            Assert.Equal((uint)(InstanceGemsPoe2.FirstAscendancySlot + cell), InstanceGemsPoe2.SlotOf(id));
            Assert.True(InstanceGemsPoe2.IsGemSkill(id));
        }
        foreach (int level in new[] { 1, 19, 40 })
            Assert.Equal((526, level, 22, 4), Poe2Gems.DecodeSupport(Poe2Gems.EncodeSupport(526, level, 22, 4)));
    }
}
