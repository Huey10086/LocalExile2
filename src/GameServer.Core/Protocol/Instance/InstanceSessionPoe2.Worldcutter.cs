using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Worldcutter (build 27491293, the client's class WorldCutter, vtable 0x14387c8f8): "Channel to encase your sword with power and release to
/// cleave the world in twain ... Each Stage increases the area and damage of Strike."
/// <list type="bullet">
/// <item>Each "charge" event (0x960e) of the channel's clip gives a stage (0x141ebd7bb), sword_slam_maximum_number_of_stages at most
/// (0x141ebe760). Nothing in the class lets go by itself: the button does.</item>
/// <item>Let go, the blow lands at the contact of the end's clip (SwordSlamEnd), which lasts channel_end_duration_as_%_of_use_time of the
/// attack's time.</item>
/// <item>Its line reaches world_cutter_melee_range_+_per_stage further for each stage (0x141ebe7c0).</item>
/// </list>
/// The first stage gives no damage: the stat counts the additional ones (its name). Not made: the blood ground and the wall of wind of the stances.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string Worldcutter = "WorldcutterPlayer", CleaveStages = "sword_slam_maximum_number_of_stages";

    // The "charge" events of the channel's clip, the same with every weapon (sword_big_slam.atl, mountain_splitter_*_01: 552, 1218 and 1880 of
    // 2666 ms). player-clips.json does not have them.
    private static readonly double[] CleaveMarks = [552 / 2666.0, 1218 / 2666.0, 1880 / 2666.0];

    private static AttackUse Cleaving(AttackUse use)
    {
        double more = 1 + use.Value(0, "world_cutter_damage_+%_final_per_additional_stage") * Math.Max(0, (use.Stages ?? 0) - 1) / 100.0;
        return Weaker(use, more) with { More = use.More * more };
    }

    private void Cleave(AttackUse use, (int X, int Y) from, (int X, int Y) aim, double contact, double seconds, int stun)
    {
        int range = SetRange(use, 0) + use.Value(0, "world_cutter_melee_range_+_per_stage") * (use.Stages ?? 0);
        var (min, max) = use.Damage(0);
        // Without the clip's shape: what stands along the line.
        _skillHits.Add(new(contact, from, null, StrikeRadius + AreaSlack, false, min, max, stun, null, 0, Use: use, Set: 0,
            Swing: SwingOf(Worldcutter + "|end", seconds, aim, range, 0, 1)) { Line = (from, Ahead(from, aim, range + Poe2PlayerSwing.StrikeBonusDistance)) });
    }
}
