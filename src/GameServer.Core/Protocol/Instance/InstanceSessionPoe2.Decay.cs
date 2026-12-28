namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Decay (KeywordPopups "Decay", build 27491293): the chaos damage over time of a skill with base_decay_to_inflict_per_minute puts
/// it on its target; it does nothing by itself. A skill with base_decay_to_consume_per_minute takes it off again and deals
/// base_chaos_damage_to_deal_per_minute_if_target_has_decay beside its own damage while there is any.
/// <para>The amount inflicted is the base × increased Decay × the supports' more (0x14282cfa0): increases of damage do not count.
/// Ours: the extra damage is scaled as the skill's own damage over time is; Decay does not run out; each skill inflicts its own.</para>
/// <para>The cracks on the monster are the client's: with the buff decay_tracker on it, whose object (0x141b34060) shows one of two
/// visuals, and the monster's current_decay, it compares that with what the player's skill removes in 3 seconds (0x141a88be0:
/// current_decay / (base_decay_to_consume_per_minute / 60 * 3), the second visual from 1 on). The server sends the buff and the stat.
/// Not yet seen in the real client.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private readonly Dictionary<int, double> _decay = [];

    /// <summary>The Decay on the i-th monster.</summary>
    public double MonsterDecay(int i) { lock (_lock) return _decay.GetValueOrDefault(i); }

    private const string DecayTracker = "decay_tracker";
    private static uint CurrentDecayKey => Poe2Build.Stat(0x6b47);   // the Stats row of current_decay + 1, as the client asks for it (0x141a88c06)
    private readonly Dictionary<int, int> _decayShown = [];

    // What the client has not been told yet of the Decay on the monsters.
    private IEnumerable<byte[]> ShowDecay(double now)
    {
        var sent = new List<byte[]>();
        foreach (int i in _decay.Keys.Union(_decayShown.Keys).ToList())
        {
            double there = MonsterAlive(i) ? _decay.GetValueOrDefault(i) : 0;
            int value = there > 0 ? (int)Math.Clamp(Math.Round(there), 1, int.MaxValue) : 0, before = _decayShown.GetValueOrDefault(i);
            if (value == before) continue;
            if (value == 0) _decayShown.Remove(i); else _decayShown[i] = value;
            if (value == 0) sent.AddRange(RemoveBuff(MonsterId(i), DecayTracker));
            else if (before == 0) sent.AddRange(ApplyBuff(MonsterId(i), DecayTracker, double.PositiveInfinity, now));
            sent.Add(InstanceCombatPoe2.StatsUpdate(MonsterId(i), [(CurrentDecayKey, value)]));
        }
        return sent;
    }

    // What a chaos damage over time of a skill does with Decay, per second, set as it is applied: its key names its skill.
    private void SetDecay(SpellDot dot, double now)
    {
        if (!dot.Key.EndsWith(":Chaos", StringComparison.Ordinal)) return;
        string skill = dot.Key.Split(':')[^2];
        if (!uint.TryParse(skill, out uint skillId)) return;
        var stats = SkillStatBag(skillId);
        int Of(string id) => stats.GetValueOrDefault(id);
        dot.Inflicts = Of("cannot_inflict_decay") != 0 ? 0 : Of("base_decay_to_inflict_per_minute") / 60.0
            * Math.Max(0, 1 + (Of("decay_inflicted_+%") + S(CombatStatsLocked(now), "decay_inflicted_+%")) / 100.0)
            * Math.Max(0, 1 + Of("support_decay_decay_inflicted_+%_final") / 100.0);
        dot.Consumes = Of("base_decay_to_consume_per_minute") / 60.0;
        double own = ChaosPerMinute(skillId);
        dot.WithDecay = dot.Consumes > 0 && own > 0 ? Of("base_chaos_damage_to_deal_per_minute_if_target_has_decay") / own : 0;
    }

    // "Enemies you Kill inflict {0}% of their Decay on another enemy within 3 metres": the nearest one (ours).
    private void PassOnDecay(int dead, int percent, double now)
    {
        if (percent <= 0 || _decay.GetValueOrDefault(dead) is not (> 0 and var there)) return;
        var at = MonsterCell(dead, now);
        int to = -1;
        for (int i = 0; i < _monsters.Count; i++)
            if (i != dead && MonsterAlive(i) && InArea(i, at, AreaCells(30), now) && (to < 0 || Distance(MonsterCell(i, now), at) < Distance(MonsterCell(to, now), at))) to = i;
        if (to >= 0) _decay[to] = _decay.GetValueOrDefault(to) + there * percent / 100;
    }

    private double ChaosPerMinute(uint skillId) =>
        GemOf(skillId) is { } g ? g.Gem.At(g.Level)?.Combat?.Sets?.Select(s => (double)s.Dot.GetValueOrDefault("chaos")).FirstOrDefault(d => d > 0) ?? 0 : 0;

    // The factor on a damage over time in a tick of `seconds`: 1, and its extra damage for the part of the tick that it found Decay
    // to take.
    private double DecayTick(SpellDot d, double seconds)
    {
        if (seconds <= 0) return 1;
        if (d.Inflicts > 0) _decay[d.Monster] = _decay.GetValueOrDefault(d.Monster) + d.Inflicts * seconds;
        if (d.Consumes <= 0 || _decay.GetValueOrDefault(d.Monster) is not (> 0 and var there)) return 1;
        double wants = d.Consumes * seconds, takes = Math.Min(there, wants);
        if (there <= takes) _decay.Remove(d.Monster); else _decay[d.Monster] = there - takes;
        return 1 + d.WithDecay * takes / wants;
    }
}
