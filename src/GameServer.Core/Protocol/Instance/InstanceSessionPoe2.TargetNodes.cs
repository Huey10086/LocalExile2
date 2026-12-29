using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// What the player's stats give against an enemy in a state, by their texts: "... against Enemies with Exposure", "... of Cold Damage as
/// Extra Fire Damage against Frozen targets", culling, and what a state the player put on the enemy does besides. The client's
/// calculators read none of them: each row says which stat it joins, as its text names it (inferred). Further rows for the plain
/// damage and the critical damage bonus are in <see cref="TargetDamage"/> and <see cref="TargetCritical"/>.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    internal static readonly (string Stat, string Adds, Func<InstanceSessionPoe2, int, double, bool> When)[] TargetAdds =
    [
        ("physical_damage_%_to_gain_as_lightning_vs_electrocuted", "non_skill_base_physical_damage_%_to_gain_as_lightning", (s, i, now) => s.MonsterElectrocuted(i, now)),
        ("physical_damage_%_to_gain_as_fire_vs_heavy_stunned", "non_skill_base_physical_damage_%_to_gain_as_fire", (s, i, now) => s.MonsterHeavyStunned(i, now)),
        ("non_skill_base_physical_damage_%_to_gain_as_cold_vs_dazed_enemies", "non_skill_base_physical_damage_%_to_gain_as_cold", (s, i, now) => s.MonsterDazed(i, now)),
        ("non_skill_base_physical_damage_%_to_gain_as_lightning_vs_dazed_enemies", "non_skill_base_physical_damage_%_to_gain_as_lightning", (s, i, now) => s.MonsterDazed(i, now)),
        ("non_skill_base_physical_damage_%_to_gain_as_lightning_vs_chilled_enemies", "non_skill_base_physical_damage_%_to_gain_as_lightning", (s, i, now) => s.MonsterChillSlow(i, now) > 0),
        ("non_skill_base_physical_damage_%_to_gain_as_cold_vs_shocked_enemies", "non_skill_base_physical_damage_%_to_gain_as_cold", (s, i, now) => s.MonsterShockFactor(i, now) > 1),
        ("non_skill_base_all_damage_%_to_gain_as_physical_against_pinned_enemies", "non_skill_base_all_damage_%_to_gain_as_physical", (s, i, now) => s.MonsterPinned(i, now)),
        ("non_skill_cold_damage_%_to_gain_as_fire_vs_frozen_enemies", "non_skill_base_cold_damage_%_to_gain_as_fire", (s, i, now) => s.IsMonsterFrozen(i, now)),
        // "Adds {0} to {1} ... Damage (to Attacks) against ... Enemies". The client reads them in no calculator (0x1427aaca0 only asks whether
        // a hit depends on its target): that the first two are of attacks and spells alike is by the text.
        ("global_minimum_added_lightning_damage_vs_shocked_enemies", "global_minimum_added_lightning_damage", (s, i, now) => s.MonsterShockFactor(i, now) > 1),
        ("global_maximum_added_lightning_damage_vs_shocked_enemies", "global_maximum_added_lightning_damage", (s, i, now) => s.MonsterShockFactor(i, now) > 1),
        ("minimum_added_cold_damage_vs_chilled_enemies", "global_minimum_added_cold_damage", (s, i, now) => s.MonsterChillSlow(i, now) > 0),
        ("maximum_added_cold_damage_vs_chilled_enemies", "global_maximum_added_cold_damage", (s, i, now) => s.MonsterChillSlow(i, now) > 0),
        ("minimum_added_fire_damage_vs_ignited_enemies", "attack_minimum_added_fire_damage", (s, i, now) => s.HasBuff(s.MonsterId(i), "ignited", now)),
        ("maximum_added_fire_damage_vs_ignited_enemies", "attack_maximum_added_fire_damage", (s, i, now) => s.HasBuff(s.MonsterId(i), "ignited", now)),
        ("ailment_chance_+%_vs_rare_or_unique_enemy", "ailment_chance_+%", (s, i, _) => s.MonsterRareOrUnique(i)),
        ("ailment_chance_+%_vs_exposed", "ailment_chance_+%", (s, i, now) => s.MonsterExposed(i, now)),
        ("ailment_duration_+%_vs_exposed", "base_all_ailment_duration_+%", (s, i, now) => s.MonsterExposed(i, now)),
        ("ailment_duration_+%_vs_beasts", "base_all_ailment_duration_+%", (s, i, _) => s.MonsterHasTag(i, Poe2MonsterTags.Beast)),
        ("hit_damage_immobilisation_multiplier_+%_vs_constructs", "hit_damage_immobilisation_multiplier_+%", (s, i, _) => s.MonsterHasTag(i, Poe2MonsterTags.Construct)),
        ("ailment_duration_+%_vs_cursed_enemy", "base_all_ailment_duration_+%", (s, i, now) => s.MonsterCursed(i, now)),
        ("ailment_magnitude_+%_vs_marked_enemies", "ailment_effect_+%", (s, i, now) => s.MonsterMarked(i, now)),
        ("poison_effect_+%_vs_non_poisoned_enemies", "base_poison_effect_+%", (s, i, now) => !s.HasBuff(s.MonsterId(i), "poison", now)),
        ("poison_duration_+%_against_slowed_enemies", OwnPoisonDuration, (s, i, now) => s.MonsterMoveSpeed(i, now) < s.AuraMoveMore(i)),
        ("base_chance_to_poison_on_hit_%_vs_non_poisoned_enemies", "base_chance_to_poison_on_hit_%", (s, i, now) => !s.HasBuff(s.MonsterId(i), "poison", now)),
        ("ignite_magnitude_+%_against_poisoned_enemies", "base_ignite_effect_+%", (s, i, now) => s.HasBuff(s.MonsterId(i), "poison", now)),
        ("hit_damage_electrocute_multiplier_+%_vs_shocked_enemies", "hit_damage_electrocute_multiplier_+%", (s, i, now) => s.MonsterShockFactor(i, now) > 1),
        ("shock_chance_+%_vs_electrocuted_enemies", "shock_chance_+%", (s, i, now) => s.MonsterElectrocuted(i, now)),
        ("maim_bleeding_enemies_on_hit_%", "maim_on_hit_%", (s, i, now) => s.HasBuff(s.MonsterId(i), "bleeding", now)),
        ("maim_on_hit_%_vs_poisoned_enemies", "maim_on_hit_%", (s, i, now) => s.HasBuff(s.MonsterId(i), "poison", now)),
    ];

    // The increases of a poison's own duration, which SkillModifiers holds and no sum of Poe2HitStats asks for.
    private const string OwnPoisonDuration = "poison_duration_+%";

    private static readonly HashSet<string> TargetAdded = [.. TargetAdds.Select(r => r.Adds)];

    private bool MonsterExposed(int i, double now) => ExposureBuffs.Any(e => MonsterExposure(i, e.Type, now) > 0);
    private bool MonsterCursed(int i, double now) => DebuffsOn(i, now).Any(d => d.Kind == Poe2SkillKinds.Kind.Curse);

    // What a stat has more of against the i-th monster as it is now.
    private int AddedAgainst(int i, string stat, double now)
    {
        if (!Poe2PassiveStats.Enabled || !TargetAdded.Contains(stat)) return 0;
        var stats = CombatStatsLocked(now);
        int more = 0;
        foreach (var row in TargetAdds)
            if (row.Adds == stat && S(stats, row.Stat) is var v and not 0 && row.When(this, i, now)) more += v;
        return more;
    }

    // Those of a hit's damage together, for the calculators; null: none.
    private Dictionary<string, int>? DamageAddedAgainst(int i, double now)
    {
        if (!Poe2PassiveStats.Enabled) return null;
        Dictionary<string, int>? made = null;
        var stats = CombatStatsLocked(now);
        foreach (var row in TargetAdds)
            if ((row.Adds.Contains("_to_gain_as_") || row.Adds.Contains("_added_")) && S(stats, row.Stat) is var v and not 0 && row.When(this, i, now))
                (made ??= [])[row.Adds] = made.GetValueOrDefault(row.Adds) + v;
        if (ColdGainedAsFire(i, now) is not 0 and var fire) (made ??= [])[FireOfCold] = made.GetValueOrDefault(FireOfCold) + fire;
        return made;
    }

    // ---- Culling Strike ----

    // Whether the player's hit culls the i-th monster, which had `before` life: "Culling Strike against Enemies you Mark", "Bow
    // Attacks have Culling Strike", "Hits that Heavy Stun Enemies have Culling Strike" (this hit: the stun's own tick has not seen it),
    // and "Culling Strike" itself, worn: every hit's (0x142718280 asks for kill_enemy_on_hit_if_under_10%_life first).
    private bool NodeCulls(int i, int before, bool attack, double now)
    {
        if (!Poe2PassiveStats.Enabled || before <= 0) return false;
        var s = PassiveStatBag();
        bool culls = S(s, CullFlag) != 0 || attack && S(s, "bow_attacks_have_culling_strike") != 0 && MainHandBase?.ClassName == "Bow"
            || S(s, "culling_strike_vs_marked_enemy") != 0 && MonsterMarked(i, now)
            || S(s, "culling_strike_vs_beasts_while_in_presence_of_beast_companion") != 0 && MonsterHasTag(i, Poe2MonsterTags.Beast)   // virtual_culling_strike_vs_beasts, 0x1427181d0
                && CompanionsInPresence(now).Any(m => MonsterTags.Has(m.Monster.VarietyId, Poe2MonsterTags.Beast))
            || S(s, "heavy_stuns_have_culling_strike") != 0 && MonsterHeavyStunned(i, now) && !_heavyStunSeen.Contains(i);
        return culls && SkillModifiers.InCullRange((int)(_monsters[i].Rolled?.Rarity ?? _monsters[i].Object.Rarity), before / (double)SpellMaximumLife(i), CullThreshold(i, now));
    }

    // "{0}% increased Culling Strike Threshold" (culling_strike_threshold_+%, 0x142718bc0): on each rarity's share of life.
    private double CullThreshold(int i, double now)
    {
        int wider = now < _cullWiderUntil ? _cullWider : 0;   // Culling Strike II
        if (!Poe2PassiveStats.Enabled) return 1 + wider / 100.0;
        var s = PassiveStatBag();
        return Math.Max(0, 1 + (wider + S(s, "base_culling_strike_threshold_+%")
            + (MonsterRareOrUnique(i) ? S(s, "culling_strike_threshold_+%_vs_rare_or_unique_monsters") : 0)
            + (MonsterImmobilised(i, now) || MonsterPinned(i, now) ? S(s, "culling_strike_threshold_+%_vs_immobilised_enemies") : 0)) / 100.0);
    }

    // ---- what the enemy takes and deals ----

    // The "increased {type} Damage" the i-th monster takes of the player's hits beside MonsterDamageTaken, percent: a frozen one of
    // cold, one with fully broken armour of the types the armour break is said to count for, one on chilled or ignited ground.
    private int ElementTakenMore(int i, Poe2DamageType type, double now)
    {
        if (!Poe2PassiveStats.Enabled || type is Poe2DamageType.Physical or Poe2DamageType.Chaos) return 0;
        var s = PassiveStatBag();
        double all = type == Poe2DamageType.Cold && IsMonsterFrozen(i, now) ? S(s, "freeze_applies_cold_damage_taken_+%") : 0;
        if (NodeBrokenArmour(type) && MonsterArmourFullyBroken(i, now)) all += BrokenArmourTaken();
        return (int)Math.Round(all) + GroundTaken(i, type, s, now);
    }

    // The Molten One's Gift, Storm's Rebuke: fully broken armour also applies to this element. ElementTakenMore counts it then, and
    // TypeTakenMore, for Imploding Impacts and Brittle Armour, does not count it again.
    private bool NodeBrokenArmour(Poe2DamageType type) => type switch
    {
        Poe2DamageType.Fire => BagStat("fully_broken_armour_and_sundered_armour_you_inflict_also_applies_to_fire_damage") != 0,
        Poe2DamageType.Cold or Poe2DamageType.Lightning => BagStat("fully_broken_armour_and_sundered_armour_you_inflict_also_applies_to_cold_and_lightning_damage") != 0,
        _ => false,
    };

    // One sum with the rest of the increased damage taken, by which DamageMonster multiplies the whole hit.
    private double ElementTakenFactor(int i, Poe2DamageType type, double now, bool byPlayer = true) =>
        ElementTakenPercent(i, type, now, byPlayer) is var more and not 0 ? AlsoTaken(i, now, more) : 1;

    private int ElementTakenPercent(int i, Poe2DamageType type, double now, bool byPlayer) =>
        (byPlayer ? ElementTakenMore(i, type, now) : 0) + HinderedTaken(i, type, now);

    // "Enemies Pinned by you deal {0}% increased Damage", "Withered also causes enemies to deal {0}% reduced Damage" (each Withered).
    private double NodeDamageMore(int i, double now)
    {
        if (!Poe2PassiveStats.Enabled) return 1;
        var s = PassiveStatBag();
        int pinned = MonsterPinned(i, now) ? S(s, "pinned_enemies_have_damage_+%") : 0;
        int withered = S(s, "withered_enemies_deal_+%_damage") is var each and not 0 ? each * MonsterWithered(i, now) : 0;
        return Math.Max(0, 1 + (pinned + withered) / 100.0);
    }

    // "Enemies you Curse are Hindered, with 15% reduced Movement Speed": while the curse is on it.
    private double CurseHinder(int i, double now) =>
        Poe2PassiveStats.Enabled && S(PassiveStatBag(), "enemies_you_curse_have_15%_hinder") != 0 && MonsterCursed(i, now) ? 1 - 0.15 * MonsterSlowShare(i) : 1;

    // ---- a monster newly immobilised, or free again ----

    private readonly HashSet<int> _immobileSeen = [], _pinSeen = [];

    // "Enemies are Intimidated for {0} seconds when you Immobilise them", "Enemies are Maimed for {0} second after becoming Unpinned".
    private double _immobilisedAt = double.NaN;

    private IEnumerable<byte[]> ImmobilisedTick(double now)
    {
        if (!Poe2PassiveStats.Enabled) yield break;
        var s = PassiveStatBag();
        double passed = double.IsNaN(_immobilisedAt) ? 0 : now - _immobilisedAt;
        _immobilisedAt = now;
        int intimidates = S(s, "enemies_intimidated_x_seconds_when_immobilised"), maims = S(s, "enemies_are_maimed_for_x_seconds_after_becoming_unpinned");
        for (int i = 0; i < _monsters.Count; i++)
        {
            if (_monsterLife[i] <= 0) { _immobileSeen.Remove(i); _pinSeen.Remove(i); continue; }
            HoldExposure(i, now, passed);
            bool pinned = MonsterPinned(i, now);
            if (!pinned && !MonsterImmobilised(i, now)) _immobileSeen.Remove(i);
            else if (_immobileSeen.Add(i) && intimidates > 0) foreach (var m in IntimidateMonster(i, intimidates, now)) yield return m;
            if (pinned) _pinSeen.Add(i);
            else if (_pinSeen.Remove(i) && maims > 0) foreach (var m in MaimFor(i, _lastHitSkill.GetValueOrDefault(i), maims, now)) yield return m;
        }
    }

    internal IEnumerable<byte[]> MaimFor(int i, uint skillId, double seconds, double now)
    {
        double slow = MaimMovePercent * SlowMagnitude(GemModifiers(skillId));
        _maimSlow[i] = Maimed(i, now) ? Math.Max(slow, _maimSlow.GetValueOrDefault(i)) : slow;
        if (Maimed(i, now)) seconds = Math.Max(seconds, _maimedUntil[i] - now);
        _maimedUntil[i] = now + seconds;
        return ApplyBuff(MonsterId(i), "maim", seconds, now, skillId, values: [-(int)Math.Round(_maimSlow[i]), -MaimEvasionPercent]);
    }

    // "Curses on Enemies Pinned by you do not expire": they last as much longer as the pin does.
    private IEnumerable<byte[]> HoldCurses(int i, double seconds, double now)
    {
        if (!Poe2PassiveStats.Enabled || S(PassiveStatBag(), "pinned_enemies_have_hex_time_does_not_tick") == 0 || !_debuffs.TryGetValue(i, out var list)) yield break;
        for (int k = 0; k < list.Count; k++)
        {
            if (list[k] is not { Kind: Poe2SkillKinds.Kind.Curse } d || now >= d.Until || double.IsInfinity(d.Until)) continue;
            list[k] = d with { Until = d.Until + seconds };
            foreach (var m in ShowBuff(MonsterId(i), d.Buff, list[k].Until - now, now, values: d.Shown(MonsterCurseShare(i)))) yield return m;
        }
    }

    /// <summary>Until when the i-th monster is cursed; 0 without a curse.</summary>
    internal double MonsterCursedUntil(int i, double now) { lock (_lock) return DebuffsOn(i, now).Where(d => d.Kind == Poe2SkillKinds.Kind.Curse).Select(d => d.Until).DefaultIfEmpty(0).Max(); }

    /// <summary>Tests: puts the i-th monster in a state for <paramref name="seconds"/>.</summary>
    internal void PutMonster(int i, string state, double now, double seconds = 30)
    {
        lock (_lock)
        {
            var a = SpellAilmentOf(i);
            double until = now + seconds;
            void Debuffed(Poe2SkillKinds.Kind kind) => AddDebuff(i, new Debuff("bench", kind, null, until, 1, 1, new Dictionary<Poe2SkillKinds.Element, int>(), seconds));
            switch (state)
            {
                case "frozen": SpellFreeze(i, until); _frozenAt[i] = now; break;
                case "ignited": _ignitedAt[i] = now; break;
                case "burning": _ = ApplyBuff(MonsterId(i), "ignited", seconds, now).ToList(); break;
                case "chilled": (a.Slow, a.ChillUntil) = (0.1, until); break;
                case "shocked": a.Shocks.Clear(); (a.Shock, a.ShockUntil, a.ShockFor) = (0.2, until, seconds); break;
                case "electrocuted": _electrocutedUntil[i] = until; break;
                case "heavily stunned": (PoiseOf(i).StunnedUntil, PoiseOf(i).Heavy) = (until, true); break;
                case "pinned": _pinned[i] = new(until, 0, 0, 0); break;
                case "cursed": Debuffed(Poe2SkillKinds.Kind.Curse); break;
                case "marked": Debuffed(Poe2SkillKinds.Kind.Mark); break;
                case "exposed": _ = ExposeMonster(i, seconds, now, 1).ToList(); break;
                case "withered": _ = Wither(i, seconds, 0, now).ToList(); break;
                case "dazed": _ = DazeMonster(i, now).ToList(); break;
                case "broken": _armourFullyBrokenUntil[i] = until; break;
                case "poisoned" or "bleeding":
                    if (state == "poisoned") _poisonsDealt.Add(now);
                    _ = ApplyBuff(MonsterId(i), state == "poisoned" ? "poison" : state, seconds, now).ToList(); break;
                default: throw new ArgumentException(state);
            }
        }
    }

    // ---- what a kill and the hits before give ----

    private double _bleedingKillAt = double.NegativeInfinity;
    private readonly List<double> _hitsDealt = [], _poisonsDealt = [];

    private static int Lately(List<double> times, double now)
    {
        times.RemoveAll(t => now - t >= RecentlySeconds);
        return times.Count;
    }

    private static void NoteDealt(List<double> times, double now)
    {
        if (times.Count >= 128) Lately(times, now);
        times.Add(now);
    }

    private IEnumerable<byte[]> NodesOnKill(int i, Dictionary<string, int> stats, uint skill, double now)
    {
        var sent = new List<byte[]>();
        ExplodeOnKill(i, stats, skill, null, now);
        // "{0}% chance to gain Onslaught on Killing Blow with Axes": 4 seconds, as every Onslaught without a time of its own.
        if (WeaponWord == "axe" && stats.GetValueOrDefault("chance_to_gain_onslaught_on_kill_with_axes_%") is > 0 and var chance && ChargeRandom.Next(100) < chance)
            sent.AddRange(GrantOnslaught(4, now));
        if (!HasBuff(MonsterId(i), "bleeding", now)) return sent;
        _bleedingKillAt = now;
        if (stats.GetValueOrDefault("gain_x_rage_on_kill_bleeding_enemy") is > 0 and var rage) sent.AddRange(GainRage(rage, now));
        return sent;
    }

    // "{0}% increased Magnitude of Bleeding for each time you have Hit an Enemy Recently, up to 50%".
    // "... if you have consumed Bleeding Recently" (bleeding_consumed_recently, 0x142786fef), in the one sum.
    private int BleedingMagnitudeNow(double now) => !Poe2PassiveStats.Enabled ? 0
        : Math.Min(50, S(PassiveStatBag(), "bleeding_magnitude_+%_for_each_time_you_have_hit_recently_up_to_50%") * Lately(_hitsDealt, now))
            + (now - _bleedingConsumedAt < RecentlySeconds ? S(PassiveStatBag(), "bleeding_magnitude_+%_if_consumed_bleeding_recently") : 0);

    private double _bleedingConsumedAt = double.NegativeInfinity;

    // "{0}% increased Poison Duration for each Poison you have inflicted Recently, up to a maximum of 100%".
    private int PoisonDurationNow(int i, double now) => !Poe2PassiveStats.Enabled ? 0 : AddedAgainst(i, OwnPoisonDuration, now)
        + (S(PassiveStatBag(), "poison_duration_+%_per_poison_applied_recently") is not 0 and var each ? Math.Min(100, each * Lately(_poisonsDealt, now)) : 0);
}
