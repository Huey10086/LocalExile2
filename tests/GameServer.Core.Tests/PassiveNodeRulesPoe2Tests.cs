using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Passive nodes that say whether something happens, not by how much: each with and without the node in the same fight.</summary>
public class PassiveNodeRulesPoe2Tests
{
    static readonly Poe2Monsters.Attack Blow = new(1, 1, 2000, 7, 21391, 26777);

    static (InstanceSessionPoe2 Session, double At) Fight(string stat, int value, string? weapon = null, bool critical = false) =>
        PlayerStatBenchPoe2.Enter(new("rule", critical ? new Dictionary<string, int> { ["critical_strike_chance_+%"] = 1_000_000 } : null, Weapon: weapon,
            Targets: [], Foe: new(1000, Critical: 500)), value == 0 ? null : new Dictionary<string, int> { [stat] = value });

    // "Enemies Pinned by you cannot deal Critical Hits".
    [Fact]
    public void A_pinned_enemy_scores_no_critical_hits_with_the_node()
    {
        if (!PresetWorldPoe2.Ready) return;
        foreach (int node in new[] { 0, 1 })
        {
            var (s, t) = Fight("pinned_enemies_cannot_crit", node);
            Assert.Equal(500, s.MonsterCriticalChance(0, Blow, t));
            var pinned = typeof(InstanceSessionPoe2).GetField("_pinned", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(s)!;
            var item = pinned.GetType().GetProperty("Item")!;
            item.SetValue(pinned, Activator.CreateInstance(item.PropertyType, t + 3, 0, 0, 0), [(object)0]);
            Assert.Equal(node == 0 ? 500 : 0, s.MonsterCriticalChance(0, Blow, t));
            Assert.Equal(500, s.MonsterCriticalChance(0, Blow, t + 4));
        }
    }

    // KeywordPopups ArmourBreak: "Fully Broken for 15 seconds, or 4 seconds for players", and only "non-player targets" take more.
    [Fact]
    public void The_players_armour_is_fully_broken_for_four_seconds_and_no_hit_takes_more_for_it()
    {
        if (!PresetWorldPoe2.Ready) return;
        var (bare, at) = Fight("base_physical_damage_reduction_rating", 0);
        var (s, t) = Fight("base_physical_damage_reduction_rating", 1000);
        int Taken(InstanceSessionPoe2 of, double now) => (int)WornStats.Call(of, "MitigatePart", Poe2DamageType.Physical, 1000, now)!;
        int whole = Taken(bare, at);
        Assert.True(Taken(s, t) < whole);
        s.BreakPlayerArmour(100_000, t);
        Assert.Equal(whole, Taken(s, t));
        Assert.True(double.IsPositiveInfinity(s.PlayerArmourBroken(t + 3.9)));
        s.Tick(t + 4.1);
        Assert.Equal(0, s.PlayerArmourBroken(t + 4.1));
    }

    // "Knocks Back Enemies if you get a Critical Hit with a Quarterstaff".
    [Theory]
    [InlineData(1, 16, true, true)]
    [InlineData(0, 16, true, false)]
    [InlineData(1, 16, false, false)]
    [InlineData(1, 5, true, false)]
    public void A_critical_hit_with_a_quarterstaff_knocks_back_with_the_node(int node, int wieldable, bool critical, bool knocks)
    {
        if (!PresetWorldPoe2.Ready) return;
        var stats = new Dictionary<string, int> { ["critical_strike_chance_+%"] = critical ? 1_000_000 : -100 };
        if (node != 0) stats["knockback_on_crit_with_quarterstaff"] = node;
        string gem = wieldable == 16 ? "IceStrikePlayer" : "EarthquakePlayer";
        var use = PlayerStatBenchPoe2.Strike(new("knocks", Weapon: PlayerStatBenchPoe2.BaseOf(wieldable)), stats, gem, after: 0.5);
        Assert.Equal(knocks, use.Session.MonsterCell(0, use.At).X > 205);
    }
}
