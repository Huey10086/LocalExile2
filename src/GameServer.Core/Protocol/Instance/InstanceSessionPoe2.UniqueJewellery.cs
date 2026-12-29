using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// What unique rings, amulets, belts, flasks and charms do (Agents/docs/poe2-uniques-jewellery.md). Where the client works a value
/// out its function is named; the client does not read the others, so they do what their text says.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // ---- Life recovery ----

    // "Life Regeneration is applied to Energy Shield instead" (0x142651890: the life regeneration is then 0), and Igniferis' "Life
    // Recovery from Regeneration is not applied / Every 4 seconds, Recover 4 Life for every 0.5 Life Recovery per second from Regeneration".
    private const string RegenerationToShield = "regenerate_energy_shield_instead_of_life",
        StoredRegeneration = "recover_4_life_per_30_life_regeneration_per_minute_every_4_seconds";
    private double _storedRegenerationAt = double.NaN;

    private IEnumerable<byte[]> StoreRegeneration(double perSecond, double now)
    {
        if (!Keystone(StoredRegeneration)) { _storedRegenerationAt = double.NaN; return []; }
        if (double.IsNaN(_storedRegenerationAt)) _storedRegenerationAt = now + 4;
        if (now < _storedRegenerationAt) return [];
        _storedRegenerationAt += 4;
        return RecoverPlayer(InstanceCombatPoe2.LifePool, 4 * Math.Floor(perSecond * 60 / 30 + 1e-6));
    }

    // "Life Recovery other than Flasks cannot Recover Life to above Low Life": the life that anything else recovers to.
    private int LifeRecoveryCap(string? overflows = null) => Keystone("cannot_recover_above_low_life_except_flasks") ? Math.Min(LifeRoom(overflows), (int)(_maximumLife * LowLifeFraction)) : LifeRoom(overflows);

    // "Life Recovery from Flasks also applies to Energy Shield" (0x1427afb00): what the flask gives, also what the full life has no room for.
    private IEnumerable<byte[]> FlaskLifeToShield(double amount, double now) =>
        amount > 0 && Keystone("life_recovery_from_flasks_also_recovers_energy_shield") ? RecoverShield(amount, now) : [];

    // "Gain {0} Rage when any Life Flask effect ends if you have at least 200 Strength".
    private IEnumerable<byte[]> LifeFlaskEnded(Recovery r, double now) => r.Pool == InstanceCombatPoe2.LifePool && _playerLife > 0
        && Poe2PassiveStats.Enabled && S(PassiveStatBag(), "gain_x_rage_on_life_flask_effect_ended_if_at_least_200_strength") is > 0 and var rage
        && CurrentSheet().Strength >= 200 ? GainRage(rage, now) : [];

    // "Recover {0}% of Missing Life before being Hit by an Enemy": missing when the hit comes, a blocked one too.
    private IEnumerable<byte[]> RecoverMissingLife() => Poe2PassiveStats.Enabled
        && S(PassiveStatBag(), "missing_life_%_gained_as_life_before_hit") is > 0 and var share && _playerLife < _maximumLife
        ? RecoverPlayer(InstanceCombatPoe2.LifePool, (_maximumLife - _playerLife) * share / 100.0) : [];

    // "{0}% of Fire Damage prevented Recouped as Life", "{0}% of Chaos damage you prevent when Hit Recouped as Life and Mana during
    // effect": prevented is what the hit had of the type and did not deal.
    private void RecoupPrevented(double now)
    {
        if (!Poe2PassiveStats.Enabled) return;
        var s = PassiveStatBag();
        double Prevented(Poe2DamageType t) => Math.Max(0, _playerHitRaw.Where(p => p.Type == t).Sum(p => p.Amount) - HitPart(t));
        double chaos = CharmStat(BangleRecoup, now) + S(s, "x%_of_chaos_damage_from_hits_prevented_recouped_as_life_and_mana") is > 0 and var bangle ? Prevented(Poe2DamageType.Chaos) * bangle / 100 : 0;
        double life = chaos + (S(s, "fire_damage_prevented_recouped_as_life_%") is > 0 and var fire ? Prevented(Poe2DamageType.Fire) * fire / 100 : 0);
        foreach (var (pool, amount) in new[] { (InstanceCombatPoe2.LifePool, life), (InstanceCombatPoe2.ManaPool, chaos) })
        {
            bool isLife = pool == InstanceCombatPoe2.LifePool;
            if (amount <= 0 || isLife && !Poe2PassiveStats.LifeRecoveryAllowed(s)) continue;
            if (double.IsNaN(_recoupFrom)) _recoupFrom = now;
            _recoup.Add(new Recoup { Pool = pool, Left = amount, PerSecond = amount / Poe2PassiveStats.Recoup(s, isLife).Seconds });
        }
    }

    // ---- Charms that do something while their effect lasts ----

    private const string BangleRecoup = "charm_x%_of_chaos_damage_from_hits_prevented_recouped_as_life_and_mana_during_effect",
        UnluckyLightningCharm = "charm_enemies_extra_damage_rolls_with_lightning_damage_during_effect";
    private static readonly string[] CharmsDuring = [BangleRecoup, UnluckyLightningCharm];
    private readonly Dictionary<string, (double Until, int Value)> _charmStats = [];

    private int CharmStat(string stat, double now) => _charmStats.TryGetValue(stat, out var held) && now < held.Until ? held.Value : 0;

    // ---- Hits on the player ----

    private double _unluckyLightning = 1;

    // "Lightning Damage of Enemies Hitting you is Unlucky": that damage rolled twice, the worse roll counts (KeywordPopups Unlucky).
    // The hit is one roll split over its types here, so its lightning part is scaled to the second roll when that one is worse.
    private void RollUnluckyLightning(Poe2Monsters.Attack attack, int rolled, double now)
    {
        _unluckyLightning = 1;
        if (rolled <= 0 || Keystone("damage_taken_from_hits_is_unlucky")
            || !Keystone("enemies_extra_damage_rolls_with_lightning_damage") && CharmStat(UnluckyLightningCharm, now) == 0) return;
        _unluckyLightning = Math.Min(1, _random.Next(attack.MinimumDamage, attack.MaximumDamage + 1) / (double)rolled);
    }

    private IReadOnlyList<(Poe2DamageType Type, int Amount)> UnluckyLightning(IReadOnlyList<(Poe2DamageType Type, int Amount)> parts) => _unluckyLightning == 1 ? parts
        : [.. parts.Select(p => (p.Type, p.Type == Poe2DamageType.Lightning ? (int)Math.Round(p.Amount * _unluckyLightning, MidpointRounding.AwayFromZero) : p.Amount))];

    // "Enemies in your Presence Gain {0}% of Damage as Extra Chaos Damage", "... of their Physical Damage as Extra Fire Damage".
    private IReadOnlyList<(Poe2DamageType Type, int Amount)> EnemyGains(int monster, IReadOnlyList<(Poe2DamageType Type, int Amount)> parts, double now)
    {
        if (!Poe2PassiveStats.Enabled) return parts;
        var s = PassiveStatBag();
        int chaos = S(s, "enemies_in_presence_non_skill_base_all_damage_%_to_gain_as_chaos"), fire = S(s, "enemies_in_presence_physical_damage_%_to_gain_as_fire");
        if (chaos <= 0 && fire <= 0 || !MonsterInPresence(monster, now)) return parts;
        int Share(double of, int percent) => (int)Math.Round(of * percent / 100.0, MidpointRounding.AwayFromZero);
        return [.. parts, (Poe2DamageType.Chaos, Share(parts.Sum(p => p.Amount), chaos)),
            (Poe2DamageType.Fire, Share(parts.Where(p => p.Type == Poe2DamageType.Physical).Sum(p => p.Amount), fire))];
    }

    // What of a hit counts for the chill on the player, all of it with base_all_damage_taken_can_chill, and while bleeding or poisoned
    // with Venopuncture or Icefang Orbit (0x142707910).
    private bool AllDamageChillsYou(double now) => Poe2PassiveStats.Enabled && PassiveStatBag() is var s
        && (S(CombatStatsLocked(now), "base_all_damage_taken_can_chill") != 0 || S(s, "all_damage_taken_chills_you_while_bleeding") != 0 && HasBuff(PlayerId, "bleeding", now)
            || S(s, "all_damage_taken_chills_you_while_poisoned") != 0 && HasBuff(PlayerId, "poison", now));

    // The same of the player's own hits on the i-th monster (0x140a73b1b, 0x140a73e13).
    private bool AllDamageChills(int i, double now) => _hitBy is null && Poe2PassiveStats.Enabled && PassiveStatBag() is var s
        && (S(s, "all_damage_to_bleeding_enemies_contributes_to_chill") != 0 && HasBuff(MonsterId(i), "bleeding", now)
            || S(s, "all_damage_to_poisoned_enemies_contributes_to_chill") != 0 && HasBuff(MonsterId(i), "poison", now));

    // The base of a bleeding on the player: "You take Fire Damage instead of Physical Damage from Bleeding" meets the fire resistance.
    private double BleedingBase(int landed, double now) => CombatRules && Keystone("bleeding_damage_on_self_taken_as_fire_instead")
        ? DotTaken(Poe2DamageType.Fire, _playerHitRaw.Where(p => p.Type == Poe2DamageType.Physical).Sum(p => p.Amount), now) : DotBase(Poe2DamageType.Physical, landed, now);

    // Damage a unique deals to its wearer ("Take {0} Fire Damage when you Ignite an Enemy"). Inferred: it is no hit, so the resistance
    // counts and the armour does not.
    private IEnumerable<byte[]> DamageYourself(Poe2DamageType type, int amount, double now) => amount <= 0 ? []
        : GroundDamagePlayer((int)Math.Round(CombatRules ? DotTaken(type, amount, now) : amount, MidpointRounding.AwayFromZero), now, elemental: type == Poe2DamageType.Fire ? 1 : 0);

    // ---- The player's hits and ailments ----

    // "Bleeding you inflict deals Fire Damage instead of Physical Damage" (0x1427066d0).
    private bool BleedsFire => _hitBy is null && Keystone("bleed_damage_applies_as_fire_instead_of_physical");

    internal bool MonsterIgnited(int i, double now) => _spellDots.Any(d => d.Monster == i && d.Key is "ignite" or ChaosIgnite && now < d.Until);

    // "Withered does not expire on Enemies Ignited by you": what was due expires with the ignite.
    private bool WitherLasts(int i, double now) => Keystone("enemies_you_ignite_wither_does_not_expire") && MonsterIgnited(i, now);
    private readonly HashSet<int> _witherWaits = [];

    // Whether the hit whose resistances are being worked out is a critical one of the player's.
    private bool _criticalHit;

    // "Critical Hits ignore Enemy Monster Elemental Resistances", "... Lightning Resistance".
    private bool CriticalIgnoresResistance(Poe2DamageType t) => _criticalHit && _hitBy is null && t is Poe2DamageType.Fire or Poe2DamageType.Cold or Poe2DamageType.Lightning
        && _criticalHit && (Keystone("critical_strikes_ignore_elemental_resistances") || t == Poe2DamageType.Lightning && Keystone("critical_strikes_ignore_lightning_resistance"));

    // "Enemies Chilled by your Hits can be Shattered as though Frozen", "Bleeding Enemies you Kill with Hits Shatter".
    private bool ShattersAsFrozen(int i, double now) => Keystone("chills_from_your_hits_cause_shattering") && now < SpellAilmentOf(i).ChillUntil
        || Keystone("shatter_on_kill_vs_bleeding_enemies") && _spellDots.Any(d => d.Monster == i && d.Key == "bleeding" && now < d.Until);

    // "Inevitable Attack Critical Hits": KeywordPopups InevitableCriticalHits, "Hits which could potentially be a Critical Hit but do not
    // roll a Critical Hit will re-roll Critical Hit chance until they succeed. Hits have 50% less Critical Damage Bonus for each time".
    // Gives the roll that counts and what is left of the bonus. Inferred: the 50 % add up (the stat is one "final" per failed roll, and
    // Path of Building adds them), so after two failed rolls nothing is left and the rolling can end.
    private (double? Roll, double BonusKept) InevitableAttackCritical(double? roll, double chance)
    {
        if (_hitBy is not null || chance <= 0 || roll is not { } r || r < chance || !Poe2PassiveStats.Enabled) return (roll, 1);
        int each = S(PassiveStatBag(), "attack_hits_eventually_crit_with_critical_strike_multiplier_+%_final_per_failed_roll");
        if (each >= 0) return (roll, 1);
        double kept = 1;
        while (r >= chance)
        {
            kept = Math.Max(0, kept + each / 100.0);
            r = kept > 0 ? CombatRandom.NextDouble() * 100 : 0;
        }
        return (r, kept);
    }

    // "{0}% chance for Spell Damage with Critical Hits to be Lucky", of the spell hit that has just rolled its critical hit.
    private bool LuckySpellCritical() => LastSpellCritical && _hitBy is null && Poe2PassiveStats.Enabled
        && S(PassiveStatBag(), "spell_critical_hit_chance_%_for_lucky_damage") is > 0 and var lucky && Chance(lucky);

    // Evergrasping Ring. A full hit gains chaos alongside other gains, from the same base.
    private int AllyChaosPercent(Minion m, double now) =>
        PresenceStat(m, "allies_in_presence_non_skill_base_all_damage_%_to_gain_as_chaos", now);

    // "Reflects opposite Ring" (Kalandra's Touch): the other ring's stats in the place of its own, none beside another of its kind.
    // "Can't use other Rings" (Thief's Torment): the others give nothing (inferred: they may still be worn; of two such rings the first
    // counts). The ring in the row. Inferred: the third ring has no opposite, so it reflects none and none reflects it.
    private (Item Item, Poe2Items.ItemType Type)? RingOf(byte row)
    {
        (Item, Poe2Items.ItemType)? Worn(byte r) => ActiveRows.Contains(r) && Equipment[r].Items.FirstOrDefault() is { } worn
            && _itemTypesByHash.GetValueOrDefault(worn.Item.TypeHash) is { } type ? (worn.Item, type) : null;
        bool Has((Item Item, Poe2Items.ItemType Type)? ring, string stat) => ring is { } r
            && Poe2ItemProperties.Stats(r.Item, r.Type, _modTable, Poe2Uniques.Current).Any(s => s.Id == stat && s.Value != 0);
        var own = Worn(row);
        if (!Poe2PassiveStats.Enabled || own is null) return own;
        var other = row == Poe2Equipment.Ring3Row ? null : Worn(row == Poe2Equipment.Ring1Row ? Poe2Equipment.Ring2Row : Poe2Equipment.Ring1Row);
        byte alone = new[] { Poe2Equipment.Ring1Row, Poe2Equipment.Ring2Row, Poe2Equipment.Ring3Row }.FirstOrDefault(r => Has(Worn(r), "local_ring_disable_other_ring"));
        if (alone != 0 && alone != row) return null;
        if (!Has(own, "local_ring_duplicate_other_ring")) return own;
        return Has(other, "local_ring_duplicate_other_ring") || Has(own, "local_ring_disable_other_ring") ? null : other;
    }

    // "After killing 1000 monsters while the amulet is equipped, it will hatch" (Serpent's Egg): it gets one of its modifiers more. Every
    // kill that rewards the player counts, a minion's too (inferred). Saved with every kill, as the experience is.
    private IEnumerable<byte[]> HatchOnKill()
    {
        if (!Poe2PassiveStats.Enabled || !ActiveRows.Contains(Poe2Equipment.AmuletRow)) return [];
        var row = Equipment[Poe2Equipment.AmuletRow];
        if (row.Items.FirstOrDefault() is not { Item.Hatching: { } count } worn) return [];
        byte[][] sent = [];
        if (--count.Left <= 0 && UniqueName(worn.Item) is { } name && Poe2UniqueJewels.Current.Hatched(name, _random) is { } mod
            && row.Replace(worn.Id, worn.Item with { Hatching = null, Mods = [.. worn.Item.Mods, mod] }) is { } change)
            sent = [change, .. EquipmentChanged()];
        ItemsChanged();
        return sent;
    }

    // "Ignites you inflict on Blinded targets deal Damage {0}% faster": per cent for the one sum in IgniteFaster.
    private int BlindedIgniteFaster(int i, double now) => _hitBy is not null || !Poe2PassiveStats.Enabled || !MonsterBlinded(i, now) ? 0
        : S(PassiveStatBag(), "ignites_you_inflict_on_blinded_targets_deal_damage_+%_faster");

    // "Targets Blinded by you cannot inflict Damaging Ailments" (KeywordPopups DamagingAilments: Bleeding, Ignite and Poison); only the
    // player blinds monsters here.
    private bool BlindedWithoutAilments(int monster, double now) =>
        monster >= 0 && Keystone("enemies_blinded_by_you_cannot_inflict_damaging_ailments") && MonsterBlinded(monster, now);

    // "Life and Mana Flasks can be equipped in either slot". A flask in the other's slot stays there without the belt, as a charm does.
    private const string SpecificSkillLevel = "unique_jewel_specific_skill_level_+_";

    // "+{0} to Level of all {1} Skills" (Prism of Belief, of which one may be in the tree).
    private static int SpecificSkillLevels(IReadOnlyList<KeyValuePair<string, int>> stats, Poe2Gems.Gem gem) =>
        Poe2Uniques.Current.SpecificSkills.TryGetValue(stats.FirstOrDefault(s => s.Key == SpecificSkillLevel + "skill").Value, out var gems)
            && gems.Contains(gem.Id, StringComparer.OrdinalIgnoreCase) ? stats.FirstOrDefault(s => s.Key == SpecificSkillLevel + "level").Value : 0;

    private bool EitherFlaskSlot => Keystone("life_and_mana_flasks_can_be_equipped_in_either_slot");

    // A ring's lines for the slot it is in: "Left ring slot: ..." (the first ring's), "Right ring slot: ...".
    private int RingSlot(byte row, string stat) => Poe2PassiveStats.Enabled && ActiveRows.Contains(row) && Equipment[row].Items.FirstOrDefault() is { } worn
        && _itemTypesByHash.GetValueOrDefault(worn.Item.TypeHash) is { } type ? WornStats(row, worn.Item, type, false).Where(s => s.Id == stat).Sum(s => s.Value) : 0;

    // "Projectiles from Spells ..." of the player's own spells, as the skill's own stats of the same meaning.
    private int SpellProjectileStat(string stat) => stat == "number_of_chains" ? RingSlot(Poe2Equipment.Ring2Row, "local_right_ring_slot_number_of_additional_chains_for_spell_projectiles") : 0;
    private bool SpellProjectileFlag(string flag) => flag switch
    {
        "projectiles_cannot_pierce" => Keystone("projectiles_from_spells_cannot_pierce"),
        "projectiles_cannot_chain" => RingSlot(Poe2Equipment.Ring1Row, "local_left_ring_slot_projectiles_from_spells_cannot_chain") != 0,
        "projectiles_fork" => RingSlot(Poe2Equipment.Ring1Row, "local_left_ring_slot_projectiles_from_spells_fork") != 0,
        "projectiles_cannot_fork" => RingSlot(Poe2Equipment.Ring2Row, "local_right_ring_slot_projectiles_from_spells_cannot_fork") != 0,
        _ => false,
    };

    // "Wind Skills which can be boosted by Elemental Ground Surfaces count as being boosted by ... Ground", with The Taming's chance of
    // each. Ours: rolled when the skill is used.
    private IEnumerable<DamageType> CountedGrounds()
    {
        foreach (var (ground, type) in new[] { ("ignited", DamageType.Fire), ("chilled", DamageType.Cold), ("shocked", DamageType.Lightning) })
            if (Keystone($"wind_skills_count_as_empowered_by_{ground}_ground")
                || Poe2PassiveStats.Enabled && Chance(S(PassiveStatBag(), $"wind_skills_count_as_empowered_by_{ground}_ground_chance_%"))) yield return type;
    }

    // A stat of the flasks whose recovery runs ("... during effect").
    private int FlaskDuring(string stat) => _recoveries.Sum(r => r.Start is not null ? r.Local?.GetValueOrDefault(stat) ?? 0 : 0);

    // "{0}% of Charges consumed by used Charms are granted to your Life Flasks", and the other way round.
    private List<byte[]> PassOnCharges(int spent, bool charm, Dictionary<string, int> stats) =>
        spent > 0 && S(stats, charm ? "charm_charges_used_%_granted_to_life_flasks" : "life_flask_charges_used_%_granted_to_charms") is > 0 and var share
            ? AddFlaskCharges((kind, _) => kind == (charm ? Poe2FlaskRules.Kind.Life : Poe2FlaskRules.Kind.Charm) ? spent * share / 100.0 : 0) : [];

    // "Hits treat Frozen Enemy Monster Elemental Resistance values as inverted". Inferred: before the penetration.
    private bool InvertsResistance(int i, Poe2DamageType t, double now) => t is Poe2DamageType.Fire or Poe2DamageType.Cold or Poe2DamageType.Lightning
        && Keystone("treat_frozen_enemy_monster_resistances_as_inverted") && IsMonsterFrozen(i, now);

    // "Enemies in your Presence have -25% to Fire Resistance".
    private int PresenceResistance(int i, Poe2DamageType t, double now) => t == Poe2DamageType.Fire && Poe2PassiveStats.Enabled
        && S(PassiveStatBag(), "enemies_in_presence_have_fire_resistance_%") is not 0 and var value && MonsterInPresence(i, now) ? value : 0;

    // ---- What goes on by itself ----

    private double _uniqueFrom = double.NaN, _degeneration;

    /// <summary>The least radius Gifts from Above gives, in tenths of a metre: its own stat is only a flag (0x1427f3e8e).</summary>
    public const int GiftsFromAboveRadius = 14;

    // virtual_consecrated_ground_while_stationary_radius (0x1427f3e69), but for the part that needs Strength to be the highest attribute.
    private int StationaryConsecration()
    {
        if (!Poe2PassiveStats.Enabled) return 0;
        var s = PassiveStatBag();
        int radius = S(s, "consecrated_ground_while_stationary_radius");
        return S(s, "gifts_from_above_consecrated_ground_while_stationary") != 0 ? Math.Max(radius, GiftsFromAboveRadius) : radius;
    }

    private bool InConsecration((int X, int Y) at, double now) =>
        _grounds.Any(g => !g.Spec.Hostile && g.Ailment == GroundAilment.Consecrate && Covers(g, (at.X, at.Y), now));

    // What it gives is ConsecratedTick's (InstanceSessionPoe2.FlaskSupports.cs), whichever of the two it is.
    private bool OnConsecratedGround((int X, int Y) at, double now) =>
        InConsecration(at, now)
        || StationaryConsecration() is > 0 and var radius
            && PlayerStateLocked("is_moving", now) == 0 && Distance(at, Walk.Look(now)) <= AreaCells(radius);

    private IEnumerable<byte[]> JewelleryTick(double now)
    {
        double dt = double.IsNaN(_uniqueFrom) ? 0 : Math.Max(0, now - _uniqueFrom);
        _uniqueFrom = now;
        if (!Poe2PassiveStats.Enabled || _playerLife <= 0) yield break;
        var s = PassiveStatBag();
        foreach (var m in Sprints(s, dt, now)) yield return m;
        // "Skills which require Glory generate {0} Glory every second if you have used a Life Flask Recently".
        if (S(s, "glory_skills_generate_x_glory_per_second_if_you_have_used_a_life_flask_recently") is > 0 and var glory && now - _lifeFlaskAt < RecentlySeconds)
            GainFlatGlory(s, glory * dt, now);
        foreach (var m in OnReachingLowLife(s, now)) yield return m;
        foreach (var m in GuardOfArmourTick(s, now)) yield return m;
        foreach (var m in FlaskNovaTick(now)) yield return m;
        foreach (var m in SacrificeReturns(dt, now)) yield return m;
        foreach (var m in MedallionTick(now)) yield return m;
        foreach (var m in PowerToFlasks(s, now)) yield return m;
        foreach (var m in WhispersTick(s, dt, now)) yield return m;
        // "Lose {0}% of maximum Life per second", "... while Sprinting".
        foreach (var m in Degenerate(S(s, "life_degeneration_%_per_minute_not_in_grace") + (SprintBenefits ? S(s, "life_loss_%_per_minute_while_sprinting") : 0) + WhisperLossPerMinute(now), dt, now)) yield return m;
    }

    private double _sprintCharge, _sprintRage;

    // "Gain a Power Charge every {0} seconds while Sprinting", "Gain {0} Rage per second while Sprinting". Ours: the time counts on
    // from one sprint to the next.
    private IEnumerable<byte[]> Sprints(Dictionary<string, int> s, double dt, double now)
    {
        if (!_sprinting) yield break;
        if (S(s, "gain_a_power_charge_every_x_ms_while_sprinting") is > 0 and var every && (_sprintCharge += dt * 1000) >= every - 1e-6)
        {
            _sprintCharge -= every;
            foreach (var m in GainChargesWithStats(ChargeTypePoe2.Power, 1, now, s)) yield return m;
        }
        if (S(s, "gain_x_rage_per_minute_while_sprinting") is > 0 and var rage && (_sprintRage += rage / 60.0 * dt) >= 1 - 1e-6)
        {
            int whole = (int)(_sprintRage + 1e-6);
            _sprintRage -= whole;
            foreach (var m in GainRage(whole, now)) yield return m;
        }
    }

    // "Lose {0}% of maximum Life per second" (0x1427bf2dd). Ours: never the last point, as the loss of a flask's.
    private IEnumerable<byte[]> Degenerate(int perMinute, double dt, double now)
    {
        if (perMinute <= 0 || _playerLife <= 1 || InScene(now)) { _degeneration = 0; yield break; }
        _degeneration += _maximumLife * perMinute / 6000.0 * dt;
        int whole = Math.Min(_playerLife - 1, (int)_degeneration);
        if (whole <= 0) yield break;
        _degeneration -= whole;
        _playerLife -= whole;
        measure?.Emit("pool", now, PlayerId, PlayerId, new { pool = "life", cause = "degeneration", before = _playerLife + whole, after = _playerLife, maximum = _maximumLife });
        yield return InstanceCombatPoe2.LifeUpdate(PlayerId, _playerLife);
    }
}
