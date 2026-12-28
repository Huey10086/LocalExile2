using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Supercharged Slam (build 27491293, the client's class at vtable 0x143904108): "Channel to charge up a heavy swing, drawing earth from the
/// ground to enlarge your mace. Release to Slam the ground, dealing damage in an area around the impact, followed by Aftershocks dealing
/// damage in a larger area."
/// <list type="bullet">
/// <item>Its channel lasts skill_animation_duration_multiplier_override times its own attack time (0x14200b8c0); each contact of the
/// channel's clip gives a stage (0x14200b670), the clip playing on for the stage its quality adds. With the last it lets go by
/// itself (0x14200bd10).</item>
/// <item>One aftershock a stage, besides those its chance gives (0x141e77f60), aftershock_delay_ms apart; each
/// aftershock_radius_+_per_previous_aftershock wider than the last, 30 at most (0x14200bdd0).</item>
/// </list>
/// The slam and its aftershocks deal channelled_slam_damage_+%_final_per_stage more damage for each stage.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string SuperchargedSlam = "SuperchargedSlamPlayer";
    private const int WiderAtMost = 30;

    private double[]? SlamStages(uint skillId, Poe2Gems.StatSet main, double channel, double start)
    {
        if (PlayerClips.Contact(ClassRow.ObjectType, SuperchargedSlam, MainHand?.Stance, OffHand?.Stance, channel).Timing?.Contacts is not { Length: > 0 } gains) return null;
        int most = Math.Max(1, main.Stats.GetValueOrDefault("channelled_slam_max_stages") + GemModifiers(skillId).Stat("channelled_slam_max_stages")
            + main.Stats.GetValueOrDefault("channelled_slam_max_stages_from_quality"));
        return [.. Enumerable.Range(0, most).Select(k => start + channel * (k / gains.Length) + gains[k % gains.Length])];
    }

    private AttackUse Charged(AttackUse use)
    {
        if (use.Gem.Effect.Id == Worldcutter) return Cleaving(use);
        double more = 1 + use.Value(0, "channelled_slam_damage_+%_final_per_stage") * (use.Stages ?? 0) / 100.0;
        return Weaker(use, more) with { More = use.More * more };
    }

    private double ChargedAftershock(AttackUse use, int previous) => SetRadius(use, 1)
        + AreaCells(Math.Min(WiderAtMost, previous * use.Value(1, "aftershock_radius_+_per_previous_aftershock"))) * use.Modifiers.RadiusMultiplier;
}
