using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Runic Reprieve (InstanceSessionPoe2.RunicReprieve.cs). The player stands at (200, 200), the enemies before and behind.</summary>
public class RunicReprievePoe2Tests
{
    const string Reprieve = "RunicReprievePlayer";

    static InstanceSessionPoe2 World(int level, int quality = 0, params (string Id, int Value)[] stats)
    {
        var made = new Dictionary<string, int> { ["base_maximum_life"] = 50_000, ["base_maximum_ward"] = 5000, ["life_regeneration_rate_+%"] = -100_000 };
        foreach (var (id, value) in stats) made[id] = value;
        var s = WarriorWorldPoe2.Fight(Reprieve, level, quality, [Still(210, 200), Still(190, 200)], wear: [], made: made, others: ("SparkPlayer", 1));
        Assert.True(s.Sheet.MaximumLife > 50_000 && s.MaximumWard >= 5000);
        Run(s, 0.1, 0.9);
        s.SetPools(life: s.Sheet.MaximumLife, ward: 4000);
        return s;
    }

    static void Hold(InstanceSessionPoe2 s, double at, int slot = 0)
    {
        s.Handle(PresetWorldPoe2.UseAt(Slot(slot), 10, 0), at);
        Run(s, at, at + 0.4);
    }

    // What a hit of 10000 takes of life and of ward.
    static (int Life, int Ward) Struck(InstanceSessionPoe2 s, int i, double now)
    {
        var (life, ward) = (s.PlayerLife + s.PlayerEnergyShield, s.PlayerWard);
        WornStats.Call(s, "DamagePlayer", new Poe2Monsters.Attack(10_000, 10_000, 1500, 6, 0, 0), now, i, true);
        return (life - s.PlayerLife - s.PlayerEnergyShield, ward - s.PlayerWard);
    }

    [Theory]
    [InlineData(1, 25, 0)]
    [InlineData(20, 21, 0)]
    [InlineData(1, 40, 15)]          // an item's share while blocking so is added
    public void It_blocks_all_around_for_a_share_that_the_ward_loses_too(int level, int percent, int more)
    {
        if (!Ready) return;
        var s = World(level, 0, ("block_%_damage_taken_while_active_blocking", more));
        var (full, spared) = Struck(s, 0, 0.95);
        Assert.InRange(full, 1000, 10_000);
        Assert.Equal(0, spared);
        Hold(s, 1);
        Assert.True(s.WardBubbleUp);
        int share = (int)Math.Round(full * percent / 100.0, MidpointRounding.AwayFromZero);
        foreach (int i in (int[])[0, 1])                      // before and behind
        {
            s.SetPools(life: s.Sheet.MaximumLife, ward: 5000);     // more than one blocked hit takes
            var (life, ward) = Struck(s, i, 1.5);
            Assert.InRange(life, share - 1, share + 1);
            Assert.Equal(life, ward);
        }
        s.Handle(Release, 1.6);
        Run(s, 1.6, 2);
        Assert.False(s.WardBubbleUp);
        Assert.Equal((full, 0), Struck(s, 0, 2));             // let go: all of it again
    }

    [Fact]
    public void It_starts_with_a_fifth_of_the_ward_and_goes_on_below_it()
    {
        if (!Ready) return;
        var s = World(1);
        int cost = ((Poe2Gems.Combat)WornStats.Call(s, "GemCombat", Slot())!).Ward;      // paid first
        s.SetPools(ward: s.MaximumWard / 5 - 1 + cost);
        s.BonusPlayerStats["ward_regeneration_rate_+%"] = -100_000;
        WornStats.Call(s, "ForgetCombatStats");
        Hold(s, 1);
        Assert.False(s.WardBubbleUp);
        s.Handle(Release, 1.4);
        s.SetPools(ward: (s.MaximumWard + 4) / 5 + cost);
        Hold(s, 2);
        Assert.True(s.WardBubbleUp);
        Struck(s, 0, 2.5);
        Assert.True(s.PlayerWard < s.MaximumWard / 5);
        for (double t = 2.5; t < 4; t += 0.25) { s.SetPools(ward: s.MaximumWard / 10); Run(s, t, t + 0.25); }      // holding it costs Runic Ward: it does not run out here
        Assert.True(s.WardBubbleUp);
    }

    [Theory]
    [InlineData(1, 0, 5)]
    [InlineData(20, 0, 100)]
    [InlineData(20, 20, 140)]
    public void The_ward_does_not_come_back_meanwhile_and_the_stun_threshold_is_higher(int level, int quality, int percent)
    {
        if (!Ready) return;
        var s = World(level, quality);
        s.CombatRules = true;                                  // the ward comes back by them
        int before = s.PlayerWard;
        Run(s, 0.9, 0.95);
        Assert.True(s.PlayerWard > before);
        double plain = s.PlayerStunThreshold(0.95);
        Hold(s, 1);
        Assert.Equal(1 + percent / 100.0, s.PlayerStunThreshold(1.5) / plain, 3);
        int ward = s.PlayerWard;
        Run(s, 1.5, 3);
        Assert.True(s.PlayerWard <= ward);                     // its cost may take some
        s.Handle(Release, 3);
        Run(s, 3, 3.5);
        ward = s.PlayerWard;
        Run(s, 3.5, 4.5);
        Assert.True(s.PlayerWard > ward);
        Assert.Equal(plain, s.PlayerStunThreshold(4.5), 3);
    }

    // The hits it blocks fill the bar of the heavy stun and never stun lightly.
    [Fact]
    public void A_hit_it_blocks_stuns_heavily_or_not_at_all()
    {
        if (!Ready) return;
        (int Light, int Heavy) Stuns(bool up)
        {
            var (light, heavy) = (0, 0);
            for (int k = 0; k < 20; k++)
            {
                var s = World(1);
                s.StunMessages = true;
                if (up) Hold(s, 1);
                foreach (double t in (double[])[1.5, 4])
                {
                    s.SetPools(life: s.Sheet.MaximumLife, ward: 4000);
                    WornStats.Call(s, "DamagePlayer", new Poe2Monsters.Attack(s.Sheet.MaximumLife * 3 / 5, s.Sheet.MaximumLife * 3 / 5, 1500, 6, 0, 0), t, 0, true);
                    if (s.PlayerHeavyStunned(t + 0.1)) heavy++;
                    else if (s.PlayerStunned(t + 0.1)) light++;
                    Run(s, t + 0.1, t + 2);
                }
            }
            return (light, heavy);
        }
        Assert.True(Stuns(false).Light > 0);
        Assert.True(Stuns(true) is (0, > 0));
    }

    // Its cost by the minute; the ward does not come back meanwhile, so that is all it loses.
    [Theory]
    [InlineData(1, 180)]
    [InlineData(20, 780)]
    public void It_costs_ward_by_the_minute_and_ends_without_any(int level, int perMinute)
    {
        if (!Ready) return;
        var s = World(level);
        s.Arrange("mana", 0.95, "off");
        Hold(s, 1);
        Run(s, 1.4, 2);
        int from = s.PlayerWard;
        Run(s, 2, 12);
        Assert.True(s.WardBubbleUp);
        Assert.InRange(from - s.PlayerWard, perMinute / 6 - 1, perMinute / 6 + 1);       // ten seconds
        s.SetPools(ward: 1);
        Run(s, 12, 13);
        Assert.False(s.WardBubbleUp);
    }

    [Fact]
    public void Another_skill_ends_it()
    {
        if (!Ready) return;
        var s = World(1);
        Hold(s, 1);
        Hold(s, 2, slot: 1);
        Run(s, 2.4, 3);
        Assert.False(s.WardBubbleUp);
        Assert.Equal(0, s.CombatStats(3).GetValueOrDefault("base_block_%_damage_taken"));
    }
}
