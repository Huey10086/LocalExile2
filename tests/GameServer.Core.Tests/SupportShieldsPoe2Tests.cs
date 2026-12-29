using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

// The support sockets of a buckler's Parry and a shield's Raise Shield (Poe2GrantedSkillItems): Shattering Parry, Styrn's Mountain.
[Collection(SharedState.Name)]
public sealed class SupportShieldsPoe2Tests(Xunit.Abstractions.ITestOutputHelper output) : SpiritKitPoe2, IDisposable
{
    const uint Many = 100_000_000;

    readonly Poe2GrantedSkillItems? before = Poe2GrantedSkillItems.Current;

    public void Dispose() => Poe2GrantedSkillItems.Current = before;

    static Poe2Gems.Gem Named(string name) => PresetWorldPoe2.Gems.Gems.Single(g => g.Name == name && g.Kind == Poe2Gems.SupportKind);

    // One-handed mace and shield, with the support clicked into the first socket of the shield's own skill.
    static InstanceSessionPoe2 Armed(ushort raises, string? support, int level = 1, int armour = 0)
    {
        Poe2GrantedSkillItems.Current = new(PresetWorldPoe2.Items, PresetWorldPoe2.Gems);
        var monster = Still(206, Many);
        var s = Fight("RollingSlamPlayer", 1, null, 1, monsters: monster with { LevelStats = monster.LevelStats! with { Armour = armour } });
        s.BonusPlayerStats["global_no_attribute_requirements"] = 1;
        s.BonusPlayerStats["base_maximum_life"] = 1_000_000;
        (s.CombatRules, s.PlayerClips) = (true, PresetWorldPoe2.Clips);
        s.CombatRandom = new ItemWorldPoe2.Always(0.9999);
        WornStats.Set(s, "_random", new ItemWorldPoe2.Always(0.5));
        string mace = PresetWorldPoe2.Items.Values.Where(t => t.ClassName == "One Hand Mace" && Poe2Items.IsGearBase(t)).OrderBy(t => t.DropLevel).ThenBy(t => t.Row).First().Id;
        Assert.True(s.Arrange("wear", 1.2, $"{mace} + {OffHandOf(raises).Id}").Result.Ok);
        s.Arrange("heal", 1.5);
        if (support is null) return s;
        var row = Off(s);
        Assert.NotEmpty(Click(s, row, support, level));
        return s;
    }

    static Poe2Inventory Off(InstanceSessionPoe2 s) =>
        ((IReadOnlyDictionary<byte, Poe2Inventory>)WornStats.Get(s, "Equipment")!)[Poe2Equipment.OffRow(0)];

    static IReadOnlyList<byte[]> Click(InstanceSessionPoe2 s, Poe2Inventory shield, string support, int level)
    {
        var gem = Named(support);
        var item = Poe2Items.Create(PresetWorldPoe2.Items[gem.Id]) with { GemExperience = gem.ItemExperience(level) };
        Assert.NotNull(((Poe2Inventory)WornStats.Get(s, "_cursor")!).Add(item, 1, 1, 1));
        return (IReadOnlyList<byte[]>)WornStats.Call(s, "SocketInherentSupport", new InstanceGemsPoe2.SocketClick(true, shield.InventoryId, shield.Items[0].Id, 0, 0), null)!;
    }

    static Item Socketed(InstanceSessionPoe2 s) => Off(s).Items[0].Item;

    [Fact]
    public void A_shield_carries_its_skill_with_the_sockets_of_its_level()
    {
        if (!Ready) return;
        foreach (var (raises, hash) in new[] { (RaisesShield, InstanceSessionPoe2.RaiseShieldGemHash), (Parries, Poe2Shields.ParryGemHash) })
        {
            var shield = Poe2Items.Create(PresetWorldPoe2.Items.Values.First(t => t.DropLevel == 1 && (t.Implicits ?? []).Any(i => i.Hash == raises)));
            Poe2GrantedSkillItems.Current = null;
            Assert.Equal(raises == RaisesShield ? 1 : 0, shield.SentSkills.Count);
            Poe2GrantedSkillItems.Current = new(PresetWorldPoe2.Items, PresetWorldPoe2.Gems);
            int Sockets(int itemLevel) => Assert.Single((shield with { ItemLevel = (byte)itemLevel }).SentSkills).Sockets.Count;
            Assert.Equal(hash, Assert.Single(shield.SentSkills).TypeHash);
            Assert.Equal([2, 3, 4, 5], new[] { 1, 36, 64, 90 }.Select(Sockets));
        }
    }

    [Fact]
    public void Shattering_Parry_breaks_the_armour_of_the_parried()
    {
        if (!Ready) return;
        const string support = "Shattering Parry", stat = "apply_X_armour_break_to_targets_when_applying_parry_with_supported_skills";
        int Left(string? with, int level = 1)
        {
            var s = Armed(Parries, with, level, armour: 90_000);
            HoldBlock(s, 10, 0, 2);
            Struck(s, 0, 2.5);
            int whole = s.MonsterArmour(0, 2.5);
            Run(s, 2.5, 2.8);
            Assert.True(s.MonsterParried(0, 2.8));
            return whole - s.MonsterArmour(0, 2.8);
        }
        var levels = Named(support).Levels;
        var (own, first, last) = (Left(null), Left(support, levels[0].GemLevel), Left(support, levels[^1].GemLevel));
        output.WriteLine($"{own}, {first}, {last}");
        Assert.Equal((0, 3 * 3, 3 * 22001), (own, first, last));      // from a normal monster three times as much
        SupportProof.Of(support, stat);
        SupportProof.At(support, levels[^1].GemLevel, stat);
    }

    [Fact]
    public void With_Frenzied_Riposte_a_parry_strikes_back_and_applies_no_Parried()
    {
        if (!Ready) return;
        const string support = "Frenzied Riposte";
        (bool Parried, bool Struck) Of(string? with)
        {
            var s = Armed(Parries, with);
            HoldBlock(s, 10, 0, 2);
            Struck(s, 0, 2.5);
            Run(s, 2.5, 2.8);
            return (s.MonsterParried(0, 2.8), s.MonsterLife(0) < Many);
        }
        Assert.Equal((true, true), Of(null));
        Assert.Equal((false, true), Of(support));
        SupportProof.Of(support, "base_cannot_apply_parried");
    }

    [Theory]
    [InlineData(RaisesShield)]
    [InlineData(Parries)]
    public void Styrns_Mountain_rewards_a_block_with_the_shields_own_skill(ushort raises)
    {
        if (!Ready) return;
        const string More = "knights_legacy_non_active_blocking_melee_skill_damage_+%_final";
        (int More, double Threshold) After(string? with)
        {
            var s = Armed(raises, with);
            HoldBlock(s, 10, 0, 2);
            s.Tick(2.4);
            double threshold = (double)WornStats.Call(s, "HeavyThresholdInAction", 2.4)!;
            Struck(s, 0, 2.5);
            Run(s, 2.5, 2.7);
            return (((IReadOnlyDictionary<string, int>)WornStats.Call(s, "CombatStatsLocked", 2.7)!).GetValueOrDefault(More), threshold);
        }
        Assert.Equal((0, 1.0), After(null));
        Assert.Equal((20, 1.25), After("Styrn's Mountain"));
    }

    [Fact]
    public void A_support_in_a_shield_is_saved_and_a_craft_keeps_it()
    {
        if (!Ready) return;
        var s = Armed(Parries, "Shattering Parry");
        uint hash = Named("Shattering Parry").Hash;
        Assert.Equal(hash, Socketed(s).InherentSkill!.Sockets[0].Gem!.TypeHash);
        var mods = new Poe2ModSkills([new("Test", 1, 1, "Test")], []);
        Assert.Equal(hash, mods.Nest(Socketed(s), PresetWorldPoe2.Items).InherentSkill!.Sockets[0].Gem!.TypeHash);
        Assert.Contains(s.SavedItems, i => i.TypeHash == Socketed(s).TypeHash && System.Text.Json.JsonSerializer.Serialize(i).Contains(hash.ToString()));
    }
}
