using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>A leap takes longer the farther it goes, on the server as by the client's formula from the record it was sent (0x141d858a0): the
/// weapon's time, the gem's added time (both in the record's base) and the way's share of skill_added_attack_time_by_distance_ms over the speed, then what comes after the speed.</summary>
public class LeapTimesPoe2Tests
{
    static uint WayStat => Protocol.Poe2Build.Stat(0x3ea8);

    static (double Server, double Client) Times(InstanceSessionPoe2 s, string effect, int level, double cells, double range, double variant = 1)
    {
        var action = s.LastPlayerAction!.Value;
        var record = s.PlayerSkills.First(k => k.Id == action.SkillId);
        int R(uint key) => record.RecordStats?.FirstOrDefault(k => k.Key == key).Value ?? 0;
        double speed = 1 + R(Poe2AttackTime.MainHandAttackSpeedStat) / 100.0;
        var gem = Gem(effect);
        double after = s.Form == Poe2ShapeShiftForm.Human ? 0 : gem.Effect.Sets![0].Stats.GetValueOrDefault("use_time_+_ms_if_shapeshift_required");
        Assert.True(R(Poe2AttackTime.MainHandTotalBaseAttackDurationStat) >= (gem.At(level)?.Combat?.AddedAttackMs ?? 0));
        Assert.True(R(WayStat) > 0);
        return (action.Seconds, ((R(Poe2AttackTime.MainHandTotalBaseAttackDurationStat) + R(WayStat) * cells / range) / speed / variant + after) / 1000);
    }

    [Theory]
    [InlineData("LeapSlamPlayer", 1, 10, 65)]
    [InlineData("LeapSlamPlayer", 20, 30, 65)]
    [InlineData("LeapSlamPlayer", 20, 60, 65)]
    [InlineData("MoltenCrashPlayer", 1, 10, 60)]
    [InlineData("MoltenCrashPlayer", 20, 60, 60)]
    public void A_jump_takes_the_time_of_its_way(string effect, int level, int cells, int range)
    {
        if (!Ready) return;
        var s = Fight(effect, level, [Still(300, 300)]);
        Use(s, 1, 4, cells);
        var (server, client) = Times(s, effect, level, cells, range);
        Assert.Equal(client, server, 3);
    }

    // Devour's way ends 70 units (6.44 cells) before its target, behind her when that is nearer; near and far variants have their own speed.
    [Theory]
    [InlineData(3, 3, "wyvern_devour_near_target_attack_speed_+%_final")]
    [InlineData(20, 14, "wyvern_devour_near_target_attack_speed_+%_final")]
    [InlineData(40, 34, null)]
    [InlineData(55, 49, "wyvern_devour_far_target_attack_speed_+%_final")]
    public void Devour_takes_the_time_of_its_way_at_its_variants_speed(int target, int way, string? variant)
    {
        if (!Ready) return;
        const string effect = "WyvernDevourPlayer";
        var s = Fight(effect, 1, [Still(200 + target, 200)], CharacterClass.Druid);
        ((IList<int>)typeof(InstanceSessionPoe2).GetField("_monsterLife", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(s)!)[0] = 0;
        Use(s, 1, 4, target, target: 0);
        var (server, client) = Times(s, effect, 1, way, 60, variant is null ? 1 : 1 + Gem(effect).Effect.Sets![0].Stats[variant] / 100.0);
        Assert.Equal(client, server, 3);
    }
}
