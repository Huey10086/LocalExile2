using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The skills that using a flask triggers (InstanceSessionPoe2.UniqueWeaponTriggers.cs has their records).
/// <list type="bullet">
/// <item>Keelhaul's Geyser: "Create a geyser of water out of the ground that rapidly hits enemies with freezing Cold damage", round where
/// the player stands (ours: the text names no place). It hits every solar_orb_base_pulse_frequency_ms (its calculator 0x1427f9f60), from
/// one period in until its duration ends, as Solar Orb does (inferred from the stat they share). At most (geyser_base_limit + the added
/// limit) × 2 with a double limit at once (0x1427fa4b0); the oldest goes first (ours).</item>
/// <item>The Conquerors' Blood Nova: "Send a nova of Blood in all directions, dealing Physical Attack damage that is not based on your
/// Weapon and leaves a pool of Blood Ground". It takes 25 % of the life the player has now, never the last point, nor what "cannot drop
/// below" keeps, and none while life cannot change; without a loss there is no nova (0x141e07b10, 0x141e07d90, 0x141e07dc0). The action
/// keeps the life lost (+0x510) and hits everything in the area. That this life is the hit's base damage, under the level's multiplier, is
/// inferred: the skill has no other damage.</item>
/// </list>
/// Neither is seen in the client yet.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private sealed class GeyserSpout { public bool Ended; }
    private readonly List<GeyserSpout> _geysers = [];

    /// <summary>How many of the player's geysers are out now.</summary>
    public int Geysers { get { lock (_lock) return _geysers.Count; } }

    private IEnumerable<byte[]> GeyserOnFlask(double now)
    {
        var sent = new List<byte[]>();
        if (ItemSkill(Geyser) is not { } own || !Chance(TriggerChance(own, "trigger_geyser_chance_%"))) return sent;
        var at = Walk.Cell(now);
        if (TriggerItemSpell(Geyser, -1, at, now, sent) is not { Def.Main: { } main } c) return sent;
        var stats = c.Def.First;
        int period = stats.Stat("solar_orb_base_pulse_frequency_ms");
        if (period <= 0 || stats.DurationMs <= 0) return sent;
        int limit = (stats.Stat("geyser_base_limit") + ModifiersOf(c.Cast).LimitAdded) * (S(PassiveStatBag(), "skill_has_double_limit") != 0 ? 2 : 1);
        while (_geysers.Count > 0 && _geysers.Count >= limit)
        {
            _geysers[0].Ended = true;
            _geysers.RemoveAt(0);
        }
        var geyser = new GeyserSpout();
        _geysers.Add(geyser);
        double radius = SpellRadius(stats.Radius, c), ends = now + stats.DurationMs / 1000.0;
        void Next(int n)
        {
            double t = now + n * period / 1000.0;
            if (t > ends + 1e-9) Schedule(ends, _ => { _geysers.Remove(geyser); return []; });
            else Schedule(t, when =>
            {
                if (geyser.Ended) return [];
                Next(n + 1);
                return SpellHitArea(c, main, at, radius, when);
            });
        }
        Next(1);
        return sent;
    }

    // 0x141e07b10, in whole points as there.
    private int NovaLife(int percent, double now)
    {
        var s = CombatStatsLocked(now);
        if (_playerLife <= 0 || LifeHeld) return 0;
        int most = _playerLife - 1;
        if (S(s, "cannot_drop_below_%_life") is > 0 and var floor) most = Math.Min(most, _playerLife - (int)((long)_maximumLife * floor / 100) - 1);
        return Math.Max(0, Math.Min(most, (int)((long)_playerLife * Math.Clamp(percent, 0, 100) / 100)));
    }

    private IEnumerable<byte[]> BloodNovaOnFlask(double now)
    {
        var sent = new List<byte[]>();
        if (ItemSkill(BloodNova) is not { } own || NovaLife(TriggerChance(own, "support_blood_nova_%_of_current_life_consumed"), now) is not (> 0 and var life)
            || ItemAttack(BloodNova, now) is not { } attack || TriggerItemSkill(BloodNova, -1, now, sent) is null) return sent;
        _playerLife -= life;
        measure?.Emit("pool", now, PlayerId, PlayerId, new { pool = "life", cause = "blood_nova", before = _playerLife + life, after = _playerLife, maximum = _maximumLife });
        sent.Add(InstanceCombatPoe2.LifeUpdate(PlayerId, _playerLife));
        // replace_main_hand_unarmed_attack_stats_with_nothing_type: a hand without damage.
        var use = WithPlayerDamage(attack with { PhysicalAdded = life }, now, Poe2StartingSkills.WeaponStats(0, 0, attack.Weapon.AttackMs, attack.Weapon.Range));
        var at = Walk.Cell(now);
        Schedule(now, t =>
        {
            List<byte[]> hit = [.. AttackArea(use, 0, at, SetRadius(use, 0), t)];
            const int Pool = 1;
            double perMinute = use.Combat?.Sets?.FirstOrDefault(s => s.Set == Pool)?.Dot.GetValueOrDefault("physical") ?? 0;
            double more = SkillDotFactor(AttackOffence(use.SkillId, t), Poe2DamageType.Physical, spell: false, projectile: false, area: true);
            hit.AddRange(AddGround(new("Blood", use.Value(Pool, "ground_blood_art_variation"), (at.X, at.Y), SetRadius(use, Pool),
                use.Value(Pool, "base_skill_effect_duration") / 1000.0 * use.Modifiers.DurationMultiplier, Hostile: false,
                Dot: [(Poe2DamageType.Physical, perMinute / 60 * more)], Key: "blood_nova", Limit: int.MaxValue), t));
            return hit;
        });
        return sent;
    }

    // "Inflicts Corrupted Blood on Hit equal to {0}% of Damage Dealt": the skill's own.
    private static int SkillCorrupts(AttackUse? use, int set) => use?.Value(set, "inflict_%_of_damage_as_corrupted_blood_on_hit") ?? 0;
}
