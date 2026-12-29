using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The channelled attacks the Squire uses: Perfect Strike and Supercharged Slam, by the player's rules (InstanceSessionPoe2.PerfectTiming.cs
/// and WarriorCharge.cs): the channel lasts his attack's time by its clip, letting go plays the clip's end, and that is where the hit lands.
/// <para>Ours, as no text says how he holds: he lets Perfect Strike go as soon as that is perfect, and the slam with its last stage. Ours
/// too: Perfect Strike's wave hits all within a circle that reaches from him to the end of its longer range.</para>
/// Without the clips' events (player-clips.json) he does not use them.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // From the start: when he lets go; then how long the end lasts, its contacts, and the stages gained.
    private sealed record SquireHeld(double LetGo, double End, double[]? Contacts, int Stages);

    private bool SquireHolds(string effect) => effect is PerfectStrike or SuperchargedSlam && Poe2AnimationClips.Enabled && SquireStages(effect, 1) is not null;

    // The clip's marks over a channel of these seconds: the stages of the slam, the start of Perfect Strike's window.
    private double[]? SquireStages(string effect, double channel)
    {
        var (main, off) = (SquireWears(Poe2Squire.WeaponRow)?.Stance, SquireWears(Poe2Squire.OffhandRow)?.Stance);
        if (effect == PerfectStrike) return PlayerClips.PerfectMarks(ClassRow.ObjectType, effect, main, off, channel) is { } marks ? [marks.Leeway] : null;
        return PlayerClips.Contact(ClassRow.ObjectType, effect, main, off, channel).Timing?.Contacts is { Length: > 0 } gains ? gains : null;
    }

    private SquireHeld? SquireHold(SquireSkill k, double use)
    {
        if (k.Gem?.Effect.Id is not { } effect || !SquireHolds(effect)) return null;
        double channel = use * (k.Stat("skill_animation_duration_multiplier_override") is > 0 and var longer ? longer : 1);
        if (SquireStages(effect, channel) is not { } marks) return null;
        double letGo = marks[0], end, least = k.Stat("base_minimum_channel_time_ms") / 1000.0;
        int stages = 0;
        if (effect == SuperchargedSlam)
        {
            stages = Math.Max(1, k.Stat("channelled_slam_max_stages") + (k.Modifiers?.Stat("channelled_slam_max_stages") ?? 0) + k.Stat("channelled_slam_max_stages_from_quality"));
            letGo = channel * ((stages - 1) / marks.Length) + marks[(stages - 1) % marks.Length];
            end = k.Stat("channel_skill_end_animation_duration_override_ms") / 1000.0;
        }
        else end = use * (k.Stat("channel_end_duration_as_%_of_use_time") is > 0 and var share ? share / 100.0 : 1);
        return new(Math.Max(letGo, least), end, PlayerClips.Contact(ClassRow.ObjectType, effect + (effect == PerfectStrike ? "|perfect" : "|end"),
            SquireWears(Poe2Squire.WeaponRow)?.Stance, SquireWears(Poe2Squire.OffhandRow)?.Stance, end).Timing?.Contacts, stages);
    }

    private void SquireLetsGo(Minion m, SquireSkill k, SquireHeld held, Poe2Gems.Hit hit, int target, (int X, int Y) aim, (int X, int Y) at, SquireEmpowers? empowered, bool command,
        double contact, Action<double, Func<double, List<byte[]>>> later)
    {
        List<byte[]> Hands(Poe2Gems.Hit of, double t, (int X, int Y) centre, double scale, double? cells)
        {
            var struck = SquireStrikes(m, k, of, target, aim, empowered, command, t, centre, scale, cells: cells);
            if (!k.Both) return struck;
            _squireUses = k.Other;
            return [.. struck, .. SquireStrikes(m, k.Other!, of, target, aim, empowered, command, t, centre, scale, cells: cells)];
        }
        if (held.Stages == 0)
        {
            // "Releasing with Perfect Timing will create a damaging wave": the further set in the first one's place.
            if (k.Combat?.Sets is not { Count: > 1 } sets || k.Gem!.Effect.Sets is not [_, var wave, ..]) return;
            double reach = (k.Weapon.Range + wave.Stats.GetValueOrDefault("melee_range_+")) / UnitsPerCell;
            later(contact, t => Hands(hit with { Multiplier = sets.First(s => s.Set == 1).Multiplier }, t, Toward(at, (aim.X - at.X, aim.Y - at.Y), reach / 2), 1, reach / 2 + StrikeSlack));
            return;
        }
        double more = 1 + k.Stat("channelled_slam_damage_+%_final_per_stage") * held.Stages / 100.0;
        var centre = SquireCentre(k, aim, at);
        later(contact, t => Hands(hit, t, centre, more, null));
        if (k.Gem!.Effect.Sets is not [_, var after, ..]) return;
        int Of(string stat) => after.Stats.GetValueOrDefault(stat);
        int quakes = held.Stages + (empowered?.Aftershocks ?? 0);
        for (int n = 1; n <= quakes; n++)
        {
            double wide = AreaCells(Of("active_skill_base_area_of_effect_radius") + Math.Min(WiderAtMost, (n - 1) * Of("aftershock_radius_+_per_previous_aftershock"))) * MinionReach(m) + AreaSlack;
            later(contact + n * Of("aftershock_delay_ms") / 1000.0, t => Hands(hit, t, centre, more * (1 + (empowered?.AftershockMore ?? 0) / 100.0), wide));
        }
    }
}
