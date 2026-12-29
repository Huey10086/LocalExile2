using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Queen's Procession (the Ritualist's Devotion to the King, queens_procession_reservation): "While active, Sprinting turns you into a locust
/// swarm which deals Impaling Attack damage in an area around you. You take damage and gain Heavy Stun buildup if this Hits any targets, but
/// damage you take from other sources while sprinting will not apply Heavy Stun or interrupt your sprinting."
/// <list type="bullet">
/// <item>"Swarm Hits all targets in area every" base_cooldown_modifiable_repeat_interval_ms, which cooldown recovery shortens.</item>
/// <item>"If Swarm Hits any targets, you take {0} to {1} Physical Hit and gain 1 Swarm's Advance, to a maximum of" maximum_locust_stacks; each is
/// locust_dash_damage_+%_final_per_stack more damage of the swarm. The hit builds up locust_dash_self_hit_stun_multiplier_+%_final more stun.</item>
/// <item>"Stun Buildup cannot empty while you have Swarm's Advance. Lose all Swarm's Advance" active_skill_heavy_stun_decay_after_action_delay_ms
/// "after you finish Sprinting".</item>
/// <item>The buff's own stats: locust_dash_additional_travel_distance on the roll's distance, locust_sprint_turn_rate as the sprint's.</item>
/// </list>
/// The dodge key goes on asking for the roll (build 27643583, 0x1401aea1e: the flag only leaves the blinks out); the client draws the swarm itself.
/// Ours: the first hit comes one interval after the sprint has begun. Inferred: the hit on the player is neither evaded nor blocked and meets the
/// armour, as his other own hits; its stun counts as a player's hit that is not melee.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    internal const string QueenEffect = "QueensProcessionReservationPlayer";
    private const string SwarmBuff = "accumulated_locusts_stacks";

    private int _swarm;                                          // Swarm's Advance
    private double _nextSwarmHit, _swarmLostAt = double.PositiveInfinity, _swarmGoneAt = double.NegativeInfinity;
    private bool _swarmHolds;                                    // "do_not_decay_heavy_stun_while_sprinting"
    private bool _swarmHits;                                     // while the swarm's hit on the player is dealt

    /// <summary>The stacks of Swarm's Advance.</summary>
    public int SwarmsAdvance { get { lock (_lock) return _swarm; } }

    private double SwarmStunMore => StatsWhileOn(QueenEffect) is { } s ? 1 + s.GetValueOrDefault("locust_dash_self_hit_stun_multiplier_+%_final") / 100.0 : 1;

    // "Damage you take from other sources while sprinting will not apply Heavy Stun or interrupt".
    private bool SwarmKeepsOn => _sprinting && PersistentOn(QueenEffect);

    private int SprintTurn => StatsWhileOn(QueenEffect)?.GetValueOrDefault("locust_sprint_turn_rate") is > 0 and var rate ? rate : SprintTurnRate;

    private IEnumerable<byte[]> SwarmAfterSprint(double now)
    {
        _nextSwarmHit = 0;
        if (_swarmHolds) (_swarmHolds, _swarmGoneAt) = (false, now);
        if (_swarm > 0) _swarmLostAt = now + (StatsWhileOn(QueenEffect)?.GetValueOrDefault("active_skill_heavy_stun_decay_after_action_delay_ms") ?? 0) / 1000.0;
        return [];
    }

    private IEnumerable<byte[]> LocustTick(double now)
    {
        var sent = new List<byte[]>();
        var stats = _playerLife > 0 ? StatsWhileOn(QueenEffect) : null;
        sent.AddRange(stats is null ? GiveSpiritStats(QueenEffect, now) : GiveSpiritStats(QueenEffect, now,
            ("dodge_roll_base_travel_distance", DodgeRollBaseTravelDistanceStat, stats.GetValueOrDefault("locust_dash_additional_travel_distance")),
            (SprintStunImmuneStat, 0x5e73u, 1), ("enable_locust_dash_roll_variation", 0x696eu, 1),
            ("do_not_decay_heavy_stun_while_sprinting", 0x69bau, 1), ("self_hits_apply_heavy_stun", StunPoe2.SelfHitsApplyHeavyStunKey, 1)));
        if (_swarm > 0 && (stats is null || now >= _swarmLostAt))
        {
            (_swarm, _swarmGoneAt, _swarmLostAt) = (0, now, double.PositiveInfinity);
            sent.AddRange(HideBuff(PlayerId, SwarmBuff, now));
        }
        if (stats is null || !_sprinting) { (_nextSwarmHit, _swarmHolds) = (0, false); return sent; }
        if (!_swarmHolds)
        {
            SetPoiseDecay(now); _playerPoise.NoDecayUntil = DecayHeldUntil();
            _playerPoise.Decay(Math.Max(1, _maximumLife), now);   // the decay up to the sprint, before the hold
            _swarmHolds = true;
        }
        _swarmLostAt = double.PositiveInfinity;      // he sprints again
        double every = RepeatSeconds(stats);
        if (_nextSwarmHit == 0) _nextSwarmHit = now + every;
        if (now < _nextSwarmHit || SocketedSkill(QueenEffect) is not uint skill || GemOf(skill)?.Gem is not { } gem || TriggeredUse(skill, gem, now) is not { } use) return sent;
        _nextSwarmHit += every;
        var stands = Walk.Cell(now);
        double radius = SetRadius(use, 0), more = 1 + _swarm * stats.GetValueOrDefault("locust_dash_damage_+%_final_per_stack") / 100.0;
        var (low, high) = use.Damage(0);
        bool any = false;
        for (int i = 0; i < _monsters.Count && _playerLife > 0; i++)
            if (MonsterTargetable(i, now) && InArea(i, stands, radius, now))
            {
                any = true;
                sent.AddRange(HitMonster(i, (int)Math.Round(low * more), (int)Math.Round(high * more), 0, stands, melee: false, now, use, 0));
            }
        if (!any || _playerLife <= 0) return sent;
        if (_swarm < stats.GetValueOrDefault("maximum_locust_stacks")) _swarm++;
        sent.AddRange(ApplyBuff(PlayerId, SwarmBuff, double.PositiveInfinity, now, skill, stacks: _swarm));
        _swarmHits = true;
        try
        {
            sent.AddRange(HitOnPlayer(InstanceSkillsPoe2.ActionHit(PlayerId, PlayerId, MonsterShotHitFlags, 0, sequence: null),
                DamagePlayer(new(stats.GetValueOrDefault("active_skill_minimum_physical_self_damage_to_take"), stats.GetValueOrDefault("active_skill_maximum_physical_self_damage_to_take"),
                    0, 0, 0, 0, SkillId: skill) { Effect = OwnHitEffect }, now, avoidable: false)));
        }
        finally { _swarmHits = false; }
        return sent;
    }
}
