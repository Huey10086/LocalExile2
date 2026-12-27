using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

public sealed partial class InstanceSessionPoe2
{
    private sealed record StolenAffix(double Until, (string Stat, int Value)[] Values);
    private readonly Dictionary<ushort, StolenAffix> _stolenAffixes = [];
    private double _nextStolenExpiry = double.PositiveInfinity;

    private bool TargetOnLowLife(int i) => _monsterLife[i] <= _monsters[i].Object.Life * LowLifeFraction;

    // Use actual rolled explicit modifiers only. The combined monster stat bag includes innate rarity bonuses.
    // Only transfer properties that have a player-side consumer. Do not summon monster-only daemons or auras.
    private static bool Transferable(string stat) => stat is
        "base_fire_damage_resistance_%" or "base_cold_damage_resistance_%" or "base_lightning_damage_resistance_%"
        or "base_maximum_fire_damage_resistance_%" or "base_maximum_cold_damage_resistance_%"
        or "base_maximum_lightning_damage_resistance_%" or "base_chaos_damage_resistance_%"
        or "accuracy_rating_+%" or "critical_strike_chance_+%" or "life_regeneration_rate_per_minute_%"
        or "non_skill_base_all_damage_%_to_gain_as_fire" or "non_skill_base_all_damage_%_to_gain_as_cold"
        or "non_skill_base_all_damage_%_to_gain_as_lightning" or "non_skill_base_all_damage_%_to_gain_as_chaos";

    private void StealRareAffixes(int i, int count, int durationMs, double now)
    {
        if (_playerLife <= 0 || _monsters[i].Rolled is not { Rarity: MonsterRarity.Rare } rare) return;
        var choices = new Dictionary<ushort, StolenAffix>();
        foreach (var mod in rare.Mods)
        {
            if (mod.Section != ModSection.Explicit || rare.Affixes.FirstOrDefault(a => a.Hash == mod.Hash) is not { } affix
                || mod.Values.Count != affix.Stats.Count) continue;
            var values = affix.Stats.Select((s, k) => (s.Stat, Value: mod.Values[k]))
                .Where(s => Transferable(s.Stat) && s.Value != 0).ToArray();
            if (values.Length != 0) choices.TryAdd(mod.Hash, new(now + durationMs / 1000d, values));
        }
        if (choices.Count == 0) return;
        var keys = choices.Keys.ToArray();
        _random.Shuffle(keys);
        foreach (var key in keys.Take(count)) _stolenAffixes[key] = choices[key];
        _nextStolenExpiry = _stolenAffixes.Values.Min(v => v.Until);
        ForgetCombatStats();
    }

    private void ExpireStolenAffixes(double now)
    {
        foreach (var key in _stolenAffixes.Where(p => p.Value.Until <= now).Select(p => p.Key).ToArray())
            _stolenAffixes.Remove(key);
        _nextStolenExpiry = _stolenAffixes.Count == 0 ? double.PositiveInfinity : _stolenAffixes.Values.Min(v => v.Until);
        ForgetCombatStats();
    }

    private void ApplyStolenDamage(SkillModifiers m, double now)
    {
        foreach (var affix in _stolenAffixes.Values)
        {
            if (affix.Until <= now) continue;
            foreach (var (stat, value) in affix.Values)
            {
                switch (stat)
                {
                    case "non_skill_base_all_damage_%_to_gain_as_fire": GainElement(m, DamageType.Fire, value); break;
                    case "non_skill_base_all_damage_%_to_gain_as_cold": GainElement(m, DamageType.Cold, value); break;
                    case "non_skill_base_all_damage_%_to_gain_as_lightning": GainElement(m, DamageType.Lightning, value); break;
                    case "non_skill_base_all_damage_%_to_gain_as_chaos": GainElement(m, DamageType.Chaos, value); break;
                }
            }
        }
    }
}
