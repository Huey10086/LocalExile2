using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>The Ritualist's As the Whispers Demand, "Grants Skill: Ritual Sacrifice" (InstanceSessionPoe2.RitualSacrifice.cs).</summary>
public class RitualSacrificePoe2Tests
{
    const string Skill = "RitualSacrificePlayer", Buff = "primalist_stolen_mods", Fire = "MonsterFireResistance1", Accuracy = "MonsterIncreasedAccuracy1";

    // The rare monsters lie dead from 0.5 on. Level 1: 82 seconds.
    static InstanceSessionPoe2 World(bool node, params Poe2Monster[] monsters)
    {
        var s = Fight(Skill, 1, monsters);
        typeof(InstanceSessionPoe2).GetProperty("MonsterMods")!.SetValue(s, Poe2MonsterRarity.Load(PresetWorldPoe2.Table("monster-mods.json")));
        if (node) s.BonusPlayerStats["head_hunt_without_a_corpse"] = 1;
        for (int i = 0; i < monsters.Length; i++) SkillsEastWorldPoe2.Call(s, "DamageMonster", i, 1_000_000_000, 0.5);
        return s;
    }

    static Poe2Monster Rare(int x, params string[] mods) => SkillSurveyKitPoe2.Rare(x, 100, mods);

    static int Stat(InstanceSessionPoe2 s, string stat) => ((IReadOnlyDictionary<string, int>)WornStats.Call(s, "PassiveStatBag")!).GetValueOrDefault(stat);

    static bool Used(InstanceSessionPoe2 s, int i) => ((HashSet<int>)SkillsEastWorldPoe2.Field(s, "_usedCorpses")!).Contains(i);

    static void On(InstanceSessionPoe2 s, int i, double at) { s.Handle(PresetWorldPoe2.UseOn(Slot(), s.MonsterId(i), 200 + 8 - 2 * i, 200), at); Run(s, at + 0.05, at + 2); }

    static void Himself(InstanceSessionPoe2 s, double at) { s.Handle(PresetWorldPoe2.UseAt(Slot(), 5, 0), at); Run(s, at + 0.05, at + 2); }

    [Fact]
    public void The_corpse_of_a_rare_monster_gives_all_its_modifiers_for_82_seconds()
    {
        var s = World(false, Rare(208, Fire, Accuracy));
        Run(s, 0.6, 0.9);
        var (fire, accuracy, life) = (Stat(s, "base_fire_damage_resistance_%"), Stat(s, "accuracy_rating_+%"), s.PlayerLife);
        On(s, 0, 1);
        Assert.Equal([Fire, Accuracy], s.StolenModifiers.Keys);
        Assert.Equal((fire + 50, accuracy + 200), (Stat(s, "base_fire_damage_resistance_%"), Stat(s, "accuracy_rating_+%")));
        Assert.True(s.HasBuff(s.PlayerId, Buff, 3));
        Assert.True(Used(s, 0));
        Assert.Equal(life, s.PlayerLife);
        double ends = s.StolenModifiers.Values.First();
        Assert.InRange(ends, 83, 84.5);
        s.Tick(ends - 0.1);
        Assert.Equal(fire + 50, Stat(s, "base_fire_damage_resistance_%"));
        s.Tick(ends + 0.1);
        Assert.Equal((fire, accuracy), (Stat(s, "base_fire_damage_resistance_%"), Stat(s, "accuracy_rating_+%")));
        Assert.False(s.HasBuff(s.PlayerId, Buff, ends + 0.1));
    }

    [Fact]
    public void The_next_corpse_replaces_the_modifiers_of_the_one_before()
    {
        var s = World(false, Rare(208, Fire), Rare(206, Accuracy));
        On(s, 0, 1);
        Assert.Equal([Fire], s.StolenModifiers.Keys);
        On(s, 1, 4);
        Assert.Equal([Accuracy], s.StolenModifiers.Keys);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Without_a_corpse_only_the_node_lets_him_stab_himself_for_a_fifth_of_his_life(bool node)
    {
        var s = World(node);
        Run(s, 0.6, 0.9);
        var idle = World(node);
        Run(idle, 0.6, 0.9);
        Himself(s, 1);
        Run(idle, 1.05, 3);
        Assert.Equal(node ? 1 : 0, s.StolenModifiers.Count);
        Assert.Equal(node, s.HasBuff(s.PlayerId, Buff, 3));
        int fifth = idle.PlayerLife / 5;
        // What he regenerates in the time counts for a few points.
        Assert.InRange(idle.PlayerLife - s.PlayerLife, node ? fifth * 0.8 : 0, node ? fifth + 1 : 0);
    }

    [Fact]
    public void A_second_stab_replaces_the_first_and_leaves_the_corpses_modifiers()
    {
        var s = World(true, Rare(208, Fire, Accuracy));
        On(s, 0, 1);
        var random = new HashSet<string>();
        for (int k = 0; k < 6; k++)
        {
            s.Arrange("heal", 4 + 3 * k - 0.1);
            Himself(s, 4 + 3 * k);
            Assert.Superset(new HashSet<string> { Fire, Accuracy }, s.StolenModifiers.Keys.ToHashSet());
            Assert.InRange(s.StolenModifiers.Count, 2, 3);
            random.UnionWith(s.StolenModifiers.Keys);
        }
        Assert.True(random.Count > 3, string.Join(' ', random));
    }

    [Fact]
    public void A_magic_monsters_corpse_is_not_taken()
    {
        var s = World(false, Still(208, 200, 100, MonsterRarity.Magic));
        On(s, 0, 1);
        Assert.False(Used(s, 0));
        Assert.Empty(s.StolenModifiers);
    }
}
