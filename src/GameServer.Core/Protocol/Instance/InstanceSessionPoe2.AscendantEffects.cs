using GameServer.Core.World;
using Cell = (int X, int Y);

namespace GameServer.Core.Protocol.Instance;

public sealed partial class InstanceSessionPoe2
{
    private readonly Queue<(double Time, Cell Position, int Life, int Mana, int Shield)> _afterimages = [];
    private readonly Dictionary<int, double> _timeStops = [];
    private readonly Dictionary<int, Queue<double>> _freezeHistory = [];
    private readonly Dictionary<int, (double Until, int Percent, long Damage)> _agony = [];
    private readonly List<(Cell Position, double Until, int Life)> _lifeGlobes = [];
    private double _nextGlobe, _nextJade, _guardUntil, _barrierReady, _meditateFrom;
    private int _jadeStacks, _jadeGuard, _sorceryBarrier;
    internal int JadeGuard => _jadeGuard;
    internal int JadeStacks => _jadeStacks;
    internal int SorceryBarrier => _sorceryBarrier;
    internal bool TimeStopped(int i, double now) => _timeStops.TryGetValue(i, out double until) && now < until;
    internal int RemnantsAvailable => _lifeGlobes.Count;

    private void ClearAscendantEffect(string effect)
    {
        _ascendantState.Remove(effect);
        if (effect is "IntoTheShadowsPlayer" or "ScapegoatPlayer" or "BloodstalkerPlayer")
        {
            _shadeLife = 0;
            _stealthUntil = _shadeUntil = 0;
        }
        if (effect == "PrimalBountyPlayer") _primalShots = 0;
        if (effect == "DemonFormPlayer") _demonRemainder = 0;
        switch (effect)
        {
            case "ElementalStormPlayer": _stormEpoch++; break;
            case "TemporalRiftPlayer": _afterimages.Clear(); break;
            case "TimeFreezePlayer": _timeStops.Clear(); _freezeHistory.Clear(); break;
            case "InevitableAgonyPlayer": _agony.Clear(); break;
            case "LifeRemnantsPlayer": _lifeGlobes.Clear(); _nextGlobe = 0; break;
            case "SorceryWardPlayer": _sorceryBarrier = 0; _barrierReady = 0; break;
            case "EncaseInJadePlayer": _jadeGuard = _jadeStacks = 0; _guardUntil = _nextJade = 0; break;
            case "MeditatePlayer": _meditateFrom = 0; break;
        }
    }

    private void ResetAscendantRoom()
    {
        ResetCompanionState();
        ResetAdvancedRoom();
        _ascendantLinks.Clear();
        _stormEpoch++;
        _afterimages.Clear();
        _lifeGlobes.Clear();
        _meditateFrom = 0;
    }

    private bool CanUseAscendant(AscendantGrant grant, double now) => !grant.Automatic && _playerLife > 0 &&
        LeavingTo is null && grant.Gem.Effect.Id switch
        {
            var key when CompanionManual(key) => CanUseCompanion(grant, now),
            var key when AdvancedManual(key) => CanUseAdvanced(grant, now),
            "EncaseInJadePlayer" => _jadeStacks > 0 && now >= _guardUntil,
            "TemporalRiftPlayer" => _afterimages.Count > 0 && now - _afterimages.Peek().Time <= 4.25,
            "MeditatePlayer" => _maximumEnergyShield > 0 && _playerEnergyShield < 2L * _maximumEnergyShield,
            _ => true
        };

    private IEnumerable<byte[]> CastAscendant(SkillCastPoe2 cast)
    {
        var grant = _ascendantGrants[cast.SkillId];
        Schedule(cast.Start + cast.Seconds, t =>
        {
            if (!_ascendantGrants.TryGetValue(cast.SkillId, out var current) || !ReferenceEquals(current, grant) ||
                !CanUseAscendant(grant, t)) return [];
            return ApplyAscendant(grant, cast, t);
        }, cancellable: true);
        return [];
    }

    private IReadOnlyList<byte[]> ApplyAscendant(AscendantGrant grant, SkillCastPoe2 cast, double now)
    {
        if (CompanionManual(grant.Gem.Effect.Id)) return [.. CastCompanion(grant, cast, now)];
        if (AdvancedManual(grant.Gem.Effect.Id)) return [.. CastAdvanced(grant, cast, now)];
        var duration = grant.Stat("base_skill_effect_duration") / 1000d;
        switch (grant.Gem.Effect.Id)
        {
            case "EncaseInJadePlayer":
                int perStack = grant.Stat("maximum_life_%_damage_absorbed_per_jade_consumed");
                _jadeGuard = (int)Math.Min(int.MaxValue, (long)_maximumLife * perStack * _jadeStacks / 100);
                _guardUntil = now + duration;
                _jadeStacks = 0;
                _nextJade = 0;
                return [InstanceShopPoe2.ChatLine($"Jade guard: {_jadeGuard}.")];
            case "TemporalRiftPlayer":
                var past = _afterimages.Peek();
                if (_playerWalkable?.Invoke(past.Position.X, past.Position.Y) == false) return [];
                var sent = EndActionsForTeleport(now).ToList();
                Walk.Place(past.Position.X, past.Position.Y, now);
                _afterimages.Clear();
                _playerLife = Math.Clamp(past.Life, 1, _maximumLife);
                _playerMana = Math.Clamp(past.Mana, 0, _maximumMana);
                _playerEnergyShield = Math.Clamp(past.Shield, 0, _maximumEnergyShield);
                sent.Add(InstanceMovementPoe2.Teleport(PlayerId, past.Position.X, past.Position.Y));
                sent.Add(InstanceCombatPoe2.LifeUpdate(PlayerId, _playerLife));
                sent.Add(InstanceCombatPoe2.LifeUpdate(PlayerId, _playerMana, InstanceCombatPoe2.ManaPool));
                sent.Add(InstanceCombatPoe2.LifeUpdate(PlayerId, _playerEnergyShield, InstanceCombatPoe2.EnergyShieldPool));
                return sent;
            case "MeditatePlayer":
                if (_heldCast?.SkillId == cast.SkillId) _meditateFrom = now;
                return [];
        }
        bool freeze = grant.Gem.Effect.Id == "TimeFreezePlayer";
        var centre = freeze ? cast.From : cast.AimCell;
        double range = grant.Stat("active_skill_base_area_of_effect_radius") * cast.AreaMore;
        for (int i = 0; i < _monsters.Count; i++)
        {
            if (!MonsterAliveInWorld(i) || BossUntargetable(i, now) || Distance(centre, MonsterCell(i, now)) > range) continue;
            if (freeze)
            {
                if (!_freezeHistory.TryGetValue(i, out var times)) _freezeHistory[i] = times = new();
                double window = grant.Stat("time_freeze_resistance_duration_ms") / 1000d;
                while (times.TryPeek(out double t) && t <= now - window) times.Dequeue();
                _timeStops[i] = Math.Max(_timeStops.GetValueOrDefault(i), now + Math.ScaleB(duration, -times.Count));
                times.Enqueue(now);
            }
            else if (!_agony.ContainsKey(i))
                _agony[i] = (now + duration, grant.Stat("curse_pain_synchronisation_base_recorded_damage_%_to_apply"), 0);
        }
        return [];
    }

    private void RecordAscendantHit(int i, int amount, double now)
    {
        if (_agony.TryGetValue(i, out var a) && now < a.Until)
            _agony[i] = (a.Until, a.Percent, a.Damage + amount);
        if (!MonsterAlive(i)) { _agony.Remove(i); _timeStops.Remove(i); _freezeHistory.Remove(i); }
        if (_remnants is not { } source || _playerLife <= 0 || _releasingReservoir) return;
        void Drop()
        {
            int life = source.Stat("life_remnants_gain_per_globe");
            if (life > 0) _lifeGlobes.Add((MonsterCell(i, now), now + source.Stat("base_remnant_duration_ms") / 1000d, life));
        }
        if (now >= _nextGlobe)
        {
            Drop();
            _nextGlobe = now + source.Stat("life_remnants_spawn_remnant_on_hit_vs_enemy_every_X_ms") / 1000d;
        }
        if (!MonsterAlive(i) && Roll(source.Stat("life_remnants_chance_to_spawn_orb_on_killing_enemy_%"))) Drop();
    }

    private int JadeStat(string id) => _jade is not { } grant ? 0 :
        _passiveNodes.Find(grant.Node)?.Stats.FirstOrDefault(p => p.Id == id).Value ?? 0;

    private int AbsorbAscendantHit(int damage, double now, int monster = -1)
    {
        if (damage <= 0) return damage;
        damage = CompanionShield(damage, now, monster);
        if (_shadeLife > 0 && now < _shadeUntil)
        {
            int share = Grant("ScapegoatPlayer") is { } decoy ? GrantValue(decoy, "shade_takes_%_damage_before_you") : 100;
            int blocked = (int)Math.Min(_shadeLife, (long)damage * share / 100);
            damage -= blocked;
            _shadeLife -= blocked;
        }
        if (damage <= 0) return 0;
        _meditateFrom = 0;
        if (_ward is { } ward && _sorceryBarrier > 0)
        {
            int elemental = _playerHitParts.Where(p => p.Type is Poe2DamageType.Fire or Poe2DamageType.Cold or Poe2DamageType.Lightning).Sum(p => p.Amount);
            int absorbed = Math.Min(damage, Math.Min(elemental, _sorceryBarrier));
            if (absorbed > 0)
            {
                _sorceryBarrier -= absorbed;
                damage -= absorbed;
                _barrierReady = now + ward.Stat("aegis_recharge_delay_ms") / 1000d;
            }
        }
        if (now < _guardUntil)
        {
            int lost = Math.Min(damage, _jadeGuard);
            _jadeGuard -= lost;
            damage -= lost;
            if (_jadeGuard == 0) _guardUntil = 0;
        }
        return damage;
    }

    private IEnumerable<byte[]> TickAscendant(double now)
    {
        if (_playerLife <= 0)
        {
            if (_ascendantState.Count > 0) ResetAdvancedRoom();
            foreach (var grant in _ascendantGrants.Values) ClearAscendantEffect(grant.Gem.Effect.Id);
            yield break;
        }
        foreach (var m in TickCompanions(now)) yield return m;
        foreach (var m in TickAdvanced(now)) yield return m;
        if (_rift is { } rift)
        {
            double interval = rift.Stat("temporal_rift_snapshot_interval", 250) / 1000d;
            int max = Math.Clamp(rift.Stat("temporal_rift_maximum_snapshots", 16), 1, 64);
            while (_afterimages.TryPeek(out var past) && past.Time < now - max * interval) _afterimages.Dequeue();
            if (_afterimages.Count == 0 || now - _afterimages.Last().Time >= interval)
            {
                if (_afterimages.Count == max) _afterimages.Dequeue();
                _afterimages.Enqueue((now, Walk.Cell(now), _playerLife, _playerMana, _playerEnergyShield));
            }
        }
        if (_jade is not null && now >= _guardUntil)
        {
            _jadeGuard = 0;
            double step = JadeStat("buildup_jade_every_x_ms") / 1000d;
            if (step > 0)
            {
                if (_nextJade == 0) _nextJade = now + step;
                if (now >= _nextJade)
                {
                    int gained = 1 + (int)((now - _nextJade) / step);
                    _jadeStacks = Math.Min(JadeStat("max_jade_stacks"), _jadeStacks + gained);
                    _nextJade += gained * step;
                }
            }
        }
        if (_ward is { } ward && now >= _barrierReady)
            _sorceryBarrier = (int)Math.Clamp((PlayerArmour(now) + PlayerEvasion(now)) *
                ward.Stat("aegis_unique_shield_max_value_from_%_armour_evasion") / 100d, 0,
                ward.Stat("aegis_unique_shield_max_value_unscalable_cap", 5000));
        if (_meditateFrom > 0 && _heldCast is { } channel && _ascendantGrants.TryGetValue(channel.SkillId, out var meditation)
            && meditation.Gem.Effect.Id == "MeditatePlayer")
        {
            double rate = _maximumEnergyShield * EnergyShieldRechargePerSecond * RechargeFactor(now) *
                (1 + meditation.Stat("meditate_energy_shield_recharge_rate_+%_final") / 100d);
            int gain = (int)Math.Min(Math.Max(0, 2L * _maximumEnergyShield - _playerEnergyShield), (now - _meditateFrom) * rate);
            if (gain > 0)
            {
                _playerEnergyShield += gain;
                _meditateFrom += gain / rate;
                _rechargeFrom = now;
                yield return InstanceCombatPoe2.LifeUpdate(PlayerId, _playerEnergyShield, InstanceCombatPoe2.EnergyShieldPool);
            }
        }
        else _meditateFrom = 0;
        for (int j = _lifeGlobes.Count - 1; j >= 0; j--)
        {
            var globe = _lifeGlobes[j];
            if (globe.Until > now && Distance(Walk.Cell(now), globe.Position) > 10) continue;
            _lifeGlobes.RemoveAt(j);
            if (globe.Until <= now) continue;
            int old = _playerLife;
            _playerLife = (int)Math.Min(int.MaxValue, Math.Min((long)_playerLife + globe.Life, 2L * _maximumLife));
            GainReservoir(_playerLife - old, true);
            yield return InstanceCombatPoe2.LifeUpdate(PlayerId, _playerLife);
        }
        if (_agony.Count == 0) yield break;
        foreach (var (i, a) in _agony.Where(p => now >= p.Value.Until).ToArray())
        {
            _agony.Remove(i);
            if (!MonsterAliveInWorld(i) || a.Damage == 0 || BossUntargetable(i, now)) continue;
            int loss = (int)Math.Min(int.MaxValue, a.Damage * a.Percent / 100);
            if (loss > 0)
                foreach (var m in DamageMonster(i, loss, now, overTime: true, lifeLoss: true)) yield return m;
        }
    }
}
