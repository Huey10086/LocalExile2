using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

// What supports change of the stun, the armour break, Withered, slows and the damage taken that a skill's hits put on monsters:
// Brink, Overpower, Vanguard, Corrosion, Withering Touch, Open Wound, Slow Potency, Intense Agony, and the player's own
// thresholds while it channels (Steadfast). The amounts are the supports' stats; Agents/docs/poe2-gem-mechanics.md has the texts.
public sealed partial class InstanceSessionPoe2
{
    // The supports' modifiers of the player's skill whose hit is landing on the i-th monster (none for a minion's).
    private SkillModifiers? HitSkillModifiers(int i) =>
        _hitBy is null && !_hitSourceSet && _lastHitSkill.GetValueOrDefault(i) is not 0 and var skill ? GemModifiers(skill) : null;

    // ---- Stun ----

    // "Hits with Supported Skills cause {0}% more Stun buildup": the client multiplies each of them into the hit's stun
    // (support_brink_... 0x1427e2942 beside the others of 0x1427e23f0), so the light stun's chance has it too.
    private static double SupportStunMore(SkillModifiers m) => m.Stats
        .Where(s => s.Key.StartsWith("support_", StringComparison.Ordinal) && s.Key.EndsWith("_hit_damage_stun_multiplier_+%_final", StringComparison.Ordinal))
        .Aggregate(1.0, (more, s) => more * Math.Max(0, 1 + s.Value / 100.0));

    // Retaliate: "Supported Skills deal {0}% more Attack Damage while you have Stun Buildup". The client looks at the bar once,
    // when it makes the action (0x141d7f69c: the stat is kept if Actor +0x4f8 is above 0), so a hit taken on the way adds nothing.
    private readonly HashSet<uint> _actedWithStunBuildup = [];

    private void NoteStunBuildup(uint skillId, double now)
    {
        if (OwnStunBuildup(now) > 0) _actedWithStunBuildup.Add(skillId); else _actedWithStunBuildup.Remove(skillId);
    }

    // The player's heavy stun bar now, as a share of the full one.
    private double OwnStunBuildup(double now)
    {
        if (_playerPoise.Buildup <= 0) return 0;
        double threshold = PlayerStunThreshold(now);
        SetPoiseDecay(now); _playerPoise.NoDecayUntil = DecayHeldUntil();
        _playerPoise.Decay(threshold, now);
        return _playerPoise.Buildup / threshold;
    }

    // Retaliate II: "Hits from Supported Skills Stun Enemies as though dealing more Damage equivalent to the current percentage
    // of your Stun Bar": the stat (100) is the share of that percentage.
    private double RetaliatedStun(SkillModifiers m, double now) =>
        m.Stat("support_hit_damage_stun_multiplier_+%_final_from_current_poise") is > 0 and var part ? 1 + OwnStunBuildup(now) * part / 100.0 : 1;

    // Practical Magic: "Gain {0}% more Spell damage for {1} second on Heavy Stunning an enemy with Supported Skills".
    private IEnumerable<byte[]> PracticalMagic(uint skill, double now) =>
        GemModifiers(skill) is var m && m.Stat("support_stunning_magic_grant_spell_damage_+%_final_buff_on_heavy_stunning") is > 0 and var spells
            ? GrantSupportBuff(skill, "stunning_magic_buff", m.Stat("support_stunning_magic_buff_duration_ms") / 1000.0 * m.DurationMultiplier, now,
                ("spell_damage_+%_final_from_stunning_magic", Poe2Build.Stat(27623), spells)) : [];

    // KeywordPopups Aggravate: it "always treats the target as moving", for the rest of the debuff's time, and takes in every
    // bleeding on the target now but none applied later (SpellAddDot starts a new one beside it).
    private void AggravateBleeding(int i)
    {
        foreach (var d in _spellDots) if (d.Monster == i && d.Key == "bleeding") d.Aggravated = true;
    }

    // Brink: "Stun buildup caused by Supported Skills cannot reach 100%". The light stun stays (inferred: the gem's text is
    // "cannot themselves Heavy Stun").
    private static bool OnlyBuildsStun(SkillModifiers m) => m.Stat("cannot_cause_stun_but_allow_stun_buildup") != 0;

    // Vanguard: "Gain {1} Guard when you Stun an Enemy. Gain an additional {0} Guard if Heavy Stunning" (0x1427784c0 adds the
    // part of the strength, which only a player's own stat has).
    private IEnumerable<byte[]> GuardOnStun(int i, StunPoe2.Outcome outcome, SkillModifiers m, double now)
    {
        var own = CombatStatsLocked(now);
        int Both(string id) => S(own, id) + m.Stat(id);
        int strength = CurrentSheet().Strength;
        int guard = Both("gain_X_guard_on_stun") + Both("gain_X_guard_on_stun_per_10_strength") * strength / 10;
        if (outcome == StunPoe2.Outcome.Heavy)
            guard += Both("gain_X_guard_on_heavy_stun") + Both("gain_X_guard_on_heavy_stun_per_10_strength") * strength / 10;
        return guard <= 0 ? [] : GainGuard(guard, Both("guard_on_stun_guard_duration_ms") / 1000.0 * m.DurationMultiplier, now);
    }

    // Steadfast: "You have {0}% more Stun Threshold / Ailment Threshold while Channelling Supported Skills". Only a skill
    // that channels takes it, so a held or burning one that has the stat is a channelled one.
    private double SteadfastMore(string threshold)
    {
        if ((_held?.SkillId ?? _fuelBurn?.SkillId) is not { } skill) return 1;
        return 1 + GemModifiers(skill).Stat($"support_steadfast_{threshold}_threshold_+%_final_while_channelling") / 100.0;
    }

    // ---- Withered (Withering Touch) ----

    // "Supported Skills have 1% chance to inflict Withered on Hit for every {100 / value}% of enemy Ailment Threshold dealt as
    // Chaos damage"; with wither_on_hit_chance_rollovercapped the chance can surpass 100 %: one for each whole 100 %, then
    // the rest as a chance (as "Surpassing" is explained in KeywordPopups).
    private IEnumerable<byte[]> WitherOnHit(uint skillId, SkillModifiers m, int i, double chaos, double now)
    {
        const string Per = "withered_on_hit_chance_%_for_every_100%_target_ailment_threshold_dealt_as_chaos_damage";
        if (chaos <= 0 || m.Stat(Per) is not (> 0 and var per)) return [];
        double chance = per * chaos / MonsterAilmentThreshold(i);
        if (m.Stat("wither_on_hit_chance_rollovercapped") == 0) chance = Math.Min(100, chance);
        int times = (int)(chance / 100);
        if (chance % 100 > 0 && AilmentRandom.NextDouble() * 100 < chance % 100) times++;
        double seconds = m.Stat("support_withered_base_duration_ms") / 1000.0 * m.DurationMultiplier;
        List<byte[]> sent = [];
        for (int n = 0; n < Math.Min(times, MaximumWithered); n++) sent.AddRange(Wither(i, seconds, skillId, now));
        return sent;
    }

    // ---- Open Wound ----

    private const string OpenWound = "support_physical_damage_taken_while_bleeding_+%";

    private readonly Dictionary<int, (int Percent, double Until)> _openWounds = [];

    // "Targets take {0}% increased Physical Damage while they are Bleeding from Supported Skills", from every source.
    private void OpenWoundOn(int i, SkillModifiers m, double until, double now)
    {
        if (m.Stat(OpenWound) is not (> 0 and var percent)) return;
        var had = _openWounds.GetValueOrDefault(i);
        _openWounds[i] = (now < had.Until ? Math.Max(had.Percent, percent) : percent, Math.Max(had.Until, until));
    }

    /// <summary>The increase of the physical damage the i-th monster takes for its Bleeding of a supported skill (percent).</summary>
    public int MonsterPhysicalTaken(int i, double now) => _demolished.GetValueOrDefault(i) + (_openWounds.TryGetValue(i, out var w) && now < w.Until ? w.Percent : 0)
        + (PinOf(i, now)?.PhysicalTaken ?? 0);     // Sitting Duck

    // ---- Easy Target (Punch Through) ----

    // "Easy Target is a Debuff which causes the next Projectile Attack Hit against the affected target to deal increased Damage, at
    // which point the Debuff is consumed" (KeywordPopups EasyTargetDebuff; buff attack_projectile_weakness, its stat
    // attack_projectile_damage_taken_+%). That hit is the only end the texts name, and no row has a duration.
    private const string EasyTargetBuff = "attack_projectile_weakness";

    private readonly Dictionary<int, int> _easyTargets = [];
    private int _hitEasyTarget;    // of the hit being dealt, percent

    /// <summary>How much more damage the next projectile attack hit deals to the i-th monster, percent.</summary>
    public int MonsterEasyTarget(int i) { lock (_lock) return _easyTargets.GetValueOrDefault(i); }

    // A hit of the use knocked the i-th monster back.
    private IEnumerable<byte[]> EasyTargetOnKnockback(int i, AttackUse? use, double now)
    {
        if (use?.Modifiers.Stat("apply_attack_projectile_weakness_%_on_knockback") is not (> 0 and var percent) || _easyTargets.GetValueOrDefault(i) >= percent) return [];
        _easyTargets[i] = percent;
        return ApplyBuff(MonsterId(i), EasyTargetBuff, double.PositiveInfinity, now, use.SkillId, values: [percent]);
    }

    // A projectile attack hit takes it.
    private IEnumerable<byte[]> TakeEasyTarget(int i, AttackUse? use, bool flew)
    {
        if (!flew || use?.Gem.Effect.Is("Attack") != true || !_easyTargets.Remove(i, out _hitEasyTarget)) return [];
        return RemoveBuff(MonsterId(i), EasyTargetBuff);
    }

    // ---- what the supports of a mark do to the marked (Mark for Death, Mark of Siphoning) ----

    private int MarkedStat(int i, string stat, double now) => DebuffsOn(i, now).Where(d => d.Kind == Poe2SkillKinds.Kind.Mark)
        .Sum(d => SocketedSkill(d.EffectId) is uint mark ? GemModifiers(mark).Stat(stat) : 0);

    // ---- Slow Potency ----

    // "Debuffs inflicted with Supported Skills have {0}% increased Slow Magnitude", with the player's own.
    private double SlowMagnitude(AttackUse use) => SlowMagnitude(use.Modifiers, OfHazard(use.FlagsOf(0), use.Modifiers));

    private double SlowMagnitude(SkillModifiers m, bool hazard = false) =>
        Math.Max(0, 1 + (m.Stat("base_debuff_slow_magnitude_+%") + PassiveStatBag().GetValueOrDefault("base_debuff_slow_magnitude_+%")
            + PassiveStatBag().GetValueOrDefault("debuff_slow_magnitude_+%")
            + (hazard || m.SkillTypes.Contains("TriggeredByTrap") ? PassiveStatBag().GetValueOrDefault(HazardSlow) : 0)) / 100.0);

    // ---- Intense Agony ----

    private bool AtFullLife(int i) => _monsterLife[i] >= SpellMaximumLife(i) || CountsAsFullLife(i);

    // "Damage over time with non-Ailment Debuffs inflicted on full-life enemies by Supported Skills deal {0}% more damage".
    private double AgonyMore(SpellCast c, bool fullLife) => fullLife
        ? 1 + ModifiersOf(c.Cast).Stat("support_chaotic_assassination_damage_over_time_+%_final_against_full_life_enemies") / 100.0 : 1;

    // ---- Drain Ailments ----

    // "Supported Skills Consume all Ailments of a random type on the target when inflicting damage over time Debuffs, causing the Debuff
    // to deal {0}% more damage if any Ailments were consumed". A use of the skill that inflicts again takes another.
    private double DrainedAilmentMore(SpellCast c, SpellPayload part, int i, double now, List<byte[]> sent)
    {
        if (part.Dot.Count == 0 || ModifiersOf(c.Cast).Stat("support_drained_ailment_damage_over_time_+%_final_if_ailment_consumed") is not (not 0 and var more)) return 1;
        var a = SpellAilmentOf(i);
        bool Dot(string key) => _spellDots.Any(d => d.Monster == i && now < d.Until && (d.Key == key || d.Key.StartsWith(key + ":", StringComparison.Ordinal)));
        List<AilmentPoe2> on = [];
        if (Dot("ignite")) on.Add(AilmentPoe2.Ignite);
        if (Dot("poison") || Dot("plague")) on.Add(AilmentPoe2.Poison);
        if (Dot("bleeding")) on.Add(AilmentPoe2.Bleed);
        if (now < a.ShockUntil) on.Add(AilmentPoe2.Shock);
        if (now < a.ChillUntil) on.Add(AilmentPoe2.Chill);
        if (IsMonsterFrozen(i, now)) on.Add(AilmentPoe2.Freeze);
        if (now < _electrocutedUntil.GetValueOrDefault(i)) on.Add(AilmentPoe2.Electrocute);
        if (on.Count == 0) return 1;
        void End(string buff, params string[] keys)
        {
            _spellDots.RemoveAll(d => d.Monster == i && keys.Any(k => d.Key == k || d.Key.StartsWith(k + ":", StringComparison.Ordinal)));
            sent.AddRange(HideBuff(MonsterId(i), buff, now));
        }
        switch (on[AilmentRandom.Next(on.Count)])
        {
            case AilmentPoe2.Ignite: sent.AddRange(ConsumeAilment(i, InfusionPoe2.Fire, now)); break;
            case AilmentPoe2.Shock: sent.AddRange(ConsumeAilment(i, InfusionPoe2.Lightning, now)); break;
            case AilmentPoe2.Freeze: sent.AddRange(EndFreeze(i, now)); break;
            case AilmentPoe2.Poison: End("poison", "poison", "plague"); break;
            case AilmentPoe2.Bleed: End("bleeding", "bleeding"); break;
            case AilmentPoe2.Chill: a.ChillUntil = now; End("chilled"); break;
            case AilmentPoe2.Electrocute:
                var s = _monsterStates[i];
                double until = _electrocutedUntil[i];
                _electrocutedUntil[i] = now;
                if (s.FreeAt == until) s.FreeAt = now;
                if (s.NextDecision == until) s.NextDecision = now;
                break;
        }
        return 1 + more / 100.0;
    }
}
