using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// What a crossbow's loaded bolts do beside their hit (client build 27491293). The bolt is its own effect (gems.json
/// "triggered"): its conversion, its ailment stats and its further stat sets are read from there; a table without it
/// leaves the bolt its main hit alone. Heat is the client's crossbow component (0x1421208c0): a bolt of a skill with
/// <c>maximum_number_of_crossbow_heat_stacks</c> adds one, 4 seconds after the last one it falls by one each 100 ms
/// (Character.ot <c>heat_base_delay_before_decay_ms</c>, <c>heat_base_decay_rate_ms</c>), and a use with
/// <c>consume_X_heat_on_skill_use</c> takes that many when there are as many (0x141d7f6e5).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    public const double HeatDelaySeconds = 4, HeatDecaySeconds = 0.1;

    private int _heat, _heatMost;
    private double _heatAt;

    /// <summary>The crossbow's Heat.</summary>
    public int Heat(double now)
    {
        double past = now - _heatAt - HeatDelaySeconds;
        double slower = 1 + S(CombatStatsLocked(now), "heat_loss_%_slower") / 100.0;
        return past < 0 ? _heat : Math.Max(0, _heat - (int)Math.Floor(past / (HeatDecaySeconds * slower)) - 1);
    }

    internal void HeatUp(Poe2Gems.Gem bolt, Poe2Gems.Combat? combat, double now)
    {
        const string Most = "maximum_number_of_crossbow_heat_stacks";
        int most = combat?.Sets?.FirstOrDefault(s => s.Set == 0)?.Stats.GetValueOrDefault(Most) ?? 0;
        if (most <= 0) most = bolt.Effect.Sets is [var set, ..] ? set.Stats.GetValueOrDefault(Most) : 0;
        if (most > 0) (_heat, _heatMost, _heatAt) = (Math.Min(most, Heat(now) + 1), most, now);
    }

    // Takes the Heat a use wants, and says whether there was enough.
    private bool TakeHeat(Poe2Gems.Gem gem, double now)
    {
        int wants = HitDebuffs && gem.Effect.Sets is [var set, ..] ? set.Stats.GetValueOrDefault("consume_X_heat_on_skill_use") : 0;
        int has = wants > 0 ? Heat(now) : 0;
        if (wants <= 0 || has < wants) return false;
        _heat = has - wants;
        _heatAt = Math.Max(_heatAt, now - HeatDelaySeconds);
        return true;
    }

    // The bolt an ammunition gem fires, with its level's values; null when the table has it not.
    private (Poe2Gems.Gem Gem, Poe2Gems.Combat Combat)? BoltOf(uint skillId, Poe2Gems.Shot shot) =>
        HitDebuffs && GemOf(skillId) is { } own && BoltGem(shot.Id, own.Gem) is { } bolt && bolt.At(own.Level)?.Combat is { } combat ? (bolt, combat) : null;

    private readonly Dictionary<(string Id, int Quality, bool Further), Poe2Gems.Gem?> _boltGems = [];

    // The bolt's effect with its ammunition's quality: most of these gems have their quality's stats on it.
    private Poe2Gems.Gem? BoltGem(string id, Poe2Gems.Gem ammunition)
    {
        var key = (id, ammunition.Quality, TriggeredQuality && ammunition.FurtherQuality);
        if (_boltGems.TryGetValue(key, out var made)) return made;
        return _boltGems[key] = _gemTable.Triggered(id)?.WithQuality(key.Item2, key.Item3);
    }

    // The pellets of a burst bolt as the client's (Poe2Projectiles.Burst); null for a bolt without the distribution's stats. Its
    // speed variation and distance variance are not modelled.
    private IReadOnlyList<(double X, double Y)>? BoltBurst(AttackUse use, (int X, int Y) aim, int count)
    {
        float Of(string end) => use.Own(0, "projectiles_normal_distribution_" + end) ?? 0;
        var (hm, hd, sm, sd) = (Of("height_mean"), Of("height_standard_deviation"), Of("spread_mean"), Of("spread_standard_deviation"));
        double length = Math.Sqrt((double)aim.X * aim.X + (double)aim.Y * aim.Y);
        return use.Ammo || length <= 0 || (hm, hd, sm, sd) == (0, 0, 0, 0) ? null
            : Poe2Projectiles.Burst((aim.X / length, aim.Y / length), count, hm, hd, sm, sd, ReleaseSeed(use.Sequence, use.Actor));
    }

    // Whether the monster a projectile strikes is its last one (nothing left to pierce, fork or chain).
    private bool _finalTarget = true;

    private static bool FinalTarget(SkillProjectile p) =>
        p.Continuation is { } c ? !c.PiercesAll && c.PiercesLeft <= 0 && c.ForksLeft <= 0 && c.ChainsLeft <= 0 : p.PierceLeft <= 0 && p.ChainsLeft <= 0;

    // "Damaging enemies on hit and in a small cone behind their final target": burst_shot_cone_angle whole degrees
    // (0x141c49e48 takes them to radians) and the main set's radius.
    private IEnumerable<byte[]> BoltCone(AttackUse use, int set, (int X, int Y) point, int? struck, (double X, double Y) way, double now)
    {
        if (struck is null || !_finalTarget || way == (0, 0)) yield break;
        double radius = AreaCells(use.Value(set, "active_skill_base_area_of_effect_radius"), use.Modifiers.RadiusMultiplier) + AreaSlack,
            half = use.Value(set, "burst_shot_cone_angle") * Math.PI / 360, length = Math.Sqrt(way.X * way.X + way.Y * way.Y);
        var (min, max) = use.Damage(set);
        for (int i = 0; i < _monsters.Count; i++)
        {
            if (i == struck || _monsterLife[i] <= 0) continue;
            var at = MonsterCell(i, now);
            double far = Distance(at, point);
            if (!InArea(i, point, radius, now) || far > 0 && Math.Acos(Math.Clamp(((at.X - point.X) * way.X + (at.Y - point.Y) * way.Y) / (far * length), -1, 1)) > half) continue;
            foreach (var m in HitMonster(i, min, max, 0, point, melee: false, now, use, set)) yield return m;
        }
    }

    // ---- hits stored on the monster ----

    // Riven Armour (a share of the hit's physical damage before mitigation, added to the later attack hits) by its end.
    private readonly Dictionary<int, (double Damage, double Until)> _riven = [];

    public const string RivenBuff = "riven_armour";

    /// <summary>What Riven Armour adds to an attack's hit on the i-th monster.</summary>
    public double MonsterRiven(int i, double now) => _riven.TryGetValue(i, out var r) && now < r.Until ? r.Damage : 0;

    // "Bolts that apply Riven Armour to enemies with Fully Broken Armour": the hit on such a monster is the further set's
    // (inferred: it has a damage share of its own and no area).
    private bool RivesArmour(AttackUse? use, int set, int i, double now) =>
        HitDebuffs && use is { Count: > 1 } && set == 0 && use.Id(1) == "HighVelocityRoundsArmourBrokenPlayer" && MonsterArmourFullyBroken(i, now);

    private IEnumerable<byte[]> RiveArmour(AttackUse use, int i, double physical, double now)
    {
        double stored = physical * use.Value(1, "exploit_debuff_attack_damage_to_convert_to_magnitude_%") / 100;
        if (stored <= 0) return [];
        double seconds = use.Value(1, "base_skill_effect_duration") / 1000.0;
        _riven[i] = (stored, now + seconds);
        return [.. RenewFullyBroken(i, use.SkillId, now), .. ApplyBuff(MonsterId(i), RivenBuff, seconds, now, use.SkillId, values: [(int)Math.Round(stored)])];
    }

    private const string PelletDuration = "ignite_duration_+%_per_shotgun_pellet_hit";

    // An ailment stat of the hit, with what the use's own condition adds.
    private static int AilmentStat(AttackUse use, int set, string id)
    {
        const string IgniteWithHeat = "ignite_effect_+%_final_if_heat_is_consumed";
        int own = use.Value(set, id);
        // Each merged fragment counts (0x1427849b5): "30% more Ignite duration for each Fragment in a single hit".
        if (id == PelletDuration) return own * use.Fragments;
        if (id == "active_skill_ignite_duration_+%_final" && use.Value(set, "incendiary_shot_ignite_duration_+%_final_per_shotgun_pellet_hit") is not 0 and var each)
            return (int)Math.Round((100 + own) * (100 + each * use.Fragments) / 100.0 - 100);
        if (use.Blade is { PoisonMore: not 0 } blade && id == "active_skill_poison_effect_+%_final") return (int)Math.Round((100 + own) * (100 + blade.PoisonMore) / 100.0 - 100);
        if (use.ShockMore != 1 && id == "active_skill_shock_effect_+%_final") return (int)Math.Round((100 + own) * use.ShockMore - 100);
        if (!use.Heated || id != "active_skill_ignite_effect_+%_final" || use.Value(0, IgniteWithHeat) is not (not 0 and var more)) return own;
        // The calculator's rule for this one stat: its other inputs are in the ailment's own arithmetic already.
        int heat = new Poe2OffenceStats(n => n switch { IgniteWithHeat => more, "interum_has_consumed_enough_heat" => 1, _ => 0 }).Get("virtual_ignite_effect_+%_final");
        return (int)Math.Round((100 + own) * (100 + heat) / 100.0 - 100);
    }
}
