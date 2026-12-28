using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The Sands of Time's Suspend in Time: "Creates a Sand Mimic of yourself, suspended in time at the point of casting the Triggering Spell.
/// If you reach the Limit of Sand Mimics, they will all finish casting their Spells and disappear." The mimics' own look is not known
/// here: none is shown. A channelled spell suspends none (ours: it has no point of casting).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const int SuspendsInTime = 6;
    private readonly List<(SpellCast Cast, (int X, int Y) Cell, double Until)> _mimics = [];

    /// <summary>Where the Sand Mimics stand.</summary>
    public IReadOnlyList<(int X, int Y)> SandMimics(double now) { lock (_lock) return [.. _mimics.Where(m => now < m.Until).Select(m => m.Cell)]; }

    private IEnumerable<byte[]> SuspendInTime(SpellCast c, double now)
    {
        var sent = new List<byte[]>();
        if (c.Cast.Triggered || !c.Cast.Is("Spell") || ItemSkill(SuspendsInTime)?.Gem is not { Effect.Sets: [var main, ..] }
            || TriggerItemSkill(SuspendsInTime, -1, now, sent) is null) return sent;
        _mimics.RemoveAll(m => now >= m.Until);
        double less = 1 + main.Stats.GetValueOrDefault("skill_used_by_sand_mimic_spell_damage_+%_final") / 100.0;
        _mimics.Add((c with { More = c.More * less }, Walk.Cell(now), now + main.Stats.GetValueOrDefault("base_skill_effect_duration") / 1000.0 * GemModifiers(ItemSkillId(SuspendsInTime)).DurationMultiplier));
        if (_mimics.Count < main.Stats.GetValueOrDefault("sands_of_time_maximum_active_mimics")) return sent;
        var all = _mimics.ToList();
        _mimics.Clear();
        foreach (var (cast, cell, _) in all) sent.AddRange(SpellReleaseAt(cast, now, cell));
        return sent;
    }
}
