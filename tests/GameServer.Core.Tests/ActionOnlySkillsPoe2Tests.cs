using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>A skill gem that is no attack and that no code plays does its action and nothing else (InstanceSessionPoe2.SkillEngine.cs, ActsOnly).</summary>
public class ActionOnlySkillsPoe2Tests
{
    static List<Poe2Gems.Gem> Bare => [.. PresetWorldPoe2.Gems.Gems.Where(g => InstanceSessionPoe2.HasActionOnly(g, g.Levels[0].GemLevel)).DistinctBy(g => g.Effect.Id)];

    static int Actions(List<(double At, byte[] Message)> sent, InstanceSessionPoe2 s) => sent.Count(m => m.Message is [0x01, 0xc8, ..]
        && System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(m.Message.AsSpan(2)) == s.PlayerId);

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(true)]
    [InlineData(false)]
    public void No_such_gem_hits_or_walks(bool onMonster)
    {
        if (!Ready) return;
        Assert.NotEmpty(Bare);
        var wrong = new List<string>();
        foreach (var gem in Bare)
        {
            var s = Fight(gem.Effect.Id, gem.Levels[0].GemLevel, [Still(206, 200), Still(225, 200)]);
            s.FillGlory(0.9);
            foreach (var type in new[] { ChargeTypePoe2.Frenzy, ChargeTypePoe2.Power, ChargeTypePoe2.Endurance }) _ = s.GainCharges(type, 3, 0.9).Count();
            var sent = Use(s, 1, 4, 25, hold: 2, target: onMonster ? 1 : null);
            var at = s.Walk.Cell(4);
            if (Lost(s, 0) != 0 || Lost(s, 1) != 0 || at != (200, 200) || Actions(sent, s) > 1) wrong.Add($"{gem.Effect.Id}: {Lost(s, 0)} {Lost(s, 1)} {at} {Actions(sent, s)}");
        }
        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    // Its cooldown runs, so a second use in it is refused.
    [Fact]
    public void Its_cooldown_starts_with_the_use()
    {
        if (!Ready) return;
        var tried = 0;
        foreach (var gem in Bare.Where(g => g.At(g.Levels[0].GemLevel)?.Combat is { CooldownMs: >= 3000 } && !g.Effect.Is("HasUsageCondition")))
        {
            var s = Fight(gem.Effect.Id, gem.Levels[0].GemLevel, [Still(206, 200)]);
            s.SetPools(ward: 10_000);        // some cost Runic Ward
            Use(s, 1, 2, 5);
            Assert.True(s.SkillUsesLeft(Slot(), 2) < s.SkillUsesLeft(Slot(), 1000), gem.Effect.Id);
            tried++;
        }
        Assert.True(tried > 0);
    }
}
