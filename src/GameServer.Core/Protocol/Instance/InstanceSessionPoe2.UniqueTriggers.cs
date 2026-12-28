using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

public sealed partial class InstanceSessionPoe2
{
    private double _doubleArmourUntil = double.NegativeInfinity;
    private readonly List<((int X, int Y) At, int Radius, double Until)> _charmGround = [];

    private double ConsecrationEffect(double now)
    {
        foreach (var ground in _charmGround)
            if (now < ground.Until && Distance(Walk.Cell(now), ground.At) <= ground.Radius) return 1;
        return 0;
    }

    // Recharge may begin immediately. Do not credit time between the previous hit and this trigger.
    private void StartUniqueRecharge(double now)
    {
        if (_playerLife <= 0 || _playerEnergyShield >= _maximumEnergyShield) return;
        if (now < _lastHitAt + RechargeDelay(now))
            (_lastHitAt, _rechargeFrom) = (double.NegativeInfinity, now);
    }

    private void TriggerUniqueCharm(Dictionary<string, int> local, Dictionary<string, int> stats, double now,
        double duration, int spent, List<byte[]> sent)
    {
        if (S(local, "charm_energy_shield_recharge_starts_when_used") != 0) StartUniqueRecharge(now);
        if (S(local, "charm_defend_with_double_armour_during_effect") != 0)
            _doubleArmourUntil = Math.Max(_doubleArmourUntil, now + duration);
        if (S(local, "charm_grants_up_to_your_maximum_rage_when_used") != 0)
            _rage.Adjust(RageLimit(now), now, RageLimit(now));
        int life = S(local, "charm_recover_life_equal_to_x%_of_mana_flask_recovery_amount");
        int mana = S(local, "charm_recover_mana_equal_to_x%_of_life_flask_recovery_amount");
        if (life > 0 || mana > 0)
        {
            // Snapshot both recovery amounts before any recovery can change the low-life state.
            double red = 0, blue = 0;
            foreach (var entry in _flasks.Items)
            {
                if (_itemTypesByHash.GetValueOrDefault(entry.Item.TypeHash) is not { Flask: { } flask } type ||
                    Poe2FlaskRules.KindOf(flask) == Poe2FlaskRules.Kind.Charm) continue;
                var use = Poe2FlaskRules.UseOf(flask, entry.Item.Quality, LocalFlaskStats(entry.Item, type),
                    stats, PlayerOnLowLife, PlayerOnLowMana);
                red += use.Life;
                blue += use.Mana;
            }
            if (blue > 0 && life > 0) sent.AddRange(RecoverPlayer(InstanceCombatPoe2.LifePool, blue * life / 100d));
            if (red > 0 && mana > 0) sent.AddRange(RecoverPlayer(InstanceCombatPoe2.ManaPool, red * mana / 100d));
        }
        if (S(local, "charm_create_consecrated_ground_when_used") != 0 &&
            S(local, "charm_create_consecrated_ground_when_used_radius") is > 0 and var radius &&
            S(local, "charm_create_consecrated_ground_when_used_duration_ms") is > 0 and var ms)
        {
            _charmGround.RemoveAll(c => c.Until <= now);
            _charmGround.Add((Walk.Cell(now), radius, now + ms / 1000d));
        }
        if (spent > 0 && S(stats, "charm_charges_used_%_granted_to_life_flasks") is > 0 and var percent)
            sent.AddRange(AddFlaskCharges((kind, _) => kind == Poe2FlaskRules.Kind.Life ? spent * percent / 100d : 0));
    }

    private void TriggerUniqueFlask(Poe2FlaskRules.Kind kind, Dictionary<string, int> stats, double now,
        int spent, List<byte[]> sent)
    {
        if (kind == Poe2FlaskRules.Kind.Mana && S(stats, "start_energy_shield_recharge_when_you_use_a_mana_flask") != 0)
            StartUniqueRecharge(now);
        if (kind == Poe2FlaskRules.Kind.Life && spent > 0 &&
            S(stats, "life_flask_charges_used_%_granted_to_charms") is > 0 and var percent)
            sent.AddRange(AddFlaskCharges((to, _) => to == Poe2FlaskRules.Kind.Charm ? spent * percent / 100d : 0));
    }

    // Equipment gain is not a charge granted by the linked skill (no Profusion bonus).
    internal IEnumerable<byte[]> CriticalCharge(SkillModifiers? mods, double now)
    {
        var stats = CombatStatsLocked(now);
        int chance = S(stats, "add_power_charge_on_critical_strike_%");
        if (chance <= 0 || (mods != null && CannotGenerate(mods.Stats, ChargeTypePoe2.Power)) || !Roll(chance))
            return [];
        return GainChargesWithStats(ChargeTypePoe2.Power, 1, now, PlayerStatBag());
    }

    internal IEnumerable<byte[]> UniqueBlock(double now)
    {
        if (_playerLife <= 0) yield break;
        var stats = CombatStatsLocked(now);
        if (S(stats, "recover_%_of_maximum_life_on_block") is > 0 and var life)
            foreach (var packet in RecoverPlayer(InstanceCombatPoe2.LifePool, _maximumLife * life / 100d)) yield return packet;
        int mana = S(stats, "mana_%_gained_on_block");
        if (mana > 0)
        {
            foreach (var packet in RecoverPlayer(InstanceCombatPoe2.ManaPool, _maximumMana * mana / 100d)) yield return packet;
        }
        else if (mana < 0 && _playerMana > 0)
        {
            _playerMana = Math.Max(0, _playerMana + (int)((long)_maximumMana * mana / 100));
            yield return InstanceCombatPoe2.LifeUpdate(PlayerId, _playerMana, InstanceCombatPoe2.ManaPool);
        }
    }
}
