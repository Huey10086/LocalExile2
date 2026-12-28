using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The lineage supports of totems (Agents/docs/poe2-gem-mechanics.md, "Lineage supports"): Tawhoa's Tending, whose totems explode when they
/// die, and Cirel's Cultivation, whose one totem grows with the other totems around it.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // ---- Tawhoa's Tending ----

    private const string VengeanceChance = "support_hardy_totems_trigger_splinter_explosion_on_death_chance_%", VengeanceEffect = "TriggeredSplinterExplosionHardyTotems";

    // Tawhoa's Vengeance: physical damage of a share of the totem's maximum life round it (0x141623820). The end of its time and a newer
    // totem taking its place are its death too (inferred: they end it with life 0 as a blow does). It is the totem's skill
    // (skill_used_by_totem): the player's totem damage counts.
    private IEnumerable<byte[]> TawhoasVengeance(Minion m, double now)
    {
        if (_playerLife <= 0 || m.Supports is not { } s || !TriggerRolled(s.Stat(VengeanceChance))
            || _gemTable.Triggered(VengeanceEffect) is not { Effect.Sets: [var set, ..] } gem) yield break;
        int damage = (int)Math.Round(m.MaximumLife * (set.Stats.GetValueOrDefault("base_physical_damage_equal_to_%_of_totem_life") / 100f), MidpointRounding.AwayFromZero);
        var at = MinionCell(m, now);
        double more = MinionIncrease("totem_damage_+%", AllyDamageIncrease(m, now)) * AllyDamageMore(m, now);
        if (damage <= 0 || Ready(m.SkillId, gem, at, now, more, 0, (Poe2DamageType.Physical, damage)) is not { } blast) yield break;
        foreach (var msg in ShowTriggered(m.SkillId, gem, at)) yield return msg;
        foreach (var msg in TriggeredArea(blast, at, now)) yield return msg;
    }

    // ---- Cirel's Cultivation ----

    // The allied totems in effect radius that count (virtual_number_of_active_totems_in_radius_for_effects_from_support_greatwood,
    // 0x142826d00). The totem itself is not its own ally (inferred, as nobody is).
    private int TotemsAround(Minion m, double now)
    {
        if (m.TotemRadius <= 0 || m.Supports is not { } s || s.Stat("supported_by_greatwood") == 0) return 0;
        double radius = AreaCells(s.Stat("support_greatwood_number_of_active_totems_in_base_radius_to_track"));
        var at = MinionCell(m, now);
        return Math.Min(s.Stat("support_greatwood_maximum_number_of_active_totems_in_radius_for_effects"),
            _minions.Count(o => o != m && o.Life > 0 && o.TotemRadius > 0 && Distance(MinionCell(o, now), at) <= radius));
    }

    private double CultivatedDamage(Minion m, double now) => TotemsAround(m, now) is > 0 and var near
        ? 1 + near * m.Supports!.Stat("damage_+%_final_per_totem_in_radius_from_support_greatwood") / 100.0 : 1;

    // Its area with what the totems around it add to the increases (0x142736d40), as large a part of what it was placed with.
    private double TotemReach(Minion m, double now) => TotemsAround(m, now) is > 0 and var near && m.PlacedRadius > 0
        ? AreaCells(SkillModifiers.Radius(m.PlacedRadius, m.Supports!.RadiusMultiplierPlus(near * m.Supports.Stat("area_of_effect_+%_per_totem_in_radius_from_support_greatwood")
                + (Poe2PassiveStats.Enabled ? PassiveStatBag().GetValueOrDefault("totem_skill_area_of_effect_+%") : 0))))
            * m.PlacedShare + AreaSlack
        : m.TotemRadius;

    private double CultivatedLife(Minion m, double now) => TotemsAround(m, now) is > 0 and var near
        ? m.MaximumLife * (near * m.Supports!.Stat("support_greatwood_life_regeneration_rate_per_minute_%_per_totem_in_radius")) / 100.0 / 60 : 0;
}
