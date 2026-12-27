using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

public sealed partial class InstanceSessionPoe2
{
    private AscendantGrant? _elementalStorm;
    private int _stormEpoch;

    // Tempest Caller triggers at the target of a critical elemental hit. All pulses
    // share the element and the centre, and cannot crit and trigger another storm.
    private IEnumerable<byte[]> TriggerElementalStorm(int monster, DamagePoe2 hit, double now)
    {
        if (_elementalStorm is not { } grant || _playerLife <= 0 || LeavingTo is not null) return [];
        var type = hit.Fire >= hit.Cold && hit.Fire >= hit.Lightning ? DamageType.Fire :
            hit.Cold >= hit.Lightning ? DamageType.Cold : DamageType.Lightning;
        if (hit[type] <= 0) return [];
        string name = type.ToString().ToLowerInvariant();
        var range = grant.Combat.Sets?.FirstOrDefault(s => s.Damage.ContainsKey(name))?.Damage.GetValueOrDefault(name);
        int interval = grant.Stat("tornado_base_damage_interval_ms");
        int duration = grant.Stat("base_skill_effect_duration");
        int radius = grant.Stat("active_skill_base_area_of_effect_radius");
        if (range is not { Max: > 0 } damage || interval < 1 || radius < 1 || duration < interval || duration / interval > 100) return [];
        var centre = MonsterCell(monster, now);
        var cast = new SkillCastPoe2(grant.Id, grant.Gem.Effect.Id, new(grant.Id, 0, 0), grant.Gem,
            grant.Level, grant.Gem.Effect, grant.Combat, [], null, 0, null, null, centre, (0, 0), now, now, 0);
        if (!CooldownReady(cast, now) || !SpendMana(grant.Id, out var spent)) return [];
        int epoch = _stormEpoch;
        for (int pulse = 1; pulse <= duration / interval; pulse++)
            Schedule(now + pulse * interval / 1000d, t =>
            {
                if (!ReferenceEquals(grant, _elementalStorm) || _stormEpoch != epoch || _playerLife <= 0 || LeavingTo is not null) return [];
                var sent = new List<byte[]>();
                for (int i = 0; i < _monsters.Count; i++)
                {
                    if (!MonsterAliveInWorld(i) || BossUntargetable(i, t) || Distance(centre, MonsterCell(i, t)) > radius) continue;
                    int rolled = Roll(damage);
                    _riftHinder[i] = Math.Max(_riftHinder.GetValueOrDefault(i), t + interval / 1000d);
                    sent.AddRange(HitMonster(cast with { Now = t }, i, rolled, t, typedHit: DamagePoe2.Of(type, rolled)));
                }
                return sent;
            });
        return [.. spent, .. StartCooldown(cast)];
    }
}
