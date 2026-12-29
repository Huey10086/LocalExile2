using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The Spirit gems that change the player's hits and defences while they are on (build 27491293). The numbers are the
/// skill's own (gems.json); which stat of the player's each becomes is in its buff's row (BuffDefinitions).
/// <list type="bullet">
/// <item>Attrition (attrition_reservation): a hit deals 1 % more to a rare or unique monster for each second it has ever
/// been in the presence, up to skill_attrition_presence_max_seconds, and culls it from
/// skill_attrition_culling_strike_at_x_or_more_stacks seconds on. Whole seconds: the skill's stat calls them stacks.</item>
/// <item>Scavenged Plating (scavenged_plating_stack): an enemy's armour fully broken gives 1, 2, 5 or 10 stacks by its
/// rarity (the gem's text), at most scavenged_plating_maximum_stacks_display, for base_skill_effect_duration; each gives more
/// armour and physical thorns. The row's MergeMode is 4, that of the counters (Arctic Armour's stages, the resonances): one
/// buff, whose time a gain starts anew.</item>
/// <item>Alchemist's Boon: charges a minute for every flask (Poe2FlaskRules.ChargesPerMinute reads the player's stat), and a
/// share of what the life flask recovers for each minion in the presence (a minion here has no mana).</item>
/// <item>Arctic Armour (new_new_arctic_armour, stages arctic_armour_stationary_stage): a stage every
/// base_active_skill_buff_stack_gain_frequency_ms up to maximum_number_of_arctic_armour_stationary_stacks; a melee attack
/// that hits the player spends one, at most one per cooldown of the skill, and the skill's cold hit strikes the attacker.</item>
/// <item>Withering Presence: each enemy in the presence is Withered every skill_withering_presence_frequency_ms, for
/// base_skill_effect_duration. Withered (KeywordPopups): 5 % increased damage over time taken, up to 10 at once, more with
/// withered_magnitude_+%; each has its own time (the row's MergeMode 1, as Wind Dancer's and Barkskin's).</item>
/// <item>Overwhelming Presence: enemies in the presence have less stun and ailment threshold (the client's "final" stats);
/// the ailment one also for freeze and electrocution, which are elemental ailments (KeywordPopups).</item>
/// <item>Combat Frenzy: a frenzy charge when the player freezes or electrocutes an enemy (nothing pins here yet), once every
/// skill_combat_frenzy_x_ms_cooldown.</item>
/// <item>Time of Need: every base_cooldown_modifiable_repeat_interval_ms (shorter with cooldown recovery) it gives
/// skill_time_of_need_gain_x_life and takes the elemental ailments and the curses off the player (all of them: inferred from the text's plural).</item>
/// <item>Barkskin (barkskin_buildup): a share of the energy shield an enemy's hit takes becomes armour for
/// base_skill_effect_duration; the gains add up, each with its own time, up to the armour written on the worn items.</item>
/// <item>Charge Regulation: skill speed with frenzy, critical chance with power, more armour, evasion and energy shield with
/// endurance charges (any number of them), and one of each kind goes every consume_frenzy_power_and_endurance_charge_every_x_ms.</item>
/// <item>Trinity: a hit with elemental damage gains Affinity of its highest element and loses some of the two others, up to
/// 100 each; a type that none came of for a while runs out (KeywordPopups Affinity). More elemental damage for each whole 30 of their sum:
/// the client divides by 30 (0x1426cd518), whatever the stat's name says.</item>
/// <item>Elemental Conflux: every base_skill_effect_duration one element at random, with its buff, deals more damage.</item>
/// <item>Iron Ward: stores a share of the physical damage that armour and reductions take off the hits on the player, up to a
/// maximum; its second skill releases it as a physical nova (neither an attack's nor a spell's), larger the fuller it is.</item>
/// <item>Plague Bearer: stores a share of what the player's poisons deal, up to a maximum; its second skill releases it as a
/// physical nova that poisons (Necrotic Poison: no limit, and not stored again).</item>
/// <item>Convalescence: its second skill starts the energy shield's recharge, which nothing interrupts for
/// base_skill_effect_duration or until the shield is full; its cooldown runs from the end of that.</item>
/// <item>Archmage: "Non-Channelling Spells Gain {4}% of Damage as extra Lightning damage for each 100 maximum Mana you have" (whole
/// hundreds: the client's 0x14281dee0) and "cost an additional {8}% of your maximum Mana" (0x14281df90, rounded), which joins the
/// base cost before its multipliers (0x1427cece0).</item>
/// <item>Ghost Dance (ghost_dance_stacks): a Ghost Shroud every base_cooldown_modifiable_repeat_interval_ms, at most
/// ghost_dance_max_stacks; "When Hit, lose a Ghost Shroud. Regenerate Energy Shield equal to {2}% of your Evasion Rating per
/// second if you have lost a Ghost Shroud Recently" (the past 4 seconds).</item>
/// </list>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string AttritionEffect = "AttritionPlayer", ScavengedPlatingEffect = "ScavengedPlatingPlayer", ScavengedPlatingBuff = "scavenged_plating_stack",
        AlchemistsBoonEffect = "AlchemistsBoonPlayer", ArcticArmourEffect = "ArcticArmourPlayer", ArcticArmourStage = "arctic_armour_stationary_stage";

    // What the Spirit gems give the player now, by effect: stats of the player's by Stats Id and client key.
    private readonly SortedDictionary<string, (string Id, uint Key, int Value)[]> _spiritStats = new(StringComparer.Ordinal);

    // A gem's stats from now on (none: it gives nothing); the messages when they differ from before.
    private IEnumerable<byte[]> GiveSpiritStats(string effect, double now, params (string Id, uint Key, int Value)[] stats)
    {
        if ((_spiritStats.GetValueOrDefault(effect) ?? []).SequenceEqual(stats)) return [];
        if (stats.Length == 0) _spiritStats.Remove(effect);
        else _spiritStats[effect] = stats;
        return BuiltUpChanged(now);
    }

    private IEnumerable<byte[]> SpiritBuffsTick(double now)
    {
        AttritionTick(now);
        ChannelTick(now);
        SealTick(now);
        LowManaTick(now);
        return [.. RunningCostTick(now), .. FrenzyTick(now), .. FontTick(now), .. StolenTick(now), .. WindBladeTick(now), .. RodTick(now), .. MovedDistanceTick(now), .. VoltTick(now), .. JoltTick(now), .. SpreadIgniteTick(now), .. AlignmentTick(now), .. BloodRemnantTick(now), .. PerfectionTick(now), .. InfernalLegionTick(now), .. SupportBuffsTick(now), .. PersistentSupportsTick(now), .. MysticismTick(now), .. ScavengedPlatingTick(now),
            .. AlchemistsBoonTick(now), .. ArcticArmourTick(now), .. WitheringPresenceTick(now), .. OverwhelmingPresenceTick(now), .. TellThresholds(now), .. TimeOfNeedTick(now),
            .. BarkskinTick(now), .. ChargeRegulationTick(now), .. TrinityTick(now), .. ElementalConfluxTick(now),
            .. IronWardTick(now), .. PlagueBearerTick(now), .. ConvalescenceTick(now), .. EnergyIconsTick(now), .. HeraldOfBloodTick(now),
            .. ArchmageTick(now), .. AlignFateTick(now), .. GhostDanceTick(now), .. RageGemsTick(now), .. SoulEaterTick(now), .. SceptreAurasTick(now), .. NodeSpiritGemsTick(now), .. BloodBoilTick(now), .. OrdnanceTick(now), .. JaggedEdgeTick(now), .. ImbueTick(now), .. SeethingMetalTick(now), .. GrimFeastTick(), .. DarknessGemsTick(now), .. AlliesTick(now),
            .. ShieldAfterPowerChargeTick(now), .. LeylinesTick(now), .. NeurotoxinTick(now), .. DjinnsTick(now), .. WildspeakerTick(now), .. ConsecratedTick(now), .. SoleraisSunsTick(now), .. GaleTick(now), .. PactTick(now), .. KhatalTick(now), .. MasterworkTick(now), .. ItemBuffsTick(now), .. LocustTick(now), .. QualityGiftsTick(now)];
    }

    // ---- Attrition ----

    // A persistent skill's stats, supports included, while it is on.
    internal Dictionary<string, int>? StatsWhileOn(string effect) =>
        PersistentOn(effect) && SocketedSkill(effect) is uint skill ? SkillStatBag(skill) : null;

    // The seconds each rare or unique monster has ever been in the presence, the skill on or not ("ever_in_presence").
    private readonly Dictionary<uint, double> _presenceSeconds = [];
    private double _attritionFrom = double.NaN;

    private void AttritionTick(double now)
    {
        double passed = double.IsNaN(_attritionFrom) ? 0 : now - _attritionFrom;
        _attritionFrom = now;
        if (passed <= 0 || SocketedSkill(AttritionEffect) is null) return;
        foreach (int i in EnemiesInPresence(now))
            if (_monsters[i].Object.Rarity is MonsterRarity.Rare or MonsterRarity.Unique)
                _presenceSeconds[MonsterId(i)] = _presenceSeconds.GetValueOrDefault(MonsterId(i)) + passed;
    }

    /// <summary>Leaves the i-th monster this much life (tests: Culling Strike).</summary>
    internal void LeaveMonsterLife(int i, int life) { lock (_lock) _monsterLife[i] = life; }

    // Whole seconds; the ticks' rounding must not lose one.
    private int AttritionSeconds(int i) => (int)(_presenceSeconds.GetValueOrDefault(MonsterId(i)) + 1e-6);

    /// <summary>What the player's Spirit gems make of a hit on the i-th monster, by damage type.</summary>
    // `calculated`: the client's calculators made the damage, which take Elemental Conflux's part themselves on 1.0.
    private DamagePoe2 SpiritHitMore(int i, double now, bool calculated = false)
    {
        double all = 1;
        if (StatsWhileOn(AttritionEffect) is { } attrition)
            all += attrition.GetValueOrDefault("skill_attrition_hit_damage_+%_final_vs_rare_or_unique_enemy_per_second_ever_in_presence_up_to_max")
                * Math.Min(AttritionSeconds(i), attrition.GetValueOrDefault("skill_attrition_presence_max_seconds")) / 100.0;
        all *= BloodBoilMore(i);
        all *= AscendancyHitMore(i, now);
        double elemental = all * TrinityMore * UnboundMore(now);
        // Withering Disintegration, "Withered you inflict also increases Chaos Hit Damage Taken".
        double chaos = Keystone(Poe2PassiveStats.WitheringDisintegration) ? all * AlsoTaken(i, now, WitheredTaken(i, now)) : all;
        double fire = Keystone("wither_inflicted_also_does_fire_hits") ? AlsoTaken(i, now, WitheredTaken(i, now)) : 1;
        return DamagePoe2.From(e => AffinityTypes.Contains(e) ? elemental * (e == DamageType.Fire ? fire : 1) * (calculated ? 1 : ConfluxMore(e)) : e == DamageType.Chaos ? chaos : all);
    }

    // After a hit of the player's took the i-th monster from `before`: Attrition's Culling Strike.
    private IEnumerable<byte[]> SpiritAfterHit(int i, int before, double now)
    {
        LifeRemnantOnHit(i, now);
        if (_monsterLife[i] <= 0 || StatsWhileOn(AttritionEffect) is not { } stats) return [];
        int from = stats.GetValueOrDefault("skill_attrition_culling_strike_at_x_or_more_stacks");
        return from > 0 && AttritionSeconds(i) >= from && SkillModifiers.InCullRange((int)_monsters[i].Object.Rarity, before / (double)SpellMaximumLife(i), CullThreshold(i, now))
            ? Cull(i, now) : [];
    }

    // ---- Scavenged Plating ----

    private int _platingStacks;
    private double _platingUntil;

    /// <summary>The stacks of Scavenged Plating.</summary>
    public int ScavengedPlating { get { lock (_lock) return _platingStacks; } }

    // The i-th monster's armour was fully broken.
    private IEnumerable<byte[]> ScavengePlating(int i, double now)
    {
        if (StatsWhileOn(ScavengedPlatingEffect) is not { } stats || SocketedSkill(ScavengedPlatingEffect) is not uint skill) return [];
        int gained = _monsters[i].Object.Rarity switch { MonsterRarity.Normal => 1, MonsterRarity.Magic => 2, MonsterRarity.Rare => 5, _ => 10 };
        _platingStacks = Math.Min(_platingStacks + gained, stats.GetValueOrDefault("scavenged_plating_maximum_stacks_display"));
        double seconds = stats.GetValueOrDefault("base_skill_effect_duration") / 1000.0 * GemModifiers(skill).DurationMultiplier;
        seconds = BuffSeconds(ScavengedPlatingBuff, seconds);
        _platingUntil = now + seconds;
        return [.. ApplyBuff(PlayerId, ScavengedPlatingBuff, seconds, now, skill, stacks: _platingStacks, real: true), .. ScavengedPlatingTick(now)];
    }

    private IEnumerable<byte[]> ScavengedPlatingTick(double now)
    {
        if (_platingStacks == 0) return [];
        if (now < _platingUntil && StatsWhileOn(ScavengedPlatingEffect) is { } stats)
        {
            int Stacked(string id) => _platingStacks * stats.GetValueOrDefault(id);
            return GiveSpiritStats(ScavengedPlatingEffect, now, ("scavenged_plating_armour_+%_final", 0x481au, Stacked("scavenged_plating_armour_+%_final_per_stack")),
                ("thorns_minimum_base_physical_damage", 0x4d26u, Stacked("scavenged_plating_thorns_minimum_physical_damage")),
                ("thorns_maximum_base_physical_damage", 0x4d27u, Stacked("scavenged_plating_thorns_maximum_physical_damage")));
        }
        _platingStacks = 0;
        return [.. RemoveBuff(PlayerId, ScavengedPlatingBuff), .. GiveSpiritStats(ScavengedPlatingEffect, now)];
    }

    // ---- Alchemist's Boon ----

    private IEnumerable<byte[]> AlchemistsBoonTick(double now) => StatsWhileOn(AlchemistsBoonEffect) is { } stats
        ? GiveSpiritStats(AlchemistsBoonEffect, now,
            ("generate_x_charges_for_any_flask_per_minute", 0x4addu, stats.GetValueOrDefault("skill_alchemists_boon_generate_x_charges_for_any_flask_per_minute")),
            (FlaskShareStat, 0x4cdbu, stats.GetValueOrDefault(FlaskShareStat)))
        : GiveSpiritStats(AlchemistsBoonEffect, now);

    private const string FlaskShareStat = "recovery_from_flasks_applies_to_allies_in_presence_%";

    // What a flask recovers for the player's minions of its life: the flask's own share, and Alchemist's Boon's in the presence.
    private List<byte[]> FlaskHealsAllies(byte pool, double recovered, int flaskShare, double now) =>
        pool != InstanceCombatPoe2.LifePool || recovered <= 0 ? []
            : [.. _minions.Where(m => m.TotemRadius <= 0).Select(m => (Minion: m, Percent: flaskShare + PresenceStat(m, FlaskShareStat, now) + (CompanionStat(m, "life_recovery_from_flasks_applies_to_companions") != 0 ? 100 : 0)))
                .Where(m => m.Percent > 0).Select(m => HealAlly(m.Minion, recovered * m.Percent / 100)).OfType<byte[]>()];

    // ---- Arctic Armour ----

    private int _arcticStages;
    private double _nextArcticStage, _arcticReady;

    /// <summary>The stages of Arctic Armour.</summary>
    public int ArcticArmourStages { get { lock (_lock) return _arcticStages; } }

    private IEnumerable<byte[]> ArcticArmourTick(double now)
    {
        if (StatsWhileOn(ArcticArmourEffect) is not { } stats || _playerLife <= 0)
        {
            (int had, _arcticStages, _nextArcticStage) = (_arcticStages, 0, 0);
            return had > 0 ? RemoveBuff(PlayerId, ArcticArmourStage) : [];
        }
        double every = Math.Max(1, stats.GetValueOrDefault("base_active_skill_buff_stack_gain_frequency_ms")) / 1000.0;
        if (_nextArcticStage == 0 || _arcticStages >= stats.GetValueOrDefault("maximum_number_of_arctic_armour_stationary_stacks")) _nextArcticStage = now + every;
        if (now < _nextArcticStage) return [];
        _nextArcticStage += every;
        _arcticStages++;
        return ShowArcticStages(now);
    }

    private IEnumerable<byte[]> ShowArcticStages(double now) => _arcticStages > 0
        ? ApplyBuff(PlayerId, ArcticArmourStage, double.PositiveInfinity, now, SocketedSkill(ArcticArmourEffect) ?? 0, stacks: _arcticStages, inPlace: true)
        : RemoveBuff(PlayerId, ArcticArmourStage);

    // The i-th monster's melee attack hit the player.
    private IEnumerable<byte[]> ArcticArmourBurst(int i, double now)
    {
        if (_arcticStages <= 0 || now < _arcticReady || LastDefence is DefenceOutcome.Evaded or DefenceOutcome.Rolled || _playerLife <= 0 || !MonsterAlive(i)
            || SocketedSkill(ArcticArmourEffect) is not uint skill || SkillSpell(skill, i, now) is not { } spell) return [];
        _arcticStages--;
        _arcticReady = now + spell.Def.CooldownMs / 1000.0;
        return [.. ShowArcticStages(now), .. SpellHit(spell, spell.Def.Main!, i, Walk.Cell(now), now)];
    }

    // The spell of a socketed gem that is not used by hand, at the i-th monster.
    private SpellCast? SkillSpell(uint skillId, int i, double now)
    {
        if (GemOf(skillId) is not { } gem || _player.Skills?.FirstOrDefault(s => s.Id == skillId) is not { } skill) return null;
        var cast = CastOf(skill, gem.Gem.Effect.Id, 0, MonsterId(i), (0, 0), now, repeat: false, null);
        if (cast.Effect is not { } effect || Poe2Spells.Resolve(effect, cast.Combat) is not { Main: not null } def) return null;
        var (more, area) = SpellSupports(cast);
        return new SpellCast(cast, def, more, area);
    }

    // After the i-th monster's melee attack on the player: what strikes back.
    internal IEnumerable<byte[]> StrikeBack(int i, double now) => Retaliate(i, now).Concat(ArcticArmourBurst(i, now));

    // ---- Withered and Withering Presence ----

    /// <summary>KeywordPopups Withered: increased damage over time taken from each, and how many at once.</summary>
    public const int WitheredPercent = 5, MaximumWithered = 10;
    private const string WitheringPresenceEffect = "WitheringPresencePlayer";

    private readonly Dictionary<int, List<double>> _withered = [];   // by monster, when each ends
    private double _nextWither;

    /// <summary>How often the i-th monster is Withered.</summary>
    public int MonsterWithered(int i, double now) { lock (_lock) return _withered.GetValueOrDefault(i)?.Count(until => now < until || WitherLasts(i, now)) ?? 0; }

    // The increased damage over time (percent) the i-th monster takes for its Withered (degen_effect_+%).
    private double WitheredTaken(int i, double now) =>
        MonsterWithered(i, now) * WitheredPercent * (1 + PassiveStatBag().GetValueOrDefault("withered_magnitude_+%") / 100.0);

    // One more on the i-th monster; at the most of them the one that ends first makes room.
    internal IEnumerable<byte[]> Wither(int i, double seconds, uint skillId, double now)
    {
        if (_hitBy is null && WornFlag("wither_never_expires")) seconds = EndlessSeconds;   // "Withered you inflict has infinite Duration"
        if (!_withered.TryGetValue(i, out var ends)) _withered[i] = ends = [];
        if (!WitherLasts(i, now)) ends.RemoveAll(until => now >= until);
        if (ends.Count >= MaximumWithered) ends.Remove(ends.Min());
        ends.Add(now + seconds);
        return ShowWithered(i, skillId, now);
    }

    // The debuff with its count, and again when one of them ends.
    private IEnumerable<byte[]> ShowWithered(int i, uint skillId, double now)
    {
        var ends = _withered[i];
        bool lasts = WitherLasts(i, now);
        if (!lasts) ends.RemoveAll(until => now >= until);
        if (!MonsterAlive(i) || ends.Count == 0) { _withered.Remove(i); return RemoveBuff(MonsterId(i), "withered"); }
        double first = ends.Min();
        if (lasts && first <= now)
        {
            if (_witherWaits.Add(i)) Schedule(now + DotTickSeconds, t => _witherWaits.Remove(i) && _withered.ContainsKey(i) ? ShowWithered(i, skillId, t) : []);
        }
        else Schedule(first, t => _withered.TryGetValue(i, out var now2) && ReferenceEquals(now2, ends) && ends.Min() <= t + 1e-9 ? ShowWithered(i, skillId, t) : []);
        return ApplyBuff(MonsterId(i), "withered", Math.Max(lasts ? 2 * DotTickSeconds : 0, ends.Max() - now), now, skillId, stacks: ends.Count, values: [WitheredPercent]);
    }

    private IEnumerable<byte[]> WitheringPresenceTick(double now)
    {
        if (StatsWhileOn(WitheringPresenceEffect) is not { } stats || SocketedSkill(WitheringPresenceEffect) is not uint skill || _playerLife <= 0) { _nextWither = 0; return []; }
        double every = Math.Max(100, stats.GetValueOrDefault("skill_withering_presence_frequency_ms")) / 1000.0;
        if (_nextWither == 0) _nextWither = now + every;
        if (now < _nextWither) return [];
        _nextWither += every;
        double seconds = stats.GetValueOrDefault("base_skill_effect_duration") / 1000.0 * GemModifiers(skill).DurationMultiplier;
        return [.. EnemiesInPresence(now).SelectMany(i => Wither(i, seconds, skill, now))];
    }

    private List<int> EnemiesInPresence(double now)
    {
        var player = Walk.Look(now);
        double presence = PresenceCells();
        return [.. Enumerable.Range(0, _monsters.Count).Where(i => MonsterAlive(i) && Distance(MonsterCell(i, now), player) <= presence)];
    }

    // ---- Overwhelming Presence ----

    // The factor on a threshold of the i-th monster: "stun" or "ailment".
    private double OverwhelmingFactor(int i, string threshold, double now) =>
        StatsWhileOn("OverwhelmingPresencePlayer") is { } stats && Distance(MonsterCell(i, now), Walk.Look(now)) <= PresenceCells()
            ? 1 + stats.GetValueOrDefault($"skill_overwhelming_pressure_aura_enemy_{threshold}_threshold_+%_final") * (1 + stats.GetValueOrDefault("aura_effect_+%") / 100.0) / 100.0 : 1;

    // stun_threshold_ and ailment_threshold_+%_final_from_overwhelming_presence: the client reckons a monster's stun, freeze and electrocute bars with
    // them (virtual_stun_threshold_+%_final 0x1427f50b0, virtual_ailment_threshold_+%_final 0x142657ee0), and the buff has no values to carry them.
    private static readonly uint StunThresholdOverwhelmed = 0x71c6u, AilmentThresholdOverwhelmed = 0x71c7u;
    private readonly Dictionary<uint, (int Stun, int Ailment)> _thresholdsTold = [];

    private IEnumerable<byte[]> TellThresholds(double now)
    {
        Dictionary<uint, (int Stun, int Ailment)> reached = [];
        if (_playerLife > 0 && StatsWhileOn("OverwhelmingPresencePlayer") is not null)
            foreach (int i in EnemiesInPresence(now))
                reached[MonsterId(i)] = (Percent(i, "stun"), Percent(i, "ailment"));
        foreach (uint id in _thresholdsTold.Keys.Except(reached.Keys).ToList())
        {
            _thresholdsTold.Remove(id);
            yield return InstanceCombatPoe2.StatsUpdate(id, [(StunThresholdOverwhelmed, 0), (AilmentThresholdOverwhelmed, 0)]);
        }
        foreach (var (id, has) in reached)
        {
            if (_thresholdsTold.TryGetValue(id, out var had) && had == has) continue;
            _thresholdsTold[id] = has;
            yield return InstanceCombatPoe2.StatsUpdate(id, [(StunThresholdOverwhelmed, has.Stun), (AilmentThresholdOverwhelmed, has.Ailment)]);
        }

        int Percent(int i, string threshold) => (int)Math.Round((OverwhelmingFactor(i, threshold, now) - 1) * 100);
    }

    // Its buff on the enemies in reach as on the player: one row for both, a debuff by its category (2) and by its text, "Less Stun and
    // Ailment Threshold". That they show it is inferred from these; the factor above is what counts.
    // No client has been sent it on an enemy, so it waits for its own name in Untried; the row on the player is the skill's and stays.
    private const string OverwhelmingAura = "overwhelming_pressure_aura", OverwhelmedEnemies = "overwhelming_pressure_aura_on_enemies";
    private readonly HashSet<uint> _overwhelmed = [];

    private IEnumerable<byte[]> OverwhelmingPresenceTick(double now)
    {
        HashSet<uint> reached = _playerLife > 0 && !UntriedBuffWithheld(OverwhelmedEnemies) && StatsWhileOn("OverwhelmingPresencePlayer") is not null ? [.. EnemiesInPresence(now).Select(MonsterId)] : [];
        if (reached.Count + _overwhelmed.Count == 0) return [];
        // Asked by the buff itself: a monster made anew has lost it.
        List<byte[]> sent = [.. _overwhelmed.Except(reached).SelectMany(id => RemoveBuff(id, OverwhelmingAura)),
            .. reached.Where(id => !HasBuff(id, OverwhelmingAura, now)).SelectMany(id => ApplyBuff(id, OverwhelmingAura, double.PositiveInfinity, now))];
        _overwhelmed.Clear();
        _overwhelmed.UnionWith(reached);
        return sent;
    }

    // ---- Combat Frenzy ----

    private double _combatFrenzyReady;

    // The player froze, electrocuted or pinned an enemy.
    private IEnumerable<byte[]> CombatFrenzyCharge(double now)
    {
        if (_hitBy is not null || now < _combatFrenzyReady || StatsWhileOn("CombatFrenzyPlayer") is not { } stats) return [];
        _combatFrenzyReady = now + stats.GetValueOrDefault("skill_combat_frenzy_x_ms_cooldown") / 1000.0;
        return GainChargesWithStats(ChargeTypePoe2.Frenzy, 1, now, null, stats);
    }

    // ---- Time of Need ----

    private double _nextBlessing;

    private IEnumerable<byte[]> TimeOfNeedTick(double now)
    {
        if (StatsWhileOn("TimeOfNeedPlayer") is not { } stats || _playerLife <= 0) { _nextBlessing = 0; return []; }
        double every = RepeatSeconds(stats);
        if (_nextBlessing == 0) _nextBlessing = now + every;
        if (now < _nextBlessing) return [];
        _nextBlessing += every;
        var sent = new List<byte[]>(RecoverPlayer(InstanceCombatPoe2.LifePool, stats.GetValueOrDefault("skill_time_of_need_gain_x_life")));
        foreach (var ailment in new[] { PlayerAilmentPoe2.Freeze, PlayerAilmentPoe2.Chill, PlayerAilmentPoe2.Shock, PlayerAilmentPoe2.Ignite, PlayerAilmentPoe2.Curse })
            CleansePlayerAilment(ailment, now, sent);
        return sent;
    }

    private const string RecoveryShortensInterval = "cooldown_recovery_modifiers_also_apply_to_repeat_interval";

    // A skill's repeat interval, less with cooldown recovery where the skill has that flag: the player's, the gem's own and its supports' in
    // one sum, as for any cooldown (SkillCooldownPoe2.Of).
    private double RepeatSeconds(Dictionary<string, int> stats, string interval = "base_cooldown_modifiable_repeat_interval_ms", int none = 0) =>
        Math.Max(100, stats.GetValueOrDefault(interval, none)) / 1000.0 / (stats.GetValueOrDefault(RecoveryShortensInterval) == 0 ? 1 : Math.Max(0.01, 1 + (PlayerCooldownRecovery()
            + stats.GetValueOrDefault("base_cooldown_speed_+%") + stats.GetValueOrDefault("support_cooldown_reduction_cooldown_recovery_+%")) / 100.0));

    // ---- Barkskin ----

    private const string BarkskinEffect = "BarkskinPlayer";
    private readonly List<(double Until, int Armour)> _bark = [];
    private int _barkShown;

    // An enemy's hit took this much energy shield.
    private IEnumerable<byte[]> GrowBark(int shield, double now)
    {
        if (StatsWhileOn(BarkskinEffect) is not { } stats || SocketedSkill(BarkskinEffect) is not uint skill) return [];
        double seconds = stats.GetValueOrDefault("base_skill_effect_duration") / 1000.0 * GemModifiers(skill).DurationMultiplier;
        _bark.Add((now + BuffSeconds(BarkskinBuff, seconds), shield * stats.GetValueOrDefault("barkskin_armour_to_gain_as_%_of_energy_shield_lost_to_enemy_hits") / 100));
        return BarkskinTick(now);
    }

    private IEnumerable<byte[]> BarkskinTick(double now)
    {
        if (_bark.Count == 0) return [];
        if (_playerLife <= 0 || StatsWhileOn(BarkskinEffect) is null) _bark.Clear();
        _bark.RemoveAll(b => now >= b.Until);
        int armour = Math.Min(_bark.Sum(b => b.Armour), WornItemArmour());
        if (armour == _barkShown && _bark.Count > 0) return [];
        _barkShown = armour;
        return armour <= 0 ? [.. RemoveBuff(PlayerId, BarkskinBuff), .. GiveSpiritStats(BarkskinEffect, now)]
            : [.. ApplyBuff(PlayerId, BarkskinBuff, _bark.Max(b => b.Until) - now, now, SocketedSkill(BarkskinEffect) ?? 0, values: [armour], real: true),
                .. GiveSpiritStats(BarkskinEffect, now, (BarkskinArmourStat, 0x5f9eu, armour))];
    }

    private const string BarkskinBuff = "barkskin_buildup", BarkskinArmourStat = "barkskin_base_armour_+";

    // KeywordPopups ItemArmour: "the exact value listed on the item".
    private int WornItemArmour() => ActiveRows.Sum(row => Equipment[row].Items.FirstOrDefault() is { } worn
        && _itemTypesByHash.GetValueOrDefault(worn.Item.TypeHash) is { } type ? Poe2ItemProperties.Defences(worn.Item, type, _modTable, Poe2Uniques.Current, _itemTypesByHash).Armour : 0);

    // ---- Charge Regulation ----

    private const string ChargeRegulationEffect = "ChargeRegulationPlayer", DefencesWithEndurance = "armour_evasion_energy_shield_+%_final_with_endurance_charges";
    private double _nextRegulation;

    private IEnumerable<byte[]> ChargeRegulationTick(double now)
    {
        if (StatsWhileOn(ChargeRegulationEffect) is not { } stats) { _nextRegulation = 0; return GiveSpiritStats(ChargeRegulationEffect, now); }
        double every = Math.Max(100, stats.GetValueOrDefault("consume_frenzy_power_and_endurance_charge_every_x_ms")) / 1000.0;
        if (_nextRegulation == 0) _nextRegulation = now + every;
        var sent = new List<byte[]>();
        if (now >= _nextRegulation)
        {
            _nextRegulation += every;
            foreach (var type in new[] { ChargeTypePoe2.Frenzy, ChargeTypePoe2.Power, ChargeTypePoe2.Endurance }) sent.AddRange(ConsumeCharges(type, 1, now, out _, stats.GetValueOrDefault(KeepsCharges)));
        }
        var given = new List<(string, uint, int)>();
        void With(ChargeTypePoe2 type, string id, uint key, string from) { if (_charges.Count(type, now) > 0) given.Add((id, key, stats.GetValueOrDefault(from))); }
        With(ChargeTypePoe2.Frenzy, "skill_speed_+%", 19626u, "charge_mastery_skill_speed_+%_with_frenzy_charges");
        With(ChargeTypePoe2.Power, "critical_strike_chance_+%", 544, "charge_mastery_crit_chance_+%_with_power_charges");
        With(ChargeTypePoe2.Endurance, DefencesWithEndurance, 0x4dd8u, "charge_mastery_" + DefencesWithEndurance);
        return [.. sent, .. GiveSpiritStats(ChargeRegulationEffect, now, [.. given])];
    }

    // ---- Trinity ----

    /// <summary>The most Affinity of a type, and how much of any type counts once.</summary>
    public const int MaximumAffinity = 100, AffinityStep = 30;
    internal const string TrinityEffect = "TrinityPlayer";
    internal static readonly DamageType[] AffinityTypes = [DamageType.Fire, DamageType.Cold, DamageType.Lightning];
    internal readonly double[] _affinity = new double[3];
    internal readonly double[] _affinityGained = new double[3];   // when each type last came
    private double _affinityAt;
    private int _affinityShown;

    /// <summary>The player's fire, cold and lightning Affinity.</summary>
    public (int Fire, int Cold, int Lightning) Affinity { get { lock (_lock) return ((int)_affinity[0], (int)_affinity[1], (int)_affinity[2]); } }

    private int AffinitySteps => TotalAffinity / AffinityStep;
    private int TotalAffinity => (int)_affinity[0] + (int)_affinity[1] + (int)_affinity[2];

    // The gem's quality: "increased Skill Speed while total Affinity at least 250" (the client compares the sum of the three too, 0x14280272e).
    private const int SpeedAffinity = 250;
    private bool _affinitySpeed;

    // A hit of the player's dealt this much of each type.
    private void GainAffinity(DamagePoe2 dealt, double now)
    {
        if (StatsWhileOn(TrinityEffect) is not { } stats) return;
        var highest = AffinityTypes.MaxBy(t => dealt[t]);
        if (dealt[highest] <= 0) return;
        _affinityGained[Array.IndexOf(AffinityTypes, highest)] = now;
        for (int k = 0; k < 3; k++)
            _affinity[k] = Math.Clamp(_affinity[k] + (AffinityTypes[k] == highest ? stats.GetValueOrDefault("trinity_resonance_to_grant") : -stats.GetValueOrDefault("trinity_loss_per_hit")), 0, MaximumAffinity);
    }

    internal IEnumerable<byte[]> TrinityTick(double now)
    {
        double passed = now - _affinityAt;
        _affinityAt = now;
        if (StatsWhileOn(TrinityEffect) is not { } stats || _playerLife <= 0)
        {
            Array.Clear(_affinity);
            (_affinityShown, _affinitySpeed) = (0, false);
            return GiveSpiritStats(TrinityEffect, now);
        }
        for (int k = 0; k < 3; k++)
            if (now > _affinityGained[k] + stats.GetValueOrDefault("trinity_resonance_decay_delay_ms") / 1000.0) _affinity[k] = Math.Max(0, _affinity[k] - passed * stats.GetValueOrDefault("trinity_resonance_loss_per_second"));
        // The client's sheet hears of it when the bonus changes, not of every hit.
        bool fast = TotalAffinity >= SpeedAffinity;
        if (AffinitySteps == _affinityShown && fast == _affinitySpeed) return [];
        (_affinityShown, _affinitySpeed) = (AffinitySteps, fast);
        return GiveSpiritStats(TrinityEffect, now, ("fire_resonance", 0x2f60u, (int)_affinity[0]), ("cold_resonance", 0x2f61u, (int)_affinity[1]),
            ("lightning_resonance", 0x2f62u, (int)_affinity[2]), ("elemental_damage_+%_final_per_50_resonance", 0x51c1u, stats.GetValueOrDefault("trinity_damage_+%_final_to_grant_per_50_resonance")),
            ("skill_speed_+%", 19626u, fast ? stats.GetValueOrDefault("trinity_skill_speed_+%_while_all_resonance_is_at_least_250_to_grant") : 0));
    }

    private double TrinityMore => StatsWhileOn(TrinityEffect) is { } stats
        ? 1 + AffinitySteps * stats.GetValueOrDefault("trinity_damage_+%_final_to_grant_per_50_resonance") / 100.0 : 1;

    // ---- Archmage ----

    private const string ArchmageEffect = "ArchmagePlayer";

    private IEnumerable<byte[]> ArchmageTick(double now) => StatsWhileOn(ArchmageEffect) is { } stats
        ? GiveSpiritStats(ArchmageEffect, now,
            (ArchmageGain, 0x4cebu, _maximumMana / 100 * stats.GetValueOrDefault("archmage_all_damage_%_to_gain_as_lightning_to_grant_to_non_channelling_spells_per_100_max_mana")),
            (Poe2PassiveStats.SpellCostAdded, 0x4cf8u, (int)(_maximumMana * stats.GetValueOrDefault("archmage_max_mana_permyriad_to_add_to_non_channelled_spell_mana_cost") / 10000f + 0.5f)))
        : GiveSpiritStats(ArchmageEffect, now);

    private const string ArchmageGain = "non_skill_base_all_damage_%_to_gain_as_lightning_with_non_channelling_spells";

    // ---- Ghost Dance ----


    private const string GhostDanceEffect = "GhostDancePlayer", GhostShroudBuff = "ghost_dance_stacks", GhostShroudLostBuff = "ghost_dance_shroud_lost_recently";
    private int _ghostShrouds;
    private double _nextGhostShroud, _ghostShroudLostUntil, _ghostRegenFrom, _ghostRegenDue;

    /// <summary>The Ghost Shrouds the player has.</summary>
    public int GhostShrouds { get { lock (_lock) return _ghostShrouds; } }

    private IEnumerable<byte[]> GhostDanceTick(double now)
    {
        var sent = new List<byte[]>();
        if (StatsWhileOn(GhostDanceEffect) is not { } stats || _playerLife <= 0)
        {
            if (_ghostShrouds > 0) sent.AddRange(RemoveBuff(PlayerId, GhostShroudBuff));
            if (_ghostShroudLostUntil > 0) sent.AddRange(RemoveBuff(PlayerId, GhostShroudLostBuff));
            (_ghostShrouds, _nextGhostShroud, _ghostShroudLostUntil, _ghostRegenDue) = (0, 0, 0, 0);
            return sent;
        }
        double until = Math.Min(now, _ghostShroudLostUntil);
        if (until > _ghostRegenFrom && _playerEnergyShield < _maximumEnergyShield && !Keystone(ScarredFaith))
        {
            _ghostRegenDue += (until - _ghostRegenFrom) * PlayerEvasion(now) / 6000
                * stats.GetValueOrDefault("skill_base_ghost_dance_grants_%_evasion_as_es_regeneration_per_minute_if_have_lost_ghost_dance_shroud_recently");
            int whole = (int)_ghostRegenDue;
            _ghostRegenDue -= whole;
            if (whole > 0)
            {
                _playerEnergyShield = Math.Min(_maximumEnergyShield, _playerEnergyShield + whole);
                sent.Add(InstanceCombatPoe2.LifeUpdate(PlayerId, _playerEnergyShield, InstanceCombatPoe2.EnergyShieldPool));
            }
        }
        _ghostRegenFrom = now;
        double every = RepeatSeconds(stats);
        if (_nextGhostShroud == 0 || _ghostShrouds >= stats.GetValueOrDefault("ghost_dance_max_stacks")) _nextGhostShroud = now + every;
        if (now < _nextGhostShroud) return sent;
        _nextGhostShroud += every;
        _ghostShrouds++;
        sent.AddRange(ApplyBuff(PlayerId, GhostShroudBuff, double.PositiveInfinity, now, SocketedSkill(GhostDanceEffect) ?? 0, stacks: _ghostShrouds));
        return sent;
    }

    // The player was Hit.
    private IEnumerable<byte[]> LoseGhostShroud(double now)
    {
        if (_ghostShrouds <= 0) return [];
        _ghostShrouds--;
        if (now >= _ghostShroudLostUntil) (_ghostRegenFrom, _ghostRegenDue) = (now, 0);
        _ghostShroudLostUntil = now + RecentlySeconds;
        uint skill = SocketedSkill(GhostDanceEffect) ?? 0;
        return [.. _ghostShrouds == 0 ? RemoveBuff(PlayerId, GhostShroudBuff) : ApplyBuff(PlayerId, GhostShroudBuff, double.PositiveInfinity, now, skill, stacks: _ghostShrouds),
            .. ApplyBuff(PlayerId, GhostShroudLostBuff, RecentlySeconds, now, skill)];
    }

    // ---- Elemental Conflux ----

    private const string ElementalConfluxEffect = "ElementalConfluxPlayer";
    private DamageType? _conflux;
    private double _confluxUntil;

    /// <summary>The element Elemental Conflux strengthens now.</summary>
    public DamageType? ElementalConflux { get { lock (_lock) return _conflux; } }

    private static string ConfluxBuff(DamageType type) => $"elemental_conflux_active_{type.ToString().ToLowerInvariant()}";

    private IEnumerable<byte[]> ElementalConfluxTick(double now)
    {
        var stats = _playerLife > 0 ? StatsWhileOn(ElementalConfluxEffect) : null;
        if (stats is null && _conflux is null || stats is not null && _conflux is not null && now < _confluxUntil) return [];
        var sent = new List<byte[]>();
        if (_conflux is { } last) sent.AddRange(RemoveBuff(PlayerId, ConfluxBuff(last)));
        _conflux = null;
        if (stats is null || SocketedSkill(ElementalConfluxEffect) is not uint skill) return [.. sent, .. GiveSpiritStats(ElementalConfluxEffect, now)];
        var next = AffinityTypes[_random.Next(3)];   // "the same Element can be affected multiple times in succession"
        double seconds = Math.Max(0.1, stats.GetValueOrDefault("base_skill_effect_duration") / 1000.0 * GemModifiers(skill).DurationMultiplier);
        seconds = BuffSeconds(ConfluxBuff(next), seconds);
        (_conflux, _confluxUntil) = (next, now + seconds);
        uint key = next switch { DamageType.Fire => 0x4c39u, DamageType.Lightning => 0x4c3au, _ => 0x4c3bu };
        return [.. sent, .. ApplyBuff(PlayerId, ConfluxBuff(next), seconds, now, skill, real: true), .. GiveSpiritStats(ElementalConfluxEffect, now,
            ("skill_elemental_conflux_has_reservation", 0x4c3du, 1), ($"skill_elemental_conflux_{next.ToString().ToLowerInvariant()}_damage_+%_final", key, ConfluxPercent(stats)))];
    }

    private static int ConfluxPercent(Dictionary<string, int> stats) => stats.GetValueOrDefault("skill_elemental_conflux_active_element_damage_+%_final");

    private double ConfluxMore(DamageType type) =>
        _conflux == type && StatsWhileOn(ElementalConfluxEffect) is { } stats ? 1 + ConfluxPercent(stats) / 100.0 : 1;

    // ---- Iron Ward ----

    private const string IronWardEffect = "IronWardPlayer";
    private const string IronWardBuff = "warding_steel_buff", IronWardGain = "warding_steel_gains_%_of_damage_from_mitigated_physical_damage";
    internal double _ironWard;
    private (int Percent, int Most)? _ironWardShown;
    internal int IronWardMost => MostStored(IronWardEffect, "warding_steel_maximum_stored_mitigated_physical_damage");

    /// <summary>The damage Iron Ward has stored.</summary>
    public int IronWardStored { get { lock (_lock) return (int)_ironWard; } }

    // A hit on the player lost this much physical damage to its armour and damage reductions.
    private void StoreInIronWard(int prevented)
    {
        if (prevented <= 0 || StatsWhileOn(IronWardEffect) is not { } stats) return;
        _ironWard = Math.Min(stats.GetValueOrDefault("warding_steel_maximum_stored_mitigated_physical_damage"),
            _ironWard + prevented * stats.GetValueOrDefault("warding_steel_gains_%_of_damage_from_mitigated_physical_damage") / 100.0);
    }

    internal IEnumerable<byte[]> IronWardTick(double now)
    {
        if (_ironWard > 0 && (_playerLife <= 0 || StatsWhileOn(IronWardEffect) is null)) _ironWard = 0;
        return ShowStore(IronWardBuff, ref _ironWardShown, _ironWard, IronWardMost, now, StatsWhileOn(IronWardEffect)?.GetValueOrDefault(IronWardGain) ?? 0);
    }

    private IEnumerable<byte[]> ReleaseIronWard(SkillCastPoe2 cast, double now)
    {
        double stored = _ironWard;
        _ironWard = 0;
        return StoredNova(cast, stored, StatsWhileOn(IronWardEffect)?.GetValueOrDefault("warding_steel_maximum_stored_mitigated_physical_damage") ?? 0,
            "warding_steel_area_of_effect_+%_final_per_charge_%", now);
    }

    // The most a skill that is on stores; 0 when it is off or the player is dead.
    private int MostStored(string effect, string stat) => _playerLife > 0 && StatsWhileOn(effect) is { } stats ? stats.GetValueOrDefault(stat) : 0;

    // The buff that shows what a skill has stored ("While active, stores ..."), from the moment the skill is on. Its icon has the
    // percent of the most (0x141abe710), so it goes out when that changes, and at the first and the last point.
    private List<byte[]> ShowStore(string buff, ref (int Percent, int Most)? shown, double stored, int most, double now, params int[] values)
    {
        if (most <= 0)
        {
            if (shown is null) return [];
            shown = null;
            return [.. RemoveBuff(PlayerId, buff)];
        }
        int percent = stored < 1 ? -1 : (int)(100 * stored / most);
        if (shown == (percent, most)) return [];
        shown = (percent, most);
        return [.. ApplyBuff(PlayerId, buff, double.PositiveInfinity, now, values: values, inPlace: true)];
    }

    // A nova of physical damage stored before: its hits are neither an attack's nor a spell's, so they are not evaded and do not
    // crit; the player's increases for its types, its supports and the monsters' defences count. More area per percent of the
    // most it can store (`perPercent`).
    private IEnumerable<byte[]> StoredNova(SkillCastPoe2 cast, double stored, int most, string perPercent, double now)
    {
        if (stored < 1 || most <= 0 || cast.Gem is not { } gem) return [];
        var stats = SkillCooldownPoe2.SkillStats(gem, cast.Level);
        var flags = gem.Effect.Sets?[0].Flags ?? [];
        var mods = ModifiersOf(cast);
        int charge = (int)(100 * stored / most);
        double radius = AreaCells(stats.GetValueOrDefault("active_skill_base_area_of_effect_radius"),
            mods.RadiusMultiplierWith(1 + charge * stats.GetValueOrDefault(perPercent) / 100.0));
        // The gem's "more" stun beside the player's increase, as one increase.
        int stun = (int)Math.Round(stats.GetValueOrDefault("active_skill_hit_damage_stun_multiplier_+%_final") * (1 + S(CombatStatsLocked(now), "hit_damage_stun_multiplier_+%") / 100.0));
        var from = Walk.Cell(now);
        var sent = new List<byte[]>();
        for (int i = 0; i < _monsters.Count; i++)
        {
            if (!MonsterAlive(i) || Distance(MonsterCell(i, now), from) > radius) continue;
            var rolled = SpellSupported(mods, [(Poe2DamageType.Physical, PassiveDamage(cast, (int)Math.Round(stored, MidpointRounding.AwayFromZero), i))], i, cast.SkillId, area: flags.Contains("is_area_damage"));
            var spirit = SpiritHitMore(i, now);
            var parts = DamagePoe2.From(t => rolled.Where(r => TypeOf(r.Type) == t).Sum(r => r.Amount * spirit[t]));
            GainAffinity(parts, now);
            var dealt = DamagePoe2.Types.Where(t => parts[t] >= 0.5).Select(t => (SpellType(t), (int)Math.Round(parts[t], MidpointRounding.AwayFromZero))).ToList();
            if (CombatRules) parts = MitigateAttack(i, cast.SkillId, new AttackRoll((int)Math.Round(parts.Total), 0, null), parts, now);
            rolled = [.. DamagePoe2.Types.Where(t => parts[t] >= 0.5).Select(t => (SpellType(t), (int)Math.Round(parts[t], MidpointRounding.AwayFromZero)))];
            _hitStunIncrease = stun;
            int before = _monsterLife[i];
            try { sent.AddRange(WithChaosShare(parts.Chaos, parts.Total, () => WithParts(parts, () => HitMonster(cast, i, WholeHit(parts.Total), now, flags: NovaHitFlags(rolled.Select(r => r.Item1)), calculated: true, byType: true)), parts.Physical, parts.Cold)); }
            finally { _hitStunIncrease = 0; }
            TraceKindHit(i, gem.Effect.Id, from, rolled, before, now);
            if (!MonsterAlive(i)) continue;
            sent.AddRange(ApplyHitAilments(cast.SkillId, id => stats.GetValueOrDefault(id), flags.Contains, mods, i, dealt, now, attack: false));
        }
        return sent;
    }

    // Damage dealt and the types' bits (SpellHitFlags), without the spell's.
    private static ushort NovaHitFlags(IEnumerable<Poe2DamageType> types) => (ushort)(SpellHitFlags(types) & ~0x0080);

    // ---- Plague Bearer ----

    private const string PlagueBearerEffect = "PlagueBearerPlayer";
    // The store, and the effect of the full one (its Id: at_max_damage).
    private const string PlagueBuff = "plague_bearer_buff", PlagueFullBuff = "plague_bearer_at_max_damage";
    internal double _plague;
    private (int Percent, int Most)? _plagueShown;
    internal int PlagueMost => MostStored(PlagueBearerEffect, "plague_bearer_maximum_stored_poison_damage");

    /// <summary>The damage Plague Bearer has stored.</summary>
    public int PlagueStored { get { lock (_lock) return (int)_plague; } }

    // The flag of a skill whose poisons Plague Bearer does not store: its own nova's.
    private const string NotStoredByPlagueBearer = "active_skill_poisons_are_not_stored_by_plague_bearer";

    // The player's poison dealt this much.
    private void StorePlague(double damage)
    {
        if (StatsWhileOn(PlagueBearerEffect) is not { } stats) return;
        _plague = Math.Min(stats.GetValueOrDefault("plague_bearer_maximum_stored_poison_damage"),
            _plague + damage * stats.GetValueOrDefault("plague_bearer_gains_%_of_damage_from_inflicted_poisons") / 100.0);
    }

    internal IEnumerable<byte[]> PlagueBearerTick(double now)
    {
        if (_plague > 0 && (_playerLife <= 0 || StatsWhileOn(PlagueBearerEffect) is null)) _plague = 0;
        int most = PlagueMost;
        bool full = most > 0 && _plague >= most;
        var sent = ShowStore(PlagueBuff, ref _plagueShown, _plague, most, now);
        if (full == HasBuff(PlayerId, PlagueFullBuff, now)) return sent;
        return [.. sent, .. full ? ApplyBuff(PlayerId, PlagueFullBuff, double.PositiveInfinity, now) : RemoveBuff(PlayerId, PlagueFullBuff)];
    }

    private IEnumerable<byte[]> ReleasePlague(SkillCastPoe2 cast, double now)
    {
        double stored = _plague;
        _plague = 0;
        return StoredNova(cast, stored, StatsWhileOn(PlagueBearerEffect)?.GetValueOrDefault("plague_bearer_maximum_stored_poison_damage") ?? 0,
            "plague_bearer_nova_area_+%_final_per_incubation_%", now);
    }

    // ---- Convalescence ----

    private const string ConvalescenceEffect = "ConvalescencePlayer", ConvalescenceBuff = "convalescence_energy_shield",
        ConvalescenceHeldCooldown = "convalescence_cooldown_stop";
    private (SkillCastPoe2 Cast, double Until)? _convalescing;

    private IEnumerable<byte[]> Convalesce(SkillCastPoe2 cast, double now)
    {
        if (cast.Gem is not { } gem) return [];
        double seconds = SkillCooldownPoe2.SkillStats(gem, cast.Level).GetValueOrDefault("base_skill_effect_duration") / 1000.0 * ModifiersOf(cast).DurationMultiplier;
        seconds = BuffSeconds(ConvalescenceBuff, seconds);
        _convalescing = (cast, now + seconds);
        _lastHitAt = double.NegativeInfinity;
        _rechargeFrom = now;
        return [.. ApplyBuff(PlayerId, ConvalescenceBuff, seconds, now, cast.SkillId, real: true), .. ApplyBuff(PlayerId, ConvalescenceHeldCooldown, seconds, now, cast.SkillId, real: true)];
    }

    private IEnumerable<byte[]> ConvalescenceTick(double now)
    {
        if (_convalescing is not { } on || now < on.Until && _playerEnergyShield < _maximumEnergyShield && _playerLife > 0) return [];
        _convalescing = null;
        StartCooldown(on.Cast with { Start = now });
        return [.. RemoveBuff(PlayerId, ConvalescenceBuff), .. RemoveBuff(PlayerId, ConvalescenceHeldCooldown)];
    }
}
