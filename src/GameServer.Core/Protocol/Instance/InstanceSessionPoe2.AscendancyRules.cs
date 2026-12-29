using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Rules that one ascendancy node brings (Agents/docs/poe2-passive-tree.md, "Ascendancy nodes with a rule of their own"):
/// Inevitable Critical Hits, Adaptations, Concentration, Eldritch Empowerment's sacrifice, Mountain's Teachings and the
/// life recovery by missing life. The texts are the client's (KeywordPopups).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // ---- Oracle, Forced Outcome ----

    private const string Inevitable = "oracle_hits_eventually_crit_with_critical_strike_multiplier_+%_final_per_failed_roll";

    // "Hits which could potentially be a Critical Hit but do not roll one will re-roll until they succeed. Hits have 50% less
    // Critical Damage Bonus for each time": whether a hit whose roll came out as `critical` is one, and the share of its bonus.
    // The number of failures is drawn at once. That the 50 % multiply for each time is inferred: "less" does so everywhere else.
    private (bool Critical, double Bonus) Inevitably(bool critical, double chance)
    {
        if (critical || chance <= 0 || _hitBy is not null || BagStat(Inevitable) is not (var less and not 0) || BagStat("critical_strike_chance_cannot_be_rerolled") != 0)
            return (critical, 1);
        int failed = chance >= 100 ? 1 : 1 + (int)Math.Min(1000, Math.Log(1 - CombatRandom.NextDouble()) / Math.Log(1 - chance / 100));
        return (true, Math.Pow(Math.Max(0, 1 + less / 100.0), failed));
    }

    // ---- Shaman, Reactive Growth and Avatar of Evolution ----

    private static readonly Dictionary<Poe2DamageType, string> AdaptationBuffs = new()
    {
        [Poe2DamageType.Fire] = "fire_adaptation", [Poe2DamageType.Cold] = "cold_adaptation", [Poe2DamageType.Lightning] = "lightning_adaptation",
    };

    // In the order gained. One more than the most replaces the oldest (inferred: "you can have 3 Adaptations at a time").
    private readonly List<(Poe2DamageType Type, double Until)> _adaptations = [];

    /// <summary>The Adaptations of the player to a damage type.</summary>
    internal int Adaptations(Poe2DamageType type, double now) { lock (_lock) return _adaptations.Count(a => a.Type == type && now < a.Until); }

    // The client's 0x142774689: 100 + per Adaptation × their number, the node's own "less" a factor beside it; doubled by
    // double_adaptation_effect.
    private double AdaptedTaken(IReadOnlyDictionary<string, int> s, Poe2DamageType type, double now)
    {
        if (!Poe2PassiveStats.Enabled || !AdaptationBuffs.ContainsKey(type)) return 1;
        int each = S(s, "ascendancy_druid_shaman_elemental_damage_taken_+%_final_per_matching_adaptation") * (S(s, "double_adaptation_effect") != 0 ? 2 : 1);
        return AdaptedNode(s, type)
            * Math.Max(0, 1 + each * _adaptations.Count(a => a.Type == type && now < a.Until) / 100.0);
    }

    // Reactive Growth's own less elemental damage, of hits and over time.
    private static double AdaptedNode(IReadOnlyDictionary<string, int> s, Poe2DamageType type) =>
        !Poe2PassiveStats.Enabled || !AdaptationBuffs.ContainsKey(type) ? 1 : Math.Max(0, 1 + S(s, "ascendancy_shaman_reactive_growth_elemental_damage_taken_+%_final") / 100.0);

    // "Adapt to the highest Elemental Damage Type of each Hit you take", for the hits after this one.
    private void Adapt(IReadOnlyDictionary<string, int> s, IReadOnlyList<(Poe2DamageType Type, int Amount)> parts, double now)
    {
        if (!Poe2PassiveStats.Enabled || S(s, "gain_X_adaptation_matching_type_when_hit_by_elemental_damage") is not (var gained and > 0)) return;
        var elements = parts.Where(p => p.Amount > 0 && AdaptationBuffs.ContainsKey(p.Type)).ToList();
        if (elements.Count == 0) return;
        double seconds = S(s, "adaptation_duration_ms") is > 0 and var ms ? ms / 1000.0 : double.PositiveInfinity;
        _adaptations.RemoveAll(a => a.Until <= now);
        var type = elements.MaxBy(p => p.Amount).Type;
        for (int k = 0; k < gained; k++) _adaptations.Add((type, now + seconds));
        while (_adaptations.Count > Math.Max(0, S(s, "base_max_adaptations"))) _adaptations.RemoveAt(0);
    }

    // ---- Witchhunter, Witchbane and No Mercy ----

    private readonly Dictionary<int, (double Lost, double At)> _concentration = [];

    /// <summary>The share (0 to 1) of its Concentration the i-th monster has lost: broken by the damage of the player's hits, "Enemies
    /// regain 10% of Concentration every second if they haven't lost Concentration in the past 5 seconds".</summary>
    internal double MissingConcentration(int i, double now)
    {
        lock (_lock)
        {
            double most = (double)SpellMaximumLife(i) * BagStat("%_maximum_life_as_focus") / 100;
            if (most <= 0 || !_concentration.TryGetValue(i, out var c)) return 0;
            double back = Math.Max(0, now - c.At - BagStat("focus_decay_delay_ms") / 1000.0) * BagStat("focus_decay_%_per_minute") / 60 / 100;
            return Math.Clamp(c.Lost / most - back, 0, 1);
        }
    }

    private void BreakConcentration(int i, int damage, double now)
    {
        if (damage <= 0 || BagStat("drain_focus_%_of_damage_dealt_on_hit") is not (var share and > 0)) return;
        double most = (double)SpellMaximumLife(i) * BagStat("%_maximum_life_as_focus") / 100;
        _concentration[i] = (Math.Min(most, MissingConcentration(i, now) * most + damage * (double)share / 100), now);
    }

    // "Deal up to {0}% more Damage to Enemies based on their missing Concentration": its share of it.
    private double ConcentrationMore(int i, double now) => 1 + BagStat("witchhunter_up_to_damage_+%_final_against_targets_with_missing_focus") * MissingConcentration(i, now) / 100;

    // "scaling down to 50% less Cooldown Recovery Rate when Concentration is 0%". Taken when a cooldown begins, not while it runs.
    private double ConcentrationCooldown(int i, double now) => 1 / (1 - 0.5 * MissingConcentration(i, now));

    // ---- Lich, Eldritch Empowerment ----

    // "Sacrifice {0}% of maximum Energy Shield when you Cast a Spell; Spells for which this Sacrifice was fully made deal {1}% more
    // Damage": of every spell, a curse too, and less energy shield than the share is given for nothing. The more is one of all the spell's
    // damage (combined_all_damage_+%_final, 0x1426ce5b5), so of its damage over time as well. No damage taken, and the
    // recharge goes on (sacrificing_energy_shield_does_not_interrupt_recharge).
    private SkillCastPoe2 SacrificeShield(SkillCastPoe2 cast, double now, List<byte[]> sent)
    {
        if (cast.Triggered || !cast.Is("Spell")) return cast;
        double more = SacrificeShield(now, sent);
        return more == 1 ? cast : cast with { DamageMore = cast.DamageMore * more, MoreBeforeSupports = cast.MoreBeforeSupports * more };
    }

    // A minion's raise that is a spell; the minions' own damage is not the spell's.
    private List<byte[]> SacrificedFor(uint skillId, double now)
    {
        var sent = new List<byte[]>();
        if (GemOf(skillId)?.Gem.Effect.Is("Spell") == true) SacrificeShield(now, sent);
        return sent;
    }

    // One spell's sacrifice: what its damage is multiplied by.
    private double SacrificeShield(double now, List<byte[]> sent)
    {
        if (_playerEnergyShield <= 0 || BagStat("spells_sacrifice_%_of_your_energy_shield") is not (var share and > 0)) return 1;
        int whole = _maximumEnergyShield * share / 100, lost = Math.Min(_playerEnergyShield, whole);
        if (lost <= 0) return 1;
        _playerEnergyShield -= lost;
        if (BagStat("sacrificing_energy_shield_does_not_interrupt_recharge") == 0) _lastHitAt = now;
        sent.Add(InstanceCombatPoe2.LifeUpdate(PlayerId, _playerEnergyShield, InstanceCombatPoe2.EnergyShieldPool));
        return lost < whole ? 1 : 1 + BagStat("ascendancy_lich_spell_damage_+%_final_when_sacrificing_energy_shield") / 100.0;
    }

    // ---- Martial Artist, Way of the Mountain ----

    private const string StoneSkinBuff = "stone_skin";
    private (int Stacks, double Until) _stoneSkin;

    /// <summary>The player's Mountain's Teachings.</summary>
    internal int MountainsTeachings(double now) { lock (_lock) return now < _stoneSkin.Until ? _stoneSkin.Stacks : 0; }

    private double Teaching(string stat, double now) => now < _stoneSkin.Until ? BagStat(stat) : 0;

    // "Attacks you use yourself ... deal 15% more damage", with any amount of them.
    private double MountainAttackMore(double now) => 1 + Teaching("stone_skin_grants_attack_damage_+%_final_you_use_yourself", now) / 100;

    // "50% more Stun Threshold".
    private double MountainThresholdMore(double now) => 1 + Teaching("stone_skin_grants_stun_threshold_+%_final", now) / 100;

    // "Enemy Hits you take that would deal damage less than or equal to 30% of your maximum Life (after mitigation ..., but before other
    // modifiers to damage taken) deal 40% less damage".
    private double MountainTaken(int mitigated, double now) =>
        mitigated <= _maximumLife * Teaching("stone_skin_grants_damage_reduction_life_threshold_%", now) / 100 ? 1 + Teaching("stone_skin_grants_damage_taken_+%_final", now) / 100 : 1;

    // "{0}% Surpassing chance per enemy Power to gain Mountain's Teachings on Immobilising an enemy"; "All Mountain's Teachings are
    // lost if you go 20 seconds without gaining any".
    private IEnumerable<byte[]> OnImmobilised(int i, double now)
    {
        if (_hitBy is not null || _allysStun || BagStat("chance_%_to_gain_one_stone_skin_stack_on_immobilising") is not (var chance and > 0)) return [];
        double sum = chance * PowerOf(i) / 100;
        int gained = (int)sum + (sum % 1 > 0 && CombatRandom.NextDouble() < sum % 1 ? 1 : 0);
        if (gained == 0) return [];
        double seconds = BagStat("stone_skin_duration_ms") / 1000.0;
        _stoneSkin = (Math.Min(BagStat("stone_skin_maximum_stacks"), MountainsTeachings(now) + gained), now + seconds);
        return ApplyBuff(PlayerId, StoneSkinBuff, seconds, now, stacks: _stoneSkin.Stacks, real: true);
    }

    // When the player last fired an attack's projectile (DecideTotem asks for it).
    private double _firedAt = double.NegativeInfinity;

    // ---- Life recovery ----

    // Wildwood Persistence, "{0}% increased Life Recovery rate per 5% missing Unreserved Life", whole steps (0x14264cea8).
    private double LifeRecoveryRate(IReadOnlyDictionary<string, int> s) => Poe2PassiveStats.LifeRecoveryRate(s,
        BagStat("life_recovery_rate_+%_per_5%_missing_life") is not (var step and not 0) || LifeKept() is not (var most and > 0) ? 0
            : step * (int)(100L * Math.Max(0, most - _playerLife) / most / 5));

    // ---- States that change with time ----

    private IEnumerable<byte[]> AscendancyRulesTick(double now) => [.. WeaknessTick(now), .. SandsOfTimeTick(now), .. UnravellingTick(now), .. JadeTick(now), .. DemonTick(now), .. FlamesTick(now), .. MeditationTick(now), .. SurgeTick(now), .. CovenantTick(now)];

    // Chronomancer, Quicksand Hourglass: KeywordPopups Chronobuff, "60% increased Skill Speed, scaling down to 1% over 10 seconds, at
    // which point it will then scale back up to 60%. It also grants 1% increased Area of Effect, scaling up to 60% over 10 seconds, ...".
    private const string SandsSpeedBuff = "chronomancer_cast_speed", SandsAreaBuff = "chronomancer_area_of_effect";
    private const double SandsSeconds = 10;
    private double _sandsFrom = double.NaN;

    private IEnumerable<byte[]> SandsOfTimeTick(double now)
    {
        bool speeds = BagStat("chronomancer_grant_cast_speed_+%") != 0 && _playerLife > 0, widens = BagStat("chronomancer_grant_area_of_effect_+%") != 0 && _playerLife > 0;
        if (!speeds && !widens)
        {
            if (double.IsNaN(_sandsFrom)) return [];
            _sandsFrom = double.NaN;
            return [.. RemoveBuff(PlayerId, SandsSpeedBuff), .. RemoveBuff(PlayerId, SandsAreaBuff), .. GiveSpiritStats(SandsSpeedBuff, now)];
        }
        if (double.IsNaN(_sandsFrom)) _sandsFrom = now;
        double phase = (now - _sandsFrom) % (2 * SandsSeconds) / SandsSeconds, down = Math.Abs(1 - phase);      // 1 at first, 0 after ten seconds
        int speed = 1 + (int)Math.Round(59 * down, MidpointRounding.AwayFromZero), area = 61 - speed;
        List<(string, uint, int)> stats = [];
        if (speeds) stats.Add(("skill_speed_+%", 0x4caau, speed));
        if (widens) stats.Add(("base_skill_area_of_effect_+%", 0x1a9, area));
        var given = GiveSpiritStats(SandsSpeedBuff, now, [.. stats]).ToList();
        if (given.Count == 0 && HasBuff(PlayerId, speeds ? SandsSpeedBuff : SandsAreaBuff, now)) return [];
        return [.. speeds ? ApplyBuff(PlayerId, SandsSpeedBuff, double.PositiveInfinity, now, values: [speed]) : [],
            .. widens ? ApplyBuff(PlayerId, SandsAreaBuff, double.PositiveInfinity, now, values: [area]) : [], .. given];
    }

    // Blood Mage, Whispers of the Flesh, "Targets Cursed by you have at least 15% of Life Reserved": what is reserved cannot be held, so
    // the life falls to the rest when the curse lands (inferred, as is that it does not come back). No monster regenerates life here, so
    // the node's second line has nothing to act on.
    private IEnumerable<byte[]> ReserveCursedLife(int i, double now)
    {
        int percent = BagStat("ascendancy_whispers_of_the_flesh_cursed_enemies_have_at_least_life_reserved_%");
        int most = Math.Max(1, (int)(SpellMaximumLife(i) * (100.0 - percent) / 100)), left = _monsterLife[i];
        if (percent <= 0 || left <= most) return [];
        _monsterLife[i] = Math.Max(1, left - BossAdjustDamage(i, left - most, now));
        return [InstanceCombatPoe2.LifeUpdate(MonsterId(i), _monsterLife[i])];
    }

    // Acolyte of Chayula, Unravelling: "your Chaos Damage randomly either also contributes to Freeze buildup, Flammability and Ignite
    // Magnitudes, or Shock chance - changing which it contributes to every two seconds": always to another one than before.
    internal static readonly (string Buff, string Stat, uint Key)[] UnravellingKinds =
        [("unravelling_ignite", "base_chaos_damage_can_ignite", 0x2debu), ("unravelling_shock", "chaos_damage_can_shock", 0x64du), ("unravelling_freeze", "chaos_damage_can_freeze", 0x1953u)];
    private int _unravelling = -1;
    private double _unravellingUntil;

    private IEnumerable<byte[]> UnravellingTick(double now)
    {
        int ms = _playerLife > 0 ? BagStat("unravelling_cycling_buff_every_x_ms") : 0;
        if (ms <= 0 && _unravelling < 0 || ms > 0 && _unravelling >= 0 && now < _unravellingUntil) return [];
        var ended = _unravelling >= 0 ? RemoveBuff(PlayerId, UnravellingKinds[_unravelling].Buff).ToList() : [];
        if (ms <= 0)
        {
            _unravelling = -1;
            return [.. ended, .. GiveSpiritStats("unravelling", now)];
        }
        _unravelling = _unravelling < 0 ? CombatRandom.Next(UnravellingKinds.Length) : (_unravelling + 1 + CombatRandom.Next(UnravellingKinds.Length - 1)) % UnravellingKinds.Length;
        _unravellingUntil = now + ms / 1000.0;
        var kind = UnravellingKinds[_unravelling];
        return [.. ended, .. ApplyBuff(PlayerId, kind.Buff, double.PositiveInfinity, now), .. GiveSpiritStats("unravelling", now, (kind.Stat, kind.Key, 1))];
    }

    // Warbringer, Jade Heritage: "Gain a stack of Jade every second"; KeywordPopups Jade: "1% additional Physical Damage Reduction per
    // stack. Maximum of 10". Encase in Jade: "You cannot gain Jade stacks while you have Guard".
    private const string JadeBuff = "jade_stacks";
    private int _jade;
    private double _jadeDue = double.NaN;

    /// <summary>The player's Jade.</summary>
    internal int Jade { get { lock (_lock) return _jade; } }

    private IEnumerable<byte[]> JadeTick(double now)
    {
        int ms = _playerLife > 0 ? BagStat("buildup_jade_every_x_ms") : 0;
        if (ms <= 0) { _jadeDue = double.NaN; return _jade == 0 ? [] : SetJade(0, now); }
        if (double.IsNaN(_jadeDue) || PlayerGuard(now) > 0 || _jade >= BagStat("max_jade_stacks")) { _jadeDue = now + ms / 1000.0; return []; }
        if (now < _jadeDue - 1e-9) return [];
        _jadeDue += ms / 1000.0;
        return SetJade(_jade + 1, now);
    }

    private IEnumerable<byte[]> SetJade(int stacks, double now)
    {
        _jade = stacks;
        return stacks == 0 ? [.. RemoveBuff(PlayerId, JadeBuff), .. GiveSpiritStats(JadeBuff, now)]
            : [.. ApplyBuff(PlayerId, JadeBuff, double.PositiveInfinity, now, stacks: stacks),
                .. GiveSpiritStats(JadeBuff, now, ("base_additional_physical_damage_reduction_%", 0x409u, stacks * BagStat("additional_physical_damage_reduction_%_per_jade")))];
    }

    // "Consume all stacks of Jade to grant Guard based off your maximum Life for each Jade consumed", at the end of its cast.
    private IEnumerable<byte[]> EncaseInJade(SkillCastPoe2 cast)
    {
        if (cast.Gem is not { } gem) return [];
        Schedule(cast.Start + cast.Seconds, now =>
        {
            if (_jade == 0 || _playerLife <= 0) return [];
            var own = SkillCooldownPoe2.SkillStats(gem, cast.Level);
            int each = own.GetValueOrDefault("maximum_life_%_damage_absorbed_per_jade_consumed"), jade = _jade;
            double seconds = own.GetValueOrDefault("base_skill_effect_duration") / 1000.0 * ModifiersOf(cast).DurationMultiplier;
            return [.. SetJade(0, now), .. GainGuard((int)((long)_maximumLife * each * jade / 100), seconds, now)];
        });
        return [];
    }
}
