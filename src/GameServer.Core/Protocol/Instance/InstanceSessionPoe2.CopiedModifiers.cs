using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The Flesh Poppet: "Copy a random Modifier from each enemy in your Presence when you Shapeshift to an Animal form. Modifiers gained
/// this way are lost after 30 seconds or when you next Shapeshift" (gain_a_modifier_from_enemies_in_presence_when_shapeshifting_ms; the
/// client only shows it). A modifier gives the player the stats it gives the monster.
/// Ours: only modifiers with a stat that does something on a player here are picked from (<see cref="CopiedStats"/>), not those that call
/// a skill of the monster's or a stat only monsters have; going back to human form is no "next Shapeshift", the texts call that reverting.
/// The client is sent the stats, not the buff that lists the modifiers.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string CopiesModifiers = "gain_a_modifier_from_enemies_in_presence_when_shapeshifting_ms";

    // The affixes' stats that a player has too, with their keys (Stats.dat row + 1).
    private static readonly IReadOnlyDictionary<string, uint> CopiedStats = new Dictionary<string, uint>(StringComparer.Ordinal)
    {
        ["non_skill_base_all_damage_%_to_gain_as_fire"] = Poe2Build.Stat(17449), ["non_skill_base_all_damage_%_to_gain_as_cold"] = Poe2Build.Stat(17450),
        ["non_skill_base_all_damage_%_to_gain_as_lightning"] = Poe2Build.Stat(17451), ["non_skill_base_all_damage_%_to_gain_as_chaos"] = Poe2Build.Stat(17452),
        ["physical_damage_+%"] = 27, ["attack_and_cast_speed_+%"] = Poe2Build.Stat(1872), ["base_movement_velocity_+%"] = 173,
        ["critical_strike_chance_+%"] = 544, ["accuracy_rating_+%"] = 85, ["hit_damage_stun_multiplier_+%"] = Poe2Build.Stat(17239),
        ["stun_threshold_+%"] = Poe2Build.Stat(3309), ["life_regeneration_rate_per_minute_%"] = 441, ["base_self_critical_strike_multiplier_-%"] = 98,
        ["base_resist_all_elements_%"] = 137, ["base_chaos_damage_resistance_%"] = 146,
        ["base_fire_damage_resistance_%"] = 140, ["base_maximum_fire_damage_resistance_%"] = 943,
        ["base_cold_damage_resistance_%"] = 142, ["base_maximum_cold_damage_resistance_%"] = 944,
        ["base_lightning_damage_resistance_%"] = 144, ["base_maximum_lightning_damage_resistance_%"] = 945,
        ["number_of_additional_projectiles"] = 169, ["number_of_chains"] = 168,
        ["global_poison_on_hit"] = Poe2Build.Stat(2238), ["global_bleed_on_hit"] = Poe2Build.Stat(19650), ["always_ignite"] = 192, ["all_damage_can_ignite"] = Poe2Build.Stat(4727),
        ["always_shock"] = 193, ["all_damage_can_shock"] = Poe2Build.Stat(4726), ["inflict_impale_X_times_on_hit"] = Poe2Build.Stat(28293), ["cannot_extract_impale"] = Poe2Build.Stat(21270),
    };

    private readonly List<Poe2MonsterRarity.Mod> _copiedModifiers = [];
    private double _copiedUntil = double.NegativeInfinity;

    /// <summary>The Ids of the monsters' modifiers the player has.</summary>
    public IReadOnlyList<string> CopiedModifiers { get { lock (_lock) return [.. _copiedModifiers.Select(m => m.Id)]; } }

    // The player turned into an animal: what it had is lost, and each enemy near gives one.
    private void CopyModifiers(double now)
    {
        _copiedModifiers.Clear();
        if (!Poe2PassiveStats.Enabled || S(PassiveStatBag(), CopiesModifiers) is not (> 0 and var ms)) return;
        foreach (int i in EnemiesInPresence(now))
            if (_monsters[i].Rolled?.Affixes.Where(a => a.Stats.Any(s => s.Min != 0 && CopiedStats.ContainsKey(s.Stat))).ToList() is { Count: > 0 } from)
                _copiedModifiers.Add(from[_random.Next(from.Count)]);
        _copiedUntil = now + ms / 1000.0;
    }

    private IEnumerable<byte[]> CopiedModifiersTick(double now)
    {
        if (_copiedModifiers.Count == 0 || now < _copiedUntil) return [];
        _copiedModifiers.Clear();
        ForgetCombatStats();
        return BuiltUpChanged(now);
    }

    private IEnumerable<(string Id, uint Key, int Value)> CopiedModifierStats() =>
        from mod in _copiedModifiers from s in mod.Stats where CopiedStats.ContainsKey(s.Stat) select (s.Stat, CopiedStats[s.Stat], s.Min);
}
