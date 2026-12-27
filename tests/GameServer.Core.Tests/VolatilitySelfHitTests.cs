using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

public sealed class VolatilitySelfHitTests
{
    [Fact]
    public void Volatility_is_a_physical_self_hit_with_bypass_not_a_scripted_pool_cost()
    {
        var nodes = new Poe2Passives(new Dictionary<ushort, Poe2Passives.Node>
        {
            [101] = new(101, "test", "test", [("base_all_damage_bypass_energy_shield_%", 0, 25),
                ("base_additional_physical_damage_reduction_%", 0, 20)])
        });
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, 500, EnergyShield: 100),
            passives: [101], passiveNodes: nodes) { CombatRules = true };
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        typeof(InstanceSessionPoe2).GetMethod("GainVolatility", System.Reflection.BindingFlags.Instance |
            System.Reflection.BindingFlags.NonPublic)!.Invoke(s, [1, 0d]);
        s.Tick(4.1);
        Assert.Equal((480, 40), (s.PlayerLife, s.PlayerEnergyShield));
    }
}
