using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Worldcutter (build 27491293, the client's class WorldCutter, vtable 0x14387c8f8): "Channel to encase your sword with power and release to
/// cleave the world in twain ... Each Stage increases the area and damage of Strike."
/// <list type="bullet">
/// <item>Each "charge" event (0x960e) of the channel's clip gives a stage (0x141ebd7bb), sword_slam_maximum_number_of_stages at most
/// (0x141ebe760). "Channelling ends 1 second after reaching maximum Stages" (the stat's text; the class has no such timer, so the server ends it).</item>
/// <item>Let go, the blow lands at the contact of the end's clip (SwordSlamEnd), which lasts channel_end_duration_as_%_of_use_time of the
/// attack's time.</item>
/// <item>Its line reaches world_cutter_melee_range_+_per_stage further for each stage (0x141ebe7c0).</item>
/// </list>
/// The first stage gives no damage: the stat counts the additional ones (its name).
/// <para>From Blood Stance the blow lays Blood Ground along its line (0x141ece270; world_cutter.geal): the first pool 15 cells ahead and each two
/// radii less 35 % further, as many as whole ones fit. From Sand Stance the third set's wall of wind stands where the blow went, its line and
/// width (0x141ece9a0, 0x141eced10), for the set's duration, and hits each in it once in world_cutter_sand_hit_frequency_ms. Which of two stances
/// counts: as Ready Stance's text says (<see cref="BloodNotSand"/>). Ours: both come whole with the blow, where the client lets them grow
/// along it. Inferred: the stages' damage is the wall's too, as its set does not leave the stat out, and not the pools', which hit nobody.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const double CleaveHeldSeconds = 1;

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
        var swing = SwingOf(Worldcutter + "|end", seconds, aim, range, 0, 1);
        var end = Ahead(from, aim, range + Poe2PlayerSwing.StrikeBonusDistance);
        // Without the clip's shape: what stands along the line.
        _skillHits.Add(new(contact, from, null, StrikeRadius + StrikeSlack, false, min, max, stun, null, 0, Use: use, Set: 0, Swing: swing) { Line = (from, end) });
        if (use.Count < 3 || aim == (0, 0)) return;
        if (_usedBlood && BloodNotSand())
        {
            double apart = SkillModifiers.Radius(use.Value(CleaveBlood, "active_skill_base_area_of_effect_radius"), use.Modifiers.RadiusMultiplier) * 2 * (1 - CleavePoolOverlap);
            int pools = (int)((range + Poe2PlayerSwing.StrikeBonusDistance - CleaveFirstPool) / apart);
            Schedule(contact, t => Enumerable.Range(0, Math.Max(0, pools)).SelectMany(k => LeaveBloodGround(use, CleaveBlood, Ahead(from, aim, CleaveFirstPool + k * apart), "blood:worldcutter", t)).ToList());
        }
        if (_usedSand && SandNotBlood()) Schedule(contact, t => WallOfWind(use, from, (i, at) => swing is not null ? Swings(swing, from, i, at)
            : FromLine(MonsterCell(i, at), from, end) <= StrikeRadius + StrikeSlack + MonsterBody(i).TargetingSize, t));
    }

    // world_cutter.geal: forward_offset_for_blood_ground, blood_ground_overlap_percent.
    private const int CleaveBlood = 1, CleaveSand = 2, CleaveFirstPool = 15;
    private const double CleavePoolOverlap = 0.35, WallTickSeconds = 0.05;

    private IEnumerable<byte[]> WallOfWind(AttackUse use, (int X, int Y) from, Func<int, double, bool> stands, double start)
    {
        double until = start + use.Value(CleaveSand, "base_skill_effect_duration") / 1000.0 * use.Modifiers.DurationMultiplier, every = use.Value(CleaveSand, "world_cutter_sand_hit_frequency_ms") / 1000.0;
        var again = new Dictionary<int, double>();
        var (min, max) = use.Damage(CleaveSand);
        return every > 0 ? Blow(start) : [];

        List<byte[]> Blow(double t)
        {
            var sent = new List<byte[]>();
            for (int i = 0; i < _monsters.Count; i++)
            {
                if (_monsterLife[i] <= 0 || again.TryGetValue(i, out double free) && t < free - 1e-6 || !stands(i, t)) continue;
                again[i] = t + every;
                sent.AddRange(HitMonster(i, min, max, 0, from, melee: true, t, use, CleaveSand));
            }
            if (t + WallTickSeconds < until - 1e-6) Schedule(t + WallTickSeconds, Blow);
            return sent;
        }
    }
}
