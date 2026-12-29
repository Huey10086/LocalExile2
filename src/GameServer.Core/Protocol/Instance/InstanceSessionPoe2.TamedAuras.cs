using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

public sealed partial class InstanceSessionPoe2
{
    // The same four buff templates as TamedAuraOn. Each has fixed values and its own stat IDs.
    // A second bearer of the same template does not stack. Cache only the effects on the owner,
    // never an enemy's position or a timed Hinder, which can change between actions.
    private (int Physical, int Resist, int Shield, int Speed, int Move) _tamedAuraStats;
    private readonly List<(Minion Bearer, double Radius)> _tamedHinderSources = [];

    private IEnumerable<byte[]> TamedAurasTick(double now)
    {
        (int Physical, int Resist, int Shield, int Speed, int Move) stats = default;
        _tamedHinderSources.Clear();
        foreach (var bearer in _minions)
        {
            if (bearer.Held || bearer.Life <= 0 || bearer.Tamed is not { } rolled) continue;
            foreach (var mod in rolled.Affixes)
            {
                if (Poe2MonsterModEffects.AuraOf(mod) is not { RadiusUnits: > 0 } aura) continue;
                double radius = AreaCells(aura.RadiusUnits);
                if (!aura.Allies)
                {
                    if (Poe2MonsterModEffects.Hinders(mod)) _tamedHinderSources.Add((bearer, radius));
                    continue;
                }
                if (Distance(MinionCell(bearer, now), Walk.Look(now)) > radius) continue;
                foreach (var (id, value, _) in mod.Stats)
                    switch (id)
                    {
                        case "physical_damage_+%": stats.Physical = Math.Max(stats.Physical, value); break;
                        case "base_resist_all_elements_%": stats.Resist = Math.Max(stats.Resist, value); break;
                        case "base_maximum_life_%_to_gain_as_total_energy_shield": stats.Shield = Math.Max(stats.Shield, value); break;
                        case "attack_and_cast_speed_+%": stats.Speed = Math.Max(stats.Speed, value); break;
                        case "base_movement_velocity_+%": stats.Move = Math.Max(stats.Move, value); break;
                    }
            }
        }
        if (stats == _tamedAuraStats) return [];
        _tamedAuraStats = stats;
        // One update to combat stats, movement, the sheet and skill records, only on a transition.
        var grants = new List<(string, uint, int)>(5);
        void Add(string id, int value)
        {
            if (value != 0) grants.Add((id, RareModStats[id], value));
        }
        Add("physical_damage_+%", stats.Physical);
        Add("base_resist_all_elements_%", stats.Resist);
        Add("base_maximum_life_%_to_gain_as_total_energy_shield", stats.Shield);
        Add("attack_and_cast_speed_+%", stats.Speed);
        Add("base_movement_velocity_+%", stats.Move);
        return GiveSpiritStats("TamedBeastAuras", now, [.. grants]);
    }

    private bool InTamedHinder(int i, double now)
    {
        if (_tamedHinderSources.Count == 0 || !MonsterAlive(i) || IsDaemon(i) || _mirages.ContainsKey(i)) return false;
        var at = MonsterCell(i, now);
        foreach (var (bearer, radius) in _tamedHinderSources)
            if (bearer.Life > 0 && !bearer.Held && _minions.Contains(bearer) && Distance(MinionCell(bearer, now), at) <= radius)
                return true;
        return false;
    }
}
