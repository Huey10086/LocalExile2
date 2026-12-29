using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Bonestorm (client action 0x141f5df70 to 0x141f5e540, build 27491293): each step of the channel adds the skill's number of
/// projectiles, up to number_of_allowed_bone_storm_projectiles. Let go, spike k of n leaves k × 0.3 / n seconds later, and none
/// before it is 0.65 seconds old. They land on a line of bone_spear_target_rectangle_length cells that starts at the aim and goes on
/// past it, n places in an order the client draws from the action's seed.
/// <para>The explosion is 0.7 metres wider with a Power Charge consumed, and has 40 % more area for each further one
/// (0x141f5d670: (charges − 1) × the stat).</para>
/// <para>Ours: a spike strikes what it meets on its way, and one too young at the release leaves as soon as it is old enough.</para>
/// </summary>
public static class BonestormPoe2
{
    /// <summary>0x143bd58c8 and 0x143bd5a84.</summary>
    public const double VolleySeconds = 0.3, YoungestSeconds = 0.65;

    /// <summary>How far past the aim each of <paramref name="count"/> spikes lands, in cells (0x141f5e350): a TinyMT over the action's
    /// words shuffles the ranks, each rank a whole <paramref name="length"/> / count apart.</summary>
    public static int[] Offsets(ushort sequence, uint caster, int count, int length)
    {
        var mt = new Poe2TinyMt(sequence, 0, caster, 0, 0, 0, 0, 0);
        int[] order = [.. Enumerable.Range(0, count)];
        for (int k = 0; k < count; k++)
        {
            int other = k + mt.Range(0, count - 1 - k);
            (order[k], order[other]) = (order[other], order[k]);
        }
        var offsets = new int[count];
        // The n-th rank goes to the spike the shuffle put there.
        for (int rank = 0; rank < count; rank++) offsets[order[rank]] = rank * (length / count);
        return offsets;
    }
}

public sealed partial class InstanceSessionPoe2
{
    // When each spike of the channel came.
    private readonly List<double> _boneSpikes = [];

    /// <summary>The spikes the channelled Bonestorm has.</summary>
    public int BoneSpikes { get { lock (_lock) return _boneSpikes.Count; } }

    private static bool IsBonestorm(SpellDef def) => def.EffectId == "BonestormPlayer";

    private void AddBoneSpikes(SpellCast c, double now)
    {
        if (_spellChannel?.SkillId != c.SkillId) return;
        int most = c.Def.First.Stat("base_number_of_allowed_bone_storm_projectiles") + GemModifiers(c.SkillId).Stat("base_number_of_allowed_bone_storm_projectiles");
        for (int n = Math.Min(most - _boneSpikes.Count, SpellProjectileCount(c, c.Def.Main!)); n > 0; n--) _boneSpikes.Add(now);
    }

    private IEnumerable<byte[]> BonestormVolley(SpellCast channel, SkillCastPoe2 release)
    {
        double[] spikes = [.. _boneSpikes];
        _boneSpikes.Clear();
        if (spikes.Length == 0) return [];
        double now = release.Now;
        var first = channel.Def.First;
        var explosion = channel.Def.Explosion!;
        List<byte[]> sent = [.. ConsumeCharges(ChargeTypePoe2.Power, MayTake(channel.SkillId, int.MaxValue), now, out int charges, GemModifiers(channel.SkillId).Stat(KeepsCharges))];
        int units = explosion.Radius + (charges > 0 ? explosion.Stat("bone_spear_power_charged_aoe_+") : 0);
        double wider = 1 + Math.Max(0, charges - 1) * explosion.Stat("bone_spear_power_charged_aoe_+%_final_per_additional_power_charge") / 100.0;
        var from = Walk.Cell(now);
        var aim = ReleaseAim(release, from, now);
        double length = Math.Sqrt((double)aim.X * aim.X + (double)aim.Y * aim.Y);
        var way = length > 0 ? (X: aim.X / length, Y: aim.Y / length) : (X: 0.0, Y: 1.0);
        int[] past = BonestormPoe2.Offsets(channel.Cast.Sequence, PlayerId, spikes.Length, first.Stat("bone_spear_target_rectangle_length"));
        for (int k = 0; k < spikes.Length; k++)
        {
            var lands = (X: from.X + aim.X + (int)Math.Round(way.X * past[k]), Y: from.Y + aim.Y + (int)Math.Round(way.Y * past[k]));
            Schedule(Math.Max(now + k * BonestormPoe2.VolleySeconds / spikes.Length, spikes[k] + BonestormPoe2.YoungestSeconds), t =>
            {
                var own = Walk.Cell(t);
                var c = channel with { Cast = channel.Cast with { From = own, Now = t }, Blast = SpellRadius(units, channel with { Area = channel.Area * Math.Sqrt(wider) }) };
                SpellLaunch(c, channel.Def.Main!, (own.X, own.Y), (lands.X - own.X, lands.Y - own.Y), 1, t, Distance(own, lands));
                return [];
            });
        }
        return sent;
    }
}
