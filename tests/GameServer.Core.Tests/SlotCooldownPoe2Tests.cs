using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>The cooldown of a gem does not go on in the one that takes its skill slot (InstanceSessionPoe2.GemSlots.cs, EnterSlot).</summary>
public class SlotCooldownPoe2Tests
{
    static bool Answered(InstanceSessionPoe2 s, double at) => s.Handle(PresetWorldPoe2.UseAt(Slot(0), 0, 0), at).Count > 0;

    // Toxic Domain has a cooldown of 11 s.
    [Theory]
    [InlineData("SnipersMarkPlayer", true)]
    [InlineData("ToxicDomainPlayer", false)]
    public void Another_gem_in_the_slot_does_not_wait_for_the_last_ones_cooldown(string between, bool ready)
    {
        if (!PresetWorldPoe2.Ready) return;
        var s = Fight("ToxicDomainPlayer", 1, [Still(205, 200, 1000, level: 1)], CharacterClass.Ranger, [Base(17)]);
        void Tick(double from, double until) { for (double t = from; t < until; t += 0.01) s.Tick(t); }
        void Put(string gem, double at)
        {
            var result = s.Arrange("gems", at, Gem(gem).Id, "1").Result;
            Assert.True(result.Ok, result.Text);
        }
        Tick(0.05, 1);
        Assert.True(Answered(s, 1));
        Tick(1, 4);
        Assert.False(Answered(s, 4));
        Put(between, 4.1);
        Put("ToxicDomainPlayer", 4.2);
        Tick(4.2, 5);
        Assert.Equal(ready, Answered(s, 5));
    }
}
