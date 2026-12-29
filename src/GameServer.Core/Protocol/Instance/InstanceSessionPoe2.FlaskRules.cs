using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The flasks and charms to PoE2's rules (PORTING-POE2.md, wave 95; the arithmetic is <see cref="Poe2FlaskRules"/>):
/// <list type="bullet">
/// <item>A use with the flask's mods and the player's stats: the charges it takes (a chance to take none), the instant
/// share at once, the rest over its time, the life or mana a "costs" prefix takes. A life flask's recovery ends at full
/// life (a mana flask's at full mana) unless a stat keeps it. A charm is not used by hand.</item>
/// <item>Kills fill the flasks and charms by the monster's Power and rarity, with the "charges gained" modifiers and the
/// killing skill's supports; a flask's "chance to gain a charge on kill"; the per-minute generation. The fractions are
/// kept per flask bar cell.</item>
/// <item>Charms trigger on their condition (<see cref="OnPlayerAilment"/>, <see cref="OnPlayerDamageTaken"/>, a stun, a
/// rare or unique kill) while they have the charges and their effect is not on: the charges go (0xde), the charm's buff
/// (BuffDefinitions <c>utility_charm_*</c>, 0x1eb) for its duration, its immunity, its on-use mods. Behind
/// <see cref="CharmTriggers"/>, on by default (env Game_POE2_CHARMS=0 turns it off). No charm buff has been seen live yet.</item>
/// </list>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether charms trigger (env Game_POE2_CHARMS=0 turns it off); the default of each session's <see cref="CharmTriggers"/>.
    /// On by default; a charm's 0x1eb buff has not been seen live yet.</summary>
    public static bool CharmTriggersDefault { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_CHARMS") != "0";

    /// <summary>This session's switch (<see cref="CharmTriggersDefault"/>).</summary>
    public bool CharmTriggers { get; set; } = CharmTriggersDefault;

    /// <summary>Whether a life or mana flask's use shows its BuffDefinitions <c>flask_effect_life</c> /
    /// <c>flask_effect_mana</c> buff (the flask's recovery per minute in its value), as PoE1's server does (env
    /// Game_POE2_FLASK_BUFF=1). Off by default: not tried live.</summary>
    public static bool FlaskEffectBuffDefault { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_FLASK_BUFF") == "1";

    public bool FlaskEffectBuff { get; set; } = FlaskEffectBuffDefault;

    // The charges' fractions (kills give half charges) and the active charms' ends, by flask bar cell: a change of charges
    // gives the item a new id (Poe2Inventory.Replace).
    private readonly Dictionary<(byte X, byte Y), double> _flaskChargeFraction = [];
    private readonly Dictionary<(byte X, byte Y), double> _charmActiveUntil = [];
    private readonly Dictionary<PlayerAilmentPoe2, double> _ailmentImmuneUntil = [];
    private double _flaskGenerationFrom = double.NaN;
    // The resistance a running resistance charm gives (percent, its UtilityFlaskBuffs value: 25 for the Ruby Charm), by
    // its buff (wave 92).
    private readonly Dictionary<string, int> _charmResistance = [];

    private static readonly Dictionary<Poe2DamageType, string> ResistanceCharmBuffs = new()
    {
        [Poe2DamageType.Fire] = "utility_charm_fire_resistance",
        [Poe2DamageType.Cold] = "utility_charm_cold_resistance",
        [Poe2DamageType.Lightning] = "utility_charm_lightning_resistance",
        [Poe2DamageType.Chaos] = "utility_charm_chaos_resistance",
    };

    /// <summary>How often the per-minute charge generation is added (seconds; ours).</summary>
    public const double GenerationStepSeconds = 1;

    /// <summary>A flask's or charm's own stats by Stats Id: its mods' (implicit and explicit, a unique's) and, for an item
    /// made without its implicit, the base's implicit at its lowest value.</summary>
    internal Dictionary<string, int> LocalFlaskStats(Item item, Poe2Items.ItemType type)
    {
        var d = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (id, v) in Poe2ItemProperties.Stats(item, type, _modTable, Poe2Uniques.Current)) d[id] = d.GetValueOrDefault(id) + v;
        if (!item.Mods.Any(m => m.Section == ModSection.Implicit))
            foreach (var implicitMod in type.Implicits ?? [])
                foreach (var s in implicitMod.Stats) d[s.Id] = d.GetValueOrDefault(s.Id) + s.Min;
        return d;
    }

    internal bool PlayerOnLowLife => _playerLife <= _maximumLife * LowLifeFraction || CountsAsLowLife();
    internal bool PlayerOnLowMana => _playerMana <= _maximumMana * LowLifeFraction || CountsAsLow("unique_you_count_as_on_low_mana_while_at_%_of_maximum_health_or_below", _playerLife, _maximumLife);

    // C→S 0x70 / 0x8c: the flask's use with its mods and the player's stats.
    private IReadOnlyList<byte[]> UseFlaskWithRules(Poe2Inventory.Entry entry, Poe2Items.ItemType type, Poe2Items.FlaskValues flask, double now, bool byHand = true)
    {
        if (Poe2FlaskRules.KindOf(flask) == Poe2FlaskRules.Kind.Charm) return [];   // charms trigger on their own
        if (Poe2FlaskRules.KindOf(flask) == Poe2FlaskRules.Kind.Life && WornFlag(ConstantLifeFlasks)) return [];
        var stats = CombatStatsLocked(now);
        var local = LocalFlaskStats(entry.Item, type);
        if (byHand && !UsedByHand(local)) return [];
        bool lowMana = PlayerOnLowMana;
        var use = Poe2FlaskRules.UseOf(flask, entry.Item.Quality, local, stats, PlayerOnLowLife, lowMana);
        if (UsesNoCharges(local))
        {
            if (now - _freeFlaskAt < 1) return [];
            _freeFlaskAt = now;
            use = use with { PerUse = 0 };
        }
        if (entry.Item.Charges < use.PerUse) return [];
        int bloodwell = local.GetValueOrDefault(BloodwellSeconds), drained = bloodwell > 0 ? entry.Item.Charges : 0;
        if (drained > 0) use = use with { PerUse = drained };
        bool kept = drained == 0 && Roll(stats.GetValueOrDefault("flasks_%_chance_to_not_consume_charges"));
        // The charges go (or stay, on the chance): the flask goes out again either way, which the client waits for.
        if (_flasks.Replace(entry.Id, entry.Item with { Charges = entry.Item.Charges - (kept ? 0 : use.PerUse) }) is not { } change) return [];
        using var source = measure?.Enter(measure.Emit("flask", now, PlayerId, PlayerId, new { item = type.Id, item_id = entry.Id,
            charges_before = entry.Item.Charges, spent = kept ? 0 : use.PerUse, life = use.Life, mana = use.Mana,
            instant = use.Instant, duration = use.Seconds }, action: true));
        var sent = new List<byte[]> { change };
        if (drained > 0) sent.AddRange(GiveBloodwell(drained, bloodwell, now));
        if (use.Life > 0)
        {
            _lifeFlaskAt = now;
            sent.AddRange(LifeFlaskBoosts(now));
            if (S(PlayerStatBag(), "remove_corrupted_blood_on_life_flask_use") != 0) _playerBlood = 0;
        }
        if (use.Mana > 0)
        {
            _manaFlaskAt = now;
            sent.AddRange(ManaFlaskChangesCosts(now));
            if (S(PlayerStatBag(), "remove_curse_on_mana_flask_use") != 0) sent.AddRange(RemovePlayerCurses(1, now));
            // "Energy Shield Recharge starts when you use a Mana Flask".
            if (S(PlayerStatBag(), "start_energy_shield_recharge_when_you_use_a_mana_flask") != 0) StartRecharge(now);
            sent.AddRange(ManaFlaskUsed(use.Mana, now));
        }
        sent.AddRange(FlaskUsed(now));
        OvergrowOnFlask(now);
        sent.AddRange(GeyserOnFlask(now));
        if (use.Life > 0) sent.AddRange(BloodNovaOnFlask(now));
        if (use.Life > 0 && !kept) sent.AddRange(PassOnCharges(use.PerUse, charm: false, stats));
        sent.AddRange(FlaskUseGives(use, stats, now));
        // "Remove Ignite on you when you use a Mana Flask", "Remove Bleeding when you use a Life Flask" and the like.
        if (Poe2PassiveStats.Enabled)
            foreach (var (stat, ailment) in use.Mana > 0 ? CuredByManaFlask : use.Life > 0 ? CuredByLifeFlask : [])
                if (stats.GetValueOrDefault(stat) != 0) CleansePlayerAilment(ailment, now, sent);
        if (use.Mana > 0 && Poe2PassiveStats.Enabled && stats.GetValueOrDefault("recover_%_maximum_life_on_mana_flask_use") is > 0 and var recovers && Poe2PassiveStats.LifeRecoveryAllowed(stats))
            sent.AddRange(RecoverPlayer(InstanceCombatPoe2.LifePool, _maximumLife * recovers / 100.0));
        if (use.Life > 0) sent.AddRange(RageFor("rage_gained_on_life_flask_use", now));
        // Azmeri Brew, "Life Flasks also recover Mana, Mana Flasks also recover Life": as much of the other (inferred, no calculator
        // of the client reads it).
        bool brew = Poe2PassiveStats.Enabled && stats.GetValueOrDefault("life_mana_flasks_restore_mana_life") != 0;
        foreach (var (pool, amount) in new[] { (InstanceCombatPoe2.LifePool, use.Life > 0 || !brew ? use.Life : use.Mana), (InstanceCombatPoe2.ManaPool, use.Mana > 0 || !brew ? use.Mana : use.Life) })
        {
            if (amount <= 0) continue;
            double instant = amount * use.Instant, rest = amount - instant;
            bool toWard = pool == InstanceCombatPoe2.LifePool && local.GetValueOrDefault("local_flask_life_recovery_from_flasks_instead_recovers_ward") != 0;
            if (instant > 0) sent.AddRange(toWard ? RecoverWard(instant, now, "flask") : RecoverPlayer(pool, instant, overflows: FlaskLifeOverflows));
            if (pool == InstanceCombatPoe2.LifePool && !toWard) sent.AddRange(FlaskLifeToShield(instant, now));
            int toMinions = pool == InstanceCombatPoe2.LifePool ? LifeFlaskToMinions(local, stats) : 0;
            sent.AddRange(FlaskHealsAllies(pool, instant, toMinions, now));
            sent.AddRange(FlaskAlsoRecovers(pool, instant, stats));
            rest *= pool == InstanceCombatPoe2.LifePool ? LifeRecoveryRate(stats) : Poe2PassiveStats.ManaRecoveryRate(stats);   // what comes over time
            int over = (int)Math.Round(rest, MidpointRounding.AwayFromZero);
            if (over <= 0) continue;
            bool life = pool == InstanceCombatPoe2.LifePool;
            var recovery = new Recovery(pool, over, now, use.Seconds)
            {
                Trace = measure?.Current, ToMinions = toMinions, ToWard = toWard, Local = local,
                WardLostAtEnd = local.GetValueOrDefault("local_unique_flask_lose_%_of_current_ward_when_flask_effect_ends"),
                GuardOfLostWard = local.GetValueOrDefault("local_unique_flask_gain_%_of_lost_ward_as_guard_when_flask_effect_ends"),
                GuardSeconds = local.GetValueOrDefault("local_unique_flask_lost_ward_gained_as_guard_duration_ms_when_flask_effect_ends") / 1000.0,
                WardlessLifeLoss = local.GetValueOrDefault("local_unique_flask_life_loss_%_per_minute_while_you_have_no_runic_ward_during_flask_effect"),
                Queues = stats.GetValueOrDefault(life ? LifeFlasksKeep : ManaFlasksKeep) == 0,
                // The flask's own mod (Blood of the Warrior, Opportunity; Melting Maelstrom), and The Cup Runneth Over's
                // "… if used while on Low Mana".
                Keeps = life ? local.GetValueOrDefault("local_flask_effect_not_removed_at_full_life") != 0
                    : local.GetValueOrDefault("local_flask_effect_not_removed_at_full_mana") != 0
                        || lowMana && PlayerStatBag().GetValueOrDefault("mana_flask_effects_not_removed_at_full_mana_if_used_while_on_low_mana") != 0,
            };
            recovery.Overflows = !life && local.GetValueOrDefault("local_unique_flask_mana_flask_recovery_can_overcap_mana_during_flask_effect") != 0;
            _recoveries.Add(recovery);
            if (RecoveryRuns(recovery)) sent.AddRange(ShowFlaskEffect(recovery, now));
        }
        // The "costs" prefixes: mana for a life flask (Impairing … Sapping), life for a mana flask (Aged … Caustic).
        if (use.ManaCost >= 1 && _playerMana > 0)
        {
            _playerMana = Math.Max(0, _playerMana - (int)use.ManaCost);
            sent.Add(InstanceCombatPoe2.LifeUpdate(PlayerId, _playerMana, InstanceCombatPoe2.ManaPool));
        }
        if (use.LifeCost >= 1)
        {
            int had = _playerLife;
            _playerLife = Math.Max(1, _playerLife - (int)use.LifeCost);
            LostLife(had - _playerLife);
            sent.Add(InstanceCombatPoe2.LifeUpdate(PlayerId, _playerLife));
        }
        return sent;
    }

    internal static readonly (string Stat, PlayerAilmentPoe2 Ailment)[] CuredByManaFlask =
        [("remove_ignite_on_mana_flask_use", PlayerAilmentPoe2.Ignite), ("remove_shock_on_mana_flask_use", PlayerAilmentPoe2.Shock), ("remove_chill_on_mana_flask_use", PlayerAilmentPoe2.Chill)],
        CuredByLifeFlask = [("remove_bleed_on_life_flask_use", PlayerAilmentPoe2.Bleed), ("remove_poison_on_life_flask_use", PlayerAilmentPoe2.Poison)];

    // The buff of a recovery that has just begun (FlaskEffectBuff), once.
    private IReadOnlyList<byte[]> ShowFlaskEffect(Recovery r, double now)
    {
        if (!FlaskEffectBuff || r.Shown) return [];
        r.Shown = true;
        return [.. ApplyBuff(PlayerId, r.Pool == InstanceCombatPoe2.LifePool ? "flask_effect_life" : "flask_effect_mana", r.Seconds, now,
            values: [(int)Math.Round(r.Amount * 60 / r.Seconds)])];
    }

    // The most charges a flask holds, with its mods.
    private int FlaskMaxCharges(Item item, Poe2Items.ItemType type, Poe2Items.FlaskValues flask) =>
        Poe2FlaskRules.UseOf(flask, item.Quality, LocalFlaskStats(item, type), null).MaxCharges;

    // Adds `amountOf(kind, local)` charges to every flask and charm (fractions kept by cell): 0xde per item that gained a
    // whole charge.
    private List<byte[]> AddFlaskCharges(Func<Poe2FlaskRules.Kind, Dictionary<string, int>, double> amountOf, int below = int.MaxValue, (int X, int Y)? only = null)
    {
        var sent = new List<byte[]>();
        foreach (var entry in _flasks.Items.ToList())
        {
            if (_itemTypesByHash.GetValueOrDefault(entry.Item.TypeHash) is not { Flask: { } flask } type) continue;
            var cell = (entry.X, entry.Y);
            if (only is { } one && cell != one) continue;
            var local = LocalFlaskStats(entry.Item, type);
            int max = Poe2FlaskRules.UseOf(flask, entry.Item.Quality, local, null).MaxCharges;
            if (entry.Item.Charges >= max) { _flaskChargeFraction.Remove(cell); continue; }
            if (entry.Item.Charges >= below) continue;
            double total = _flaskChargeFraction.GetValueOrDefault(cell) + amountOf(Poe2FlaskRules.KindOf(flask), local);
            int whole = (int)Math.Floor(total + 1e-9);
            _flaskChargeFraction[cell] = Math.Max(0, total - whole);
            if (whole <= 0) continue;
            int charges = Math.Min(max, entry.Item.Charges + whole);
            if (charges >= max) _flaskChargeFraction.Remove(cell);
            if (_flasks.Replace(entry.Id, entry.Item with { Charges = charges }) is { } change) sent.Add(change);
        }
        return sent;
    }

    // A kill's charges for the flasks and charms: the monster's (Poe2FlaskRules) times the gain modifiers, and a flask's
    // own chance of one more.
    private List<byte[]> FlaskChargesOnKill(MonsterRarity rarity, Dictionary<string, int> stats, Dictionary<string, int> killingSkill, string? variety = null) =>
        AddFlaskCharges((kind, local) =>
            (kind == Poe2FlaskRules.Kind.Charm ? Poe2FlaskRules.CharmChargesOnKill(rarity) : Poe2FlaskRules.FlaskChargesOfKill(rarity, variety))
                * Poe2FlaskRules.ChargeGainFactor(kind, local, stats, killingSkill)
            + (Roll(local.GetValueOrDefault("local_%_chance_to_gain_flask_charge_on_kill")) ? 1 : 0));

    // For the lab's record only: "lab-flask <cell of the belt> <charges>" when a flask's or charm's charges have changed, whatever changed them.
    private readonly Dictionary<int, int> _tracedCharges = [];
    private void TraceFlaskCharges()
    {
        if (MonsterTrace is null) return;
        foreach (var e in _flasks.Items)
            if (_tracedCharges.GetValueOrDefault(e.X, -1) != e.Item.Charges) MonsterTrace($"lab-flask {e.X} {_tracedCharges[e.X] = e.Item.Charges}");
    }

    // Each tick (from FlaskTick): the per-minute generation, the death and stun watch (ChargeSources.cs).
    private IEnumerable<byte[]> FlaskRulesTick(double now)
    {
        TraceFlaskCharges();
        foreach (var m in ChargeSourcesTick(now)) yield return m;
        // Generation is worked out once a second (the stats are read then).
        if (double.IsNaN(_flaskGenerationFrom) || _pausedAt is not null || _playerLife <= 0) { _flaskGenerationFrom = now; yield break; }
        double from = _flaskGenerationFrom;
        if (now - from < GenerationStepSeconds) yield break;
        _flaskGenerationFrom = now;
        double minutes = (now - from) / 60;
        Dictionary<string, int>? stats = null;
        bool any = false;
        foreach (var entry in _flasks.Items)
            if (_itemTypesByHash.GetValueOrDefault(entry.Item.TypeHash) is { Flask: { } f } t)
            {
                stats ??= PlayerStatBag();
                if (Poe2FlaskRules.ChargesPerMinute(Poe2FlaskRules.KindOf(f), LocalFlaskStats(entry.Item, t), stats) > 0 || S(stats, ChargesBelowTen) > 0 || Poe2FlaskRules.AnyFlaskOne && S(stats, Poe2FlaskRules.AnyFlask) > 0) { any = true; break; }
            }
        if (!any) yield break;
        foreach (var m in ManaFlasksBelowTen(minutes, stats!)) yield return m;
        if (Poe2FlaskRules.AnyFlaskOne && ChargeRandom.NextDouble() < S(stats!, Poe2FlaskRules.AnyFlask) * minutes)
        {
            var flasks = _flasks.Items.Where(e => _itemTypesByHash.GetValueOrDefault(e.Item.TypeHash) is { Flask: { } f } && Poe2FlaskRules.KindOf(f) != Poe2FlaskRules.Kind.Charm).ToList();
            if (flasks.Count > 0 && flasks[ChargeRandom.Next(flasks.Count)] is var drawn)
                foreach (var m in AddFlaskCharges((kind, local) => Poe2FlaskRules.ChargeGainFactor(kind, local, stats), only: (drawn.X, drawn.Y))) yield return m;
        }
        foreach (var m in AddFlaskCharges((kind, local) =>
            Poe2FlaskRules.ChargesPerMinute(kind, local, stats) * minutes * Poe2FlaskRules.ChargeGainFactor(kind, local, stats)))
            yield return m;
    }

    // The player's "Life (Mana) Flask Effects are not removed when Unreserved Life (Mana) is Filled / Life (Mana) Flask
    // Effects do not Queue" (Stats rows, 1.0 stat_descriptions).
    private const string LifeFlasksKeep = "life_flask_effects_are_not_removed_at_full_life",
        ManaFlasksKeep = "mana_flask_effects_not_removed_at_full_mana";

    // A running life recovery ends at full life and a mana one at full mana, unless the player's stats, the flask or the
    // use keep it. The next one of the queue begins then, and ends at once too while the pool is still full.
    private void EndFullRecoveries(double now)
    {
        // A life flask that fills the ward instead ends with the ward full. Ours: the flask rule's "full" is of the pool it fills.
        bool lifeFull = _playerLife >= LifeRoom(FlaskLifeOverflows), manaFull = _playerMana >= _maximumMana, wardFull = _playerWard >= WardCap(now);
        bool Full(Recovery r) => r.ToWard ? wardFull : r.Pool == InstanceCombatPoe2.LifePool ? lifeFull : r.Overflows ? _playerMana >= _maximumMana * 3 / 2 : manaFull;
        if (!_recoveries.Any(Full)) return;
        var stats = SheetStatBag();
        bool endLife = stats.GetValueOrDefault(LifeFlasksKeep) == 0, endMana = stats.GetValueOrDefault(ManaFlasksKeep) == 0;
        foreach (var r in _recoveries.ToList())
        {
            if (r.Keeps || !Full(r) || !(r.Pool == InstanceCombatPoe2.LifePool ? endLife : endMana) || !RecoveryRuns(r)) continue;
            _recoveries.Remove(r);
            if (r.Queues) _recoveryQueueFree[r.Pool] = now;
            measure?.Emit("flask_cap_end", observationTime, PlayerId, PlayerId, new { remaining = r.Amount - r.Applied, pool_id = r.Pool }, parent: r.Trace);
        }
    }

    // ---- Charms ------------------------------------------------------------------------------------------------------

    /// <summary>Something befell the player (wave 92's ailments, a stun): the charms that answer it trigger. The messages
    /// to send (the charm's 0xde, its buff, what its mods recover); nothing with <see cref="CharmTriggers"/> off. Takes the
    /// session's lock.</summary>
    public IReadOnlyList<byte[]> OnPlayerAilment(PlayerAilmentPoe2 ailment, double now)
    {
        lock (_lock) return [.. PlayerAilmentNow(ailment, now)];
    }

    /// <summary>The player took <paramref name="amount"/> of <paramref name="type"/> damage from a hit: Ruby, Sapphire,
    /// Topaz and Amethyst Charms trigger on fire, cold, lightning and chaos. Takes the session's lock.</summary>
    public IReadOnlyList<byte[]> OnPlayerDamageTaken(DamageType type, int amount, double now)
    {
        lock (_lock)
        {
            if (amount <= 0) return [];
            if (type == DamageType.Lightning) ChargeUp(amount);
            var trigger = type switch
            {
                DamageType.Fire => Poe2FlaskRules.CharmTrigger.FireDamage,
                DamageType.Cold => Poe2FlaskRules.CharmTrigger.ColdDamage,
                DamageType.Lightning => Poe2FlaskRules.CharmTrigger.LightningDamage,
                DamageType.Chaos => Poe2FlaskRules.CharmTrigger.ChaosDamage,
                _ => Poe2FlaskRules.CharmTrigger.None,
            };
            return TriggerCharms(trigger, now, null);
        }
    }

    /// <summary>Whether a charm's effect keeps <paramref name="ailment"/> off the player at <paramref name="now"/> (for the
    /// ailments' code to ask before it applies one).</summary>
    public bool PlayerAilmentImmune(PlayerAilmentPoe2 ailment, double now)
    {
        lock (_lock)
        {
            // Chaos Inoculation: "Immune to Chaos Damage and Bleeding".
            if (ailment == PlayerAilmentPoe2.Bleed && Poe2PassiveStats.Enabled && Poe2PassiveStats.Has(PassiveStatBag(), Poe2PassiveStats.ChaosInoculation))
                return true;
            // The worn items' and passives' own ("Immune to Chill").
            if (AilmentImmunities.TryGetValue(ailment, out var ids) && CombatStatsLocked(now) is var stats && ids.Any(id => stats.GetValueOrDefault(id) != 0))
                return true;
            bool immune = _ailmentImmuneUntil.TryGetValue(ailment, out double until) && now < until;
            if (immune) measure?.Emit("immunity", now, null, PlayerId, new { ailment = ailment.ToString(), until });
            return immune;
        }
    }

    // The Stats that keep an ailment off the player.
    private static readonly IReadOnlyDictionary<PlayerAilmentPoe2, string[]> AilmentImmunities = new Dictionary<PlayerAilmentPoe2, string[]>
    {
        [PlayerAilmentPoe2.Chill] = ["base_immune_to_chill", "base_cannot_be_chilled", "base_cannot_be_chilled_or_frozen", "base_immune_to_cold_ailments", "base_immune_to_elemental_ailments"],
        [PlayerAilmentPoe2.Freeze] = ["base_immune_to_freeze", "base_cannot_be_frozen", "base_cannot_be_chilled_or_frozen", "base_immune_to_cold_ailments", "base_immune_to_elemental_ailments"],
        [PlayerAilmentPoe2.Ignite] = ["base_immune_to_ignite", "base_cannot_be_ignited", "base_immune_to_elemental_ailments"],
        [PlayerAilmentPoe2.Shock] = ["base_immune_to_shock", "base_cannot_be_shocked", "base_immune_to_elemental_ailments"],
        [PlayerAilmentPoe2.Bleed] = ["immune_to_bleeding"],
        [PlayerAilmentPoe2.Poison] = ["cannot_be_poisoned", "immune_to_poison"],   // 0x142751840
        [PlayerAilmentPoe2.Electrocute] = ["base_cannot_be_electrocuted"],
    };

    /// <summary>A charm's immunity has just started while the player has <paramref name="ailment"/>: the ailments' code
    /// (wave 92, InstanceSessionPoe2.PlayerAilments.cs) takes it off and adds its messages to <paramref name="sent"/>.</summary>
    partial void CleansePlayerAilment(PlayerAilmentPoe2 ailment, double now, List<byte[]> sent);

    private IEnumerable<byte[]> PlayerAilmentNow(PlayerAilmentPoe2 ailment, double now, int? cause = null)
    {
        PreventAilment(ailment, now);
        MonsterTrace?.Invoke(FormattableString.Invariant($"lab-ailment {now:0.00} {ailment}"));
        return TriggerCharms(Poe2FlaskRules.TriggerOf(ailment), now, null, ailment, cause: cause);
    }

    // Every charm in the flask bar whose trigger this is, with the charges and its effect not on, is used.
    private List<byte[]> TriggerCharms(Poe2FlaskRules.CharmTrigger trigger, double now, Dictionary<string, int>? stats,
        PlayerAilmentPoe2? ailment = null, (int X, int Y)? only = null, bool gratis = false, int? cause = null)
    {
        var sent = new List<byte[]>();
        if (!CharmTriggers || trigger == Poe2FlaskRules.CharmTrigger.None && only is null || _playerLife <= 0) return sent;
        // Oasis: "Cannot use Charms".
        if (Poe2PassiveStats.Enabled && Poe2PassiveStats.Has(stats ?? PassiveStatBag(), Poe2PassiveStats.Oasis)) return sent;
        if (S(stats ?? PlayerStatBag(), "cannot_use_charms") != 0) return sent;   // "Charms cannot be Used"
        foreach (var entry in _flasks.Items.ToList())
        {
            if (_itemTypesByHash.GetValueOrDefault(entry.Item.TypeHash) is not { Flask: { } flask } type
                || Poe2FlaskRules.KindOf(flask) != Poe2FlaskRules.Kind.Charm) continue;
            var local = LocalFlaskStats(entry.Item, type);
            var cell = (entry.X, entry.Y);
            if (only is null ? Poe2FlaskRules.TriggerOf(local) != trigger : cell != only) continue;   // `only`: that charm, whatever its trigger
            if (_charmActiveUntil.TryGetValue(cell, out double until) && now < until) continue;
            stats ??= PlayerStatBag();
            // "{0}% increased Corrupted Charms effect duration": one sum with the other increases.
            int corrupted = entry.Item.Corrupted ? stats.GetValueOrDefault("corrupted_charms_have_+%_duration") : 0;
            var use = Poe2FlaskRules.UseOf(flask, entry.Item.Quality, local, corrupted == 0 ? stats
                : new Dictionary<string, int>(stats) { ["charm_duration_+%"] = stats.GetValueOrDefault("charm_duration_+%") + corrupted });
            bool free = gratis || stats.GetValueOrDefault("charms_use_no_charges") != 0;
            // Mind Phylacteries, "Can instead consume {0}% of maximum Mana to trigger Charms with insufficient charges".
            bool paid = false;
            if (!free && entry.Item.Charges < use.PerUse)
            {
                int mana = Poe2PassiveStats.Enabled ? (int)(_maximumMana * (long)stats.GetValueOrDefault("drain_%_max_mana_to_activate_expended_charms") / 100) : 0;
                if (mana <= 0 || _playerMana < mana) continue;
                _playerMana -= mana;
                paid = true;
                sent.Add(InstanceCombatPoe2.LifeUpdate(PlayerId, _playerMana, InstanceCombatPoe2.ManaPool));
            }
            bool kept = free || paid || Roll(stats.GetValueOrDefault("charms_%_chance_to_not_consume_charges"));
            if (_flasks.Replace(entry.Id, entry.Item with { Charges = entry.Item.Charges - (kept ? 0 : use.PerUse) }) is { } change) sent.Add(change);
            _charmActiveUntil[cell] = now + use.CharmSeconds;
            foreach (var buff in flask.Buffs ?? [])
            {
                // virtual_charm_effect_+%: a resistance charm's percent; an immunity is one or none.
                int[] values = [.. buff.Values.Select(v => (int)Math.Round(v * CharmEffect(stats), MidpointRounding.AwayFromZero))];
                if (values.Length > 0) _charmResistance[buff.Id] = values[0];
                sent.AddRange(ApplyBuff(PlayerId, buff.Id, use.CharmSeconds, now, values: values.Length > 0 ? values : null));
                foreach (var immune in Poe2FlaskRules.ImmunitiesOf(buff.Id))
                {
                    _ailmentImmuneUntil[immune] = Math.Max(_ailmentImmuneUntil.GetValueOrDefault(immune), now + use.CharmSeconds);
                    if (ailment == immune) CleansePlayerAilment(immune, now, sent);
                }
            }
            if (!kept)
            {
                sent.AddRange(PassOnCharges(use.PerUse, charm: true, stats));
                EnergyOfCharm(use.PerUse, cause ?? _charmCause, now);
            }
            _charmUsedAt = now;
            sent.AddRange(CharmOnUse(local, stats, now));
            sent.AddRange(UniqueCharmUsed(local, stats, use.CharmSeconds, now));
            sent.AddRange(GainGuard(local.GetValueOrDefault("charm_gain_X_guard_for_duration"), use.CharmSeconds, now));
            // "{0}% chance when a Charm is used to use another Charm without consuming Charges": one whose effect is not on; that this use rolls
            // for no third one is inferred.
            if (!gratis && Poe2PassiveStats.Enabled && Roll(stats.GetValueOrDefault("charms_%_chance_on_use_to_use_another_charm_without_consuming_charges")))
            {
                var others = _flasks.Items.Where(e => (e.X, e.Y) != cell && _itemTypesByHash.GetValueOrDefault(e.Item.TypeHash)?.Flask is { } f && Poe2FlaskRules.KindOf(f) == Poe2FlaskRules.Kind.Charm
                    && !(_charmActiveUntil.TryGetValue((e.X, e.Y), out double on) && now < on)).ToList();
                if (others.Count > 0 && others[ChargeRandom.Next(others.Count)] is var other)
                    sent.AddRange(TriggerCharms(Poe2FlaskRules.CharmTrigger.None, now, stats, ailment, (other.X, other.Y), gratis: true));
            }
        }
        return sent;
    }

    private double CharmEffect(Dictionary<string, int> stats) => !Poe2PassiveStats.Enabled ? 1 : Math.Max(0, 1 + (stats.GetValueOrDefault("charm_effect_+%")
        + stats.GetValueOrDefault("charm_effect_+%_per_empty_charm_slot") * Math.Max(0, CharmSlots() - _flasks.Items.Count(f => _itemTypesByHash.GetValueOrDefault(f.Item.TypeHash)?.Flask is { } flask
            && Poe2FlaskRules.KindOf(flask) == Poe2FlaskRules.Kind.Charm))) / 100.0);

    // A charm's on-use mods (Herbal … Evergreen life, Drizzling … Raindancer's mana, the uniques' charges) and the
    // player's recover_%_maximum_mana_on_charm_use.
    private List<byte[]> CharmOnUse(Dictionary<string, int> local, Dictionary<string, int> stats, double now)
    {
        var sent = new List<byte[]>();
        sent.AddRange(RecoverWard(stats.GetValueOrDefault("recover_X_ward_on_charm_use"), now));
        if (local.GetValueOrDefault("charm_recover_X_life_when_used") is int life and > 0) sent.AddRange(RecoverPlayer(InstanceCombatPoe2.LifePool, life));
        double mana = local.GetValueOrDefault("charm_recover_X_mana_when_used") + _maximumMana * stats.GetValueOrDefault("recover_%_maximum_mana_on_charm_use") / 100.0;
        if (mana > 0) sent.AddRange(RecoverPlayer(InstanceCombatPoe2.ManaPool, mana));
        if (local.GetValueOrDefault("charm_grants_power_charge_when_used") != 0) sent.AddRange(GainChargesWithStats(ChargeTypePoe2.Power, 1, now, stats));
        if (local.GetValueOrDefault("charm_grants_frenzy_charge_when_used") != 0) sent.AddRange(GainChargesWithStats(ChargeTypePoe2.Frenzy, 1, now, stats));
        if (local.GetValueOrDefault("charm_grants_up_to_your_maximum_rage_when_used") != 0) sent.AddRange(GainRage(MaximumRageLocked(), now));
        if (local.GetValueOrDefault("charm_energy_shield_recharge_starts_when_used") != 0) StartRecharge(now);
        sent.AddRange(PossessedByCharm(local, now));
        return sent;
    }

    /// <summary>The resistance (percent) a running resistance charm gives against <paramref name="type"/> at
    /// <paramref name="now"/>; wave 92's typed monster hits take it off that part.</summary>
    private int CharmResistance(Poe2DamageType type, double now) =>
        ResistanceCharmBuffs.TryGetValue(type, out var buff) && HasBuff(PlayerId, buff, now) ? _charmResistance.GetValueOrDefault(buff) : 0;

    // Death ends the charms' effects (their buffs go with the death on the client).
    private void EndCharms()
    {
        _charmActiveUntil.Clear();
        _ailmentImmuneUntil.Clear();
        _guardUntil = double.NegativeInfinity;
    }

    /// <summary>Whether the charm in the flask bar cell (x, y) has its effect on at <paramref name="now"/>.</summary>
    public bool CharmActive(byte x, byte y, double now)
    {
        lock (_lock) return _charmActiveUntil.TryGetValue((x, y), out double until) && now < until;
    }
}
