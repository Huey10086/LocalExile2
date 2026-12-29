using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>The Huntress' whirlwinds at their first and last level: Whirling Slash and Whirlwind Lance.</summary>
public class SkillsEastWhirlwindsPoe2Tests
{
    const string Slash = "WhirlingSlashPlayer", Lance = "WhirlwindLancePlayer";

    static double Cells(int units) => units;

    static void Place(InstanceSessionPoe2 s, int x, int y, double now)
    {
        var walk = s.GetType().GetField("Walk", Hidden)?.GetValue(s) ?? s.GetType().GetProperty("Walk", Hidden)!.GetValue(s)!;
        walk.GetType().GetMethods(Hidden).First(m => m.Name == "Place" && m.GetParameters().Length == 3).Invoke(walk, [x, y, now]);
    }

    const System.Reflection.BindingFlags Hidden = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;

    // The damage the first monster takes when the player leaves a whirlwind of so many stages.
    // Enemies with a body, at which his clip stops: past nothing he would run on, out of his whirlwind.
    static InstanceSessionPoe2 Slashing(int level, int seed, params Poe2Monster[] monsters) =>
        InFight(Slash, level, seed, [.. monsters.Select(m => m with { Variety = ItemWorldPoe2.ZombieBody })]);

    static void Lay(InstanceSessionPoe2 s, string ground, double at, double seconds = 5)
    {
        s.GroundEffectsEnabled = true;
        foreach (var _ in (IEnumerable<byte[]>)Call(s, "AddGround", new GroundSpecPoe2(ground, 0, (200, 200), 5, seconds, Hostile: true, Dot: []), at)!) { }
    }

    static double Collapse(int level, int stages, int seed, params string[] grounds)
    {
        var s = Slashing(level, seed, Still(204, 200));
        double at = 1;
        for (int k = 0; k < stages; k++, at += 1.5) Use(s, at, at + 1.5, x: 4);
        Assert.Equal(stages, Assert.Single(s.Whirlwinds).Stages);
        foreach (string ground in grounds) Lay(s, ground, at);
        if (grounds.Length > 0) s.Tick(at += 0.05);
        int before = (int)s.MonsterLife(0);
        s.Tick(at);
        Assert.Equal(before, (int)s.MonsterLife(0));   // while its creator stays it deals nothing
        Place(s, 260, 200, at + 0.01);
        s.Tick(at + 0.02);
        Assert.Empty(s.Whirlwinds);
        return before - (int)s.MonsterLife(0);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Whirling_Slash_leaves_a_whirlwind_that_blinds_slows_and_grows_to_three_stages(int level)
    {
        if (!Ready) return;
        var s = Slashing(level, 1, Still(204, 200), Still(240, 200));
        double speed = s.MonsterMoveSpeed(0, 1);
        Use(s, 1, 2.5, x: 4);
        var first = Assert.Single(s.Whirlwinds);
        Assert.Equal((1, Cells(18)), (first.Stages, first.Radius));
        Assert.Single(System.Text.Json.JsonSerializer.SerializeToElement(s.Arrange("effects", 2.5).Result.Data).EnumerateArray(), e => e.GetProperty("kind").GetString() == "whirlwind");
        Assert.True(s.MonsterBlinded(0, 2.5));
        Assert.False(s.MonsterBlinded(1, 2.5));
        Assert.Equal(speed * 0.7, s.MonsterMoveSpeed(0, 2.49), 3);
        Assert.Equal(1, s.MonsterMoveSpeed(1, 2.49), 3);
        for (int k = 1; k < 5; k++) Use(s, 1 + 1.5 * k, 2.5 + 1.5 * k, x: 4);
        var grown = Assert.Single(s.Whirlwinds);
        Assert.Equal((3, Cells(18 + 2 * 3)), (grown.Stages, grown.Radius));
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(1)]
    [InlineData(20)]
    public void Leaving_the_whirlwind_deals_its_sets_damage_and_150_percent_more_for_each_additional_stage(int level)
    {
        if (!Ready) return;
        double one = Mean(k => Collapse(level, 1, k)), three = Mean(k => Collapse(level, 3, k));
        Assert.InRange(three / one, 4 * 0.93, 4 * 1.07);
        double slash = Mean(k => Use(Slashing(level, k, Still(204, 200)), 1, 2.5, x: 4, monsters: 1).First().Life);
        double expected = Share(Slash, level, 1) / Share(Slash, level, 0);
        Assert.InRange(one / slash, expected * 0.93, expected * 1.07);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_whirlwind_over_ignited_ground_gains_half_its_damage_as_fire(int level)
    {
        if (!Ready) return;
        double ratio = Mean(k => Collapse(level, 1, k, "IgnitedGround")) / Mean(k => Collapse(level, 1, k));
        Assert.InRange(ratio, 1.42, 1.58);
    }

    // KeywordPopups BloodGroundBoost: 50 % as physical; Whirlwind: "can take on all Element Types at once".
    [Theory]
    [InlineData(1.5, "Blood")]
    [InlineData(2.0, "Blood", "IgnitedGround")]
    [InlineData(2.0, "IgnitedGround", "ChilledGround")]
    public void A_whirlwind_takes_on_blood_ground_and_every_element_at_once(double times, params string[] grounds)
    {
        if (!Ready) return;
        double ratio = Mean(k => Collapse(20, 1, k, grounds)) / Mean(k => Collapse(20, 1, k));
        Assert.InRange(ratio, times * 0.94, times * 1.06);
    }

    [Theory]
    [InlineData("ChilledGround", "chilled")]
    [InlineData("ShockedGround", "shocked")]
    public void An_elemental_whirlwind_leaves_its_grounds_debuff_for_eight_seconds(string ground, string debuff)
    {
        if (!Ready) return;
        var s = Slashing(20, 1, Still(204, 200), Still(260, 260));
        Use(s, 1, 2.5, x: 4);
        Lay(s, ground, 2.5, seconds: 0.3);
        double t = 2.5;
        for (; t < 4; t += 0.05) s.Tick(t);      // the ground is long gone, the whirlwind keeps the element
        bool Has(int i, double now) => s.HasBuff(s.MonsterId(i), debuff, now);
        Assert.True(Has(0, 4 + 6.9));
        Assert.False(Has(0, 4 + 8.1));
        Assert.False(Has(1, 4));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Whirlwind_Lance_leaves_one_where_it_lands_that_collapses_when_the_player_enters(int level)
    {
        if (!Ready) return;
        double Enter(int seed, bool charged)
        {
            var s = InFight(Lance, level, seed, Still(240, 200));
            if (charged) s.GainCharges(ChargeTypePoe2.Frenzy, 1, 0.9);
            Use(s, 1, 4, target: 0);
            Assert.Equal(charged ? 4 : 1, Assert.Single(s.Whirlwinds).Stages);   // "one more than its normal maximum number of stages"
            Assert.Equal(0, s.Charges(ChargeTypePoe2.Frenzy, 4));
            int before = (int)s.MonsterLife(0);
            Place(s, 238, 200, 4.01);
            s.Tick(4.02);
            Assert.Empty(s.Whirlwinds);
            return before - (int)s.MonsterLife(0);
        }
        double plain = Mean(k => Enter(k, false));
        Assert.True(plain > 0);
        Assert.InRange(Mean(k => Enter(k, true)) / plain, 5.5 * 0.93, 5.5 * 1.07);   // three additional stages of 150 % each

        // The three stages knock back by 10 % each on top (whirling_slash_knockback_distance_+%_final_per_stage).
        double Pushed(bool charged)
        {
            var s = InFight(Lance, level, 1, Still(240, 200), Still(240, 210));
            if (charged) s.GainCharges(ChargeTypePoe2.Frenzy, 1, 0.9);
            Use(s, 1, 4, target: 0);
            double from = s.MonsterCell(1, 4).Y;
            Place(s, 238, 200, 4.01);
            for (double t = 4.02; t < 6; t += 0.05) s.Tick(t);
            return s.MonsterCell(1, 6).Y - from;
        }
        Assert.InRange(Pushed(true) / Pushed(false), 1.22, 1.38);

        // The collapse reaches 3 units further than the storm (sandstorm_swipe_nova_radius_+): 21 of 18.
        var edge = InFight(Lance, level, 1, Still(240, 200), Still(390, 390), Still(390, 380));
        Use(edge, 1, 4, target: 0);
        var middle = Assert.Single(edge.Whirlwinds).Cell;
        for (int k = 1; k < 3; k++) Call(edge, "PlaceMonster", k, (middle.X, middle.Y + (k == 1 ? 19 : 24)), 4.0);
        int full = (int)edge.MonsterLife(2);
        Assert.Equal((true, false), (edge.MonsterInWhirlwind(0, 4) < 1, edge.MonsterInWhirlwind(1, 4) < 1));
        Place(edge, middle.X, middle.Y, 4.01);
        edge.Tick(4.02);
        Assert.Equal((true, false), (edge.MonsterLife(1) < full, edge.MonsterLife(2) < full));

        var late = InFight(Lance, level, 1, Still(240, 200));
        Use(late, 1, 15, target: 0);
        Assert.Single(late.Whirlwinds);
        for (double t = 15; t < 18; t += 0.05) late.Tick(t);
        Assert.Empty(late.Whirlwinds);                                               // 15 seconds
    }
}
