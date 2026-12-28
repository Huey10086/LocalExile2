using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// What the grounds, the hits taken and the player's Exposure, curses and ignites do besides, by the texts of the passives. No calculator
/// of the client reads these stats: each joins the sum its text names (inferred).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // Whether someone at the place stands in a ground of the type, whoever laid it.
    private bool OnGround(string type, (int X, int Y) at, double now) => _grounds.Any(g => g.Spec.Type == type && now < g.Ends && Covers(g, at, now));

    // "Enemies standing on Ignited Ground take {0}% increased Cold Damage", and on Chilled Ground of Fire Damage.
    private int GroundTaken(int i, Poe2DamageType type, Dictionary<string, int> s, double now) => type switch
    {
        Poe2DamageType.Cold when S(s, "enemies_in_ignited_ground_take_+%_cold_damage") is var more and not 0 && OnGround("IgnitedGround", MonsterCell(i, now), now) => more,
        Poe2DamageType.Fire when S(s, "enemies_in_chilled_ground_take_+%_fire_damage") is var more and not 0 && OnGround("ChilledGround", MonsterCell(i, now), now) => more,
        _ => 0,
    };

    // "Enemies Ignited by you have {0}% to Fire Resistance", "Enemies you Curse have {0}% to Chaos Resistance": values below 0.
    private int NodeResistance(int i, Poe2DamageType type, double now)
    {
        if (!Poe2PassiveStats.Enabled) return 0;
        var s = CombatStatsLocked(now);
        return type switch
        {
            Poe2DamageType.Fire when S(s, "ignites_apply_fire_resistance_+") is var fire and not 0 && HasBuff(MonsterId(i), "ignited", now) => fire,
            Poe2DamageType.Chaos when S(s, "enemies_chaos_resistance_%_while_cursed") is var chaos and not 0 && MonsterCursed(i, now) => chaos,
            _ => 0,
        };
    }

    // "Hits ignore non-negative Elemental Resistances of Frozen Enemies".
    private bool IgnoresResistance(int i, Poe2DamageType type, double now) => type is Poe2DamageType.Fire or Poe2DamageType.Cold or Poe2DamageType.Lightning
        && Poe2PassiveStats.Enabled && S(CombatStatsLocked(now), "hits_ignore_elemental_resistances_vs_frozen_enemies") != 0 && IsMonsterFrozen(i, now);

    // "Hits have {0}% chance to treat Enemy Monster Elemental Resistance values as inverted" (0x14272ddb0): one roll for a hit, whatever
    // types it has. Inferred: the value the curses and Exposure leave is inverted, before the penetration, which lowers no resistance below 0.
    private (int Monster, double At, bool Negates) _negated = (-1, double.NaN, false);
    private bool NegatesResistances(int i, double now)
    {
        if (!Poe2PassiveStats.Enabled || S(CombatStatsLocked(now), "treat_enemy_resistances_as_negated_on_elemental_damage_hit_%_chance") is not (> 0 and var chance)) return false;
        if (_negated.Monster != i || _negated.At != now) _negated = (i, now, Roll(chance));
        return _negated.Negates;
    }

    // "Exposure you inflict does not expire on Enemies affected by an Elemental Ailment".
    private void HoldExposure(int i, double now, double passed)
    {
        if (passed <= 0 || S(PassiveStatBag(), "exposure_does_not_expire_on_enemies_affected_by_elemental_ailments") == 0 || ElementalAilmentsOn(i, now) == 0) return;
        // The exposure of one element and the elemental one are kept apart; the elemental one has a single buff for all three.
        foreach (var (type, buff, elemental) in ExposureBuffs.Select(b => (b.Type, b.Buff, false)).Concat(ExposureBuffs.Select(b => (b.Type, "exposure_elemental", true))))
            if (_exposed.TryGetValue((i, type, elemental), out var e) && now - passed < e.Until)
            {
                _exposed[(i, type, elemental)] = (e.Percent, e.Until + passed);
                if ((!elemental || type == Poe2DamageType.Fire) && _buffs.TryGetValue((MonsterId(i), Buffs.Find(buff)?.Row ?? UnknownBuffRow(buff)), out var shown)) shown.Ends += passed;
            }
    }

    // When a hit last had a part of the element: "to Maximum Resistances of each Elemental Damage Type you have been Hit with Recently".
    private readonly Dictionary<Poe2DamageType, double> _hitByElement = [];

    private void NoteElements(double now)
    {
        foreach (var (type, amount) in _playerHitRaw) if (amount > 0) _hitByElement[type] = now;
    }

    private int MaximumOfRecent(Poe2DamageType type, Dictionary<string, int> s, double now) =>
        S(s, "maximum_elemental_resistance_+%_of_each_elemental_damage_type_youve_been_hit_with_recently") is var more and not 0
            && _hitByElement.TryGetValue(type, out double at) && now - at < RecentlySeconds ? more : 0;

    /// <summary>Tests: the player hit by an element at <paramref name="now"/>.</summary>
    internal void WasHitBy(Poe2DamageType type, double now) { lock (_lock) _hitByElement[type] = now; }
}
