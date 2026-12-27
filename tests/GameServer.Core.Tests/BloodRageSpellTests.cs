using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

public sealed class BloodRageSpellTests
{
    private static (InstanceSessionPoe2 Session, RagePool Pool) Setup(int rage, int cost)
    {
        var gem = SpellsPoe2Tests.SpellGem("BloodRagePlayer", ["Buff", "Cooldown", "GeneratesCharges"], 500,
            [new("BloodRagePlayer", [], new() { ["blood_rage_surpassing_chance_%_to_gain_frenzy_charge_per_rage_consumed"] = 5 },
                new())], mana: 0, cooldownMs: 9300, uses: 1);
        var level = gem.Levels[0];
        gem = gem with { Levels = [level with { Combat = level.Combat! with { LifeCost = cost } }] };
        var session = SpellsPoe2Tests.InWorld(gem, 500, (205, 200));
        var pool = (RagePool)typeof(InstanceSessionPoe2).GetField("_rage",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(session)!;
        pool.Adjust(rage, 0);
        return (session, pool);
    }

    private static void Use(InstanceSessionPoe2 s, double now)
    {
        s.Handle(Convert.FromHexString($"01A500{InstanceGemsPoe2.FirstGemSkillId:X8}0400FF000000000500000000"), now);
        s.Handle(InstanceCombatPoe2Tests.Release, now);
        s.Tick(now + .6);
    }

    [Fact]
    public void Consumes_all_rage_pays_life_and_grants_frenzy_without_a_weapon_hit()
    {
        var (s, pool) = Setup(20, 10);
        Use(s, .1);
        Assert.Equal(48, s.PlayerLife);
        Assert.Equal(48, s.PlayerMana);
        Assert.Equal(0, pool.At(1));
        Assert.Equal(1, s.Charges(ChargeTypePoe2.Frenzy, 1));
        Assert.Equal(500, s.MonsterLife(0));
        pool.Adjust(20, 1);
        Use(s, 1);
        Assert.Equal(20, pool.At(2));
        Assert.Equal(48, s.PlayerLife);
    }

    [Theory]
    [InlineData(0, 10)]
    [InlineData(20, 58)]
    [InlineData(20, 0)]
    public void Missing_life_data_no_rage_or_lethal_cost_stops_the_cast(int rage, int life)
    {
        var (s, pool) = Setup(rage, life);
        Use(s, .1);
        Assert.Equal(58, s.PlayerLife);
        Assert.Equal(rage, pool.At(1));
        Assert.Equal(0, s.Charges(ChargeTypePoe2.Frenzy, 1));
    }
}
