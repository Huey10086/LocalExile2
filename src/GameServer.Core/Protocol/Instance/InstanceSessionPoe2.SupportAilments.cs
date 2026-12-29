using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

// What supports do with the ailments on a monster: Inferno, Prolonged Electrocution, Chaotic Freeze.
public sealed partial class InstanceSessionPoe2
{
    // ---- Inferno ----

    // "Supported Skills have {0}% chance to refresh Ignite duration on Critical Hit": the ignites on it last as long again as when they
    // were inflicted, whoever's they are.
    private List<byte[]> RefreshIgnite(uint skillId, SkillModifiers m, int i, double now)
    {
        if (_hitBy is not null || m.Stat("refresh_ignite_duration_on_critical_strike_chance_%") is not (> 0 and var chance)) return [];
        var burning = _spellDots.Where(d => d.Monster == i && d.Key is "ignite" or ChaosIgnite && now < d.Until && d.Seconds > 0).ToList();
        if (burning.Count == 0 || AilmentRandom.Next(100) >= chance) return [];
        foreach (var d in burning) d.Until = Math.Max(d.Until, now + d.Seconds);
        return [.. ApplyBuff(MonsterId(i), "ignited", burning.Max(d => d.Until) - now, now, skillId)];
    }

    // ---- Prolonged Electrocution ----

    private const int JoltsMost = 6;        // the text's "up to a maximum of 6"

    private readonly Dictionary<int, (double From, double Seconds, int Percent)> _jolts = [];

    private void NoteJolts(int i, uint skillId, double seconds, double now)
    {
        var m = GemModifiers(skillId);
        if (m.Stat("targets_electrocuted_by_you_gain_1_jolt_per_second") != 0) _jolts[i] = (now, seconds, m.Stat("jolt_lightning_damage_taken_+%_per_stack"));
    }

    /// <summary>The Jolts on a monster: "Targets Electrocuted by Supported Skills gain 1 Jolt each second, up to a maximum of 6. After
    /// Electrocution ends on the target, Jolts persist for a duration equal to the Electrocution's duration".</summary>
    public int MonsterJolts(int i, double now) => _jolts.TryGetValue(i, out var j) && now >= j.From && now < j.From + 2 * j.Seconds
        ? Math.Min(JoltsMost, (int)(Math.Min(now - j.From, j.Seconds) + 1e-9)) : 0;

    // "{0}% increased Lightning Damage taken" for each.
    private double JoltTaken(int i, double now) => 1 + (MonsterJolts(i, now) is > 0 and var jolts ? jolts * _jolts[i].Percent / 100.0 : 0);

    private readonly Dictionary<int, int> _joltsShown = [];

    private List<byte[]> JoltTick(double now)
    {
        if (_jolts.Count == 0 && _joltsShown.Count == 0) return [];
        var sent = new List<byte[]>();
        foreach (var (i, j) in _jolts.ToList())
        {
            int count = MonsterAlive(i) ? MonsterJolts(i, now) : 0;
            if (count != _joltsShown.GetValueOrDefault(i))
            {
                _joltsShown[i] = count;
                sent.AddRange(count > 0 ? ApplyBuff(MonsterId(i), "jolt_debuff", j.From + 2 * j.Seconds - now, now, stacks: count) : RemoveBuff(MonsterId(i), "jolt_debuff"));
            }
            if (!MonsterAlive(i) || now >= j.From + 2 * j.Seconds) { _jolts.Remove(i); _joltsShown.Remove(i); }
        }
        return sent;
    }

    // ---- Chaotic Freeze ----

    // "Chaos damage Contributes to Freeze buildup for Hits against targets taking damage over time from Supported Skills", from any
    // source: a damage over time of the skill's own (its key, a ground's behind "ground:"), no ailment.
    private bool FreezesByChaos(int i, double now) => _spellDots.Any(d => d.Monster == i && now < d.Until
        && (IsGroundDot(d) ? d.Key.AsSpan(GroundDotKey.Length) : d.Key) is var key && key.IndexOf(':') is > 0 and var end && uint.TryParse(key[..end], out uint skill)
        && GemModifiers(skill).Stat("support_chaotic_freeze_dots_allow_enemies_to_be_frozen_by_chaos_damage") != 0);

    // ---- Neural Overload ----

    /// <summary>Whether the i-th monster is primed for electrocution (its buildup past its rarity's share, as for a freeze).</summary>
    public bool MonsterPrimedForElectrocution(int i, double now)
    {
        lock (_lock)
        {
            if (!StunBar || MonsterElectrocuted(i, now) || !_electrocuteBars.TryGetValue(i, out var bar)) return false;
            bar.Decay(MonsterBarThreshold(i), now);
            return bar.Value / MonsterBarThreshold(i) >= StunPoe2.PrimedShare(_monsters[i].Object.Rarity);
        }
    }

    // "Supported Skills Electrocute Primed enemies on Hit" (the client asks the skill for it beside has_freeze_cull: 0x14221ab7f).
    private IEnumerable<byte[]> ElectrocutePrimed(int i, uint skillId, double now)
    {
        if (!MonsterAlive(i)) return [];
        _electrocuteBars.Remove(i);
        ThresholdModifiersOf(i).Add(Poe2AilmentConstants.ElectrocuteThresholdModifier, Poe2AilmentConstants.ElectrocuteModifierSeconds, now);
        return Electrocute(i, now, skillId);
    }

    // ---- Stormfire ----

    private readonly Dictionary<int, (int Percent, double Until)> _stormfire = [];

    private void NoteStormfire(int i, SkillModifiers m, double until, double now)
    {
        if (m.Stat("support_stormfire_targets_shocked_by_this_take_%_of_damage_from_ignite_as_lightning_damage") is not (> 0 and var percent)) return;
        _stormfire[i] = _stormfire.TryGetValue(i, out var had) && now < had.Until ? (Math.Max(had.Percent, percent), Math.Max(had.Until, until)) : (percent, until);
    }

    // "Ignite on Targets Shocked by Supported Skills deals {0}% of Fire damage as additional Lightning damage". Inferred: the
    // lightning meets the lightning resistance in the fire's stead (DotTaken has the fire's).
    private double StormfireFactor(SpellDot d, double now)
    {
        if (d.Key != "ignite" || !_stormfire.TryGetValue(d.Monster, out var storm) || now >= storm.Until) return 1;
        double fire = RulesTaken(d.Monster, Poe2DamageType.Fire, now, byPlayer: false);
        return fire <= 0 ? 1 : 1 + storm.Percent / 100.0 * RulesTaken(d.Monster, Poe2DamageType.Lightning, now, byPlayer: false) / fire;
    }

    // ---- Wildfire ----

    private const double SpreadSeconds = 0.5;       // the text's

    // `stat`: the skill's own (Phantasmal Arrow's explosion). The widest radius counts, and the skill's own delay in the text's stead
    // (1.0.1 0x1427ae4c0, 0x1427aeb79).
    private void NoteSpread(SpellDot burn, bool attack, SkillModifiers mods, double faster, Func<string, int> stat)
    {
        int within = Math.Max(Math.Max(mods.Stat("support_ignite_proliferation_radius"), stat("active_skill_ignite_proliferation_radius")), attack ? StrikingHandLocal("local_ignite_proliferation_radius") : 0);
        burn.SpreadsWithin = (int)(within * mods.RadiusMultiplier);
        // "Modifiers which make Ignite deal damage faster also affect how quickly it Spreads": never slower (0x14279a297).
        burn.SpreadsAfter = (stat("active_skill_ignite_proliferation_delay_ms") is > 0 and var delay ? delay / 1000.0 : SpreadSeconds) / (BagStat("ignite_faster_burn_%_applies_to_ignite_proliferation_delay_ms") != 0 ? Math.Max(1, faster) : 1);
    }

    // At each step, not with the damage every 0.25 s: that would count who stays near only from the next damage on, up to 0.25 s late, and
    // could not tell a third of a second from a half.
    private IEnumerable<byte[]> SpreadIgniteTick(double now)
    {
        if (!_spellDots.Any(d => d.SpreadsWithin > 0)) return [];
        var sent = new List<byte[]>();
        foreach (var d in _spellDots.Where(d => d.SpreadsWithin > 0 && MonsterAlive(d.Monster)).ToList()) sent.AddRange(SpreadIgnite(d, now));
        return sent;
    }

    // "Ignites inflicted by Supported Skills Spread to other enemies that stay within {0} metre for 0.5 seconds". Inferred: the other
    // gets it as strong and for the time that is left, once, and passes it on no further. The Flame of Hope's do so within its own radius; of
    // the two the wider counts (0x142799e30), with the skill's area.
    private List<byte[]> SpreadIgnite(SpellDot d, double now)
    {
        var sent = new List<byte[]>();
        double within = AreaCells(d.SpreadsWithin), rest = d.Until - now;
        if (rest <= 0) return sent;
        var near = d.Near ??= [];
        var at = MonsterPosition(d.Monster, now);
        for (int i = 0; i < _monsters.Count; i++)
        {
            if (i == d.Monster || !MonsterAlive(i)) continue;
            var to = MonsterPosition(i, now);
            bool inside = Math.Sqrt((to.X - at.X) * (to.X - at.X) + (to.Y - at.Y) * (to.Y - at.Y)) <= within + MonsterBody(i).TargetingSize;
            if (near.TryGetValue(i, out double since) && double.IsPositiveInfinity(since)) continue;
            if (!inside) near.Remove(i);
            else if (!near.ContainsKey(i)) near[i] = now;
            else if (now - since >= d.SpreadsAfter - 1e-6)
            {
                near[i] = double.PositiveInfinity;
                sent.AddRange(SpellAddDot(i, d.Key, d.PerSecond, d.Until, now, "ignited"));
            }
        }
        return sent;
    }

    // ---- Combustion ----

    // The skills whose ignite is on each monster, with the time of the buff and the fire damage it adds to attacks.
    private readonly Dictionary<int, Dictionary<uint, (double Seconds, int Least, int Most)>> _combustion = [];

    // "Adds {0} to {1} Fire damage to Attacks for {2} seconds on Killing Enemies Ignited by Supported Skills"; the buff's time takes
    // the skill effect's modifiers (0x142730230).
    private void NoteCombustion(int i, uint skillId, SkillModifiers m)
    {
        if (m.Stat(SupportsPoe2.CombustionBuffMs) is not (> 0 and var ms)) return;
        if (!_combustion.TryGetValue(i, out var by)) _combustion[i] = by = [];
        by[skillId] = (ms / 1000.0 * m.DurationMultiplier, m.Stat(SupportsPoe2.CombustionLeast), m.Stat(SupportsPoe2.CombustionMost));
    }

    private void CombustionOnDeath(int i, double now)
    {
        if (!_combustion.Remove(i, out var by) || _hitBy is not null || !_spellDots.Any(d => d.Monster == i && d.Key is "ignite" or ChaosIgnite && now < d.Until)) return;
        var (skill, best) = by.MaxBy(b => b.Value.Most);
        Schedule(now, t => GrantSupportBuff(skill, "fiery_demise", best.Seconds, t,
            ("attack_minimum_added_fire_damage", 0x2e, best.Least), ("attack_maximum_added_fire_damage", 0x2f, best.Most)));
    }
}
