using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Wind Blades and Dismember (KeywordPopups rows 754 and 1071, build 27491293):
/// <list type="bullet">
/// <item>a hit leaves blades that store 20 % of its physical damage before mitigation, at most 10 on a target; 2 seconds after the last
/// new one they activate, one every 130 ms (GameConstants WindBladeHitFrequencyMs), each dealing what it stores as hit damage that
/// nothing scales;</item>
/// <item>a target they kill is Dismembered: its corpse is destroyed. Nothing else that dismembers is known here;</item>
/// <item>Dismember I and II: Flesh Chunks from the dismembered, more of them the rarer it was; II also from each activating blade by its
/// chance;</item>
/// <item>Sharpened Blades: the Honed Edge buff, a stack for each target dismembered.</item>
/// </list>
/// Inferred: with ten on it, a new blade takes the place of the weakest; the skill of the last blade is the one that dismembers.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>The keyword text's numbers.</summary>
    public const int WindBladePercent = 20, WindBladeMaximum = 10;
    public const double WindBladeDelaySeconds = 2, WindBladeIntervalSeconds = 0.13;

    private const string WindBladeBuff = "wind_blade_stack", HonedEdge = "sharpened_blades", FleshChunks = "TriggeredSupportDismemberPlayer";

    private sealed class BladesOn { public readonly List<double> Stored = []; public double At; public uint Skill; }

    private readonly Dictionary<int, BladesOn> _windBlades = [];
    private int _honed;

    /// <summary>What each Wind Blade on the i-th monster stores.</summary>
    public IReadOnlyList<double> MonsterWindBlades(int i) { lock (_lock) return _windBlades.TryGetValue(i, out var on) ? [.. on.Stored] : []; }

    // A hit of the player's with `physical` damage before mitigation; `own`: the blades the skill or what makes it inflicts by itself.
    private IEnumerable<byte[]> InflictWindBlades(int i, double physical, uint skillId, SkillModifiers m, double now, int own = 0)
    {
        int count = own + (m.IsEmpty ? 0 : m.Stat("apply_x_wind_blade_stacks_on_hit"));
        if (count <= 0 || physical <= 0 || !MonsterAlive(i)) return [];
        count += BladesOnUnique(i);
        if (!_windBlades.TryGetValue(i, out var on)) _windBlades[i] = on = new();
        double stored = physical * WindBladePercent / 100;
        for (int k = 0; k < count; k++)
        {
            if (on.Stored.Count >= WindBladeMaximum)
            {
                if (on.Stored.Min() >= stored) break;
                on.Stored.Remove(on.Stored.Min());
            }
            on.Stored.Add(stored);
        }
        (on.At, on.Skill) = (now + WindBladeDelaySeconds, skillId);
        return [.. ApplyBuff(MonsterId(i), WindBladeBuff, WindBladeDelaySeconds, now, skillId, stacks: on.Stored.Count), .. SandOfBlades(count, now)];
    }

    private IEnumerable<byte[]> WindBladeTick(double now)
    {
        if (_windBlades.Count == 0) return [];
        var sent = new List<byte[]>();
        foreach (var (i, on) in _windBlades.Where(b => now >= b.Value.At || !MonsterAlive(b.Key)).ToList())
        {
            _windBlades.Remove(i);
            sent.AddRange(RemoveBuff(MonsterId(i), WindBladeBuff));
            for (int k = 0; k < on.Stored.Count; k++)
            {
                double stored = on.Stored[k];
                Schedule(now + k * WindBladeIntervalSeconds, t => WindBladeStrikes(i, stored, on.Skill, t));
            }
        }
        return sent;
    }

    // One blade activates.
    private IEnumerable<byte[]> WindBladeStrikes(int i, double stored, uint skillId, double now)
    {
        if (!MonsterAlive(i)) return [];
        var sent = new List<byte[]>();
        var at = MonsterCell(i, now);
        NoteHitSkill(i, skillId);
        double taken = PhysicalHitTaken(i, stored, now);
        int before = _monsterLife[i];
        sent.AddRange(WithParts(DamagePoe2.Of(DamageType.Physical, taken), () => DamageMonster(i, WholeHit(taken), now, mitigated: true)));
        TraceParts(i, DamagePoe2.Of(DamageType.Physical, taken), false);
        TraceHit(i, WindBladeBuff, at, before, now);
        var m = GemModifiers(skillId);
        bool dismembered = !MonsterAlive(i);
        int chunks = TriggerRolled(m.Stat("support_%_chance_trigger_flesh_chunks_on_windblade_stack_hit")) ? 1 : 0;
        if (dismembered && TriggerRolled(m.Stat("support_%_chance_trigger_flesh_chunks_on_slice"))) chunks++;
        for (; chunks > 0; chunks--) CarveFlesh(skillId, i, at, now);
        if (dismembered) sent.AddRange(Dismembered(i, m, skillId, now));
        return sent;
    }

    private void CarveFlesh(uint skillId, int i, (int X, int Y) at, double now)
    {
        if (Ready(skillId, _gemTable?.Triggered(FleshChunks), at, now) is not { } flesh) return;
        string? rarity = _monsters[i].Object.Rarity switch { MonsterRarity.Magic => "magic", MonsterRarity.Rare => "rare", MonsterRarity.Unique => "unique", _ => null };
        ScatterFragments(flesh, at, flesh.Stat("base_number_of_projectiles") + flesh.Modifiers.AdditionalProjectiles
            + (rarity is null ? 0 : flesh.Stat($"{rarity}_monster_additional_flesh_chunk_projectiles")), now);
    }

    private IEnumerable<byte[]> Dismembered(int i, SkillModifiers m, uint skillId, double now)
    {
        List<byte[]> sent = [];
        if (UsableCorpse(i))
        {
            _usedCorpses.Add(i);
            sent.Add(RemoveWorldObject(MonsterId(i)));
        }
        if (m.Stat("sharpened_blades_gain_%_of_damage_as_physical_on_slicing") is not (> 0 and var percent)) return sent;
        _honed = Math.Min(m.Stat("sharpened_blades_max_stacks"), (_supportBuffs.ContainsKey(HonedEdge) ? _honed : 0) + 1);
        sent.AddRange(GrantSupportBuff(skillId, HonedEdge, m.Stat("sharpened_blades_duration_ms") / 1000.0, now,
            ("non_skill_base_all_damage_%_to_gain_as_physical", 17449u, percent * _honed)));
        return sent;
    }
}
