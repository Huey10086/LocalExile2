using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Electromagnetism's Shocking Rift (client table 0x141e37b00-0x141e38b40): "On Hitting an enemy where there are at least 3 Shocked or Electrocuted
/// enemies within 4 metres that are not already in a Shocking Rift, Supported Skills Consume Shock of all enemies within 4 metres to Trigger this
/// Skill"; "Pull enemies in and pulse Lightning damage, Hindering enemies Hit. Each pulse increases in damage, with the final pulse dealing
/// additional damage".
/// <list type="bullet">
/// <item>A pulse comes after each shocking_rift_pulse_interval_ms / (1 + shocking_rift_speed_+%_per_shock_consumed x the shocks consumed), 0.1 s at
/// the least (0x141e38740); the last of them is the second stat set's, and each deals more by the pulses before it (0x141e37f40).</item>
/// <item>The pull is a tornado's (0x141db3a90) with the numbers 0x141e37c20 gives it: every 40 ms for the first 500 ms, 50 % of the way, pushiness
/// 55, over the secondary radius.</item>
/// <item>At virtual_shocking_rift_limit rifts no other starts (0x141e37b00).</item>
/// </list>
/// </summary>
/// <remarks>Inferred: the enemy hit counts among the three, with what the hit itself inflicted; a rift's own hits trigger none; a hit at the limit
/// consumes nothing; the rift lies where the enemy hit stands.</remarks>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether the client is told of a Shocking Rift: on unless <c>Game_POE2_SHOCKING_RIFT=0</c>. Not seen in the real client yet; without it
    /// the rift deals its damage and pulls nobody, for the client moves the monsters itself.</summary>
    public bool ShockingRiftShown { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_SHOCKING_RIFT") != "0";

    private const double RiftPullEvery = 0.04, RiftPullSeconds = 0.5, RiftLeftAlone = 1, RiftLeastInterval = 0.1;
    private const int RiftPullStrength = 50, RiftPushiness = 55;

    private sealed record Rift((int X, int Y) Cell, double Radius);

    private readonly List<Rift> _rifts = [];
    private bool _riftStrikes;

    /// <summary>The cells of the Shocking Rifts that still pulse.</summary>
    public IReadOnlyList<(int X, int Y)> ShockingRifts { get { lock (_lock) return [.. _rifts.Select(r => r.Cell)]; } }

    private IEnumerable<byte[]> OpenRift(uint skillId, SkillModifiers m, (int X, int Y) at, double now)
    {
        if (_riftStrikes || m.Stat("consume_shock_or_electrocute_of_X_enemies_to_trigger_shocking_rift") is not (> 0 and var needed)) return [];
        double reach = AreaCells(m.Stat("try_consuming_shock_or_electrocute_to_trigger_shocking_rift_in_radius_on_hit"));
        bool Shocked(int i) => now < SpellAilmentOf(i).ShockUntil;
        var near = Enumerable.Range(0, _monsters.Count).Where(i => MonsterAlive(i) && (Shocked(i) || now < _electrocutedUntil.GetValueOrDefault(i)) && InArea(i, at, reach, now)).ToList();
        if (near.Count(i => !_rifts.Exists(r => InArea(i, r.Cell, r.Radius, now))) < needed) return [];
        if (Matching(m, "TriggeredShockingRiftAttackPlayer", "TriggeredShockingRiftPlayer") is not { } gem || Ready(skillId, gem, at, now) is not { } first
            || _rifts.Count >= first.Stat("number_of_shocking_rifts_allowed") || !Take(first, now)) return [];
        var sent = new List<byte[]>();
        int shocks = 0;
        foreach (int i in near.Where(Shocked))
        {
            sent.AddRange(EndShock(i, now));
            shocks++;
        }
        int pulses = first.Stat("shocking_rift_number_of_pulses"), more = first.Stat("shocking_rift_damage_+%_final_per_pulse_performed");
        double every = Math.Max(RiftLeastInterval, first.Stat("shocking_rift_pulse_interval_ms") / 1000.0 / (1 + first.Stat("shocking_rift_speed_+%_per_shock_consumed") * shocks / 100.0));
        double hinder = first.Stat("shocking_rift_hinder_ms") / 1000.0 * Longer("hinder_duration_+%"), slow = HinderPercent * SlowMagnitude(first.Modifiers);
        var rift = new Rift(at, first.Radius);
        _rifts.Add(rift);
        for (int k = 0; k < pulses; k++)
        {
            bool last = k == pulses - 1;
            var pulse = Ready(skillId, gem, at, now, 1 + more * k / 100.0, last ? 1 : 0);
            Schedule(now + every * (k + 1), t =>
            {
                var hits = new List<byte[]>();
                _riftStrikes = true;
                for (int i = 0; pulse is not null && i < _monsters.Count; i++)
                    if (MonsterAlive(i) && InArea(i, at, rift.Radius, t))
                    {
                        hits.AddRange(pulse.Hit(i, at, t));
                        if (MonsterAlive(i)) hits.AddRange(HinderFor(i, slow, hinder, skillId, t));
                    }
                _riftStrikes = false;
                if (last) _rifts.Remove(rift);
                return hits;
            });
        }
        if (!ShockingRiftShown) return sent;
        double pulls = AreaCells(first.Stat("active_skill_base_secondary_area_of_effect_radius"), first.Modifiers.RadiusMultiplier);
        var alone = new Dictionary<int, double>();
        for (int k = 1; k * RiftPullEvery < RiftPullSeconds; k++)
            ScheduleAction(now + k * RiftPullEvery, t =>
            {
                for (int i = 0; i < _monsters.Count; i++)
                    if (MonsterAlive(i) && Distance(MonsterCell(i, t), at) <= pulls + MonsterBody(i).TargetingSize) PullTo(at, i, RiftPullStrength, RiftPushiness, RiftLeftAlone, alone, t);
            });
        if (FurtherRecord(skillId, gem) is not var (record, _)) return sent;
        sent.AddRange(ShowTriggered(skillId, gem, at).ToList());
        // The client reads the shocks consumed as one raw u32 into its action's +0x55c (0x141e386e0); that it is the action's data is inferred.
        sent.Add(InstanceSkillsPoe2.ActionData(PlayerId, (ushort)gem.Effect.Action, record.Id, ActionSequence(_actionSequences.GetValueOrDefault(PlayerId)), BitConverter.GetBytes((uint)shocks)));
        return sent;
    }
}
