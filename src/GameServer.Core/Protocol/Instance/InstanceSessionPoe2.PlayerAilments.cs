using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The monsters' hits on the player with their damage types, and the ailments they inflict (PORTING-POE2.md, wave 92).
/// With <see cref="PlayerAilments"/> (env Game_POE2_PLAYER_AILMENTS=1):
/// <list type="bullet">
/// <item>a monster's or boss's hit is split by the types of its variety's melee attack or ranged skill
/// (data/poe2/monster-hit-types.json: the effect's physical conversion or its base damage types); an active resistance
/// charm takes its value off its type; a shock raises the whole hit;</item>
/// <item>the ailments, against the player's ailment threshold (GameConstants PlayerAilmentThresholdLifeFactor: half its
/// maximum life): cold chills (ChillEffectMultiplier × its share, at most ChillMaxEffect %, none under 30 %, for
/// BaseChillDurationPlayer) and builds the freeze bar (× FreezeDamageScalePlayer, × the hit's freeze multiplier, against
/// the maximum life as the player's stun); a full bar freezes for FreezeDurationPlayer (the player is held as by a
/// heavy stun); lightning shocks at its share × ShockChanceMultiplier % (× shock chance stats) for
/// BaseShockDurationPlayer (BaseShockMagnitude % more damage taken); fire adds its share × IgniteChanceMultiplier %
/// (× ignite chance stats) to the player's Flammability for 4 s and ignites at the sum: IgniteHitDamagePercentPerMinute of the fire a minute for
/// BaseIgniteDuration; a hit with poison on hit poisons (PoisonHitDamagePercentPerMinute of its physical and chaos, for
/// BasePoisonDuration; of each monster's poisons the strongest deal their damage, one and its additional ones); a hit with bleeding on hit (or its chance) bleeds (BleedingHitDamagePercentPerMinute of
/// its physical for BaseBleedingDurationPlayer); poison and bleeding pass the energy shield by;</item>
/// <item>each shows as its buff (chilled with its slow, frozen, shocked with its damage taken, ignited, poison,
/// bleeding) and triggers the charms that answer it (wave 95's <see cref="OnPlayerAilment"/>; a charm's immunity is asked
/// first with <see cref="PlayerAilmentImmune"/>, and its cure takes the ailment off in <c>CleansePlayerAilment</c>).</item>
/// </list>
/// Off, monster hits stay untyped and nothing here acts. Ours: the player's poise threshold (its
/// maximum life), damage over time ticks of <see cref="DotTickSeconds"/>. Of several ignites or bleedings the strongest deals its damage.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether monster hits carry their types and ailments to the player (env Game_POE2_PLAYER_AILMENTS=1); the
    /// default of each session's <see cref="PlayerAilments"/>.</summary>
    public static bool PlayerAilmentsDefault { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_PLAYER_AILMENTS") == "1";

    /// <summary>This session's switch (<see cref="PlayerAilmentsDefault"/>).</summary>
    public bool PlayerAilments { get; set; } = PlayerAilmentsDefault;

    /// <summary>The ailment chances' rolls (their own stream, so that the damage rolls do not move).</summary>
    public Random AilmentRandom { get; set; }

    internal sealed class PlayerDot
    {
        public required string Kind;
        public CombatMeasurementPoe2.Link? Trace;
        public double PerSecond, Until;
        // Up to when its damage is counted, and what of the time before is not paid yet, at the rate it had then.
        public double From, Owed;
        // How many of its kind deal their damage at a time, for a poison of its inflicter's (a monster's place in the list; -1: nobody's).
        public int Limit = 1, By = -1;
    }

    // The ailments that lie side by side, of which the strongest deal their damage: "Debuffs of the same type do not stack - only the copy
    // with the strongest effect applies" (KeywordPopups Debuff), and of poisons as many as their inflicter may have on a target ("Targets
    // can be affected by {0:+d} of your Poisons at the same time"). Of any other kind there is one, whose rate and time are kept.
    private static bool SideBySide(string kind) => kind is "ignite" or "bleeding" or "poison";

    // Those that come before d: the stronger ones of its kind, of a poison's inflicter's alone; of equal ones the first.
    private static IEnumerable<PlayerDot> Before(List<PlayerDot> on, PlayerDot d)
    {
        bool first = true;
        foreach (var other in on)
            if (other == d) first = false;
            else if (other.Kind == d.Kind && (d.Kind != "poison" || other.By == d.By) && (other.PerSecond > d.PerSecond || other.PerSecond == d.PerSecond && first)) yield return other;
    }

    private static bool Deals(List<PlayerDot> on, PlayerDot d, double now) =>
        now < d.Until && (!SideBySide(d.Kind) || Before(on, d).Count(other => now < other.Until) < d.Limit);

    // The rates that deal damage now, by kind.
    private static Dictionary<string, double> DealtRates(List<PlayerDot> on, double now) =>
        on.Where(d => Deals(on, d, now)).GroupBy(d => d.Kind).ToDictionary(g => g.Key, g => g.Sum(d => d.PerSecond));

    // What each has dealt since it was last counted, before the damage taken: from its beginning at the earliest, to its end at the
    // latest, and only while it is among the strongest. All first, as one that is counted would no more stand before the others.
    private static List<(PlayerDot Dot, double Damage)> CountDots(List<PlayerDot> on, double now, string? kind = null)
    {
        var dealt = new List<(PlayerDot, double)>();
        foreach (var d in on)
        {
            if (kind is not null && d.Kind != kind) continue;
            double from = d.From;
            // The last of the `Limit` strongest before it to end lets it deal its own.
            if (SideBySide(d.Kind) && Before(on, d).Select(other => Math.Min(now, other.Until)).OrderDescending().Skip(d.Limit - 1).ToList() is [var free, ..]) from = Math.Max(from, free);
            dealt.Add((d, d.Owed + d.PerSecond * Math.Max(0, Math.Min(now, d.Until) - from)));
        }
        foreach (var (d, _) in dealt) (d.From, d.Owed) = (now, 0);
        return dealt;
    }

    // One more. Null when it could never deal anything beside those there; those it leaves nothing for go. One that has ended gives
    // nothing on but its last unpaid part, which it keeps itself.
    private static PlayerDot? LayDot(List<PlayerDot> on, string kind, double perSecond, double until, double now, int limit = 1, int by = -1)
    {
        foreach (var (d, damage) in CountDots(on, now, kind)) d.Owed = damage;
        var laid = new PlayerDot { Kind = kind, PerSecond = perSecond, Until = until, From = now, Limit = limit, By = by };
        var alike = on.Where(d => d.Kind == kind && now < d.Until && (kind != "poison" || d.By == by)).ToList();
        if (!SideBySide(kind))
        {
            if (alike is not [var one, ..]) on.Add(laid);
            else
            {
                laid = one;
                (one.PerSecond, one.Until) = (Math.Max(one.PerSecond, perSecond), Math.Max(one.Until, until));
            }
            return laid;
        }
        if (alike.Count(d => d.PerSecond >= perSecond && d.Until >= until) >= limit) return null;
        on.Add(laid);
        foreach (var d in alike.Where(d => d.PerSecond <= perSecond && d.Until <= until).OrderBy(d => d.PerSecond))
        {
            if (on.Count(o => o != d && o.Kind == kind && (kind != "poison" || o.By == by) && o.PerSecond >= d.PerSecond && o.Until >= d.Until) < d.Limit) continue;
            laid.Owed += d.Owed;
            on.Remove(d);
        }
        return laid;
    }

    private readonly List<PlayerDot> _playerDots = [];
    private readonly Bar _playerFreezeBar = new();
    private double? _playerFreezeThreshold;
    private double _playerFrozenUntil = double.NegativeInfinity, _playerShockUntil = double.NegativeInfinity, _playerShock;
    private readonly TimedModifiersPoe2 _playerFlammability = new();

    /// <summary>The player's Flammability at <paramref name="now"/>: the percent chance of the next fire hit to ignite it.</summary>
    public double PlayerFlammability(double now) { lock (_lock) return Math.Min(100, _playerFlammability.Sum(now)); }
    // The damage not yet a whole point: what the energy shield takes (ignite, a Soulrend), its chaos part apart, and what
    // passes it by (poison, bleeding).
    private double _playerDotFrom = double.NegativeInfinity, _playerDotDue, _playerDotChaosDue, _playerDotPastShieldDue;
    // The last hit's parts by type, after mitigation (for its ailments).
    private IReadOnlyList<(Poe2DamageType Type, int Amount)> _playerHitParts = [];
    // The same before its mitigation, "taken as" done and without the player's damage taken, a shock's too (KeywordPopups
    // Premitigation): the damaging ailments' base under the combat rules.
    private IReadOnlyList<(Poe2DamageType Type, int Amount)> _playerHitRaw = [];
    // What the mitigation kept off of its physical part.
    private int _playerHitPrevented;
    private Poe2HitTypes.Hit _playerHitKind = Poe2HitTypes.Physical;

    /// <summary>Whether the player is frozen at <paramref name="now"/>.</summary>
    public bool PlayerFrozen(double now) => now < _playerFrozenUntil;

    /// <summary>The player's freeze build-up as a share of its threshold (<see cref="PlayerFreezeThreshold"/> at its last cold hit).</summary>
    public double PlayerFreezeShare { get { lock (_lock) return _playerFreezeBar.Value / (_playerFreezeThreshold ?? Math.Max(1, _maximumLife)); } }

    /// <summary>The damage over time on the player now, per second, by kind (ignite, poison, bleeding).</summary>
    public IReadOnlyDictionary<string, double> PlayerDots(double now)
    {
        lock (_lock)
            return DealtRates(_playerDots, now);
    }

    /// <summary>The player's shock (more damage taken, 0.2 for 20 %) at <paramref name="now"/>.</summary>
    internal double PlayerChill(double now) { lock (_lock) return HasBuff(PlayerId, "chilled", now) ? _playerChill : 0; }
    /// <summary>A chill on the player may be more than 50 % (<c>Game_POE2_CHILL_BEYOND_50=0</c>: held there, and rounded).</summary>
    public static bool ChillBeyond50 { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_CHILL_BEYOND_50") != "0";
    private double _playerChill;   // percent, of the last chill

    public double PlayerShock(double now) { lock (_lock) return PlayerShockNow(now); }

    // What the curses on the player give of a resistance, for a hit that the combat rules do not work out (PlayerResistance has it too).
    private int CursedResistance(Poe2DamageType type) =>
        type == Poe2DamageType.Physical ? 0 : PlayerDebuffStat(type == Poe2DamageType.Chaos ? CurseChaos : CurseElements);

    // The i-th monster's (or a boss's) hit of `damage` on the player, before it lands: its types, a shock's more damage
    // taken and an active resistance charm. The damage that lands.
    private int PlayerHitTaken(int monster, Poe2Monsters.Attack attack, int damage, double now)
    {
        (_playerHitParts, _playerHitRaw, _playerHitPrevented) = ([], [], 0);
        bool own = attack.Effect == OwnHitEffect;   // a hit without an attacker (Scold's Bridle)
        if (!PlayerAilments && !CombatRules || !own && (monster < 0 || monster >= _monsters.Count)) return damage;
        _mitigatedFrom = monster;
        _playerHitKind = own ? Poe2HitTypes.Physical : HitKindOf(monster, attack);
        // The ascendancies' "taken as" (Infernalist's Altered Flesh, Shaman's Avatar of Evolution) before mitigation.
        var keystones = PassiveStatBag();
        double knight = KnightTakenMore(keystones, now);
        const string AsLightning = "physical_hit_and_dot_damage_%_taken_as_lightning";
        if (ActiveBlocking && S(keystones, AsLightning + "_while_active_blocking") is > 0 and var blocking)
            keystones = new(keystones) { [AsLightning] = S(keystones, AsLightning) + blocking };
        var split = _playerHitKind.Split(damage);
        if (_physicalLuck < 1) split = [.. split.Select(p => (p.Type, p.Type == Poe2DamageType.Physical ? (int)Math.Round(p.Amount * _physicalLuck, MidpointRounding.AwayFromZero) : p.Amount))];
        var raw = Poe2PassiveStats.TakenAs(keystones, own ? split : EnemyGains(monster, UnluckyLightning(split), now)).ToList();
        if (HitStats) raw = TakenAsRandomElement(raw, keystones.GetValueOrDefault("physical_damage_from_hits_%_taken_as_random_element"), AilmentRandom);
        if (HitStats) raw = TakenAsRandomElement(raw, keystones.GetValueOrDefault("chaos_damage_from_hits_%_taken_as_random_element"), AilmentRandom, Poe2DamageType.Chaos);
        raw = WithoutAvoided(raw, now);
        _defendsWith = DefendsWith(monster, attack.Projectile is not null, now);
        // Wave 104 (Game_POE2_COMBAT_RULES): armour on the physical part, the resistances (a charm's among them) on the
        // others; without the rules only an active resistance charm.
        var cloaked = Cloaked(raw);
        _treatedAs90 = Roll(S(CombatStatsLocked(now), TreatsAs90));   // Seraph's Heart: one roll for the hit
        var mitigated = cloaked
            .Select(p => (p.Type, Amount: CombatRules ? MitigatePart(p.Type, p.Amount, now, monster)
                : (int)Math.Round(p.Amount * (1 - (CharmResistance(p.Type, now) + CursedResistance(p.Type)) / 100.0), MidpointRounding.AwayFromZero)))
            // Chronomancer's "Take {0}% less Damage"; Chaos Inoculation's "Immune to Chaos Damage".
            .ToList();
        double mountain = MountainTaken(mitigated.Sum(p => p.Amount), now);
        var parts = mitigated
            .Select(p => (p.Type, Amount: (int)Math.Round(p.Amount * Poe2PassiveStats.TakenMore(keystones, p.Type) * AdaptedTaken(keystones, p.Type, now) * knight * mountain
                * UniqueTaken(p.Type, now) * PlatesTaken() * InfluxTaken(now, hit: true), MidpointRounding.AwayFromZero)))
            .Select(p => (p.Type, Amount: p.Type switch
            {
                Poe2DamageType.Physical => Math.Max(0, p.Amount + PhysicalAttackTaken(attack)),
                Poe2DamageType.Cold when p.Amount > 0 && HitStats && Poe2PassiveStats.Enabled => Math.Max(0, p.Amount + S(PassiveStatBag(), "cold_damage_taken_+")),
                _ => p.Amount,
            }))
            .Select(p => (p.Type, Amount: DefilerTakes(p.Type, p.Amount)))
            .Where(p => p.Amount > 0).ToList();
        _treatedAs90 = false;
        Adapt(keystones, parts, now);
        _playerHitPrevented = cloaked.Where(p => p.Type == Poe2DamageType.Physical).Sum(p => p.Amount)
            - parts.Where(p => p.Type == Poe2DamageType.Physical).Sum(p => p.Amount);
        // A shock last: "The target's modifiers to Damage taken apply after their mitigation" (KeywordPopups Premitigation).
        if (now < _playerShockUntil)
            parts = [.. parts.Select(p => (p.Type, (int)Math.Round(p.Amount * ShockedTaken(now), MidpointRounding.AwayFromZero)))];
        (_playerHitParts, _playerHitRaw) = (parts, raw);
        _defendsWith = 1;
        NoteElements(now);
        if (LastDefence != DefenceOutcome.Blocked)
        {
            StoreInIronWard(_playerHitPrevented);
            StoreInStoneWard(_playerHitPrevented, now);
        }
        return parts.Sum(p => p.Amount);
    }

    // What a shock makes of the damage the player takes, on top of its other increased and reduced damage taken (already in the amount): the
    // client has both in one sum (damage_taken_+%: base_damage_taken_+% and base_damage_taken_+%_from_shock), so 10 % reduced and a
    // shock of 20 % are 1.10 together, not 0.90 x 1.20.
    private double ShockedTaken(double now)
    {
        double other = 1 + S(PassiveStatBag(), "base_damage_taken_+%") / 100.0;
        return now >= _playerShockUntil || other <= 0 ? 1 : Math.Max(0, other + PlayerShockNow(now)) / other;
    }

    // The same of damage over time, which Withered raises too, whatever its type (KeywordPopups Withered: "5% increased Damage Over Time
    // Taken"; hits are not raised). On a monster the client has them in the same sum (AlsoTaken).
    private double OverTimeTaken(double now)
    {
        double other = 1 + S(PassiveStatBag(), "base_damage_taken_+%") / 100.0;
        double shock = CombatRules ? PlayerShockNow(now) : 0;
        return other <= 0 ? 1 : Math.Max(0, other + shock + PlayerWitheredTaken(now)) / other;
    }

    // The last hit's damage of a type, after mitigation.
    private int HitPart(Poe2DamageType type) => _playerHitParts.Where(p => p.Type == type).Sum(p => p.Amount);

    /// <summary>The player's elemental ailment threshold now.</summary>
    internal double PlayerAilmentThreshold(double now) => Poe2PassiveStats.AilmentThreshold(CombatStatsLocked(now),
        Math.Max(1, Math.Round(LifeForThresholds(CurrentSheet()) * Poe2AilmentConstants.PlayerAilmentThresholdLifeFactor, MidpointRounding.AwayFromZero))   // whole (0x14264329a)
            // Polish That Gear, "Gain {0}% of Evasion Rating as extra Ailment Threshold".
            + ArmourAndEvasionLocked(now).Evasion * S(CombatStatsLocked(now), "evasion_rating_%_to_gain_as_ailment_threshold") / 100.0, CurrentSheet().Dexterity,
        Poe2PassiveStats.ThresholdPool(PassiveStatBag(), _maximumEnergyShield, _maximumMana)) * SteadfastMore("ailment");

    // After a hit that the player survived: its ailments, their buffs and the charms they trigger; `monster` dealt it (-1: none to reflect to).
    private IEnumerable<byte[]> AilmentsOnPlayer(double now, int monster = -1)
    {
        _charmCause = monster;
        try { return AilmentsOfHit(now, monster).ToList(); }
        finally { _charmCause = -1; }
    }

    private IEnumerable<byte[]> AilmentsOfHit(double now, int monster)
    {
        bool harmless = BlindedWithoutAilments(monster, now);   // no bleeding, ignite or poison
        if (!PlayerAilments || _playerLife <= 0 || _playerHitParts.Count == 0) yield break;
        var hit = _playerHitKind;
        int physical = HitPart(Poe2DamageType.Physical), fire = HitPart(Poe2DamageType.Fire), cold = HitPart(Poe2DamageType.Cold),
            lightning = HitPart(Poe2DamageType.Lightning), chaos = HitPart(Poe2DamageType.Chaos);
        // As on a monster (ApplyHitAilments): chill and Flammability by the hit before the defences, the freeze's build-up and the
        // chance to shock by what they left. By Path of Building for the player's own hits; the client defines each ailment once for
        // players and non-players and names only other durations, so the rule is taken to be the same (inferred).
        int Before(Poe2DamageType type, int landed) => !CombatRules || landed <= 0 ? landed : _playerHitRaw.Where(p => p.Type == type).Sum(p => p.Amount);
        // "All Damage from Hits Contributes to ..." (all_damage_can_chill, _shock, _ignite; client 0x142706b30, 0x142707000, 0x142706750).
        int landedAll = _playerHitParts.Sum(p => p.Amount), beforeAll = CombatRules ? _playerHitRaw.Sum(p => p.Amount) : landedAll;
        bool allIgnites = hit.Has("all_damage_can_ignite");
        int chilling = hit.Has("all_damage_can_chill") || AllDamageChillsYou(now) ? beforeAll : Before(Poe2DamageType.Cold, cold),
            flaming = allIgnites ? beforeAll : Before(Poe2DamageType.Fire, fire), shocking = hit.Has("all_damage_can_shock") ? landedAll : lightning;
        // The threshold with the passives' ailment threshold stats (Poe2PassiveStats.AilmentThreshold).
        double threshold = PlayerAilmentThreshold(now);
        var sent = new List<byte[]>();
        // Damage taken of a type: the resistance charms (wave 95).
        foreach (var (type, amount) in new[] { (DamageType.Fire, fire), (DamageType.Cold, cold), (DamageType.Lightning, lightning),
                     (DamageType.Chaos, chaos) })
            sent.AddRange(OnPlayerDamageTaken(type, amount, now));

        // "All Damage taken from Hits Contributes to Magnitude of Chill inflicted on you" (0x142707910): also what cold itself may not.
        if (chilling > 0 && (AllDamageChillsYou(now) || !hit.Has("cold_damage_cannot_chill")) && !hit.Has("never_freeze_or_chill")
            && !PlayerAilmentImmune(PlayerAilmentPoe2.Chill, now) && !Avoids("chill", now))
        {
            double effect = Poe2AilmentConstants.ChillEffectMultiplier * chilling / threshold
                * (1 + hit.Stat("active_skill_chill_effect_+%_final") / 100.0) * (1 + hit.Stat("stormweaver_chill_effect_+%_final") / 100.0);
            double inflicted = Math.Min(Poe2AilmentConstants.ChillMaxEffect, effect);
            effect *= SelfEffect("chill_effectiveness", now);
            // "Chills from your Hits always reduce Action Speed by at least {0}%" (client 0x1427898a0): also one that would be too weak (inferred).
            int least = hit.Stat("chill_minimum_slow_%");
            effect = Math.Max(effect, least);
            bool lands = least > 0 || effect >= Poe2AilmentConstants.ChillMinimumEffect - 1e-9;
            // Not held at the monsters' 50: 76 of 101 gave 75, 48 of 101 gave 47, 18 of 51 gave 35, cut (official, 28 Dec, 1.0.1). More
            // than 75 was not seen, and all slows together are held there (MostSlowed).
            effect = ChillBeyond50 ? Math.Min(-MostSlowed, effect) : Math.Min(Poe2AilmentConstants.ChillMaxEffect, effect);
            if (lands)
            {
                _playerChill = effect;
                sent.AddRange(ApplyBuff(PlayerId, "chilled", OnSelf("chill", Poe2AilmentConstants.ChillSecondsPlayer, now), now, values: [(ChillReversed(now) ? 1 : -1) * (ChillBeyond50 ? (int)(effect + 1e-6) : (int)Math.Round(effect))]));
                sent.AddRange(PlayerAilmentNow(PlayerAilmentPoe2.Chill, now));   // a Slow (KeywordPopups Chill): the Silver Charm
                sent.AddRange(ReflectChill(monster, inflicted / 100, now));
            }
        }
        if (cold > 0 && !PlayerFrozen(now) && !hit.Has("never_freeze") && !hit.Has("never_freeze_or_chill")
            && !PlayerAilmentImmune(PlayerAilmentPoe2.Freeze, now))
        {
            double gain = cold * Poe2AilmentConstants.FreezeDamageScalePlayer * (1 + hit.Stat("active_skill_hit_damage_freeze_multiplier_+%_final") / 100.0)
                / _playerThresholdModifiers.Factor(now);
            double freezeAt = PlayerFreezeThreshold(now);
            _playerFreezeThreshold = freezeAt;
            if (_playerFreezeBar.Add(gain, freezeAt, now)) sent.AddRange(FreezePlayer(now));
        }
        if (shocking > 0 && !hit.Has("never_shock") && !PlayerAilmentImmune(PlayerAilmentPoe2.Shock, now)
            && Rolled(hit.Has("always_shock") ? 1 : shocking / threshold * Poe2AilmentConstants.ShockChanceMultiplier / 100.0
                * (1 + hit.Stat("shock_chance_+%") / 100.0) * (1 + hit.Stat("active_skill_shock_chance_+%_final") / 100.0))
            && !Avoids("shock", now))
        {
            sent.AddRange(ShockPlayer(Poe2AilmentConstants.BaseShockMagnitude / 100.0 * SelfEffect("shocked_effect", now), OnSelf("shock", Poe2AilmentConstants.ShockSecondsPlayer, now), now));
            sent.AddRange(PlayerAilmentNow(PlayerAilmentPoe2.Shock, now));
            sent.AddRange(ReflectShock(monster, Poe2AilmentConstants.BaseShockMagnitude / 100.0, now));
        }
        // "Flammability cannot be inflicted on you": nothing to ignite by.
        bool burns = !harmless && flaming > 0 && (allIgnites ? landedAll : fire) > 0 && S(CombatStatsLocked(now), "cannot_gain_flammability") == 0 && !hit.Has("never_ignite") && !PlayerAilmentImmune(PlayerAilmentPoe2.Ignite, now);
        if (burns)
        {
            _playerFlammability.Add(flaming / threshold * Poe2AilmentConstants.IgniteChanceMultiplier
                * (1 + hit.Stat("ignite_chance_+%") / 100.0) * (1 + hit.Stat("active_skill_ignite_chance_+%_final") / 100.0),
                Poe2AilmentConstants.FlammabilitySecondsPlayer, now);
            sent.AddRange(ShowFlammability(PlayerId, _playerFlammability, now, added: true));
        }
        if (burns && Rolled(hit.Has("always_ignite") ? 1 : _playerFlammability.Sum(now) / 100))
        {
            sent.AddRange(AddPlayerDot("ignite", IgniteBase(allIgnites, allIgnites ? landedAll : fire, now) * Poe2AilmentConstants.IgnitePercentPerMinute / 6000.0 * SelfEffect("ignite_effect", now), OnSelf("ignite", Poe2AilmentConstants.IgniteSeconds, now),
                stacks: false, "ignited", now));
            sent.AddRange(PlayerAilmentNow(PlayerAilmentPoe2.Ignite, now));
        }
        if (!harmless && physical + chaos > 0 && !PlayerAilmentImmune(PlayerAilmentPoe2.Poison, now) && Rolled(PoisonChance(hit) + S(CombatStatsLocked(now), "chance_to_be_poisoned_%") / 100.0))
        {
            sent.AddRange(AddPlayerDot("poison", PoisonBase(physical + chaos, now) * Poe2AilmentConstants.PoisonPercentPerMinute / 6000.0,
                OnSelf("poison", Poe2AilmentConstants.PoisonSeconds, now), stacks: true, "poison", now, 1 + AdditionalPoisons(hit, monster), monster));
            sent.AddRange(PlayerAilmentNow(PlayerAilmentPoe2.Poison, now));
        }
        if (!harmless && physical > 0 && !PlayerAilmentImmune(PlayerAilmentPoe2.Bleed, now)
            && !(_playerHitDeflected && S(CombatStatsLocked(now), "deflected_hits_cannot_inflict_bleeding_on_self") != 0) && Rolled(BleedChance(hit) + S(CombatStatsLocked(now), "receive_bleeding_chance_%_when_hit") / 100.0))
        {
            sent.AddRange(AddPlayerDot("bleeding", BleedingBase(physical, now) * Poe2AilmentConstants.BleedingPercentPerMinute / 6000.0
                * Math.Max(0, 1 + S(CombatStatsLocked(now), "base_bleeding_magnitude_+%_on_self") / 100.0),
                OnSelf("bleed", Poe2AilmentConstants.BleedingSecondsPlayer, now), stacks: false, "bleeding", now));
            sent.AddRange(PlayerAilmentNow(PlayerAilmentPoe2.Bleed, now));
        }
        sent.AddRange(DebuffsOfHit(hit, hit.Attack, _playerHitDeflected, now));
        foreach (var m in sent) yield return m;
    }

    // How strong an ailment is on the player: "{0}% increased Magnitude of Ignite on you", "increased Effect of Chill on you",
    // "increased effect of Shock on you" (the client's 0x1427debd0, 0x1427de890, 0x1427dea30).
    private double SelfEffect(string ailment, double now) =>
        !HitStats ? 1 : Math.Max(0, 1 + (S(CombatStatsLocked(now), ailment + "_on_self_+%")
            + (ailment is "chill_effectiveness" or "shocked_effect" ? S(CombatStatsLocked(now), "non_damaging_ailment_effect_+%_on_self") : 0)) / 100.0);   // 0x1427d92f0, in the one sum

    // How long an ailment lasts on the player: its own and the general increase add up (the client's 0x14278af60 for poison,
    // 0x14278a050 for bleeding), and "Debuffs on you expire {0}% faster" runs its time faster.
    private double OnSelf(string ailment, double seconds, double now)
    {
        if (!HitStats) return seconds;
        var s = CombatStatsLocked(now);
        return seconds * SelfDurationFactor(ailment, s) / Math.Max(0.01, 1 + S(s, "debuff_time_passed_+%") / 100.0);
    }

    private double SelfDurationFactor(string ailment, Dictionary<string, int> s) => SelfAilmentMore(ailment) * Math.Max(0, 1
        + (S(s, $"self_{ailment}_duration_+%") - S(s, $"base_self_{ailment}_duration_-%") + S(s, "base_all_ailment_duration_on_self_+%")
            - (ailment is "poison" or "bleed" ? 0 : S(s, "self_elemental_status_duration_-%"))) / 100.0);

    // A damaging ailment's base from the hit's part of a type: the part that landed, or under the combat rules (wave
    // 104) the part before mitigation with the type's resistance on the damage over time (none on a bleed).
    private double DotBase(Poe2DamageType type, int landed, double now) =>
        !CombatRules ? landed : DotTaken(type, _playerHitRaw.Where(p => p.Type == type).Sum(p => p.Amount), now);

    // Ignite: the fire damage, or with "All Damage ... Contributes to ... Ignite Magnitudes" all of it, as fire damage over time.
    private double IgniteBase(bool all, int landed, double now) => !all ? DotBase(Poe2DamageType.Fire, landed, now)
        : !CombatRules ? landed : DotTaken(Poe2DamageType.Fire, _playerHitRaw.Sum(p => p.Amount), now);

    // Poison: the physical and chaos before mitigation, as chaos damage over time (chaos resistance).
    private double PoisonBase(int landed, double now) =>
        !CombatRules ? landed : DotTaken(Poe2DamageType.Chaos,
            _playerHitRaw.Where(p => p.Type is Poe2DamageType.Physical or Poe2DamageType.Chaos).Sum(p => p.Amount), now);

    /// <summary>A hit's chance (0–1) to poison: always with global_poison_on_hit, else base_chance_to_poison_on_hit_%.</summary>
    public static double PoisonChance(Poe2HitTypes.Hit hit) =>
        hit.Has("global_poison_on_hit") || hit.Has("base_poison_on_hit") ? 1
            : Math.Clamp((hit.Stat("base_chance_to_poison_on_hit_%") + hit.Stat("poison_on_hit_%")) / 100.0, 0, 1);

    /// <summary>A hit's chance (0–1) to bleed: always with attacks_inflict_bleeding_on_hit, else its chance stats.</summary>
    public static double BleedChance(Poe2HitTypes.Hit hit) =>
        hit.Has("attacks_inflict_bleeding_on_hit") || hit.Has("global_bleed_on_hit") ? 1
            : Math.Clamp((hit.Stat("bleed_on_hit_with_attacks_%") + hit.Stat("base_chance_to_inflict_bleeding_%")) / 100.0, 0, 1);

    // "{0}% chance to Avoid being Shocked", "... Chilled": base_avoid_shock_% (0x142750ba0) and base_avoid_chill_% (0x14274f8d0).
    private bool Avoids(string ailment, double now) => Rolled(S(CombatStatsLocked(now), $"base_avoid_{ailment}_%") / 100.0);

    private bool Rolled(double chance) => chance >= 1 || chance > 0 && AilmentRandom.NextDouble() < chance;

    // Frozen: the attack in progress is lost, the player stands, skill uses are dropped (PlayerStunBlocks) until it thaws.
    // A held skill's hold stays and goes on after the thaw, as after a heavy stun (InstanceSessionPoe2.Stun.cs).
    private IEnumerable<byte[]> FreezePlayer(double now)
    {
        double seconds = OnSelf("freeze", Poe2AilmentConstants.FreezeSecondsPlayer, now);
        _playerFrozenUntil = now + seconds;
        _playerThresholdModifiers.Add(Poe2AilmentConstants.FreezeThresholdModifier, Poe2AilmentConstants.FreezeModifierSeconds, now);
        InterruptActions(now);
        foreach (var m in ApplyBuff(PlayerId, "frozen", seconds, now)) yield return m;
        foreach (var m in PlayerAilmentNow(PlayerAilmentPoe2.Freeze, now)) yield return m;
    }

    // "Targets can be affected by {0:+d} of your Poisons at the same time", of the attack or of the monster's modifiers. No monster of the
    // data has it.
    private int AdditionalPoisons(Poe2HitTypes.Hit hit, int monster) =>
        Math.Max(0, hit.Stat("number_of_additional_poison_stacks") + (monster >= 0 ? ModAndAuraStat(monster, "number_of_additional_poison_stacks") : 0));

    // A damage over time on the player (LayDot). `stacks`: its buff counts those that deal damage; `limit` and `by`: how many of an
    // inflicter's do so at a time, and which monster that is.
    private IEnumerable<byte[]> AddPlayerDot(string kind, double perSecond, double seconds, bool stacks, string? buff, double now, int limit = 1, int by = -1)
    {
        if (perSecond <= 0 || kind == "poison" && S(CombatStatsLocked(now), "immune_to_poison") != 0
            || kind == "bleeding" && Shapeshifted && S(CombatStatsLocked(now), "immune_to_bleeding_while_shapeshifted") != 0) return [];
        // "Damaging Ailments Cannot Be inflicted on you while you already have one".
        if (kind is "ignite" or "poison" or "bleeding" && _playerDots.Any(d => now < d.Until && d.Kind is "ignite" or "poison" or "bleeding")
            && S(CombatStatsLocked(now), "cannot_have_more_than_1_damaging_ailment") != 0) return [];
        if (_playerDots.Count == 0) (_playerDotFrom, _playerDotDue, _playerDotChaosDue, _playerDotPastShieldDue) = (now, 0, 0, 0);
        var old = stacks ? null : _playerDots.Where(d => d.Kind == kind && now < d.Until).MaxBy(d => d.PerSecond);
        var application = measure?.Emit("ailment_apply", now, null, PlayerId, new { kind, perSecond, seconds, stacks,
            prior = old?.Trace?.Id, prior_rate = old?.PerSecond });
        double oldRate = old?.PerSecond ?? 0;
        if (LayDot(_playerDots, kind, perSecond, now + seconds, now, limit, by) is { } laid && (laid != old || perSecond > oldRate)) laid.Trace = application;
        if (buff is null) return [];     // its buff is shown elsewhere (a monster's cold drain, InstanceSessionPoe2.Monsters.cs)
        double until = _playerDots.Where(d => d.Kind == kind).Max(d => d.Until);
        if (stacks) _playerPoisonsShown = PoisonsOnPlayer(now);
        return ApplyBuff(PlayerId, buff, until - now, now, stacks: stacks ? _playerPoisonsShown : 1);
    }

    private int _playerPoisonsShown;

    private int PoisonsOnPlayer(double now) => _playerDots.Count(d => d.Kind == "poison" && Deals(_playerDots, d, now));

    // The poison's buff counts those that deal their damage: fewer when some have ended.
    private IEnumerable<byte[]> ShowFewerPoisons(double now)
    {
        if (PoisonsOnPlayer(now) is not (> 0 and var left) || left == _playerPoisonsShown || !HasBuff(PlayerId, "poison", now)) return [];
        _playerPoisonsShown = left;
        return ApplyBuff(PlayerId, "poison", _playerDots.Where(d => d.Kind == "poison").Max(d => d.Until) - now, now, stacks: left);
    }

    // Wave 95's hook: a charm's immunity has just started while the player has the ailment that set it off. The ailment
    // and its buff are taken off.
    partial void CleansePlayerAilment(PlayerAilmentPoe2 ailment, double now, List<byte[]> sent)
    {
        switch (ailment)
        {
            case PlayerAilmentPoe2.Freeze:
                _playerFrozenUntil = Math.Min(_playerFrozenUntil, now);
                HoldWalk(now);   // thawed: the held direction walks on at once, or when a stun ends
                _playerFreezeBar.Value = 0;
                sent.AddRange(RemoveBuff(PlayerId, "frozen"));
                break;
            case PlayerAilmentPoe2.Chill: sent.AddRange(RemoveBuff(PlayerId, "chilled")); break;
            case PlayerAilmentPoe2.Shock:
                _playerShockUntil = Math.Min(_playerShockUntil, now);
                sent.AddRange(RemoveBuff(PlayerId, "shocked"));
                break;
            case PlayerAilmentPoe2.Ignite:
                _playerFlammability.Clear();
                sent.AddRange(ShowFlammability(PlayerId, _playerFlammability, now));
                CureDot("ignite", "ignited");
                break;
            case PlayerAilmentPoe2.Poison: CureDot("poison", "poison"); break;
            case PlayerAilmentPoe2.Bleed: CureDot("bleeding", "bleeding"); break;
            case PlayerAilmentPoe2.Curse: sent.AddRange(RemovePlayerCurses(int.MaxValue, now)); break;
        }

        void CureDot(string kind, string buff)
        {
            _playerDots.RemoveAll(d => d.Kind == kind);
            sent.AddRange(RemoveBuff(PlayerId, buff));
        }
    }

    // The damage over time on the player since the last tick (whole points, the rest carried); all of it ends at death.
    private IEnumerable<byte[]> PlayerAilmentTick(double now)
    {
        if (_playerDots.Count == 0) yield break;
        if (_playerLife <= 0) { _playerDots.Clear(); yield break; }
        if (now - _playerDotFrom < DotTickSeconds) yield break;
        _playerDotFrom = now;
        NoteDotOnPlayer(now);
        // "Modifiers and Debuffs that affect the enemy's ability to mitigate damage (such as Shock) can affect the damage" of it.
        double raised = OverTimeTaken(now);
        double taken = TakenOverTime(now);
        double elemental = 0, untyped = 0;   // of what the energy shield can take: the elemental part (an ignite, Soulrend's) and all of it
        var contributors = measure is null ? null : new List<long>();
        foreach (var (d, damage) in CountDots(_playerDots, now))
        {
            double due = UnaffectedBy(d.Kind, now) ? 0 : damage * raised * taken;
            // KeywordPopups rows 11 and 41: damage from bleeding and poison bypasses the energy shield.
            if (d.Kind is "bleeding" or "poison") _playerDotPastShieldDue += due;
            else if (d.Kind.EndsWith("_chaos", StringComparison.Ordinal)) _playerDotChaosDue += due;
            else _playerDotDue += due;
            if (d.Kind is not ("bleeding" or "poison")) untyped += due;
            if (d.Kind == "bleeding" || d.Kind.EndsWith("_physical", StringComparison.Ordinal)) LosesBlood(due);
            if (d.Kind == "ignite" || d.Kind.EndsWith("_fire", StringComparison.Ordinal) || d.Kind.EndsWith("_cold", StringComparison.Ordinal)
                || d.Kind.EndsWith("_lightning", StringComparison.Ordinal)) elemental += due;
            var component = measure?.Emit("ailment_tick", now, null, PlayerId, new { d.Kind, d.PerSecond, due, expires = now >= d.Until }, parent: d.Trace);
            if (component is not null) contributors!.Add(component.Id);
        }
        _playerDots.RemoveAll(d => now >= d.Until);
        foreach (var m in ShowFewerPoisons(now)) yield return m;
        int chaos = (int)_playerDotChaosDue, whole = (int)_playerDotDue + chaos, past = (int)_playerDotPastShieldDue;
        _playerDotDue -= whole - chaos;
        _playerDotChaosDue -= chaos;
        _playerDotPastShieldDue -= past;
        if (whole + past > 0)
        {
            using var aggregate = measure?.Enter(measure.Emit("dot_application", now, null, PlayerId, new { whole, past, contributors = contributors?.ToArray(),
                remainder = _playerDotDue + _playerDotChaosDue + _playerDotPastShieldDue }));
            foreach (var m in GroundDamagePlayer(whole, now, chaos: chaos, elemental: untyped > 0 ? elemental / untyped : 0)) yield return m;
            foreach (var m in GroundDamagePlayer(past, now, pastShield: true)) yield return m;
        }
    }

    // A resurrection: the player's ailments and debuffs are gone.
    internal List<byte[]> ClearPlayerAilments(double now)
    {
        _playerDots.Clear();
        _playerFreezeBar.Value = 0;
        _playerFlammability.Clear();
        _playerThresholdModifiers.Clear();
        _playerFrozenUntil = _playerShockUntil = _playerImprisonedUntil = double.NegativeInfinity;
        return [.. ShowFlammability(PlayerId, _playerFlammability, now), .. ClearPlayerDebuffs(now)];
    }
}
