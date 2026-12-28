namespace GameServer.Core.Protocol.Instance;

/// <summary>Pinnacle of Power, which Adonia's Ego grants (<see cref="World.Poe2ModSkills"/>): consumes every Power Charge for a buff of
/// 12 seconds with 15% more Elemental Damage for each (elemental_power_buff_base_duration_ms,
/// elemental_power_elemental_damage_+%_final_per_power_charge). A new use replaces the buff (ours).</summary>
public sealed partial class InstanceSessionPoe2
{
    internal const string PinnacleOfPowerEffect = "PinnacleOfPowerPlayer";
    private const string PinnacleDamage = "elemental_power_elemental_damage_+%_final";
    private int _pinnacleDamage;
    private double _pinnacleUntil = double.NegativeInfinity;

    private static void RegisterPinnacleOfPower(SkillRegistryPoe2 registry) =>
        registry.Add(PinnacleOfPowerEffect, new SkillBehaviourPoe2((s, cast) => s.GainPinnacle(cast)) { Held = false, WhileMoving = true, Seconds = _ => 0 });

    /// <summary>The "more Elemental Damage" of Pinnacle of Power now, 0 without the buff.</summary>
    public int PinnacleOfPower(double now) { lock (_lock) return now < _pinnacleUntil ? _pinnacleDamage : 0; }

    private IEnumerable<byte[]> GainPinnacle(SkillCastPoe2 cast)
    {
        if (cast.Effect?.Sets is not [var set, ..]) return [];
        var modifiers = GemModifiers(cast.SkillId);
        double seconds = set.Stats.GetValueOrDefault("elemental_power_buff_base_duration_ms") / 1000.0 * modifiers.DurationMultiplier;
        _pinnacleDamage = ConsumedCharges(ChargeTypePoe2.Power) * set.Stats.GetValueOrDefault("elemental_power_elemental_damage_+%_final_per_power_charge");
        _pinnacleUntil = cast.Now + seconds;
        ForgetCombatStats();
        return [.. ApplyBuff(PlayerId, "elemental_power", seconds, cast.Now, cast.SkillId), .. BuiltUpChanged(cast.Now)];
    }

    private IEnumerable<byte[]> PinnacleTick(double now)
    {
        if (_pinnacleDamage == 0 || now < _pinnacleUntil) return [];
        _pinnacleDamage = 0;
        ForgetCombatStats();
        return BuiltUpChanged(now);
    }
}
