using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Impale on monsters, one store for attacks and spells (KeywordPopups row 441 and GameConstants rows 83 to 86, build 27491293):
/// a hit that inflicts it stores 30 % of its physical damage before mitigation, times its magnitude, at most 20 on a target; an
/// attack's hit that cannot inflict it takes one off, the strongest first, and adds what it stored to its own physical damage before
/// mitigation, unscaled. From a poisoned target that also deals 20 % of it to everything within 1.5 metres.
/// <para>Ours: with 20 on it a new one takes the place of the weakest, if it is stronger. The text names no duration, so one stays
/// until it is taken, unless impale_lasts_X_ms_instead gives it one.</para>
/// <para>A Spectral one adds chaos damage instead, and extracting it sets off 60 % of it round the target (KeywordPopups SpectralImpale).</para>
/// <para>An Electrified one adds lightning damage and sets off 40 % of it, which can electrocute (KeywordPopups ElectrifiedImpale).</para>
/// <para>A minion's hit takes one off too, with the skills whose attack this is known of: Ravenous Swarm and the Living Bolt of Living
/// Lightning, both Attacks that inflict none (GrantedEffects RavenousSwarmAttack, LivingLightningZapAttack). Ours: that it is one, that
/// the player's own extraction modifiers do not count for it, and that what counts "Impales you have extracted" leaves it out; other
/// minions' attacks take none yet.</para>
/// <para>Not built: Festering Wounds, what a pinned target adds to the magnitude.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>GameConstants ImpalePercentage, ImpaleMaximumStacks, BaseImpaleAOERadius, PoisonImpaleAoEDamagePercentage.</summary>
    public const int ImpalePercent = 30, ImpaleMaximum = 20, ImpaleAreaRadius = 15, ImpalePoisonPercent = 20, SpectralExplosionPercent = 60, ElectrifiedExplosionPercent = 40;

    public const string ImpaledBuff = "impaled_debuff";

    // By monster: what each stores and when it ends.
    private readonly Dictionary<int, List<(double Stored, double Until, DamageType Type)>> _impales = [];

    /// <summary>What an extraction took: how many Impales, of which kinds, and whether the target was poisoned.</summary>
    internal readonly record struct ImpaleExtraction(int Count, bool Spectral, bool Electrified, bool Poisoned);

    // What the hits since it was last emptied took (InstanceSessionPoe2.MaligarosExtraction.cs).
    private readonly List<ImpaleExtraction> _extractions = [];

    /// <summary>What each Impale on the i-th monster stores.</summary>
    public IReadOnlyList<double> MonsterImpales(int i, double now)
    {
        lock (_lock) return _impales.TryGetValue(i, out var on) ? [.. on.Where(x => now < x.Until).Select(x => x.Stored)] : [];
    }

    // When the player extracted Impales: one entry each.
    private readonly Recent _impalesExtracted = new();

    // "{0}% increased Magnitude of Poison you inflict per Impale on target": read by no calculator of the client; in the one sum (inferred).
    private int PoisonPerImpale(int i, double now) => S(CombatStatsLocked(now), "poison_effect_+%_per_impale_on_target") is not 0 and var each ? each * MonsterImpales(i, now).Count : 0;

    // A stat of the skill's hit: the player's own, the gem's and its supports'.
    private Func<string, int> ImpaleStats(uint skillId, double now)
    {
        var skill = SkillStatBag(skillId);
        var own = CombatStatsLocked(now);
        return id => S(own, id) + skill.GetValueOrDefault(id);
    }

    // How many Impales a hit inflicts, asked before it lands: its skill's, a critical one's ("Critical Hits Impale") and, of an attack
    // (its gem given), the weapon's own; "Impaling Hits with this Weapon Impale +1 time" adds to a hit that inflicts any.
    private int ImpalesInflicted(int i, uint skillId, bool critical, Poe2Gems.Effect? weapon, double now, bool empowered = false, Func<string, int>? stats = null)
    {
        var stat = stats ?? ImpaleStats(skillId, now);
        if (stat("cannot_impale") != 0) return 0;
        int count = Math.Max(0, stat("inflict_impale_X_times_on_hit") + (empowered ? stat("empowered_attacks_inflict_impale_X_times_on_hit") : 0)) + (critical ? stat("inflict_impale_X_times_on_critical_hit") : 0) + ((_hitChords & Chords.Impale) != 0 ? 1 : 0);
        if (weapon is null) return count;
        count += StrikingHandLocal("local_hits_with_this_weapon_inflict_X_impales") + (weapon.Is("Slam") ? StrikingHandLocal("local_slams_inflict_X_impales") : 0)
            + (FrozenForSkills(i, now) ? StrikingHandLocal("local_hits_with_this_weapon_inflict_X_impales_against_frozen_enemies") : 0);
        return count > 0 ? count + StrikingHandLocal("local_impaling_hits_impales_inflicted_+") : 0;
    }

    // "Treat Cold Damage as though it was Physical for determining Impale Magnitude" (read by 0x1427b9930).
    private double ImpaleBase(double physical, double cold, uint skillId, double now, Func<string, int>? stats = null) =>
        physical + (cold != 0 && (stats ?? ImpaleStats(skillId, now))("base_cold_damage_can_impale") != 0 ? cold : 0);

    // A triggered skill's own: SkillStatBag knows only the gem's.
    private static int TriggeredImpales(AttackUse? use, int set) => use is not null && use.Gem.Is("Triggered") ? use.Value(set, "inflict_impale_X_times_on_hit") : 0;

    // And its magnitude ("active_skill_impale_magnitude_+%_final"), where the skill it belongs to is another one: Cluster Trap's explosion.
    private Func<string, int>? TriggeredMagnitude(AttackUse? use, int set, uint skillId, Func<string, int>? stat) =>
        stat is null || use is null || !use.Gem.Is("Triggered") || GemOf(skillId)?.Gem.Effect.Id == use.Gem.Effect.Id ? stat
            : id => id == "active_skill_impale_magnitude_+%_final" ? stat(id) + use.Value(set, id) : stat(id);

    /// <summary>A hit's Impales: <paramref name="physical"/> is its physical damage before mitigation, without what it extracted.</summary>
    internal IEnumerable<byte[]> ImpaleMonster(int i, double physical, int count, uint skillId, double now, bool spell = false, Func<string, int>? stats = null, bool weapon = false)
    {
        if (count <= 0 || physical <= 0 || !MonsterTargetable(i, now)) return [];
        var stat = stats ?? ImpaleStats(skillId, now);
        double stored = physical * ImpalePercent / 100
            * Math.Max(0, 1 + (stat("impale_magnitude_+%") + (spell ? stat("spell_impale_magnitude_+%") : 0)
                + (PinOf(i, now) is not null ? S(CombatStatsLocked(now), "pinned_enemies_have_impale_magnitude_on_self_+%") : 0) + NecroticImpale(i, stat, now)) / 100.0)   // the pinned one's by its text
            * Math.Max(0, 1 + stat("active_skill_impale_magnitude_+%_final") / 100.0);
        if (stored <= 0) return [];
        double until = stat("impale_lasts_X_ms_instead") is > 0 and var ms ? now + ms / 1000.0 : double.PositiveInfinity;
        if (!_impales.TryGetValue(i, out var on)) _impales[i] = on = [];
        on.RemoveAll(x => now >= x.Until);
        // An Impale is of one kind; one that would be both is spectral (ours).
        var type = stat("impales_are_spectral") != 0 ? DamageType.Chaos
            : stat("impales_are_electrified") != 0 || !spell && StrikingHandLocal("local_impales_are_electrified") != 0 ? DamageType.Lightning : DamageType.Physical;
        int most = ImpaleMaximum + stat("number_of_additional_maximum_impale_stacks");
        for (int k = 0; k < count; k++)
        {
            if (on.Count >= most)
            {
                var weakest = on.MinBy(x => x.Stored);
                if (weakest.Stored >= stored) break;
                on.Remove(weakest);
            }
            on.Add((stored, until, type));
        }
        return ShowImpales(i, skillId, now);
    }

    /// <summary>What a hit of the skill takes off the monster and adds to its physical damage before mitigation: 0 for a hit that
    /// inflicts Impale itself, a spell without spells_can_extract_impale, and a skill with cannot_extract_impale.</summary>
    private DamagePoe2 ExtractImpale(int i, uint skillId, double now, List<byte[]> sent, int inflicts, bool spell = false, bool critical = false, bool weapon = false,
        AttackUse? use = null, int set = 0)
    {
        if (!_impales.TryGetValue(i, out var on) || on.RemoveAll(x => now >= x.Until) >= 0 && on.Count == 0) return default;
        var stat = ImpaleStats(skillId, now);
        if (inflicts > 0 || BarsExtraction() || critical && stat("critical_hits_cannot_extract_impale") != 0
            || spell && stat("spells_can_extract_impale") == 0) return default;
        // Of a skill whose stat sets differ in it (Maligaro's Extraction), the set that hits.
        bool BarsExtraction() => stat("cannot_extract_impale") != 0
            && (use is null || use.Has(set, "cannot_extract_impale") || use.Modifiers.Stat("cannot_extract_impale") != 0 || S(CombatStatsLocked(now), "cannot_extract_impale") != 0);
        int chance = Math.Max(0, stat("surpassing_chance_%_to_extract_up_to_an_additional_impale_stack"));
        int take = 1 + Math.Max(0, stat("extract_up_to_X_additional_impale_stacks_on_hit")) + (weapon ? StrikingHandLocal("local_extract_up_to_X_additional_impale_stacks_on_hit") : 0) + chance / 100 + (chance % 100 > 0 && _random.Next(100) < chance % 100 ? 1 : 0);
        if (stat("chance_to_extract_all_impale_stacks_instead_%") is > 0 and var all && _random.Next(100) < all) take = on.Count;
        return TakeImpales(i, take, skillId, now, sent);
    }

    private static bool TakesImpales(Minion m) => m.SwarmReach > 0 || m.Monster.VarietyId == LivingLightningVariety;

    // The strongest ones first; `yours` is false for a minion's.
    private DamagePoe2 TakeImpales(int i, int take, uint skillId, double now, List<byte[]> sent, bool yours = true)
    {
        if (!_impales.TryGetValue(i, out var on)) return default;
        var taken = on.OrderByDescending(x => x.Stored).Take(take).ToList();
        if (taken.Count == 0) return default;
        foreach (var x in taken) on.Remove(x);
        if (yours)
        {
            foreach (var _ in taken) _impalesExtracted.Add(now);
            NoteExtracted(i, taken.Count, now);
            _extractions.Add(new(taken.Count, taken.Any(x => x.Type == DamageType.Chaos), taken.Any(x => x.Type == DamageType.Lightning), HasBuff(MonsterId(i), "poison", now)));
            if (ImpaleStats(skillId, now)("enemies_from_which_you_have_extracted_an_impale_cannot_recover_life") != 0) _neverRecovers.Add(i);
        }
        sent.AddRange(ShowImpales(i, skillId, now));
        return DamagePoe2.From(t => taken.Where(x => x.Type == t).Sum(x => x.Stored));
    }

    // Once the hit that took them has landed. Anything else that follows an extraction belongs here.
    private IEnumerable<byte[]> AfterExtraction(int i, uint skillId, DamagePoe2 taken, bool poisoned, double now, bool yours = true)
    {
        double stored = taken.Total;
        if (stored > 0 && yours) foreach (var m in GainShard(now)) yield return m;
        if (stored <= 0) yield break;
        // "Extracting Impales causes you to recover {0}% of Extracted damage as life over 4 seconds": of what they stored.
        if (yours && S(CombatStatsLocked(now), "recover_x%_of_damage_you_extract_from_impales_as_life_over_4_seconds") is > 0 and var share)
        {
            if (double.IsNaN(_recoupFrom)) _recoupFrom = now;
            _recoup.Add(new Recoup { Pool = InstanceCombatPoe2.LifePool, Left = stored * share / 100, PerSecond = stored * share / 100 / 4 });
        }
        var at = MonsterCell(i, now);
        if (taken.Chaos > 0)
            for (int k = 0; k < _monsters.Count; k++)
                if (MonsterAlive(k) && (k == i || InArea(k, at, ImpaleAreaRadius * CellsPerRadiusUnit, now)))
                {
                    double chaos = taken.Chaos * SpectralExplosionPercent / 100 * MonsterTakenMore(k, Poe2SkillKinds.Element.Chaos, now);
                    int before = _monsterLife[k];
                    foreach (var m in WithChaosShare(chaos, chaos, () => WithParts(DamagePoe2.Of(DamageType.Chaos, chaos), () => DamageMonster(k, WholeHit(chaos), now, mitigated: true)))) yield return m;
                    if (BagStat("your_impale_explosions_apply_paralysis") != 0) foreach (var m in GainNeurotoxin(k, before - _monsterLife[k], now)) yield return m;
                }
        if (taken.Lightning > 0)
        {
            double burst = taken.Lightning * ElectrifiedExplosionPercent / 100;
            double more = (1 + ImpaleStats(skillId, now)("impale_aoe_electrocutes_as_though_dealt_damage_+%_final") / 100.0) * ImmobilisationMore();
            for (int k = 0; k < _monsters.Count; k++)
                if (MonsterAlive(k) && (k == i || InArea(k, at, ImpaleAreaRadius * CellsPerRadiusUnit, now)))
                {
                    double lightning = burst * MonsterTakenMore(k, Poe2SkillKinds.Element.Lightning, now);
                    foreach (var m in WithChaosShare(0, lightning, () => WithParts(DamagePoe2.Of(DamageType.Lightning, lightning), () => DamageMonster(k, WholeHit(lightning), now, mitigated: true)))) yield return m;
                    if (StunBar) foreach (var m in BarColdLightning(k, 0, WholeHit(burst), 0, true, more * MarkedImmobilisation(k, now), skillId, now)) yield return m;
                }
        }
        if (!poisoned) yield break;
        for (int k = 0; k < _monsters.Count; k++)
            if (MonsterAlive(k) && (k == i || InArea(k, at, ImpaleAreaRadius * CellsPerRadiusUnit, now)))
                foreach (var m in DamageMonster(k, WholeHit(PhysicalHitTaken(k, stored * ImpalePoisonPercent / 100, now)), now, mitigated: true)) yield return m;
    }

    private IEnumerable<byte[]> ShowImpales(int i, uint skillId, double now) => _impales.GetValueOrDefault(i) is { Count: > 0 } on
        ? ApplyBuff(MonsterId(i), ImpaledBuff, on.Max(x => x.Until) - now, now, skillId, stacks: on.Count)
        : RemoveBuff(MonsterId(i), ImpaledBuff);
}
