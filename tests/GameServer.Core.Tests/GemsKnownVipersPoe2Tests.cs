using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.Tests;

/// <summary>Cloud of Vipers (InstanceSessionPoe2.CloudOfVipers.cs): the vipers of a gas cloud against the same cloud without them.</summary>
public class GemsKnownVipersPoe2Tests : SkillSurveyKitPoe2
{
    [Fact]
    public void A_gas_cloud_bites_and_slows_with_two_vipers_at_most()
    {
        if (!HitSupports) return;
        // Each tick from the cloud's first: the time since, the life lost so far, the vipers and the speed left.
        List<(double At, double Lost, int Vipers, double Speed)> Cloud(string? support)
        {
            var s = Equipped("Gas Grenade", support, [], Still(225, 200, Many));
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 25, 0), 1);
            s.Handle(Release, 1.02);
            var seen = new List<(double, double, int, double)>();
            double came = 0;
            for (double t = 1.03; t < 14; t += 0.01)
            {
                s.Tick(t);
                if (came == 0 && s.GasClouds(t).Count > 0) came = t;
                if (came > 0 && s.GasClouds(t).Count > 0) seen.Add((t - came, Many - s.MonsterLife(0), s.VipersOn(0), s.MonsterMoveSpeed(0, t)));
            }
            Assert.NotEmpty(seen);
            return seen;
        }
        var (plain, with) = (Cloud(null), Cloud("Cloud Of Vipers"));
        Assert.All(plain, x => Assert.Equal(0, x.Vipers));
        (double At, double Lost, int Vipers, double Speed) Of(List<(double At, double Lost, int Vipers, double Speed)> cloud, double at) => cloud.First(x => x.At >= at);
        // One each 0.33 s, two at most; each lets go after a second.
        foreach (var (at, vipers) in new[] { (0.3, 0), (0.36, 1), (0.7, 2), (1.3, 2) })
        {
            var x = Of(with, at);
            Assert.Equal(vipers, x.Vipers);
            Assert.Equal(1 - 0.15 * vipers, x.Speed / Of(plain, at).Speed, 0.001);
        }
        Assert.Equal(2, with.Max(x => x.Vipers));
        // Each bite is one hit, the same each time.
        double Extra(double at) => Of(with, at).Lost - Of(plain, at).Lost;
        Assert.Equal(0, Extra(0.3), 1.0);
        double bite = Extra(0.36);
        Assert.True(bite > 5, $"{bite}");
        Assert.Equal(2, Extra(0.7) / bite, 0.05);
        SupportProof.Of("Cloud Of Vipers", "poison_clouds_trigger_cloud_of_vipers");
    }

    // The gas of a minion's command is a cloud of the supported skill as well.
    [Theory]
    [InlineData(null, 0)]
    [InlineData("Cloud Of Vipers", 2)]
    public void A_minions_gas_cloud_bites_too(string? support, int vipers)
    {
        if (!HitSupports) return;
        var s = Equipped("Skeletal Sniper", support, [], Still(225, 200, Many));
        s.BonusSpirit = 2000;
        To(s, 0.5, 2.5);
        var minion = ((System.Collections.IEnumerable)Hidden(s, "_minions")!).Cast<object>().First();
        var kind = typeof(InstanceSessionPoe2).GetNestedType("MinionGas", System.Reflection.BindingFlags.NonPublic)!;
        WornStats.Call(s, "LayMinionGas", Activator.CreateInstance(kind, minion, (225, 200), 20.0, 0.0, 0.0, 2.5, 8.5)!, 2.5);
        To(s, 2.51, 3.5);
        Assert.Equal(vipers, s.VipersOn(0));
    }
}
