using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.Tests;

/// <summary>The monsters' decisions are spread over the ticks: in one tick they held the session, and the messages behind it, 38 ms.</summary>
public class MonsterStaggerPoe2Tests
{
    private const int Crowd = 64;
    private const double TickSeconds = 1 / 30.0;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]   // all of them woken in the same moment
    public void A_crowd_does_not_decide_in_one_tick_nor_after_a_late_one(bool together)
    {
        var next = Enumerable.Range(0, Crowd).Select(i => together ? 0 : InstanceSessionPoe2.Stagger(i)).ToArray();
        var count = new int[Crowd];
        double now = 1000;
        for (int i = 0; i < Crowd; i++) next[i] += now;
        for (int tick = 0; tick < 900; tick++)
        {
            bool late = tick % 100 == 50;
            now += late ? 0.3 : TickSeconds;
            int decided = 0;
            for (int i = 0; i < Crowd; i++)
            {
                if (now < next[i]) continue;
                next[i] = InstanceSessionPoe2.DecisionAfter(i, now);
                Assert.InRange(next[i] - now, InstanceSessionPoe2.DecisionSeconds / 2 - 1e-6, InstanceSessionPoe2.DecisionSeconds * 1.5 + 1e-6);
                count[i]++;
                decided++;
            }
            // The late tick itself has them all, and the tick or two after it may; an interval later they are apart again.
            // (The first second is the start: Stagger lets the last ones begin only then.)
            if (tick > 30 && tick % 100 is < 50 or > 65) Assert.InRange(decided, 0, Crowd / 4);
        }
        // As often as before: once in an interval.
        Assert.All(count, n => Assert.InRange(n * InstanceSessionPoe2.DecisionSeconds / (now - 1000), 0.9, 1.1));
    }
}
