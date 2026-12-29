using GameServer.Core.Accounts;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The byte of a skill's record from which the client knows what bypasses its cooldown (GrantedEffectsPerLevel CooldownBypassType).
/// Read in the client and compared with the official server's records; the use past the cooldown is not seen in the client yet.</summary>
[Collection(SharedState.Name)]
public sealed class CooldownBypassPoe2Tests : SharedState
{
    static byte Written(string effect)
    {
        var gem = new Poe2Gems.Gem("Metadata/Items/Gems/SkillGemTestBypass", 600, "Test", 0x11112222, 36, 36, 3, Poe2Gems.SkillKind, 1, 0, 0, 100,
            new Poe2Gems.Effect(36, effect, 0x33334444, "test_bypass", "Test", CastMs: 500, Types: ["Spell"],
                Sets: [new Poe2Gems.StatSet(effect, [], new Dictionary<string, int>())]),
            [new Poe2Gems.Level(1, 100, [200], new Poe2Gems.Combat(0, 0, [new(0, 0)], 5, CooldownMs: 8000, Uses: 1))]);
        return ByteOf(InstanceGemsPoe2.Skill(gem, 1, 0)!);
    }

    // u32 id, u8 source, (u8, u32 GEPL), (u8, u32 GESSPL), u8 flags, u8 supports, then u32, u32, u32 cooldown, u8.
    static byte ByteOf(GrantedSkillPoe2 skill)
    {
        var w = new BlobWriter();
        ActorSkillsPoe2.WriteRecord(w, skill);
        return w.ToArray()[29];
    }

    [Theory]
    [InlineData("SeismicCryPlayer", 1)]
    [InlineData("InfernalCryPlayer", 1)]
    [InlineData("FortifyingCryPlayer", 1)]
    [InlineData("FerociousRoarMetaPlayer", 1)]
    [InlineData("WolfArcticHowlPlayer", 1)]
    [InlineData("IntimidatePlayer", 1)]
    [InlineData("IceTippedArrowsPlayer", 2)]
    [InlineData("AncestralCryPlayer", 5)]
    public void The_record_says_what_bypasses_the_cooldown(string effect, byte type) => Assert.Equal(type, Written(effect));

    [Fact]
    public void A_skill_nothing_bypasses_has_the_official_servers_five()     // recorded on the official server, 28 Dec, 1.0.1
        => Assert.Equal(5, ByteOf(new GrantedSkillPoe2(0x112, 7, 9)));

    [Fact]
    public void Without_the_switch_the_byte_is_zero()
    {
        bool was = SkillCooldownPoe2.TellsTheBypass;
        try
        {
            SkillCooldownPoe2.TellsTheBypass = false;
            Assert.Equal(0, Written("SeismicCryPlayer"));
        }
        finally { SkillCooldownPoe2.TellsTheBypass = was; }
    }
}
