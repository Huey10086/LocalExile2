using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The lineage supports that keep a state for a time (build 27491293): on the player, on its allies, on a monster or on the way of a
/// projectile. The values are the supports' own stats; what only a text or a buff's keyword text names is a constant here.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // ---- Vorana's Siege ----

    /// <summary>KeywordPopups Isolated: "An enemy is Isolated if none of its allies are within 6m of it".</summary>
    public const int IsolatedRadius = 60;

    // From cell to cell (inferred: the text does not say from where the 6 m are measured).
    internal bool Isolated(int i, double now) => MonsterCell(i, now) is var at
        && !Enumerable.Range(0, _monsters.Count).Any(k => k != i && MonsterAlive(k) && Distance(MonsterCell(k, now), at) <= AreaCells(IsolatedRadius));

    // ---- Uruk's Smelting ----

    /// <summary>The stat's own name: "up_to_20%".</summary>
    public const int DemolishedMost = 20;

    private const string DemolishedBuff = "support_demolisher_permanent";
    private readonly Dictionary<int, int> _demolished = [];      // by monster, percent, for good

    private IEnumerable<byte[]> Demolish(uint skillId, int i, double now)
    {
        if (skillId == 0 || GemModifiers(skillId).Stat("support_demolisher_physical_damage_taken_+%_on_fully_armour_breaking_up_to_20%") is not (> 0 and var more)) return [];
        _demolished[i] = Math.Min(DemolishedMost, _demolished.GetValueOrDefault(i) + more);
        return ApplyBuff(MonsterId(i), DemolishedBuff, double.PositiveInfinity, now, skillId, values: [_demolished[i]]);
    }

    // ---- Styrn's Ferocity ----

    private const string CrushedBreakBuff = "crushed_target_phys_taken_as_armour_break";
    private readonly Dictionary<int, (double Until, int Breaks)> _crushBreaks = [];   // Crushed itself: InstanceSessionPoe2.UniqueWeapons.cs

    private IEnumerable<byte[]> CrushMonster(uint skillId, int i, double now)
    {
        if (skillId == 0 || !MonsterAlive(i) || GemModifiers(skillId) is not { IsEmpty: false } m || m.Stat("support_knights_ferocity_crush_on_hit_ms") is not (> 0 and var ms)) return [];
        int breaks = m.Stat("crushed_target_%_physical_damage_taken_as_armour_break");
        _crushBreaks[i] = (now + ms / 1000.0, breaks);
        return [.. CrushMonster(i, ms / 1000.0, now, skillId), .. breaks == 0 ? [] : ApplyBuff(MonsterId(i), CrushedBreakBuff, ms / 1000.0, now, skillId)];
    }

    // "Physical taken by Crushed targets Breaks Armour": of every hit and of the damage over time, whoever's it is.
    private IEnumerable<byte[]> CrushedBreaks(uint skillId, int i, double physical, double now) =>
        physical > 0 && MonsterAlive(i) && MonsterCrushed(i, now) && _crushBreaks.TryGetValue(i, out var c) && now < c.Until && c.Breaks is > 0 and var share ? BreakArmour(skillId, i, (int)(physical * share / 100), now) : [];

    private readonly Dictionary<int, double> _crushBreakDue = [];     // below a point of armour, for the next tick

    private IEnumerable<byte[]> CrushedDotBreaks(int i, double physical, double now)
    {
        if (physical <= 0 || !MonsterCrushed(i, now) || !_crushBreaks.TryGetValue(i, out var c) || now >= c.Until || c.Breaks <= 0) return [];
        double due = _crushBreakDue.GetValueOrDefault(i) + physical * c.Breaks / 100;
        _crushBreakDue[i] = due - Math.Floor(due);
        return MonsterAlive(i) ? BreakArmour(0, i, (int)due, now) : [];
    }

    // ---- Innocence's Ambition, Sin's Lament ----

    // The flat damage the projectile's way has given it (0x141d03d10 puts it among the global added damage), for its later hits.
    private IEnumerable<AddedOnWay> AddedByWay(SkillModifiers m)
    {
        if (_hitConditions is not { } met) yield break;
        if (met.Contains(ProjectileContinuationPoe2.PiercedIgnited) && m.Stat("flamepierce_maximum_added_fire_damage_if_pierced_ignited_enemy") is > 0 and var fire)
            yield return new("fire", m.Stat("flamepierce_minimum_added_fire_damage_if_pierced_ignited_enemy"), fire);
        if (met.Contains(ProjectileContinuationPoe2.ForkedFromFrozen) && m.Stat("freezefork_maximum_added_cold_damage_if_forked_from_frozen_enemy") is > 0 and var cold)
            yield return new("cold", m.Stat("freezefork_minimum_added_cold_damage_if_forked_from_frozen_enemy"), cold);
    }

    internal readonly record struct AddedOnWay(string Type, int Least, int Most);

    private static void AddOnWay(Dictionary<string, int> t, AddedOnWay added)
    {
        foreach (var (id, v) in new[] { ($"global_minimum_added_{added.Type}_damage", added.Least), ($"global_maximum_added_{added.Type}_damage", added.Most) })
            t[id] = t.GetValueOrDefault(id) + v;
    }

    // ---- Vruun's Inevitability ----

    private int AreaOfCombo(uint skillId, SkillModifiers m) => m.Stat("area_of_effect_+%_per_combo_stack") * _comboSpent.GetValueOrDefault(skillId);

    // ---- Medved's Felling ----

    private readonly Dictionary<uint, int> _felling = [];       // by the skill's last use, the fives of Rage it paid life for

    // "gain Medved's Felling if able to pay the cost of {0}% of maximum Life per 5 Rage" (0x141d86ce2: max(1, life × 1 % × fives)).
    private IEnumerable<byte[]> PayFelling(uint skillId, SkillModifiers m)
    {
        _felling.Remove(skillId);
        if (m.Stat("support_medveds_felling_lose_x%_of_life_per_5_rage_on_skill_use") is not (> 0 and var share) || _rage / 5 is not (> 0 and var fives)) yield break;
        int cost = Math.Max(1, (int)(_maximumLife * (long)share * fives / 100));
        if (_playerLife <= cost) yield break;
        _playerLife -= cost;
        _felling[skillId] = fives;
        yield return InstanceCombatPoe2.LifeUpdate(PlayerId, _playerLife);
    }

    private double FellingSpeed(uint skillId)
    {
        if (!_felling.TryGetValue(skillId, out int fives) || GemModifiers(skillId) is not { } m) return 1;
        return Math.Max(0.01, 1 + (m.AttackSpeedIncrease + fives * m.Stat("support_medveds_felling_attack_speed_+%_per_5_rage")) / 100.0) / Math.Max(0.01, 1 + m.AttackSpeedIncrease / 100.0);
    }

    // Its Rage on a melee hit, only when it was paid (0x1427be0d0).
    private int RageOfFelling(uint skillId) => _felling.ContainsKey(skillId) ? MaximumRageLocked() * GemModifiers(skillId).Stat("support_medveds_felling_gain_x%_of_maximum_rage_on_melee_hit") / 100 : 0;

    // ---- Uhtred's Rite ----

    /// <summary>KeywordPopups OverflowingChalice: "Flasks gain 2 charges per second" and "30% increased recovery".</summary>
    public const int ChaliceChargesPerMinute = 120, ChaliceRecovery = 30;

    private const string ChaliceBuff = "overflowing_chalice";

    private void Chalice(uint skillId, SkillModifiers m, SkillCooldownPoe2 cooldown, double now)
    {
        if (m.Stat("support_uhtreds_chalice_buff_on_skill_use_duration_ms_per_1000_ms_cooldown") is not (> 0 and var each) || cooldown.Rate <= 0) return;
        _stormMessages.AddRange(GrantSupportBuff(skillId, ChaliceBuff, each / 1000.0 * cooldown.BaseSeconds / cooldown.Rate, now,
            ("generate_x_charges_for_life_and_mana_flasks_per_minute", 0x5f8au, ChaliceChargesPerMinute), ("flask_life_and_mana_to_recover_+%", 0x2903u, ChaliceRecovery)));
    }

    internal const string ManaFlaskUsed8 = "number_of_mana_flasks_used_in_past_8_seconds", EfficiencyOfManaFlask = "base_mana_cost_efficiency_+%_if_used_mana_flask_in_past_8_seconds";

    // The costs in the records follow the flask, now and when its eight seconds are over.
    private IEnumerable<byte[]> ManaFlaskChangesCosts(double now)
    {
        if (!AskedOfSupports(EfficiencyOfManaFlask)) return [];
        Schedule(now + 8, _ => PassiveSkillRecordsChanged());
        return PassiveSkillRecordsChanged();
    }

    // ---- Bhatair's Vengeance ----

    private const string FangBuff = "support_shatter_fang_buff";

    // "for each 2 Rage you have, you and Allies in your Presence gain 1% of Damage as Cold Damage": the Rage at the freeze.
    private IEnumerable<byte[]> ShatterFang(uint skillId, SkillModifiers m, double now)
    {
        if (m.Stat("supported_skill_grants_shatter_fang_to_you_and_allies_in_presence_for_base_X_ms_on_freeze") is not (> 0 and var ms) || _rage / 2 is not (> 0 and var gain)) return [];
        double seconds = ms / 1000.0 * m.DurationMultiplier;
        List<byte[]> sent = [.. GrantSupportBuff(skillId, FangBuff, seconds, now, (ColdGain, 0x442bu, gain))];
        foreach (var ally in _minions.Where(a => a.Life > 0 && a.TotemRadius <= 0 && InPresence(a, now)))
        {
            (ally.ColdGain, ally.ColdGainUntil) = (gain, now + seconds);
            sent.AddRange(ApplyBuff(ally.Id, FangBuff, seconds, now, skillId));
        }
        return sent;
    }

    // ---- Helbrym's Hide ----

    private const string ComposureBuff = "support_hide_of_helbrym_buff";
    private (double Until, uint Skill, double Stored)? _composure;

    // The skill puts the player in another form: what it takes until then is stored.
    private void BeginComposure(uint skillId, double now)
    {
        if (GemModifiers(skillId).Stat("support_hide_of_helbrym_soak_duration_ms") is not (> 0 and var ms)) return;
        double until = now + ms / 1000.0;
        _composure = (until, skillId, 0);
        _stormMessages.AddRange(ApplyBuff(PlayerId, ComposureBuff, ms / 1000.0, now, skillId));
        Schedule(until, t => _composure is { } c && t >= c.Until - 1e-6 ? EndComposure(c, t) : []);
    }

    // The damage of a hit after its mitigation (inferred: before Guard, energy shield and life share it).
    private void StoreInComposure(int damage, double now)
    {
        if (damage > 0 && _composure is { } c && now < c.Until) _composure = c with { Stored = c.Stored + damage };
    }

    private IEnumerable<byte[]> EndComposure((double Until, uint Skill, double Stored) c, double now)
    {
        _composure = null;
        var sent = new List<byte[]>(RemoveBuff(PlayerId, ComposureBuff));
        if (_playerLife <= 0 || c.Stored <= 0) return sent;
        var m = GemModifiers(c.Skill);
        sent.AddRange(GainGuard((int)(c.Stored * m.Stat("support_hide_of_helbrym_gain_guard_from_%_of_damage_taken") / 100), m.Stat("support_hide_of_helbrym_guard_duration_ms") / 1000.0, now));
        sent.AddRange(GainRage((int)(c.Stored * m.Stat("support_hide_of_helbrym_gain_rage_from_%_of_damage_taken") / 100), now));
        return sent;
    }

    // ---- Styrn's Mountain ----

    private const string LegacyBuff = "support_knights_legacy_blocked_recently", LegacyMore = "knights_legacy_non_active_blocking_melee_skill_damage_+%_final";

    // The skill whose action the player is in (0: none).
    private uint SkillInAction(double now) => Refuting(now) ? _refutation!.Value.SkillId : _block is { } held && now >= held.Start ? held.SkillId : now < _attackFreeAt ? _attackSkillInFlight : 0;

    // "if you've Blocked a Hit with Supported Skills Recently": one blocked during their action (inferred).
    private IEnumerable<byte[]> BlockedInAction(double now) => SkillInAction(now) is not 0 and var skill
        && GemModifiers(skill).Stat("knights_legacy_non_active_blocking_melee_skill_damage_+%_final_to_grant_if_active_blocked_with_supported_skills_recently") is > 0 and var more
        ? GrantSupportBuff(skill, LegacyBuff, RecentlySeconds, now, (LegacyMore, 0x6575u, more)) : [];

    private double LegacyFactor(AttackUse use, double now) => !IsMelee(use.Gem) || use.Gem.Effect.Is("ActiveBlock") ? 1 : 1 + S(CombatStatsLocked(now), LegacyMore) / 100.0;

    private double HeavyThresholdInAction(double now) => SkillInAction(now) is not 0 and var skill
        ? 1 + GemModifiers(skill).Stat("support_knights_legacy_heavy_stun_threshold_+%_final_while_performing_action") / 100.0 : 1;

    // ---- Crossbows: Arjun's Medal, Ratha's Assault ----

    // One of the player's crossbow skills gets bolts, up to a whole load. One never used before keeps them at its first switch, which fills
    // an empty one only, as the client's (InstanceSessionPoe2.Ammunition.cs).
    private void LoadBolts(uint skillId, int bolts, double now)
    {
        if (bolts <= 0 || !IsAmmunition(skillId)) return;
        int most = ClipOf(skillId, now);
        _bolts[skillId] = Math.Max(_bolts.GetValueOrDefault(skillId), Math.Min(most, _bolts.GetValueOrDefault(skillId) + bolts));
        TellBolts(skillId);
    }

    private IEnumerable<uint> GemSkills => (_player.Skills ?? []).Select(s => s.Id).Where(InstanceGemsPoe2.IsGemSkill).ToList();

    // "{0}% chance to load a bolt into all Crossbow skills on dealing a Killing Blow with Supported Skill": a hit of the player's own.
    private void LoadOnKillingBlow(uint skill, double now)
    {
        if (_hitBy is not null || skill == 0 || !Roll(GemModifiers(skill).Stat("chance_to_load_a_bolt_on_killing_an_enemy_%"))) return;
        foreach (uint id in GemSkills) LoadBolts(id, 1, now);
    }

    private void LoadOnDodge(double now)
    {
        foreach (uint id in GemSkills) LoadBolts(id, GemModifiers(id).Stat("crossbow_load_x_bolts_on_dodge"), now);
    }

    // ---- Sione's Temper ----

    private const string WildshardBuff = "skill_instance_wildshard_stack", ShardChance = "spell_skill_%_chance_to_fire_8_additional_projectiles_in_nova_per_wildshard_stack";
    private readonly Dictionary<uint, int> _wildshards = [];

    /// <summary>The Wildshards a skill has.</summary>
    public int WildshardsOf(uint skillId) { lock (_lock) return _wildshards.GetValueOrDefault(skillId); }

    // A cast's own counts for it (0x141cf3640 reads the buff's stacks when the projectiles leave).
    private IEnumerable<byte[]> GainWildshards(uint skillId, SkillModifiers m, double now)
    {
        if (m.Stat("gain_X_wildshard_stacks_on_cast") is not (> 0 and var gained)) return [];
        _wildshards[skillId] = _wildshards.GetValueOrDefault(skillId) + gained;
        return ApplyBuff(PlayerId, WildshardBuff, double.PositiveInfinity, now, skillId, stacks: _wildshards[skillId]);
    }

    private void SpendWildshards(uint skillId)
    {
        if (_wildshards.Remove(skillId)) _stormMessages.AddRange(RemoveBuff(PlayerId, WildshardBuff));
    }

    // ---- While a persistent buff is on: Her Declaration, Arbiter's Reach ----

    /// <summary>The text of Arbiter's Reach: "Guard equal to 10% of your maximum Life ..., every 6 seconds"; its stat has the Guard's time.</summary>
    public const int WardLifePercent = 10;
    public const double WardEverySeconds = 6;

    private HashSet<int>? _metInPresence;        // null: Her Declaration is not on
    private readonly Dictionary<uint, double> _nextWard = [];

    private int WhileOn(string stat) => _activePersistent.Values.Select(a => GemModifiers(a.SkillId).Stat(stat)).DefaultIfEmpty().Max();

    private IEnumerable<byte[]> LineageAurasTick(double now)
    {
        var sent = new List<byte[]>();
        if (_playerLife > 0 && WhileOn("support_mothers_declaration_intimidate_enemies_when_they_enter_your_presence_base_duration_ms") is > 0 and var ms)
        {
            var inside = Enumerable.Range(0, _monsters.Count).Where(i => MonsterAlive(i) && InPresence(i, now)).ToHashSet();
            // One that is there when the skill comes on has not entered.
            if (_metInPresence is { } before) foreach (int i in inside.Where(i => !before.Contains(i))) sent.AddRange(IntimidateMonster(i, ms / 1000.0, now));
            _metInPresence = inside;
        }
        else _metInPresence = null;
        foreach (uint gone in _nextWard.Keys.Where(id => _activePersistent.Values.All(a => a.SkillId != id)).ToList()) _nextWard.Remove(gone);
        foreach (var active in _activePersistent.Values.ToList())
        {
            if (_playerLife <= 0 || GemModifiers(active.SkillId).Stat("support_mothers_ward_base_duration_ms") is not (> 0 and var lasts)) continue;
            if (now < _nextWard.GetValueOrDefault(active.SkillId)) continue;
            _nextWard[active.SkillId] = now + WardEverySeconds;     // the first at once (inferred)
            foreach (var ally in _minions.Where(a => a.Life > 0 && a.TotemRadius <= 0 && InPresence(a, now)).ToList())
                sent.AddRange(GuardAlly(ally, _maximumLife * WardLifePercent / 100, lasts / 1000.0, active.SkillId, now));
        }
        return sent;
    }

    private IEnumerable<byte[]> GuardAlly(Minion m, int guard, double seconds, uint skillId, double now)
    {
        if (Guarded(now < m.GuardUntil ? m.Guard : 0, m.GuardUntil - now, m.GuardSeconds, Math.Min(guard, 2 * m.MaximumLife), seconds) is not { } given) return [];
        (m.Guard, m.GuardSeconds, m.GuardUntil) = (given.Amount, given.Original, now + given.Left);
        return ApplyBuff(m.Id, GuardBuff, given.Left, now, skillId, data: [(uint)given.Amount]);
    }

    // ---- Seraph's Heart ----

    private const string TreatsAs90 = "enemy_hits_%_chance_to_treat_all_resistances_as_90%";
    private bool _treatedAs90;      // while a hit's parts meet the player's resistances

    // ---- Atziri's Communion ----

    private const string LifePerSpirit = "skill_reserves_X_life_permyriad_per_spirit_instead_of_spirit";

    // The client's life_reservation_permyriad (0x1427d5550): the stat times total_base_spirit_reservation, in which the supports' reservation
    // multipliers are (0x1427d1280), then the efficiency of reservations, rounded. A minion skill's Spirit there is one minion's, so each one
    // that would cost Spirit reserves life (inferred: the panel never multiplies either, and no gem of the data has both).
    private int LifeReservation(byte slot, (Poe2Gems.Gem Gem, int Level, Poe2Gems.Combat Combat, Poe2SkillKinds.Info Info) k, int? minions = null)
    {
        if (GemModifiers(PersistentSkillId(slot)).Stat(LifePerSpirit) is not (> 0 and var each)) return 0;
        var types = k.Gem.Effect.Types;
        double efficiency = Poe2PassiveStats.ReservationEfficiency(new Dictionary<string, int> { ["base_reservation_efficiency_+%"] = PassiveStat("base_reservation_efficiency_+%") }, types);
        int Of(int spirit) => (int)((double)(spirit * k.Combat.SupportReservationPermyriad / 10_000) * each / Math.Max(0.01, efficiency) + 0.5);
        return k.Info.Kind != Poe2SkillKinds.Kind.PersistentMinion ? Of(k.Combat.Reservation + k.Combat.SupportSpirit + SocketedSpirit(k.Gem, SupportsOf(slot)))
            : Of(k.Combat.Reservation) * Math.Max(0, (minions ?? DesiredMinions(k.Combat)) - k.Combat.Stat(FreeMinions)) + Of(k.Combat.SupportSpirit);
    }

    // In hundredths of a percent of the maximum life.
    private int LifeReservedPermyriad() => _activePersistent.Values.Sum(a => a.LifePermyriad);

    // ---- Guatelitzi's Ablation ----

    private const string OfferingCharge = "supported_offerings_grant_you_a_powercharge_every_x_ms", OfferingBack = "recover_%_life_and_mana_per_minute_for_supported_offering_lifetime";
    private readonly List<(double From, double Until, int PerMinute)> _ablations = [];

    // "Offerings from Supported Skills grant you a Power Charge every {0} seconds".
    private IEnumerable<byte[]> OfferingChargesTick(double now)
    {
        var sent = new List<byte[]>();
        foreach (var o in _offerings.ToList())
        {
            if (o.ChargeMs <= 0) continue;
            int due = (int)((Math.Min(now, o.Until) - o.Since) * 1000 / o.ChargeMs + 1e-6);
            if (due <= o.Charged) continue;
            sent.AddRange(GainChargesNow(ChargeTypePoe2.Power, due - o.Charged, now));
            o.Charged = due;
        }
        for (int k = 0; k < _ablations.Count; k++)
        {
            var (from, until, perMinute) = _ablations[k];
            double seconds = Math.Min(now, until) - from;
            if (seconds > 0 && _playerLife > 0)
            {
                if (Poe2PassiveStats.LifeRecoveryAllowed(CombatStatsLocked(now))) sent.AddRange(RecoverPlayer(InstanceCombatPoe2.LifePool, _maximumLife * perMinute / 6000.0 * seconds));
                sent.AddRange(RecoverPlayer(InstanceCombatPoe2.ManaPool, _maximumMana * perMinute / 6000.0 * seconds));
            }
            _ablations[k] = (Math.Min(now, until), until, perMinute);
        }
        _ablations.RemoveAll(a => now >= a.Until || _playerLife <= 0);
        return sent;
    }

    // "When an Offering from Supported Skills dies, Regenerate {0}% of your Life and Mana per second, for as long as that Offering was
    // alive": also at the end of its time (inferred).
    private void OfferingDied(Offering o, double now)
    {
        if (o.PerMinute > 0 && !o.Gone) _ablations.Add((now, now + Math.Min(now, o.Until) - o.Since, o.PerMinute));
        o.Gone = true;
    }
}
