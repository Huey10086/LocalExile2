using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Corrupted Blood on monsters (KeywordPopups CorruptedBlood) and the persistent skill Blood Boil, which inflicts it.
/// <list type="bullet">
/// <item>A target holds at most half its maximum life of it. Life it loses to damage, hits and damage over time alike, removes as much
/// of it and is lost once more: min(loss, held) × (100 + extra_life_loss_+%_from_corrupted_blood) / 100 (client 0x1421f1839). A loss
/// that is no damage removes none, nor does a hit that inflicts it.</item>
/// <item>Blood Boil: a boil on every enemy in the presence that is not unique, each blood_boil_application_interval_ms. With it the enemy
/// takes blood_boil_phys_damage_per_minute_%_corrupted_blood of its Corrupted Blood for each boil as physical damage for a second; the
/// text divides the number by 60, as the stat's name says. When it dies the boils pop blood_boil_explosion_delay_ms later: Corrupted
/// Blood of 2 % of its life for each to the enemies near, the area 20 % larger for each.</item>
/// </list>
/// Inferred: the boils stay when the enemy leaves the presence; nothing scales their damage over time. The client keeps the amount in the
/// trailing list of its buff corrupted_blood: the whole part, a number nothing read here uses (0, as the client's own object makes it) and
/// the hundredths (0x14245be70). With that list its object does not touch the pointer it follows for an empty one (0x14245bb50). Not seen
/// in a real client yet.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private readonly Dictionary<int, double> _corruptedBlood = [];

    /// <summary>The Corrupted Blood on the i-th monster.</summary>
    public double MonsterCorruptedBlood(int i) { lock (_lock) return _corruptedBlood.GetValueOrDefault(i); }

    // Puts `amount` on the i-th monster, as far as it can hold it; what it took. After the damage of the hit that inflicts it, which
    // is given DamageMonster's `keepsBlood`.
    private double InflictCorruptedBlood(int i, double amount)
    {
        if (amount <= 0 || !MonsterAlive(i) || MonsterModStat(i, "cannot_be_inflicted_by_corrupted_blood") != 0) return 0;
        double had = _corruptedBlood.GetValueOrDefault(i), now = Math.Min(had + amount, Math.Max(had, SpellMaximumLife(i) / 2.0));
        if (now > 0) _corruptedBlood[i] = now;
        return now - had;
    }

    // Anaemia (KeywordPopups): "increases the amount of additional Life Loss caused by Corrupted Blood on the target ... determined by the
    // effect that inflicts it, and it lasts for 60 seconds". Its buff grants extra_life_loss_+%_from_corrupted_blood (BuffDefinitions anaemia).
    private const double AnaemiaSeconds = 60;
    private readonly Dictionary<int, (int Percent, double Until)> _anaemia = [];

    private int Anaemia(int i) => _anaemia.TryGetValue(i, out var a) && observationTime < a.Until ? a.Percent : 0;

    // "Inflict Anaemia on Hit, increasing additional Life Loss from Corrupted Blood by {0}%".
    private IEnumerable<byte[]> AnaemiaOnHit(int i, uint skillId, double now)
    {
        if (S(CombatStatsLocked(now), "apply_anaemia_magnitude_on_hit") is not (> 0 and var percent) || !MonsterAlive(i)) return [];
        _anaemia[i] = (percent, now + AnaemiaSeconds);
        return ApplyBuff(MonsterId(i), "anaemia", AnaemiaSeconds, now, skillId, values: [percent]);
    }

    // The Corrupted Blood the player's hits removed, and when: what is not recent any more goes with the next look at it.
    private readonly List<(double At, double Amount)> _bloodRemoved = [];

    private int BloodRemovedByHits(double now)
    {
        _bloodRemoved.RemoveAll(r => now - r.At >= RecentlySeconds);
        return (int)_bloodRemoved.Sum(r => r.Amount);
    }

    // The i-th monster lost `lost` life to damage: the life it loses besides. `ofHit`: to a hit of the player.
    private int CorruptedBloodLoss(int i, int lost, double now, bool ofHit)
    {
        if (lost <= 0 || !_corruptedBlood.TryGetValue(i, out double held)) return 0;
        double removed = Math.Min(lost, held);
        if (ofHit) _bloodRemoved.Add((now, removed));
        if (removed >= held) _corruptedBlood.Remove(i); else _corruptedBlood[i] = held - removed;
        return (int)Math.Round(removed * Math.Max(0, 100 + MonsterModStat(i, "extra_life_loss_+%_from_corrupted_blood") + Anaemia(i)) / 100.0, MidpointRounding.AwayFromZero);
    }

    private const string CorruptedBloodBuff = "corrupted_blood";
    private readonly Dictionary<int, int> _corruptedShown = [];

    // The buff of each monster whose amount has changed, by whole points.
    private IEnumerable<byte[]> CorruptedBloodTick(double now)
    {
        if (UntriedBuffWithheld(CorruptedBloodBuff) || _corruptedShown.Count == 0 && _corruptedBlood.Count == 0) return [];
        var sent = new List<byte[]>();
        foreach (int i in _corruptedShown.Keys.Where(i => !_corruptedBlood.ContainsKey(i)).ToList())
        {
            _corruptedShown.Remove(i);
            sent.AddRange(RemoveBuff(MonsterId(i), CorruptedBloodBuff));
        }
        foreach (var (i, held) in _corruptedBlood)
        {
            int whole = (int)held;
            if (_corruptedShown.TryGetValue(i, out int shown) && shown == whole) continue;
            _corruptedShown[i] = whole;
            sent.AddRange(ApplyBuff(MonsterId(i), CorruptedBloodBuff, double.PositiveInfinity, now,
                data: [(uint)whole, 0, (uint)((held - whole) * 100)]));
        }
        return sent;
    }

    // ---- Blood Boil ----

    private const string BloodBoilEffect = "BloodBoilPlayer", BloodBoilBuff = "blood_boil_stack";
    private readonly Dictionary<int, int> _bloodBoils = [];
    private double _nextBoil;

    /// <summary>The Blood Boils on the i-th monster.</summary>
    public int MonsterBloodBoils(int i) { lock (_lock) return _bloodBoils.GetValueOrDefault(i); }

    private IEnumerable<byte[]> BloodBoilTick(double now)
    {
        if (StatsWhileOn(BloodBoilEffect) is not { } stats || SocketedSkill(BloodBoilEffect) is not uint skill || _playerLife <= 0) { _nextBoil = 0; return []; }
        double every = Math.Max(100, stats.GetValueOrDefault("blood_boil_application_interval_ms")) / 1000.0;
        if (_nextBoil == 0) _nextBoil = now + every;
        if (now < _nextBoil) return [];
        _nextBoil += every;
        var sent = new List<byte[]>();
        foreach (int i in EnemiesInPresence(now).Where(i => _monsters[i].Object.Rarity != MonsterRarity.Unique))
        {
            int boils = _bloodBoils[i] = _bloodBoils.GetValueOrDefault(i) + 1;
            sent.AddRange(ApplyBuff(MonsterId(i), BloodBoilBuff, double.PositiveInfinity, now, skill, stacks: boils));
            double perSecond = _corruptedBlood.GetValueOrDefault(i) * boils * stats.GetValueOrDefault("blood_boil_phys_damage_per_minute_%_corrupted_blood") / 100.0 / 60;
            if (perSecond > 0) sent.AddRange(SpellAddDot(i, "blood_boil:Physical", perSecond * DotMultiplier(Poe2DamageType.Physical), now + 1, now));
        }
        return sent;
    }

    // The i-th monster died, by anyone's hand.
    private void BloodBoilsPop(int i, double now)
    {
        _anaemia.Remove(i);
        _corruptedBlood.Remove(i);
        if (!_bloodBoils.Remove(i, out int boils) || StatsWhileOn(BloodBoilEffect) is not { } stats || SocketedSkill(BloodBoilEffect) is not uint skill) return;
        var at = MonsterCell(i, now);
        double blood = SpellMaximumLife(i) * boils * stats.GetValueOrDefault("blood_boil_%_health_as_corrupted_blood") / 100.0;
        double area = 1 + boils * stats.GetValueOrDefault("blood_boil_explosion_area_+%_final_per_boil") / 100.0;
        double radius = AreaCells(stats.GetValueOrDefault("active_skill_base_area_of_effect_radius"), GemModifiers(skill).RadiusMultiplierWith(Math.Max(0, area))) + AreaSlack;
        Schedule(now + stats.GetValueOrDefault("blood_boil_explosion_delay_ms") / 1000.0, t =>
        {
            for (int k = 0; k < _monsters.Count; k++)
                if (MonsterAlive(k) && InArea(k, at, radius, t)) InflictCorruptedBlood(k, blood);
            return [];
        });
    }

    private void ForgetBlood(int i)
    {
        _anaemia.Remove(i);
        _corruptedBlood.Remove(i);
        _bloodFevered.Remove(i);
        _bloodBoils.Remove(i);
    }

    // The Ritualist's Corrupted Lifeforce: "more damage against enemies affected by Blood Boils".
    private double BloodBoilMore(int i) => _bloodBoils.ContainsKey(i)
        ? 1 + PassiveStatBag().GetValueOrDefault("ascendancy_ritualist_damage_+%_final_vs_enemies_affected_by_blood_boil") / 100.0 : 1;
}
