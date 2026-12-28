using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using GameServer.TestSupport;
using static GameServer.Core.Tests.StunPoe2Tests;

namespace GameServer.Core.Tests;

/// <summary>A light stun told with the blow itself (Game_POE2_STUN_ON_HIT).</summary>
[Collection(SharedState.Name)]
public sealed class StunOnHitPoe2Tests : SharedState
{
    // Recorded on the official server (2026-12-27, 1.0.1): a hit monster flinches by the side of the blow, which the client does with a stun on the hit.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_monsters_light_stun_rides_on_the_blow(bool onHit)
    {
        InstanceSessionPoe2.StunOnHit = onHit;
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Witch, [], [new Poe2Monster("Metadata/Monsters/Test", 1736, 60,
            new MonsterObjectPoe2(210, 200, 1000, MonsterObjectPoe2.BaseComponents))]);
        s.StunMessages = true;
        s.StunBar = true;
        s.StunRandom = new Lowest();
        s.Tick(0);
        // A blow of the player's: its hit message, then the damage, as they leave the server.
        var made = s.AsPlayer(() =>
        {
            var blow = InstanceSkillsPoe2.ActionHit(0x1000, s.MonsterId(0), InstanceSkillsPoe2.MeleeHitFlags, 64, sequence: null);
            blow = (byte[])WornStats.Call(s, "TrackHit", blow, 0, 5.0)!;
            return [blow, .. (List<byte[]>)WornStats.Call(s, "DamageMonster", 0, 400, 5.0)!];
        });
        var sent = (List<byte[]>)WornStats.Call(s, "WithHitStuns", made)!;

        var hit = Assert.Single(sent, IsActionHit);
        Assert.Equal(onHit, (HitFlags(hit) & StunPoe2.HitStunFlag) != 0);
        Assert.Equal(!onHit, sent.Any(m => m[0] == 0x01 && m[1] == 0xfc));
        if (onHit) Assert.Equal("01F4", Convert.ToHexString(hit, hit.Length - 2, 2));
        Assert.Equal(600, s.MonsterLife(0));
    }

    private sealed class Lowest() : Random(1) { public override double NextDouble() => 0; }
}
