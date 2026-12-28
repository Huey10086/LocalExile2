using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;
using static GameServer.Core.Tests.WarriorWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Skittering Stone I and II (InstanceSessionPoe2.SkitteringStone.cs) on Earthshatter's pillars and Shield Wall's segments, and the
/// Conquerors' modifier. The player stands at (200, 200).</summary>
[Collection(SharedState.Name)]
public class GemsKnownStonePoe2Tests : SharedState
{
    const string Earthshatter = "EarthshatterPlayer", Wall = "ShieldWallPlayer", Cry = "InfernalCryPlayer",
        First = "Skittering Stone I", Second = "Skittering Stone II", Stat = "support_hatching_elementals_triggered_on_shatter";

    static bool Off => !Ready || PresetWorldPoe2.Minion(InstanceSessionPoe2.StoneVariety, 1) is null;

    static List<uint> Stones(InstanceSessionPoe2 s) => [.. s.MinionIds.Where(id => s.MinionVariety(id) == InstanceSessionPoe2.StoneVariety)];

    // So many pillars, then a warcry beside them; far from every monster, so that no stone dies or fights.
    static (InstanceSessionPoe2 S, double At) Pillars(string? support, int level, int pillars, bool cry = true, IReadOnlyDictionary<string, int>? made = null)
    {
        var s = Fight(Earthshatter, level, 0, [Still(300, 300)], support: support, made: made, others: (Cry, 1));
        s.BonusPlayerStats["attack_speed_+%"] = 400;
        s.ClipMoves = false;
        s.Tick(0.2);
        double t = 1;
        for (int k = 0; k < pillars; k++, t += 0.6) Hits(s, t, t + 0.6, 1, aim: (25, 0));
        Assert.Equal(pillars, s.EarthenPillars(t));
        Assert.Empty(Stones(s));
        if (cry) { Hits(s, t, t + 2, 1, slot: 1, aim: (1, 0)); t += 2; Assert.Equal(0, s.EarthenPillars(t)); }
        return (s, t);
    }

    [Theory]
    [InlineData(null, 0)]
    [InlineData(First, 3)]
    [InlineData(Second, 3)]
    public void Each_shattered_pillar_leaves_a_stone_for_twenty_seconds(string? support, int stones)
    {
        if (Off) return;
        var (s, t) = Pillars(support, 20, 3);
        Assert.Equal(stones, Stones(s).Count);
        for (double at = t; at < t + 17.5; at += 0.1) s.Tick(at);
        Assert.Equal(stones, Stones(s).Count);
        for (double at = t + 17.5; at < t + 20.5; at += 0.1) s.Tick(at);
        Assert.Empty(Stones(s));
        if (support is not null) SupportProof.Of(support, Stat);
    }

    [Fact]
    public void A_pillar_that_runs_out_leaves_none()
    {
        if (Off) return;
        var (s, t) = Pillars(First, 20, 2, cry: false);
        for (double at = t; at < t + 12; at += 0.1) { s.Tick(at); Assert.Empty(Stones(s)); }
        Assert.Equal(0, s.EarthenPillars(t + 12));
    }

    // The wall has eleven segments: more than the first support allows, fewer than the second.
    [Theory]
    [InlineData(null, 0)]
    [InlineData(First, 8)]
    [InlineData(Second, 11)]
    public void The_segments_of_a_broken_wall_leave_no_more_than_the_limit(string? support, int stones)
    {
        if (Off) return;
        var s = Fight(Wall, 20, 0, [Still(300, 300)], wear: [Base(5), Base(28)], support: support, others: (Cry, 1));
        Hits(s, 1, 3, 1, aim: (20, 0));
        Assert.Equal(11, s.ShieldWallSegments.Count);
        Hits(s, 3, 5, 1, slot: 1, aim: (1, 0));
        Assert.Empty(s.ShieldWallSegments);
        Assert.Equal(stones, Stones(s).Count);
    }

    // Its level is that of the other minion gems at the supported gem's level.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_stones_level_follows_the_supported_gem(int level)
    {
        if (Off) return;
        var (s, _) = Pillars(First, level, 1);
        int want = PresetWorldPoe2.Gems.Triggered("TriggeredSkitteringStonePlayer")!.At(level)!.Combat!.MinionLevel;
        Assert.True(want > 1);
        object stone = ((System.Collections.IEnumerable)WornStats.Get(s, "_minions")!).Cast<object>().Single();
        Assert.Equal(want, ((Poe2Monster)stone.GetType().GetField("Monster")!.GetValue(stone)!).Level);
    }

    // One percent more in the sum of its increases for each point of Strength.
    [Fact]
    public void A_stone_strikes_harder_with_the_players_strength()
    {
        if (Off) return;
        double More(int strength)
        {
            var (s, _) = Pillars(First, 20, 1, made: new Dictionary<string, int> { ["additional_strength"] = strength });
            object stone = ((System.Collections.IEnumerable)WornStats.Get(s, "_minions")!).Cast<object>().Single();
            return (double)WornStats.Call(s, "MinionDamageIncreaseOn", stone, 0, 5.0)!;
        }
        Assert.Equal(1.0, More(200) - More(100), 3);
    }

    // The Conquerors' "Trigger Skittering Stone on Slam".
    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void The_conquerors_modifier_brings_one_for_a_slam(bool worn, int stones)
    {
        InstanceSessionPoe2.UntriedDefault = InstanceSessionPoe2.UntriedFrom(string.Join(",", InstanceSessionPoe2.ItemSkillsUnseen));
        if (Off || !ItemWorldPoe2.Ready || ItemWorldPoe2.Mods.ById("ConquerorsGrantsTriggerSkitteringStoneOnSlam1") is null) return;
        (Poe2Uniques.Current, Poe2ModSkills.Current) = (ItemWorldPoe2.Uniques, ItemWorldPoe2.ModSkills);
        var type = ItemWorldPoe2.Plain("Two Hand Mace");
        var item = ItemWorldPoe2.Item(type, worn ? [ItemWorldPoe2.Mod("ConquerorsGrantsTriggerSkitteringStoneOnSlam1", 1)] : []) with { ItemLevel = 90, InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(type)) };
        var s = ItemWorldPoe2.World([item], monsters: ItemWorldPoe2.Dummies(null, [(212, 200)]), roll: 0.5,
            gems: [new(PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == "EarthquakePlayer").Hash, 20, 0)]);
        s.Arrange("mana", 0.01, "on");
        s.Tick(0.9);
        s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 212, 200), 1);
        s.Handle(Convert.FromHexString("01AC00"), 1.02);
        for (double t = 1.02; t < 3; t += 0.01) s.Tick(t);
        Assert.Equal(stones, Stones(s).Count);
    }
}
